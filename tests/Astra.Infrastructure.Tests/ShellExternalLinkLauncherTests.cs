using Astra.Application.Links;
using Astra.Infrastructure.Links;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Astra.Infrastructure.Tests;

public sealed class ShellExternalLinkLauncherTests
{
    [Theory]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("ms-settings:privacy")]
    [InlineData("mailto:jemand@example.com")]
    public void LauncherRefusesNonWebUrisEvenWithoutPolicyCheck(string url)
    {
        // Diese Fälle dürfen nie bis zur Shell kommen; der Test startet bewusst keinen Browser.
        var launcher = new ShellExternalLinkLauncher();

        Assert.Throws<ArgumentException>(() => launcher.Open(new Uri(url)));
    }

    [Fact]
    public void RegistrationProvidesServiceWithShellLauncher()
    {
        using var provider = new ServiceCollection().AddAstraExternalLinks().BuildServiceProvider();

        Assert.IsType<ShellExternalLinkLauncher>(provider.GetRequiredService<IExternalLinkLauncher>());
        Assert.NotNull(provider.GetRequiredService<ExternalLinkService>());
    }
}
