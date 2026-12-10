using System.Runtime.CompilerServices;
using Astra.Application.Agents;
using Astra.Application.Observability;

namespace Astra.Application.Chat;

/// <summary>
/// Anwendungsfall "lokaler Chat": nimmt Benutzereingaben an, vergibt Korrelations-IDs,
/// lässt pro Sitzung höchstens einen Agentenlauf gleichzeitig zu und erzwingt den
/// Ereignisvertrag (genau ein Abschluss pro Lauf).
/// </summary>
/// <remarks>
/// Der Gesprächskontext selbst liegt im Agentenadapter und lebt so lange wie dieser Dienst
/// (eine Instanz pro laufender Anwendung). Persistenz ist bewusst nicht Teil dieses Slices (ADR-013).
/// </remarks>
public sealed class LocalChatSession
{
    private readonly IAstraAgent agent;
    private int activeRun;

    public LocalChatSession(IAstraAgent agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        this.agent = agent;
    }

    public bool IsRunning => Volatile.Read(ref activeRun) == 1;

    /// <summary>
    /// Startet einen Agentenlauf. Die Eingabe wird sofort geprüft; der Lauf beginnt beim Aufzählen.
    /// </summary>
    /// <exception cref="ArgumentException">Die Eingabe ist leer oder zu lang.</exception>
    /// <exception cref="InvalidOperationException">Beim Aufzählen, wenn bereits ein Lauf aktiv ist.</exception>
    public IAsyncEnumerable<AstraAgentEvent> SendAsync(string userText, CancellationToken cancellationToken)
    {
        var request = new AstraAgentRequest(userText, OperationId.New(), AgentRunId.New());
        return RunAsync(request, cancellationToken);
    }

    private async IAsyncEnumerable<AstraAgentEvent> RunAsync(
        AstraAgentRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref activeRun, 1, 0) != 0)
        {
            throw new InvalidOperationException("A chat run is already active for this session.");
        }

        try
        {
            await foreach (var item in agent.RunAsync(request, cancellationToken)
                               .ValidateTerminalContract(cancellationToken)
                               .ConfigureAwait(false))
            {
                yield return item;
            }
        }
        finally
        {
            Volatile.Write(ref activeRun, 0);
        }
    }
}
