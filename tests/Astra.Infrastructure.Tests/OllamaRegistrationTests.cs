using Astra.Application.Errors;
using Astra.Application.Providers;
using Astra.Infrastructure.Ollama;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Astra.Infrastructure.Tests;

/// <summary>
/// Prüft die Registrierung über den echten Host-Builder, ohne Netzwerkzugriff.
/// </summary>
public sealed class OllamaRegistrationTests
{
    [Fact]
    public void ValidConfigurationRegistersOllamaWithCancellationConvention()
    {
        using var host = BuildHost(new() { ["Astra:Ollama:Endpoint"] = "http://localhost:11434", ["Astra:Ollama:Model"] = "qwen3:4b" });

        Assert.IsType<CancellationConformingChatClient>(host.Services.GetRequiredService<IChatClient>());
        Assert.IsType<OllamaProviderStatusService>(host.Services.GetRequiredService<IAstraProviderStatusService>());
    }

    [Fact]
    public async Task InvalidEndpointShowsInvalidConfigurationInsteadOfFailingStartup()
    {
        using var host = BuildHost(new() { ["Astra:Ollama:Endpoint"] = "kein uri", ["Astra:Ollama:Model"] = "qwen3:4b" });

        var status = await host.Services.GetRequiredService<IAstraProviderStatusService>()
            .GetStatusAsync(TestContext.Current.CancellationToken);

        Assert.Equal(AstraProviderState.InvalidConfiguration, status.State);
        Assert.Equal(AstraErrorCode.OllamaConfigurationInvalid, status.Error!.Code);
        Assert.Equal(AstraErrorCategory.Validation, status.Error.Category);
        Assert.False(status.Error.IsRetryable);
        Assert.Contains("Astra:Ollama:Endpoint", status.Error.SuggestedAction, StringComparison.Ordinal);
        Assert.Equal("qwen3:4b", status.ModelDisplayName);
    }

    [Fact]
    public async Task InvalidConfigurationTurnsChatAttemptsIntoTheSameSafeError()
    {
        using var host = BuildHost(new() { ["Astra:Ollama:Endpoint"] = "ftp://localhost:11434" });
        var chatClient = host.Services.GetRequiredService<IChatClient>();

        var exception = await Assert.ThrowsAsync<AstraErrorException>(async () =>
        {
            await foreach (var _ in chatClient.GetStreamingResponseAsync(
                               [new ChatMessage(ChatRole.User, "Hallo")],
                               cancellationToken: TestContext.Current.CancellationToken))
            {
            }
        });

        Assert.Equal(AstraErrorCode.OllamaConfigurationInvalid, exception.Error.Code);
    }

    private static IHost BuildHost(Dictionary<string, string?> configuration)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(configuration);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddLogging();
        builder.AddAstraOllama();
        return builder.Build();
    }
}
