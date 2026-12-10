using Astra.Application.Errors;
using Astra.Application.Providers;
using Microsoft.Extensions.Logging;
using OllamaSharp;

namespace Astra.Infrastructure.Ollama;

/// <summary>
/// Prüft, ob der lokale Ollama-Dienst erreichbar ist und das eingestellte Modell installiert ist.
/// </summary>
public sealed partial class OllamaProviderStatusService : IAstraProviderStatusService
{
    public const string ProviderDisplayName = "Ollama";

    /// <summary>Zeitbudget für die Statusprüfung. Ein lokaler Dienst antwortet auf /api/tags deutlich schneller.</summary>
    public static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(5);

    private readonly OllamaApiClient client;
    private readonly OllamaSettings settings;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<OllamaProviderStatusService> logger;

    public OllamaProviderStatusService(
        OllamaApiClient client,
        OllamaSettings settings,
        TimeProvider timeProvider,
        ILogger<OllamaProviderStatusService> logger)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this.client = client;
        this.settings = settings;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    public async ValueTask<AstraProviderStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = new CancellationTokenSource(CheckTimeout, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

        IReadOnlyList<string> installedModels;
        try
        {
            var models = await client.ListLocalModelsAsync(linked.Token).ConfigureAwait(false);
            installedModels = [.. models.Select(model => model.Name)];
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogStatusCheckTimedOut(logger, (long)CheckTimeout.TotalMilliseconds);
            return Unavailable();
        }
        catch (HttpRequestException exception)
        {
            LogServiceUnavailable(logger, exception);
            return Unavailable();
        }

        if (!installedModels.Any(settings.MatchesInstalledModel))
        {
            return Status(
                AstraProviderState.ModelUnavailable,
                new AstraError(
                    AstraErrorCode.AgentModelNotFound,
                    AstraErrorCategory.NotFound,
                    $"Das Modell {settings.Model} ist in Ollama nicht installiert.",
                    isRetryable: true,
                    suggestedAction: $"Installiere es mit: ollama pull {settings.Model}"));
        }

        return Status(AstraProviderState.Available, error: null);
    }

    private AstraProviderStatus Unavailable() => Status(
        AstraProviderState.ServiceUnavailable,
        new AstraError(
            AstraErrorCode.AgentProviderUnavailable,
            AstraErrorCategory.Unavailable,
            "Der lokale KI-Dienst ist nicht erreichbar.",
            isRetryable: true,
            suggestedAction: "Prüfe, ob Ollama gestartet ist, und versuche es erneut."));

    private AstraProviderStatus Status(AstraProviderState state, AstraError? error) =>
        new(state, ProviderDisplayName, settings.Model, timeProvider.GetUtcNow(), error);

    [LoggerMessage(EventId = 3001, Level = LogLevel.Information, Message = "Ollama status check timed out after {DurationMs} ms")]
    private static partial void LogStatusCheckTimedOut(ILogger logger, long durationMs);

    [LoggerMessage(EventId = 3002, Level = LogLevel.Information, Message = "Ollama is not reachable")]
    private static partial void LogServiceUnavailable(ILogger logger, Exception exception);
}
