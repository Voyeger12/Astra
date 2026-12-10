using System.Diagnostics.CodeAnalysis;

namespace Astra.Application.Links;

/// <summary>
/// Entscheidet, welche Links aus Modellantworten überhaupt geöffnet werden dürfen (ADR-014).
/// </summary>
/// <remarks>
/// Modellantworten sind nicht vertrauenswürdig. Erlaubt sind nur absolute http- und https-Adressen ohne
/// eingebettete Zugangsdaten. Alles andere (javascript:, file:, Pfade, Netzwerkfreigaben, App-Protokolle wie
/// ms-settings:) könnte lokale Programme oder Dateien öffnen und wird abgelehnt.
/// </remarks>
public static class ExternalLinkPolicy
{
    public const int MaximumLength = 2048;

    public static bool TryCreate(string? text, [NotNullWhen(true)] out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (trimmed.Length > MaximumLength
            || !Uri.TryCreate(trimmed, UriKind.Absolute, out var candidate)
            || (candidate.Scheme != Uri.UriSchemeHttp && candidate.Scheme != Uri.UriSchemeHttps)
            || candidate.IsUnc
            || !string.IsNullOrEmpty(candidate.UserInfo)
            || string.IsNullOrEmpty(candidate.Host))
        {
            return false;
        }

        uri = candidate;
        return true;
    }
}
