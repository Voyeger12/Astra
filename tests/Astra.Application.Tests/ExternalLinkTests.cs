using Astra.Application.Links;
using Xunit;

namespace Astra.Application.Tests;

public sealed class ExternalLinkTests
{
    [Theory]
    [InlineData("https://learn.microsoft.com/dotnet/")]
    [InlineData("http://localhost:11434/api/tags")]
    [InlineData("  https://example.com/pfad?x=1#abschnitt  ")]
    public void PolicyAllowsPlainWebLinks(string url)
    {
        Assert.True(ExternalLinkPolicy.TryCreate(url, out var uri));
        Assert.NotNull(uri);
        Assert.Contains(uri.Scheme, new[] { Uri.UriSchemeHttp, Uri.UriSchemeHttps });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("C:\\Windows\\System32\\calc.exe")]
    [InlineData("\\\\server\\share\\datei.exe")]
    [InlineData("mailto:jemand@example.com")]
    [InlineData("ms-settings:privacy")]
    [InlineData("ftp://example.com/datei")]
    [InlineData("/relativer/pfad")]
    [InlineData("https://benutzer:passwort@example.com/")]
    public void PolicyRejectsEverythingElse(string? url)
    {
        Assert.False(ExternalLinkPolicy.TryCreate(url, out var uri));
        Assert.Null(uri);
    }

    [Fact]
    public void PolicyRejectsOverlongLinks()
    {
        var url = "https://example.com/" + new string('a', ExternalLinkPolicy.MaximumLength);

        Assert.False(ExternalLinkPolicy.TryCreate(url, out _));
    }

    [Fact]
    public void ServiceOpensAllowedLinkThroughThePort()
    {
        var launcher = new RecordingLauncher();
        var service = new ExternalLinkService(launcher);

        var opened = service.TryOpen("https://example.com/doku");

        Assert.True(opened);
        Assert.Equal(new Uri("https://example.com/doku"), Assert.Single(launcher.Opened));
    }

    [Fact]
    public void ServiceNeverPassesForbiddenLinksToThePort()
    {
        var launcher = new RecordingLauncher();
        var service = new ExternalLinkService(launcher);

        var opened = service.TryOpen("file:///C:/Windows/System32/calc.exe");

        Assert.False(opened);
        Assert.Empty(launcher.Opened);
    }

    private sealed class RecordingLauncher : IExternalLinkLauncher
    {
        public List<Uri> Opened { get; } = [];

        public void Open(Uri uri) => Opened.Add(uri);
    }
}
