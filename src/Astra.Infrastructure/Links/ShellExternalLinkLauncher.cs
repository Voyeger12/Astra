using System.Diagnostics;
using Astra.Application.Links;
using Microsoft.Extensions.DependencyInjection;

namespace Astra.Infrastructure.Links;

/// <summary>
/// Öffnet eine geprüfte http- oder https-Adresse im Standardbrowser von Windows.
/// </summary>
public sealed class ShellExternalLinkLauncher : IExternalLinkLauncher
{
    public void Open(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        // Zweite Verteidigungslinie: Die Shell würde auch Dateien und Programme starten.
        if (!uri.IsAbsoluteUri || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Only absolute http or https URIs may be opened.", nameof(uri));
        }

        using var process = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }
}

public static class AstraExternalLinkExtensions
{
    public static IServiceCollection AddAstraExternalLinks(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IExternalLinkLauncher, ShellExternalLinkLauncher>();
        services.AddSingleton<ExternalLinkService>();
        return services;
    }
}
