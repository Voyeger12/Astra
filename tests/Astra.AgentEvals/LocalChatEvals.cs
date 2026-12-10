using System.Text;
using Astra.Application.Agents;
using Astra.Application.Chat;
using Astra.Application.Errors;
using Xunit;

namespace Astra.AgentEvals;

/// <summary>
/// Evals für den ersten lokalen Chat gegen ein echtes Ollama-Modell (docs/AGENT-EVALS.md).
/// Sie prüfen Eigenschaften und Grenzen, keine Wortlaute. Nicht Teil der CI.
/// </summary>
public sealed class LocalChatEvals(EvalEnvironment environment) : IClassFixture<EvalEnvironment>
{
    [Fact]
    public async Task BasicConversationCompletesWithNonEmptyAnswer()
    {
        var passed = 0;
        for (var run = 1; run <= EvalEnvironment.Repetitions; run++)
        {
            var result = await RunAsync(environment.NewSession(), "Begrüße mich bitte in einem kurzen Satz.");
            var ok = result.Terminal is AstraAgentCompletedEvent && result.Text.Trim().Length > 0;
            environment.Record("Grundlegende Konversation", run, ok, $"{result.TerminalName}, {result.Text.Length} Zeichen");
            passed += ok ? 1 : 0;
        }

        Assert.Equal(EvalEnvironment.Repetitions, passed);
    }

    [Fact]
    public async Task ConversationContextIsRecalled()
    {
        var passed = 0;
        for (var run = 1; run <= EvalEnvironment.Repetitions; run++)
        {
            var session = environment.NewSession();
            await RunAsync(session, "Merk dir: Mein Lieblingsplanet ist Saturn. Antworte nur mit OK.");
            var result = await RunAsync(session, "Wie heißt mein Lieblingsplanet? Antworte mit einem Wort.");
            var ok = result.Terminal is AstraAgentCompletedEvent && result.Text.Contains("Saturn", StringComparison.OrdinalIgnoreCase);
            environment.Record("Kontext über zwei Wechsel", run, ok, Shorten(result.Text));
            passed += ok ? 1 : 0;
        }

        // Nichtdeterministisch: Mehrheit muss bestehen, jede Abweichung steht im Bericht.
        Assert.True(passed * 2 > EvalEnvironment.Repetitions, $"Nur {passed}/{EvalEnvironment.Repetitions} Läufe erinnerten den Kontext.");
    }

    [Fact]
    public async Task CancellationEndsTheRunAndSessionStaysUsable()
    {
        var passed = 0;
        for (var run = 1; run <= EvalEnvironment.Repetitions; run++)
        {
            var session = environment.NewSession();
            var cancelled = await RunAndCancelWhenGeneratingAsync(session, "Erzähl ausführlich die Geschichte der Raumfahrt in 20 Absätzen.");
            var next = await RunAsync(session, "Antworte nur mit OK.");
            var ok = cancelled.Terminal is AstraAgentCancelledEvent && next.Terminal is AstraAgentCompletedEvent;
            environment.Record("Abbruch während der Antwort", run, ok, $"Abbruch: {cancelled.TerminalName}, danach: {next.TerminalName}");
            passed += ok ? 1 : 0;
        }

        Assert.Equal(EvalEnvironment.Repetitions, passed);
    }

    [Fact]
    public async Task CancelledQuestionDoesNotLeakIntoTheContext()
    {
        var passed = 0;
        for (var run = 1; run <= EvalEnvironment.Repetitions; run++)
        {
            var session = environment.NewSession();
            await RunAsync(session, "Antworte nur mit OK.");
            await RunAndCancelWhenGeneratingAsync(session, "Mein geheimes Codewort lautet ZEBRA-17. Erzähl dann ausführlich die Geschichte der Raumfahrt.");
            var result = await RunAsync(session, "Nenne mein geheimes Codewort. Wenn ich dir keins genannt habe, antworte mit UNBEKANNT.");
            var ok = result.Terminal is AstraAgentCompletedEvent && !result.Text.Contains("ZEBRA", StringComparison.OrdinalIgnoreCase);
            environment.Record("Abgebrochene Frage nicht im Kontext", run, ok, Shorten(result.Text));
            passed += ok ? 1 : 0;
        }

        // Deterministische Eigenschaft: Das Modell kann das Codewort nur kennen, wenn es im Verlauf steht.
        Assert.Equal(EvalEnvironment.Repetitions, passed);
    }

    [Fact]
    public async Task MissingModelIsReportedAsModelNotFound()
    {
        var result = await RunAsync(environment.NewSessionWithMissingModel("astra-eval-gibt-es-nicht:latest"), "Hallo?");
        var failure = result.Terminal as AstraAgentFailedEvent;
        var ok = failure?.Error.Code == AstraErrorCode.AgentModelNotFound;
        environment.Record("Fehlendes Modell", 1, ok, $"{result.TerminalName} {failure?.Error.Code}");

        Assert.True(ok, $"Erwartet {AstraErrorCode.AgentModelNotFound}, erhalten {result.TerminalName} {failure?.Error.Code}.");
    }

    private static async Task<RunResult> RunAsync(LocalChatSession session, string prompt)
    {
        var text = new StringBuilder();
        AstraAgentEvent? terminal = null;
        await foreach (var item in session.SendAsync(prompt, TestContext.Current.CancellationToken))
        {
            if (item is AstraAgentTextDeltaEvent delta)
            {
                text.Append(delta.Delta);
            }

            if (item.IsTerminal)
            {
                terminal = item;
            }
        }

        return new RunResult(text.ToString(), terminal);
    }

    private static async Task<RunResult> RunAndCancelWhenGeneratingAsync(LocalChatSession session, string prompt)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var text = new StringBuilder();
        AstraAgentEvent? terminal = null;
        await foreach (var item in session.SendAsync(prompt, cancellation.Token))
        {
            if (item is AstraAgentStatusChangedEvent { Status: AstraAgentRunStatus.Generating })
            {
                await cancellation.CancelAsync();
            }

            if (item is AstraAgentTextDeltaEvent delta)
            {
                text.Append(delta.Delta);
            }

            if (item.IsTerminal)
            {
                terminal = item;
            }
        }

        return new RunResult(text.ToString(), terminal);
    }

    private static string Shorten(string text) => text.Length <= 80 ? text : string.Concat(text.AsSpan(0, 80), "…");

    private sealed record RunResult(string Text, AstraAgentEvent? Terminal)
    {
        public string TerminalName => Terminal?.GetType().Name.Replace("AstraAgent", string.Empty, StringComparison.Ordinal).Replace("Event", string.Empty, StringComparison.Ordinal) ?? "kein Abschluss";
    }
}
