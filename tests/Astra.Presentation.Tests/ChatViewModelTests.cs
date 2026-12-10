using System.Runtime.CompilerServices;
using Astra.Application.Agents;
using Astra.Application.Chat;
using Astra.Application.Errors;
using Astra.Application.Links;
using Astra.Application.Observability;
using Astra.Application.Providers;
using Astra.Presentation.Chat;
using Xunit;

namespace Astra.Presentation.Tests;

/// <summary>
/// ViewModel-Tests nach docs/TEST-STRATEGY.md, Abschnitt 6: Verhalten statt Pixel.
/// Sie laufen ohne Fenster; die echte <see cref="LocalChatSession"/> wird mit einem Test-Agenten verwendet.
/// </summary>
public sealed class ChatViewModelTests
{
    [Fact]
    public async Task SendShowsQuestionAndStreamedAnswerAndClearsInput()
    {
        var agent = new TestAgent(TestAgent.Answer("Hallo ", "Duncan"));
        using var viewModel = CreateViewModel(agent);
        viewModel.Input = "Hallo Astra";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, viewModel.Input);
        Assert.Equal(2, viewModel.Messages.Count);
        Assert.True(viewModel.Messages[0].IsFromUser);
        Assert.Equal("Hallo Astra", viewModel.Messages[0].Text);
        Assert.False(viewModel.Messages[1].IsFromUser);
        Assert.Equal("Hallo Duncan", viewModel.Messages[1].Text);
        Assert.Null(viewModel.Messages[1].Note);
        Assert.False(viewModel.Messages[1].IsPending);
        Assert.False(viewModel.IsRunning);
        Assert.Equal("Hallo Astra", Assert.Single(agent.Requests).UserText);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void SendIsDisabledForBlankInput(string input)
    {
        using var viewModel = CreateViewModel(new TestAgent());
        viewModel.Input = input;

        Assert.False(viewModel.SendCommand.CanExecute(null));
    }

    [Fact]
    public async Task WhileRunningSendIsDisabledAndCancelEndsTheRunKeepingPartialText()
    {
        var agent = new TestAgent(TestAgent.AnswerThenWaitForCancellation("Ein Teil"));
        using var viewModel = CreateViewModel(agent);
        viewModel.Input = "Erzähl etwas Langes";

        var run = viewModel.SendCommand.ExecuteAsync(null);
        await agent.WaitingForCancellation;

        Assert.True(viewModel.IsRunning);
        viewModel.Input = "Noch eine Frage";
        Assert.False(viewModel.SendCommand.CanExecute(null));
        Assert.True(viewModel.CancelCommand.CanExecute(null));

        viewModel.CancelCommand.Execute(null);
        await run;

        var answer = viewModel.Messages[^1];
        Assert.Equal("Ein Teil", answer.Text);
        Assert.StartsWith("Abgebrochen.", answer.Note, StringComparison.Ordinal);
        Assert.Contains("nicht Teil des Gesprächsverlaufs", answer.Note, StringComparison.Ordinal);
        Assert.False(viewModel.IsRunning);
        Assert.False(viewModel.CancelCommand.CanExecute(null));
        Assert.True(viewModel.SendCommand.CanExecute(null));
    }

    [Fact]
    public async Task FailureShowsSafeMessageWithCodeAndDiagnosisIdAndRefreshesStatus()
    {
        var agent = new TestAgent(TestAgent.ProviderUnavailable());
        var status = new TestStatusService(AstraProviderState.ServiceUnavailable);
        using var viewModel = NewViewModel(new LocalChatSession(agent), status);
        viewModel.Input = "Bist du da?";

        await viewModel.SendCommand.ExecuteAsync(null);

        var note = viewModel.Messages[^1].Note;
        Assert.NotNull(note);
        Assert.Contains("nicht erreichbar", note, StringComparison.Ordinal);
        Assert.Contains("ASTRA-AGENT-PROVIDER-UNAVAILABLE", note, StringComparison.Ordinal);
        Assert.Contains(agent.Requests[0].OperationId.ToString(), note, StringComparison.Ordinal);
        Assert.Contains("nicht Teil des Gesprächsverlaufs", note, StringComparison.Ordinal);
        Assert.Equal(1, status.Calls);
        Assert.False(viewModel.IsProviderAvailable);
    }

    [Fact]
    public async Task StatusLineShowsAvailableProviderAndModel()
    {
        using var viewModel = NewViewModel(new LocalChatSession(new TestAgent()), new TestStatusService(AstraProviderState.Available));

        await viewModel.RefreshStatusCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsProviderAvailable);
        Assert.Contains("bereit", viewModel.ProviderStatusText, StringComparison.Ordinal);
        Assert.Contains("qwen3:4b", viewModel.ProviderStatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StatusLineShowsMissingModelWithHint()
    {
        using var viewModel = NewViewModel(new LocalChatSession(new TestAgent()), new TestStatusService(AstraProviderState.ModelUnavailable));

        await viewModel.RefreshStatusCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsProviderAvailable);
        Assert.Contains("ollama pull qwen3:4b", viewModel.ProviderStatusText, StringComparison.Ordinal);
    }

    [Fact]
    public void OpeningALinkAsksFirstAndOpensOnlyAfterConfirmation()
    {
        var launcher = new RecordingLauncher();
        var confirmation = new ScriptedConfirmation(answer: true);
        using var viewModel = NewViewModel(new LocalChatSession(new TestAgent()), new TestStatusService(AstraProviderState.Available), launcher, confirmation);
        var link = new Uri("https://learn.microsoft.com/dotnet/");

        viewModel.OpenLinkCommand.Execute(link);

        Assert.Contains(link.AbsoluteUri, Assert.Single(confirmation.Questions), StringComparison.Ordinal);
        Assert.Equal(link, Assert.Single(launcher.Opened));
    }

    [Fact]
    public void DecliningTheConfirmationOpensNothing()
    {
        var launcher = new RecordingLauncher();
        using var viewModel = NewViewModel(new LocalChatSession(new TestAgent()), new TestStatusService(AstraProviderState.Available), launcher, new ScriptedConfirmation(answer: false));

        viewModel.OpenLinkCommand.Execute(new Uri("https://example.com/"));

        Assert.Empty(launcher.Opened);
    }

    [Fact]
    public void ForbiddenLinkIsRejectedWithoutAskingOrOpening()
    {
        var launcher = new RecordingLauncher();
        var confirmation = new ScriptedConfirmation(answer: true);
        using var viewModel = NewViewModel(new LocalChatSession(new TestAgent()), new TestStatusService(AstraProviderState.Available), launcher, confirmation);

        viewModel.OpenLinkCommand.Execute(new Uri("file:///C:/Windows/System32/calc.exe"));

        Assert.Empty(confirmation.Questions);
        Assert.Empty(launcher.Opened);
    }

    [Fact]
    public void ClickingARenderedLinkReachesTheConfirmation()
    {
        var confirmation = new ScriptedConfirmation(answer: false);
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var viewModel = NewViewModel(new LocalChatSession(new TestAgent()), new TestStatusService(AstraProviderState.Available), confirmation: confirmation);
                var document = Astra.Presentation.Markdown.MarkdownDocumentBuilder.Build("[Doku](https://example.com/doku)", viewModel.OpenLinkCommand);
                var link = System.Windows.LogicalTreeHelper.GetChildren(document.Blocks.FirstBlock).OfType<System.Windows.Documents.Hyperlink>().Single();
                var peer = System.Windows.Automation.Peers.ContentElementAutomationPeer.CreatePeerForElement(link);
                ((System.Windows.Automation.Provider.IInvokeProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke();
            }
            catch (Exception exception)
            {
                failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();

        Assert.Single(confirmation.Questions);
    }

    private static ChatViewModel CreateViewModel(TestAgent agent) =>
        NewViewModel(new LocalChatSession(agent), new TestStatusService(AstraProviderState.Available));

    private static ChatViewModel NewViewModel(
        LocalChatSession session,
        IAstraProviderStatusService status,
        RecordingLauncher? launcher = null,
        ScriptedConfirmation? confirmation = null) =>
        new(session, status, new ExternalLinkService(launcher ?? new RecordingLauncher()), confirmation ?? new ScriptedConfirmation(answer: false));

    private sealed class RecordingLauncher : IExternalLinkLauncher
    {
        public List<Uri> Opened { get; } = [];

        public void Open(Uri uri) => Opened.Add(uri);
    }

    private sealed class ScriptedConfirmation(bool answer) : IUserConfirmation
    {
        public List<string> Questions { get; } = [];

        public bool Confirm(string title, string message)
        {
            Questions.Add(message);
            return answer;
        }
    }

    private sealed class TestStatusService(AstraProviderState state) : IAstraProviderStatusService
    {
        public int Calls { get; private set; }

        public ValueTask<AstraProviderStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            AstraError? error = state switch
            {
                AstraProviderState.ServiceUnavailable => new AstraError(
                    AstraErrorCode.AgentProviderUnavailable, AstraErrorCategory.Unavailable, "Der lokale KI-Dienst ist nicht erreichbar.", true),
                AstraProviderState.ModelUnavailable => new AstraError(
                    AstraErrorCode.AgentModelNotFound, AstraErrorCategory.NotFound, "Das Modell qwen3:4b ist nicht installiert.", true, suggestedAction: "Installiere es mit: ollama pull qwen3:4b"),
                _ => null
            };

            return ValueTask.FromResult(new AstraProviderStatus(state, "Ollama", "qwen3:4b", DateTimeOffset.UtcNow, error));
        }
    }

    private sealed class TestAgent : IAstraAgent
    {
        private readonly Queue<Script> scripts;
        private readonly TaskCompletionSource waitingForCancellation = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TestAgent(params Script[] scripts) => this.scripts = new Queue<Script>(scripts);

        public delegate IAsyncEnumerable<AstraAgentEvent> Script(TestAgent agent, AstraAgentRequest request, CancellationToken cancellationToken);

        public List<AstraAgentRequest> Requests { get; } = [];

        /// <summary>Wird erfüllt, sobald ein Skript nur noch auf Cancellation wartet.</summary>
        public Task WaitingForCancellation => waitingForCancellation.Task;

        public IAsyncEnumerable<AstraAgentEvent> RunAsync(AstraAgentRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return scripts.Dequeue()(this, request, cancellationToken);
        }

        public static Script Answer(params string[] deltas) => (_, request, cancellationToken) => AnswerAsync(request, deltas, cancellationToken);

        public static Script AnswerThenWaitForCancellation(string delta) =>
            (agent, request, cancellationToken) => AnswerThenWaitAsync(agent, request, delta, cancellationToken);

        public static Script ProviderUnavailable() => (_, request, _) => FailAsync(request);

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

            yield return new AstraAgentCompletedEvent(request.OperationId, request.AgentRunId, DateTimeOffset.UtcNow, TimeSpan.Zero);
        }

        private static async IAsyncEnumerable<AstraAgentEvent> AnswerThenWaitAsync(
            TestAgent agent,
            AstraAgentRequest request,
            string delta,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return new AstraAgentTextDeltaEvent(request.OperationId, request.AgentRunId, DateTimeOffset.UtcNow, ProviderCallId.New(), delta);

            var neverCompletes = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var cancelled = false;
            agent.waitingForCancellation.TrySetResult();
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

        private static async IAsyncEnumerable<AstraAgentEvent> FailAsync(AstraAgentRequest request)
        {
            await Task.Yield();
            yield return new AstraAgentFailedEvent(
                request.OperationId,
                request.AgentRunId,
                DateTimeOffset.UtcNow,
                new AstraError(
                    AstraErrorCode.AgentProviderUnavailable,
                    AstraErrorCategory.Unavailable,
                    "Der lokale KI-Dienst ist nicht erreichbar.",
                    isRetryable: true,
                    request.OperationId,
                    "Prüfe, ob Ollama gestartet ist, und versuche es erneut."));
        }
    }
}
