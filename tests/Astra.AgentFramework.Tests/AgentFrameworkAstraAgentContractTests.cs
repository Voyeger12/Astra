using System.Net;
using System.Runtime.CompilerServices;
using Astra.Application.Agents;
using Astra.Application.Errors;
using Astra.Application.Observability;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Astra.AgentFramework.Tests;

/// <summary>
/// Agent Contract Tests: echter Microsoft-Agent-Framework-Pfad, aber ein kontrollierter
/// Fake-<see cref="IChatClient"/> statt Ollama (docs/TEST-STRATEGY.md, Abschnitt 4).
/// </summary>
public sealed class AgentFrameworkAstraAgentContractTests
{
    [Fact]
    public async Task StreamingTextIsForwardedInOrderAndRunEndsCompleted()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var chatClient = new FakeChatClient(FakeChatClient.Stream("Hal", "lo", " Duncan"));
        var agent = CreateAgent(chatClient);
        var request = NewRequest("Sag Hallo");

        var events = await CollectAsync(agent.RunAsync(request, cancellationToken), cancellationToken);

        Assert.IsType<AstraAgentRunStartedEvent>(events[0]);
        Assert.Equal(["Hal", "lo", " Duncan"], events.OfType<AstraAgentTextDeltaEvent>().Select(x => x.Delta));
        Assert.Single(events.OfType<AstraAgentTextDeltaEvent>().Select(x => x.ProviderCallId).Distinct());
        Assert.Contains(events, x => x is AstraAgentStatusChangedEvent { Status: AstraAgentRunStatus.Generating });
        Assert.IsType<AstraAgentCompletedEvent>(events[^1]);
        Assert.Single(events, x => x.IsTerminal);
        Assert.All(events, x => Assert.Equal(request.OperationId, x.OperationId));
        Assert.All(events, x => Assert.Equal(request.AgentRunId, x.AgentRunId));
    }

    [Fact]
    public async Task ReasoningPhaseSwitchesToGeneratingButIsNotShownAsAnswerText()
    {
        // Gemessen mit qwen3:4b über OllamaSharp: Das Modell streamt zuerst TextReasoningContent, dann TextContent.
        var cancellationToken = TestContext.Current.CancellationToken;
        var chatClient = new FakeChatClient(FakeChatClient.ReasonThenStream("Ich überlege …", "Hallo", "!"));
        var agent = CreateAgent(chatClient);

        var events = await CollectAsync(agent.RunAsync(NewRequest("Sag Hallo"), cancellationToken), cancellationToken);

        var generatingIndex = events.FindIndex(x => x is AstraAgentStatusChangedEvent { Status: AstraAgentRunStatus.Generating });
        var firstDeltaIndex = events.FindIndex(x => x is AstraAgentTextDeltaEvent);
        Assert.InRange(generatingIndex, 0, firstDeltaIndex - 1);
        Assert.Single(events, x => x is AstraAgentStatusChangedEvent { Status: AstraAgentRunStatus.Generating });
        Assert.Equal(["Hallo", "!"], events.OfType<AstraAgentTextDeltaEvent>().Select(x => x.Delta));
        Assert.IsType<AstraAgentCompletedEvent>(events[^1]);
    }

    [Fact]
    public async Task ReasoningAloneAlreadyCountsAsGenerating()
    {
        // Unterscheidet "Denkphase sichtbar" von "Status erst beim ersten Antworttext".
        var cancellationToken = TestContext.Current.CancellationToken;
        var chatClient = new FakeChatClient(FakeChatClient.ReasonThenStream("Ich überlege noch"));
        var agent = CreateAgent(chatClient);

        var events = await CollectAsync(agent.RunAsync(NewRequest("Denk nach"), cancellationToken), cancellationToken);

        Assert.Contains(events, x => x is AstraAgentStatusChangedEvent { Status: AstraAgentRunStatus.Generating });
        Assert.Empty(events.OfType<AstraAgentTextDeltaEvent>());
    }

    [Fact]
    public async Task ConversationContextIsKeptAcrossRuns()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var chatClient = new FakeChatClient(
            FakeChatClient.Stream("Freut mich, Duncan."),
            FakeChatClient.Stream("Du heißt Duncan."));
        var agent = CreateAgent(chatClient);

        await CollectAsync(agent.RunAsync(NewRequest("Ich heiße Duncan."), cancellationToken), cancellationToken);
        await CollectAsync(agent.RunAsync(NewRequest("Wie heiße ich?"), cancellationToken), cancellationToken);

        var secondCall = chatClient.ReceivedCalls[1];
        Assert.Contains(secondCall, m => m.Role == ChatRole.User && m.Text == "Ich heiße Duncan.");
        Assert.Contains(secondCall, m => m.Role == ChatRole.Assistant && m.Text == "Freut mich, Duncan.");
        Assert.Equal("Wie heiße ich?", secondCall.Last(m => m.Role == ChatRole.User).Text);
    }

    [Fact]
    public async Task UserCancellationEndsTheRunAsCancelled()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var chatClient = new FakeChatClient(FakeChatClient.StreamThenWaitForCancellation("Ein langer"));
        var agent = CreateAgent(chatClient);
        using var userCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var events = new List<AstraAgentEvent>();
        await foreach (var item in agent.RunAsync(NewRequest("Erzähl etwas"), userCancellation.Token))
        {
            events.Add(item);
            if (item is AstraAgentTextDeltaEvent)
            {
                await userCancellation.CancelAsync();
            }
        }

        Assert.Equal("Ein langer", Assert.Single(events.OfType<AstraAgentTextDeltaEvent>()).Delta);
        Assert.IsType<AstraAgentCancelledEvent>(events[^1]);
        Assert.Single(events, x => x.IsTerminal);
    }

    [Fact]
    public async Task ProviderThatEndsSilentlyOnCancellationStillYieldsCancelled()
    {
        // Gemessen mit OllamaSharp 5.5.2: Bei Abbruch endet der Strom ohne OperationCanceledException.
        // Der Adapter darf das nicht als Completed melden.
        var cancellationToken = TestContext.Current.CancellationToken;
        var chatClient = new FakeChatClient(FakeChatClient.StreamThenEndSilentlyOnCancellation("Ein Teil"));
        var agent = CreateAgent(chatClient);
        using var userCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var events = new List<AstraAgentEvent>();
        await foreach (var item in agent.RunAsync(NewRequest("Erzähl etwas"), userCancellation.Token))
        {
            events.Add(item);
            if (item is AstraAgentTextDeltaEvent)
            {
                await userCancellation.CancelAsync();
            }
        }

        Assert.IsType<AstraAgentCancelledEvent>(events[^1]);
        Assert.DoesNotContain(events, x => x is AstraAgentCompletedEvent);
    }

    [Fact]
    public async Task CancelledOrFailedTurnsDoNotBecomePartOfTheConversationContext()
    {
        // Gemessen mit Microsoft.Agents.AI 1.28.0: Wirft der Provider wie bei IChatClient üblich eine Exception,
        // wird der nicht abgeschlossene Wechsel nicht in die AgentSession übernommen. Für Ollama stellt
        // Astra.Infrastructure dieses Verhalten sicher (CancellationConformingChatClient).
        // Die Oberfläche weist darauf hin; dieser Test meldet eine Änderung beim Update.
        var cancellationToken = TestContext.Current.CancellationToken;
        var chatClient = new FakeChatClient(
            FakeChatClient.StreamThenWaitForCancellation("Teilantwort"),
            FakeChatClient.Throw(new HttpRequestException("connection refused")),
            FakeChatClient.Stream("Antwort"));
        var agent = CreateAgent(chatClient);

        using (var userCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            await foreach (var item in agent.RunAsync(NewRequest("Abgebrochene Frage"), userCancellation.Token))
            {
                if (item is AstraAgentTextDeltaEvent)
                {
                    await userCancellation.CancelAsync();
                }
            }
        }

        await CollectAsync(agent.RunAsync(NewRequest("Fehlgeschlagene Frage"), cancellationToken), cancellationToken);
        await CollectAsync(agent.RunAsync(NewRequest("Neue Frage"), cancellationToken), cancellationToken);

        var lastCall = chatClient.ReceivedCalls[^1];
        Assert.Equal("Neue Frage", Assert.Single(lastCall, m => m.Role == ChatRole.User).Text);
        Assert.DoesNotContain(lastCall, m => m.Role == ChatRole.Assistant);
    }

    [Fact]
    public async Task UnreachableOllamaBecomesSafeProviderUnavailableFailure()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionRefused = new HttpRequestException(
            "Es konnte keine Verbindung hergestellt werden. (localhost:11434)",
            new IOException("secret internal detail"));
        var chatClient = new FakeChatClient(FakeChatClient.Throw(connectionRefused));
        var agent = CreateAgent(chatClient);
        var request = NewRequest("Hallo?");

        var events = await CollectAsync(agent.RunAsync(request, cancellationToken), cancellationToken);

        var failure = Assert.IsType<AstraAgentFailedEvent>(events[^1]);
        Assert.Equal(AstraErrorCode.AgentProviderUnavailable, failure.Error.Code);
        Assert.Equal(AstraErrorCategory.Unavailable, failure.Error.Category);
        Assert.True(failure.Error.IsRetryable);
        Assert.Equal(request.OperationId, failure.Error.OperationId);
        Assert.DoesNotContain("11434", failure.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", failure.Error.Message, StringComparison.Ordinal);
        Assert.Empty(events.OfType<AstraAgentTextDeltaEvent>());
    }

    [Fact]
    public async Task HttpErrorStatusIsProviderFailureNotUnavailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var chatClient = new FakeChatClient(FakeChatClient.Throw(
            new HttpRequestException("Internal Server Error", inner: null, HttpStatusCode.InternalServerError)));
        var agent = CreateAgent(chatClient);

        var events = await CollectAsync(agent.RunAsync(NewRequest("Hallo?"), cancellationToken), cancellationToken);

        var failure = Assert.IsType<AstraAgentFailedEvent>(events[^1]);
        Assert.Equal(AstraErrorCode.AgentProviderFailure, failure.Error.Code);
        Assert.Equal(AstraErrorCategory.ProviderFailure, failure.Error.Category);
    }

    [Fact]
    public async Task MissingModelIsReportedAsModelNotFound()
    {
        // Gemessen mit Ollama 0.40.21 und OllamaSharp 5.5.2: ein nicht installiertes Modell liefert
        // beim Chat eine HttpRequestException mit Status 404, keinen eigenen Exceptiontyp.
        var cancellationToken = TestContext.Current.CancellationToken;
        var chatClient = new FakeChatClient(FakeChatClient.Throw(
            new HttpRequestException("Response status code does not indicate success: 404 (Not Found).", inner: null, HttpStatusCode.NotFound)));
        var agent = CreateAgent(chatClient);

        var events = await CollectAsync(agent.RunAsync(NewRequest("Hallo?"), cancellationToken), cancellationToken);

        var failure = Assert.IsType<AstraAgentFailedEvent>(events[^1]);
        Assert.Equal(AstraErrorCode.AgentModelNotFound, failure.Error.Code);
        Assert.Equal(AstraErrorCategory.NotFound, failure.Error.Category);
        Assert.Contains("ollama pull", failure.Error.SuggestedAction, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProviderTimeoutIsNotMistakenForUserCancellation()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var httpTimeout = new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.", new TimeoutException());
        var chatClient = new FakeChatClient(FakeChatClient.Throw(httpTimeout));
        var agent = CreateAgent(chatClient);

        var events = await CollectAsync(agent.RunAsync(NewRequest("Hallo?"), cancellationToken), cancellationToken);

        var failure = Assert.IsType<AstraAgentFailedEvent>(events[^1]);
        Assert.Equal(AstraErrorCode.AgentTimeout, failure.Error.Code);
        Assert.Equal(AstraErrorCategory.Timeout, failure.Error.Category);
        Assert.DoesNotContain(events, x => x is AstraAgentCancelledEvent);
    }

    [Fact]
    public async Task SafeErrorFromProviderIsPassedThroughWithRunOperationId()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var providerError = new AstraError(
            AstraErrorCode.OllamaConfigurationInvalid,
            AstraErrorCategory.Validation,
            "Die Ollama-Einstellungen sind ungültig.",
            isRetryable: false,
            suggestedAction: "Prüfe Astra:Ollama:Endpoint.");
        var chatClient = new FakeChatClient(FakeChatClient.Throw(new AstraErrorException(providerError)));
        var agent = CreateAgent(chatClient);
        var request = NewRequest("Hallo?");

        var events = await CollectAsync(agent.RunAsync(request, cancellationToken), cancellationToken);

        var failure = Assert.IsType<AstraAgentFailedEvent>(events[^1]);
        Assert.Equal(AstraErrorCode.OllamaConfigurationInvalid, failure.Error.Code);
        Assert.Equal(AstraErrorCategory.Validation, failure.Error.Category);
        Assert.Equal(providerError.Message, failure.Error.Message);
        Assert.Equal(providerError.SuggestedAction, failure.Error.SuggestedAction);
        Assert.False(failure.Error.IsRetryable);
        Assert.Equal(request.OperationId, failure.Error.OperationId);
    }

    [Fact]
    public async Task UnknownExceptionStaysUnexpected()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var chatClient = new FakeChatClient(FakeChatClient.Throw(new InvalidDataException("kaputt")));
        var agent = CreateAgent(chatClient);

        var events = await CollectAsync(agent.RunAsync(NewRequest("Hallo?"), cancellationToken), cancellationToken);

        var failure = Assert.IsType<AstraAgentFailedEvent>(events[^1]);
        Assert.Equal(AstraErrorCode.Unexpected, failure.Error.Code);
        Assert.Equal(AstraErrorCategory.Unexpected, failure.Error.Category);
        Assert.False(failure.Error.IsRetryable);
        Assert.DoesNotContain("kaputt", failure.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SessionRecoversAfterProviderWasUnavailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var chatClient = new FakeChatClient(
            FakeChatClient.Throw(new HttpRequestException("connection refused")),
            FakeChatClient.Stream("Jetzt klappt es."));
        var agent = CreateAgent(chatClient);

        var failedRun = await CollectAsync(agent.RunAsync(NewRequest("Hallo?"), cancellationToken), cancellationToken);
        var nextRun = await CollectAsync(agent.RunAsync(NewRequest("Nochmal"), cancellationToken), cancellationToken);

        Assert.IsType<AstraAgentFailedEvent>(failedRun[^1]);
        Assert.IsType<AstraAgentCompletedEvent>(nextRun[^1]);
        Assert.Equal("Jetzt klappt es.", Assert.Single(nextRun.OfType<AstraAgentTextDeltaEvent>()).Delta);
    }

    private static AgentFrameworkAstraAgent CreateAgent(IChatClient chatClient) =>
        new(chatClient, TimeProvider.System, NullLogger<AgentFrameworkAstraAgent>.Instance);

    private static AstraAgentRequest NewRequest(string text) => new(text, OperationId.New(), AgentRunId.New());

    private static async Task<List<AstraAgentEvent>> CollectAsync(
        IAsyncEnumerable<AstraAgentEvent> events,
        CancellationToken cancellationToken)
    {
        var result = new List<AstraAgentEvent>();
        await foreach (var item in events.ValidateTerminalContract(cancellationToken))
        {
            result.Add(item);
        }

        return result;
    }

    /// <summary>
    /// Kontrollierter Provider-Test-Double: jeder Aufruf verwendet das nächste Verhalten
    /// und merkt sich die empfangenen Nachrichten, damit Kontext und Reihenfolge prüfbar sind.
    /// </summary>
    private sealed class FakeChatClient : IChatClient
    {
        private readonly Queue<Behavior> behaviors;

        public FakeChatClient(params Behavior[] behaviors) => this.behaviors = new Queue<Behavior>(behaviors);

        public delegate IAsyncEnumerable<ChatResponseUpdate> Behavior(CancellationToken cancellationToken);

        public List<IReadOnlyList<ChatMessage>> ReceivedCalls { get; } = [];

        public static Behavior Stream(params string[] chunks) => cancellationToken => StreamAsync(chunks, cancellationToken);

        public static Behavior StreamThenWaitForCancellation(string chunk) => cancellationToken => StreamThenWaitAsync(chunk, cancellationToken);

        public static Behavior Throw(Exception exception) => _ => ThrowAsync(exception);

        public static Behavior StreamThenEndSilentlyOnCancellation(string chunk) =>
            cancellationToken => StreamThenEndSilentlyAsync(chunk, cancellationToken);

        public static Behavior ReasonThenStream(string reasoning, params string[] chunks) =>
            cancellationToken => ReasonThenStreamAsync(reasoning, chunks, cancellationToken);

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Astra uses streaming responses only.");

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            ReceivedCalls.Add([.. messages]);
            return behaviors.Dequeue()(cancellationToken);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose()
        {
        }

        private static async IAsyncEnumerable<ChatResponseUpdate> StreamAsync(
            string[] chunks,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var messageId = Guid.NewGuid().ToString("N");
            foreach (var chunk in chunks)
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                yield return new ChatResponseUpdate(ChatRole.Assistant, chunk) { MessageId = messageId };
            }
        }

        private static async IAsyncEnumerable<ChatResponseUpdate> StreamThenEndSilentlyAsync(
            string chunk,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, chunk);

            // Wie OllamaSharp: auf Cancellation warten, dann den Strom ohne Exception beenden.
            var neverCompletes = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await neverCompletes.Task.WaitAsync(cancellationToken).ContinueWith(
                _ => { },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        private static async IAsyncEnumerable<ChatResponseUpdate> ReasonThenStreamAsync(
            string reasoning,
            string[] chunks,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var messageId = Guid.NewGuid().ToString("N");
            foreach (var part in reasoning.Split(' '))
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                yield return new ChatResponseUpdate(ChatRole.Assistant, [new TextReasoningContent(part + " ")]) { MessageId = messageId };
            }

            foreach (var chunk in chunks)
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                yield return new ChatResponseUpdate(ChatRole.Assistant, chunk) { MessageId = messageId };
            }
        }

        private static async IAsyncEnumerable<ChatResponseUpdate> StreamThenWaitAsync(
            string chunk,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, chunk);

            // Ein Modell, das erst durch Cancellation endet: kein Zeitfenster, nur das Token entscheidet.
            var neverCompletes = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await neverCompletes.Task.WaitAsync(cancellationToken);
        }

        private static async IAsyncEnumerable<ChatResponseUpdate> ThrowAsync(Exception exception)
        {
            await Task.Yield();
            if (exception is not null)
            {
                throw exception;
            }

            yield break;
        }
    }
}
