using System.Net;
using System.Text;
using Astra.Application.Errors;
using Astra.Application.Providers;
using Astra.Infrastructure.Ollama;
using Microsoft.Extensions.Logging.Abstractions;
using OllamaSharp;
using Xunit;

namespace Astra.Infrastructure.Tests;

public sealed class OllamaProviderTests
{
    [Fact]
    public void SettingsFallBackToLocalDefaults()
    {
        var settings = OllamaSettings.FromConfiguration(null, " ");

        Assert.Equal(OllamaSettings.DefaultEndpoint, settings.Endpoint);
        Assert.Equal(OllamaSettings.DefaultModel, settings.Model);
    }

    [Theory]
    [InlineData("kein uri")]
    [InlineData("ftp://localhost:11434")]
    [InlineData("C:\\ollama")]
    public void SettingsRejectInvalidEndpointsInsteadOfSilentlyFallingBack(string endpoint)
    {
        Assert.Throws<ArgumentException>(() => OllamaSettings.FromConfiguration(endpoint, "qwen3:4b"));
    }

    [Theory]
    [InlineData("qwen3:4b", "qwen3:4b", true)]
    [InlineData("qwen3", "qwen3:latest", true)]
    [InlineData("QWEN3:4B", "qwen3:4b", true)]
    [InlineData("qwen3:4b", "qwen3:8b", false)]
    [InlineData("qwen3", "qwen3:4b", false)]
    public void ModelMatchingFollowsOllamaTagRules(string configured, string installed, bool expected)
    {
        var settings = new OllamaSettings(OllamaSettings.DefaultEndpoint, configured);

        Assert.Equal(expected, settings.MatchesInstalledModel(installed));
    }

    [Fact]
    public async Task StatusIsAvailableWhenServiceAnswersAndModelIsInstalled()
    {
        var handler = new FakeOllamaHandler(TagsResponse("llama3.2:latest", "qwen3:4b"));
        var service = CreateService(handler, "qwen3:4b");

        var status = await service.GetStatusAsync(TestContext.Current.CancellationToken);

        Assert.Equal(AstraProviderState.Available, status.State);
        Assert.Null(status.Error);
        Assert.Equal("qwen3:4b", status.ModelDisplayName);
        Assert.Equal("/api/tags", handler.LastRequestPath);
    }

    [Fact]
    public async Task StatusIsModelUnavailableWhenModelIsMissing()
    {
        var service = CreateService(new FakeOllamaHandler(TagsResponse("llama3.2:latest")), "qwen3:4b");

        var status = await service.GetStatusAsync(TestContext.Current.CancellationToken);

        Assert.Equal(AstraProviderState.ModelUnavailable, status.State);
        Assert.Equal(AstraErrorCode.AgentModelNotFound, status.Error!.Code);
        Assert.Contains("ollama pull qwen3:4b", status.Error.SuggestedAction, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StatusIsServiceUnavailableWhenOllamaIsNotReachable()
    {
        var handler = new FakeOllamaHandler(_ => throw new HttpRequestException("No connection could be made (localhost:11434)"));
        var service = CreateService(handler, "qwen3:4b");

        var status = await service.GetStatusAsync(TestContext.Current.CancellationToken);

        Assert.Equal(AstraProviderState.ServiceUnavailable, status.State);
        Assert.Equal(AstraErrorCode.AgentProviderUnavailable, status.Error!.Code);
        Assert.Equal(AstraErrorCategory.Unavailable, status.Error.Category);
        Assert.DoesNotContain("11434", status.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CallerCancellationIsNotReportedAsUnavailable()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var service = CreateService(new FakeOllamaHandler(TagsResponse("qwen3:4b")), "qwen3:4b");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await service.GetStatusAsync(cancelled.Token));
    }

    private static OllamaProviderStatusService CreateService(FakeOllamaHandler handler, string model)
    {
        var settings = new OllamaSettings(OllamaSettings.DefaultEndpoint, model);
        var httpClient = new HttpClient(handler) { BaseAddress = settings.Endpoint };
        return new OllamaProviderStatusService(
            new OllamaApiClient(httpClient, settings.Model),
            settings,
            TimeProvider.System,
            NullLogger<OllamaProviderStatusService>.Instance);
    }

    private static Func<HttpRequestMessage, HttpResponseMessage> TagsResponse(params string[] modelNames) => _ =>
    {
        var models = string.Join(',', modelNames.Select(name => $$"""{"name":"{{name}}","model":"{{name}}","size":1}"""));
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""{"models":[{{models}}]}""", Encoding.UTF8, "application/json")
        };
    };

    private sealed class FakeOllamaHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public string? LastRequestPath { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastRequestPath = request.RequestUri?.AbsolutePath;
            return Task.FromResult(respond(request));
        }
    }
}
