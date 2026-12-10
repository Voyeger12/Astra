using System.Runtime.CompilerServices;
using Astra.Application.Agents;
using Astra.Application.Chat;
using Astra.Application.Errors;
using Astra.Application.Observability;
using Xunit;

namespace Astra.Application.Tests;

public sealed class LocalChatSessionTests
{
    [Fact]
    public async Task SendStreamsTextDeltasInOrderAndEndsWithCompletion()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var agent = new ScriptedAgent(ScriptedAgent.Answer("Hal", "lo", "!"));
        var session = new LocalChatSession(agent);

        var events = await CollectAsync(session.SendAsync("Hallo Astra", cancellationToken), cancellationToken);

        Assert.Equal(["Hal", "lo", "!"], events.OfType<AstraAgentTextDeltaEvent>().Select(x => x.Delta));
        Assert.IsType<AstraAgentCompletedEvent>(events[^1]);
        var request = Assert.Single(agent.Requests);
        Assert.Equal("Hallo Astra", request.UserText);
        Assert.All(events, x => Assert.Equal(request.OperationId, x.OperationId));
        Assert.All(events, x => Assert.Equal(request.AgentRunId, x.AgentRunId));
    }

    [Fact]
    public async Task EveryRunGetsFreshCorrelationIdentifiers()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var agent = new ScriptedAgent(ScriptedAgent.Answer("Eins"), ScriptedAgent.Answer("Zwei"));
        var session = new LocalChatSession(agent);

        await CollectAsync(session.SendAsync("Erste Frage", cancellationToken), cancellationToken);
        await CollectAsync(session.SendAsync("Zweite Frage", cancellationToken), cancellationToken);

        Assert.Equal(2, agent.Requests.Count);
        Assert.NotEqual(agent.Requests[0].OperationId, agent.Requests[1].OperationId);
        Assert.NotEqual(agent.Requests[0].AgentRunId, agent.Requests[1].AgentRunId);
    }

    [Fact]
    public async Task CancellationIsPropagatedToTheAgentAndEndsTheRunAsCancelled()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var agent = new ScriptedAgent(ScriptedAgent.AnswerThenWaitForCancellation("Teil"));
        var session = new LocalChatSession(agent);
        using var userCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var events = new List<AstraAgentEvent>();
        await foreach (var item in session.SendAsync("Erzähl etwas Langes", userCancellation.Token))
        {
            events.Add(item);
            if (item is AstraAgentTextDeltaEvent)
            {
                await userCancellation.CancelAsync();
            }
        }

        Assert.True(agent.LastRunToken.IsCancellationRequested);
        Assert.Equal("Teil", Assert.Single(events.OfType<AstraAgentTextDeltaEvent>()).Delta);
        Assert.IsType<AstraAgentCancelledEvent>(events[^1]);
        Assert.DoesNotContain(events, x => x is AstraAgentCompletedEvent or AstraAgentFailedEvent);
        Assert.False(session.IsRunning);
    }

    [Fact]
    public async Task UnreachableProviderIsReportedAsSafeFailureAndSessionStaysUsable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var agent = new ScriptedAgent(ScriptedAgent.ProviderUnavailable(), ScriptedAgent.Answer("Wieder da"));
        var session = new LocalChatSession(agent);

        var failedRun = await CollectAsync(session.SendAsync("Bist du da?", cancellationToken), cancellationToken);
        var failure = Assert.IsType<AstraAgentFailedEvent>(failedRun[^1]);
        Assert.Equal(AstraErrorCode.AgentProviderUnavailable, failure.Error.Code);
        Assert.Equal(AstraErrorCategory.Unavailable, failure.Error.Category);
        Assert.False(session.IsRunning);

        var nextRun = await CollectAsync(session.SendAsync("Und jetzt?", cancellationToken), cancellationToken);
        Assert.IsType<AstraAgentCompletedEvent>(nextRun[^1]);
    }

    [Fact]
    public async Task SecondSendWhileARunIsActiveIsRejected()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var agent = new ScriptedAgent(ScriptedAgent.AnswerThenWaitForCancellation("Teil"));
        var session = new LocalChatSession(agent);
        using var userCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        await using var firstRun = session.SendAsync("Erste Frage", userCancellation.Token)
            .GetAsyncEnumerator(userCancellation.Token);
        Assert.True(await firstRun.MoveNextAsync());
        Assert.True(session.IsRunning);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await CollectAsync(session.SendAsync("Zweite Frage", cancellationToken), cancellationToken));
        Assert.Single(agent.Requests);

        await userCancellation.CancelAsync();
        while (await firstRun.MoveNextAsync())
        {
        }

        Assert.False(session.IsRunning);
    }

    [Fact]
    public void BlankInputIsRejectedBeforeTheAgentIsCalled()
    {
        var agent = new ScriptedAgent();
        var session = new LocalChatSession(agent);

        Assert.Throws<ArgumentException>(() => session.SendAsync("   ", CancellationToken.None));
        Assert.Empty(agent.Requests);
        Assert.False(session.IsRunning);
    }

    [Fact]
    public async Task AgentThatEndsWithoutTerminalEventViolatesTheContract()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var agent = new ScriptedAgent(ScriptedAgent.AnswerWithoutTerminalEvent("Hallo"));
        var session = new LocalChatSession(agent);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await CollectAsync(session.SendAsync("Hallo", cancellationToken), cancellationToken));
        Assert.False(session.IsRunning);
    }

    private static async Task<List<AstraAgentEvent>> CollectAsync(
        IAsyncEnumerable<AstraAgentEvent> events,
        CancellationToken cancellationToken)
    {
        var result = new List<AstraAgentEvent>();
        await foreach (var item in events.WithCancellation(cancellationToken))
        {
            result.Add(item);
        }

        return result;
    }

    /// <summary>
    /// Test-Double für <see cref="IAstraAgent"/>: Jeder Lauf verwendet das nächste Skript und
    /// reagiert auf Eingabe-IDs und Cancellation wie ein echter Adapter.
    /// </summary>
    private sealed class ScriptedAgent : IAstraAgent
    {
        private readonly Queue<Script> scripts;

        public ScriptedAgent(params Script[] scripts) => this.scripts = new Queue<Script>(scripts);

        public delegate IAsyncEnumerable<AstraAgentEvent> Script(AstraAgentRequest request, CancellationToken cancellationToken);

        public List<AstraAgentRequest> Requests { get; } = [];

        public CancellationToken LastRunToken { get; private set; }

        public IAsyncEnumerable<AstraAgentEvent> RunAsync(AstraAgentRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            LastRunToken = cancellationToken;
            return scripts.Dequeue()(request, cancellationToken);
        }

        public static Script Answer(params string[] deltas) => (request, cancellationToken) => AnswerAsync(request, deltas, cancellationToken);

        public static Script AnswerThenWaitForCancellation(string delta) =>
            (request, cancellationToken) => AnswerThenWaitAsync(request, delta, cancellationToken);

        public static Script ProviderUnavailable() => (request, _) => ProviderUnavailableAsync(request);

        public static Script AnswerWithoutTerminalEvent(string delta) => (request, _) => WithoutTerminalAsync(request, delta);

        private static async IAsyncEnumerable<AstraAgentEvent> AnswerAsync(
            AstraAgentRequest request,
            string[] deltas,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return new AstraAgentRunStartedEvent(request.OperationId, request.AgentRunId, DateTimeOffset.UtcNow);
            var providerCallId = ProviderCallId.New();
            foreach (var delta in deltas)
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                yield return new AstraAgentTextDeltaEvent(request.OperationId, request.AgentRunId, DateTimeOffset.UtcNow, providerCallId, delta);
            }

            yield return new AstraAgentCompletedEvent(request.OperationId, request.AgentRunId, DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(5));
        }

        private static async IAsyncEnumerable<AstraAgentEvent> AnswerThenWaitAsync(
            AstraAgentRequest request,
            string delta,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return new AstraAgentTextDeltaEvent(request.OperationId, request.AgentRunId, DateTimeOffset.UtcNow, ProviderCallId.New(), delta);

            // Simuliert ein Modell, das erst durch Cancellation endet: kein Zeitfenster, nur das Token entscheidet.
            var neverCompletes = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var cancelled = false;
            try
            {
                await neverCompletes.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
            }

            yield return cancelled
                ? new AstraAgentCancelledEvent(request.OperationId, request.AgentRunId, DateTimeOffset.UtcNow)
                : new AstraAgentCompletedEvent(request.OperationId, request.AgentRunId, DateTimeOffset.UtcNow, TimeSpan.Zero);
        }

        private static async IAsyncEnumerable<AstraAgentEvent> ProviderUnavailableAsync(AstraAgentRequest request)
        {
            await Task.Yield();
            yield return new AstraAgentRunStartedEvent(request.OperationId, request.AgentRunId, DateTimeOffset.UtcNow);
            yield return new AstraAgentFailedEvent(
                request.OperationId,
                request.AgentRunId,
                DateTimeOffset.UtcNow,
                new AstraError(
                    AstraErrorCode.AgentProviderUnavailable,
                    AstraErrorCategory.Unavailable,
                    "Der lokale KI-Dienst ist nicht erreichbar.",
                    isRetryable: true,
                    request.OperationId));
        }

        private static async IAsyncEnumerable<AstraAgentEvent> WithoutTerminalAsync(AstraAgentRequest request, string delta)
        {
            await Task.Yield();
            yield return new AstraAgentTextDeltaEvent(request.OperationId, request.AgentRunId, DateTimeOffset.UtcNow, ProviderCallId.New(), delta);
        }
    }
}
