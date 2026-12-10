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
/// Der Wrapper besitzt den inneren Client nicht: Dessen Lebensdauer verwaltet der DI-Container.
/// </remarks>
public sealed class CancellationConformingChatClient : IChatClient
{
    private readonly IChatClient innerClient;

    public CancellationConformingChatClient(IChatClient innerClient)
    {
        ArgumentNullException.ThrowIfNull(innerClient);
        this.innerClient = innerClient;
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        innerClient.GetResponseAsync(messages, options, cancellationToken);

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var update in innerClient.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
        {
            yield return update;
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType.IsInstanceOfType(this)
            ? this
            : innerClient.GetService(serviceType, serviceKey);
    }

    /// <summary>Gibt bewusst nichts frei; der innere Client gehört dem DI-Container.</summary>
    public void Dispose()
    {
    }
}
