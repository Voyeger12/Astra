using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace Astra.Infrastructure.Ollama;

/// <summary>
/// Stellt die übliche .NET-Konvention her: Ein abgebrochener Strom endet mit
/// <see cref="OperationCanceledException"/>.
/// </summary>
/// <remarks>
/// Gemessen mit OllamaSharp 5.5.2 gegen Ollama 0.40.21: Bei Abbruch endet der Strom still. Das Microsoft
/// Agent Framework hält den Wechsel dann für abgeschlossen und übernimmt eine abgebrochene Frage samt leerer
/// oder halber Antwort in den Gesprächsverlauf. Mit diesem Wrapper verwirft es den Wechsel, wie bei Fehlern.
/// </remarks>
public sealed class CancellationConformingChatClient(IChatClient innerClient) : DelegatingChatClient(innerClient)
{
    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
        {
            yield return update;
        }

        cancellationToken.ThrowIfCancellationRequested();
    }
}
