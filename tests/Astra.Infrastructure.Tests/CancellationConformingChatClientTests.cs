using System.Runtime.CompilerServices;
using Astra.Infrastructure.Ollama;
using Microsoft.Extensions.AI;
using Xunit;

namespace Astra.Infrastructure.Tests;

public sealed class CancellationConformingChatClientTests
{
    [Fact]
    public async Task SilentEndAfterCancellationBecomesOperationCanceledException()
    {
        using var client = new CancellationConformingChatClient(new SilentOnCancelChatClient());
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var received = new List<string>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "Hallo")], cancellationToken: cancellation.Token))
            {
                received.Add(update.Text);
                await cancellation.CancelAsync();
            }
        });

        Assert.Equal(["Teil"], received);
    }

    [Fact]
    public async Task NormalStreamIsPassedThroughUnchanged()
    {
        using var client = new CancellationConformingChatClient(new SilentOnCancelChatClient("Hal", "lo"));
        var received = new List<string>();

        await foreach (var update in client.GetStreamingResponseAsync(
                           [new ChatMessage(ChatRole.User, "Hallo")],
                           cancellationToken: TestContext.Current.CancellationToken))
        {
            received.Add(update.Text);
        }

        Assert.Equal(["Hal", "lo"], received);
    }

    /// <summary>
    /// Verhält sich wie OllamaSharp 5.5.2 (gegen Ollama 0.40.21 gemessen): Nach Cancellation endet
    /// der Strom ohne Exception. Ohne Wartepunkt liefert er die angegebenen Teile und endet normal.
    /// </summary>
    private sealed class SilentOnCancelChatClient(params string[] chunks) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            chunks.Length == 0 ? PartThenSilentEndAsync(cancellationToken) : ChunksAsync(chunks);

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }

        private static async IAsyncEnumerable<ChatResponseUpdate> ChunksAsync(string[] chunks)
        {
            foreach (var chunk in chunks)
            {
                await Task.Yield();
                yield return new ChatResponseUpdate(ChatRole.Assistant, chunk);
            }
        }

        private static async IAsyncEnumerable<ChatResponseUpdate> PartThenSilentEndAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, "Teil");
            var neverCompletes = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await neverCompletes.Task.WaitAsync(cancellationToken).ContinueWith(
                _ => { },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }
}
