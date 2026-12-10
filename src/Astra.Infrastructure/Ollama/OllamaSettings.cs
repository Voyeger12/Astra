namespace Astra.Infrastructure.Ollama;

/// <summary>
/// Verbindungsdaten für den lokalen Ollama-Dienst. Werte kommen aus der Konfiguration
/// (Abschnitt <c>Astra:Ollama</c>) und fallen auf lokale Standardwerte zurück.
/// </summary>
public sealed record OllamaSettings
{
    public const string ConfigurationSection = "Astra:Ollama";

    public static readonly Uri DefaultEndpoint = new("http://localhost:11434");

    public const string DefaultModel = "qwen3:4b";

    public OllamaSettings(Uri endpoint, string model)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        if (!endpoint.IsAbsoluteUri || (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("The Ollama endpoint must be an absolute http or https URI.", nameof(endpoint));
        }

        Endpoint = endpoint;
        Model = model.Trim();
    }

    public Uri Endpoint { get; }

    public string Model { get; }

    /// <summary>
    /// Erstellt die Einstellungen aus optionalen Konfigurationswerten. Leere Werte bedeuten Standardwert,
    /// ungültige Werte führen zu einer <see cref="ArgumentException"/> statt zu stillem Fallback.
    /// </summary>
    public static OllamaSettings FromConfiguration(string? endpoint, string? model)
    {
        var resolvedEndpoint = DefaultEndpoint;
        if (!string.IsNullOrWhiteSpace(endpoint)
            && !Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out resolvedEndpoint))
        {
            throw new ArgumentException("The configured Ollama endpoint is not a valid absolute URI.", nameof(endpoint));
        }

        return new OllamaSettings(resolvedEndpoint, string.IsNullOrWhiteSpace(model) ? DefaultModel : model);
    }

    /// <summary>
    /// Ollama listet Modelle ohne Tag als <c>name:latest</c>. "qwen3" und "qwen3:latest" gelten daher als gleich.
    /// </summary>
    public bool MatchesInstalledModel(string installedModelName)
    {
        ArgumentNullException.ThrowIfNull(installedModelName);
        return string.Equals(WithTag(Model), WithTag(installedModelName), StringComparison.OrdinalIgnoreCase);
    }

    private static string WithTag(string name) => name.Contains(':', StringComparison.Ordinal) ? name : name + ":latest";
}
