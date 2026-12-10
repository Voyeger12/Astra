namespace Astra.Application.Links;

/// <summary>Port zum Öffnen einer bereits geprüften Adresse im Standardbrowser.</summary>
public interface IExternalLinkLauncher
{
    void Open(Uri uri);
}
