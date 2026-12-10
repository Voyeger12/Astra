namespace Astra.Application.Links;

/// <summary>
/// Anwendungsfall "Link aus einer Antwort öffnen". Prüft die <see cref="ExternalLinkPolicy"/> unmittelbar vor
/// dem Öffnen erneut, unabhängig davon, was die Oberfläche bereits geprüft hat.
/// </summary>
public sealed class ExternalLinkService
{
    private readonly IExternalLinkLauncher launcher;

    public ExternalLinkService(IExternalLinkLauncher launcher)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        this.launcher = launcher;
    }

    /// <returns><see langword="true"/>, wenn der Link erlaubt war und an den Browser übergeben wurde.</returns>
    public bool TryOpen(string? url)
    {
        if (!ExternalLinkPolicy.TryCreate(url, out var uri))
        {
            return false;
        }

        launcher.Open(uri);
        return true;
    }
}
