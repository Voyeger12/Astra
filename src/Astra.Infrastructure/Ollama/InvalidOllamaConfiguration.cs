using Astra.Application.Errors;
using Astra.Application.Providers;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Astra.Infrastructure.Ollama;

/// <summary>
/// Ersatz-Registrierung, wenn <c>Astra:Ollama</c> ungültig konfiguriert ist: Astra startet trotzdem,
/// zeigt den Fehler in der Statuszeile und beantwortet Chatversuche mit demselben sicheren Fehler.
/// </summary>
public sealed partial class InvalidOllamaConfiguration : IAstraProviderStatusService, IChatClient
{
    private readonly string modelDisplayName;
    private readonly string reason;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<InvalidOllamaConfiguration> logger;

    public InvalidOllamaConfiguration(
        string? configuredModel,
        string reason,
        TimeProvider timeProvider,
        ILogger<InvalidOllamaConfiguration> logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        modelDisplayName = string.IsNullOrWhiteSpace(configuredModel) ? OllamaSettings.DefaultModel : configuredModel.Trim();
        this.reason = reason;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    public static AstraError Error { get; } = new(
        AstraErrorCode.OllamaConfigurationInvalid,
        AstraErrorCategory.Validation,
        "Die Ollama-Einstellungen sind ungültig.",
        isRetryable: false,
        suggestedAction: "Prüfe Astra:Ollama:Endpoint (absolute http- oder https-Adresse) und Astra:Ollama:Model, dann starte Astra neu.");

    public ValueTask<AstraProviderStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LogInvalidConfiguration(logger, reason);
        return ValueTask.FromResult(new AstraProviderStatus(
            AstraProviderState.InvalidConfiguration,
            OllamaProviderStatusService.ProviderDisplayName,
            modelDisplayName,
            timeProvider.GetUtcNow(),
            Error));
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Task.FromException<ChatResponse>(new AstraErrorException(Error));

    /// <summary>Jeder Chatversuch endet mit dem sicheren Konfigurationsfehler.</summary>
    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new AstraErrorException(Error);

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose()
    {
    }

    [LoggerMessage(EventId = 3003, Level = LogLevel.Warning, Message = "Ollama configuration is invalid: {Reason}")]
    private static partial void LogInvalidConfiguration(ILogger logger, string reason);
}
