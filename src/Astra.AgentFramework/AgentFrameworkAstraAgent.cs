using System.Net;
using System.Runtime.CompilerServices;
using Astra.Application.Agents;
using Astra.Application.Errors;
using Astra.Application.Observability;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Astra.AgentFramework;

/// <summary>
/// Adapter zwischen dem Astra-Vertrag <see cref="IAstraAgent"/> und dem Microsoft Agent Framework.
/// Übersetzt Streaming-Updates in Astra-Ereignisse und technische Exceptions in sichere Astra-Fehler.
/// </summary>
/// <remarks>
/// Die <see cref="AgentSession"/> hält den Gesprächsverlauf im Speicher, solange diese Instanz lebt
/// (Singleton in der Desktop-Anwendung). Sie wird beim ersten Lauf angelegt und nicht persistiert (ADR-013).
/// </remarks>
public sealed partial class AgentFrameworkAstraAgent : IAstraAgent
{
    private readonly AIAgent agent;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<AgentFrameworkAstraAgent> logger;
    private AgentSession? session;

    public AgentFrameworkAstraAgent(
        IChatClient chatClient,
        TimeProvider timeProvider,
        ILogger<AgentFrameworkAstraAgent> logger)
    {
        ArgumentNullException.ThrowIfNull(chatClient);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        agent = new ChatClientAgent(chatClient, instructions: null, name: "Astra");
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    public async IAsyncEnumerable<AstraAgentEvent> RunAsync(
        AstraAgentRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var startedAt = timeProvider.GetTimestamp();
        var providerCallId = ProviderCallId.New();
        LogRunStarted(logger, request.OperationId, request.AgentRunId);

        yield return new AstraAgentRunStartedEvent(request.OperationId, request.AgentRunId, Now());
        yield return Status(request, AstraAgentRunStatus.Connecting);

        IAsyncEnumerator<AgentResponseUpdate>? updates = null;
        AstraAgentEvent? terminal = null;
        var generating = false;

        try
        {
            try
            {
                session ??= await agent.CreateSessionAsync(cancellationToken).ConfigureAwait(false);
                updates = agent.RunStreamingAsync(request.UserText, session, cancellationToken: cancellationToken)
                    .GetAsyncEnumerator(cancellationToken);
            }
            catch (Exception exception)
            {
                terminal = MapFailure(exception, request, cancellationToken);
            }

            while (terminal is null)
            {
                string? text = null;
                var isReasoning = false;
                try
                {
                    if (!await updates!.MoveNextAsync().ConfigureAwait(false))
                    {
                        break;
                    }

                    text = updates.Current.Text;
                    isReasoning = updates.Current.Contents.OfType<TextReasoningContent>().Any();
                }
                catch (Exception exception)
                {
                    terminal = MapFailure(exception, request, cancellationToken);
                    break;
                }

                // Denkphasen (z. B. qwen3) zählen schon als Generieren, ihr Text wird aber nicht als Antwort gezeigt.
                if (!generating && (isReasoning || !string.IsNullOrEmpty(text)))
                {
                    generating = true;
                    yield return Status(request, AstraAgentRunStatus.Generating);
                }

                if (!string.IsNullOrEmpty(text))
                {
                    yield return new AstraAgentTextDeltaEvent(request.OperationId, request.AgentRunId, Now(), providerCallId, text);
                }
            }
        }
        finally
        {
            if (updates is not null)
            {
                await updates.DisposeAsync().ConfigureAwait(false);
            }
        }

        // Manche Provider (gemessen: OllamaSharp 5.5.2) beenden den Strom bei Abbruch ohne Exception.
        // Ein ausgelöstes Benutzer-Token bedeutet trotzdem Abbruch, nie Abschluss.
        if (terminal is null && cancellationToken.IsCancellationRequested)
        {
            LogRunCancelled(logger, request.OperationId, request.AgentRunId);
            terminal = new AstraAgentCancelledEvent(request.OperationId, request.AgentRunId, Now());
        }

        if (terminal is null)
        {
            var duration = timeProvider.GetElapsedTime(startedAt);
            LogRunCompleted(logger, request.OperationId, request.AgentRunId, (long)duration.TotalMilliseconds);
            terminal = new AstraAgentCompletedEvent(request.OperationId, request.AgentRunId, Now(), duration);
        }

        yield return terminal;
    }

    private AstraAgentEvent MapFailure(Exception exception, AstraAgentRequest request, CancellationToken cancellationToken)
    {
        // Nur ein tatsächlich ausgelöstes Benutzer-Token zählt als Abbruch (docs/ERROR-HANDLING.md, Abschnitt Cancellation).
        if (exception is OperationCanceledException && cancellationToken.IsCancellationRequested)
        {
            LogRunCancelled(logger, request.OperationId, request.AgentRunId);
            return new AstraAgentCancelledEvent(request.OperationId, request.AgentRunId, Now());
        }

        var error = exception switch
        {
            // Der Provider kennt den Fehler bereits als sicheren Astra-Fehler: nur die Lauf-ID ergänzen.
            AstraErrorException { Error: var known } => new AstraError(
                known.Code,
                known.Category,
                known.Message,
                known.IsRetryable,
                request.OperationId,
                known.SuggestedAction),
            HttpRequestException { StatusCode: null } => new AstraError(
                AstraErrorCode.AgentProviderUnavailable,
                AstraErrorCategory.Unavailable,
                "Der lokale KI-Dienst ist nicht erreichbar.",
                isRetryable: true,
                request.OperationId,
                "Prüfe, ob Ollama gestartet ist, und versuche es erneut."),
            HttpRequestException { StatusCode: HttpStatusCode.NotFound } => new AstraError(
                AstraErrorCode.AgentModelNotFound,
                AstraErrorCategory.NotFound,
                "Das eingestellte Modell ist im lokalen KI-Dienst nicht installiert.",
                isRetryable: true,
                request.OperationId,
                "Installiere es mit \"ollama pull <modell>\". Die Statuszeile zeigt den Modellnamen."),
            HttpRequestException => new AstraError(
                AstraErrorCode.AgentProviderFailure,
                AstraErrorCategory.ProviderFailure,
                "Der lokale KI-Dienst hat die Anfrage mit einem Fehler beantwortet.",
                isRetryable: true,
                request.OperationId,
                "Versuche es erneut. Bleibt der Fehler, hilft das Ollama-Log bei der Diagnose."),
            OperationCanceledException { InnerException: TimeoutException } => new AstraError(
                AstraErrorCode.AgentTimeout,
                AstraErrorCategory.Timeout,
                "Der lokale KI-Dienst hat nicht rechtzeitig geantwortet.",
                isRetryable: true,
                request.OperationId,
                "Versuche es erneut oder wähle ein kleineres Modell."),
            _ => new AstraError(
                AstraErrorCode.Unexpected,
                AstraErrorCategory.Unexpected,
                "Beim Erzeugen der Antwort ist ein unerwarteter Fehler aufgetreten.",
                isRetryable: false,
                request.OperationId)
        };

        LogRunFailed(logger, exception, request.OperationId, request.AgentRunId, error.Code.Value);
        return new AstraAgentFailedEvent(request.OperationId, request.AgentRunId, Now(), error);
    }

    private AstraAgentStatusChangedEvent Status(AstraAgentRequest request, AstraAgentRunStatus status) =>
        new(request.OperationId, request.AgentRunId, Now(), status);

    private DateTimeOffset Now() => timeProvider.GetUtcNow();

    [LoggerMessage(EventId = 2001, Level = LogLevel.Information, Message = "Agent run {OperationId}/{AgentRunId} started")]
    private static partial void LogRunStarted(ILogger logger, OperationId operationId, AgentRunId agentRunId);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Information, Message = "Agent run {OperationId}/{AgentRunId} completed in {DurationMs} ms")]
    private static partial void LogRunCompleted(ILogger logger, OperationId operationId, AgentRunId agentRunId, long durationMs);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Information, Message = "Agent run {OperationId}/{AgentRunId} was cancelled")]
    private static partial void LogRunCancelled(ILogger logger, OperationId operationId, AgentRunId agentRunId);

    [LoggerMessage(EventId = 2901, Level = LogLevel.Warning, Message = "Agent run {OperationId}/{AgentRunId} failed with {ErrorCode}")]
    private static partial void LogRunFailed(ILogger logger, Exception exception, OperationId operationId, AgentRunId agentRunId, string errorCode);
}
