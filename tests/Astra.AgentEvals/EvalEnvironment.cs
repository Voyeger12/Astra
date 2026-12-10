using System.Globalization;
using System.Text;
using Astra.AgentFramework;
using Astra.Application.Agents;
using Astra.Application.Chat;
using Astra.Application.Providers;
using Astra.Infrastructure.Ollama;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OllamaSharp;
using Xunit;

namespace Astra.AgentEvals;

/// <summary>
/// Gemeinsame Umgebung aller Evals: echter Ollama-Provider über dieselbe Registrierung wie die Desktop-App.
/// Sammelt die Ergebnisse und schreibt am Ende einen Bericht nach artifacts/evals.
/// </summary>
public sealed class EvalEnvironment : IAsyncLifetime
{
    /// <summary>Wiederholungen je nichtdeterministischem Eval (docs/TEST-STRATEGY.md, Abschnitt 7).</summary>
    public const int Repetitions = 3;

    private readonly List<EvalResult> results = [];
    private readonly List<IHost> extraHosts = [];
    private IHost? host;

    public string Model { get; private set; } = string.Empty;

    public string ModelDigest { get; private set; } = "unbekannt";

    public string OllamaVersion { get; private set; } = "unbekannt";

    public Uri Endpoint { get; private set; } = OllamaSettings.DefaultEndpoint;

    public async ValueTask InitializeAsync()
    {
        host = BuildHost(model: null);
        var settings = host.Services.GetRequiredService<OllamaSettings>();
        Model = settings.Model;
        Endpoint = settings.Endpoint;

        var status = await host.Services.GetRequiredService<IAstraProviderStatusService>().GetStatusAsync().ConfigureAwait(false);
        if (status.State != AstraProviderState.Available)
        {
            throw new InvalidOperationException(
                $"Evals brauchen ein laufendes Ollama mit installiertem Modell {Model}. Status: {status.State}. {status.Error?.SuggestedAction}");
        }

        var client = host.Services.GetRequiredService<OllamaApiClient>();
        OllamaVersion = (await client.GetVersionAsync().ConfigureAwait(false)).ToString();
        var installed = await client.ListLocalModelsAsync().ConfigureAwait(false);
        ModelDigest = installed.FirstOrDefault(m => settings.MatchesInstalledModel(m.Name))?.Digest ?? "unbekannt";
    }

    /// <summary>Neue Chatsitzung mit leerem Gesprächsverlauf, damit sich Evals nicht gegenseitig beeinflussen.</summary>
    public LocalChatSession NewSession() => NewSession(host!);

    /// <summary>Sitzung gegen ein Modell, das bewusst nicht installiert ist.</summary>
    public LocalChatSession NewSessionWithMissingModel(string missingModel)
    {
        var missingHost = BuildHost(missingModel);
        extraHosts.Add(missingHost);
        return NewSession(missingHost);
    }

    public void Record(string eval, int run, bool passed, string observation)
    {
        lock (results)
        {
            results.Add(new EvalResult(eval, run, passed, observation));
        }
    }

    public ValueTask DisposeAsync()
    {
        WriteReport();
        host?.Dispose();
        foreach (var extra in extraHosts)
        {
            extra.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    private static LocalChatSession NewSession(IHost source)
    {
        var agent = new AgentFrameworkAstraAgent(
            source.Services.GetRequiredService<IChatClient>(),
            TimeProvider.System,
            NullLogger<AgentFrameworkAstraAgent>.Instance);
        return new LocalChatSession(agent);
    }

    private static IHost BuildHost(string? model)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddEnvironmentVariables();
        if (model is not null)
        {
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Astra:Ollama:Model"] = model });
        }

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));
        builder.AddAstraOllama();
        return builder.Build();
    }

    private void WriteReport()
    {
        var root = FindRepositoryRoot();
        var directory = Path.Combine(root, "artifacts", "evals");
        Directory.CreateDirectory(directory);
        var now = DateTimeOffset.Now;
        var path = Path.Combine(directory, $"evals-{now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.md");

        var report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture, $"# Astra Agent Evals – {now:yyyy-MM-dd HH:mm}");
        report.AppendLine();
        report.AppendLine(CultureInfo.InvariantCulture, $"- Modell: `{Model}` (Digest `{ModelDigest}`)");
        report.AppendLine(CultureInfo.InvariantCulture, $"- Ollama: {OllamaVersion} unter {Endpoint}");
        report.AppendLine("- Modellparameter: Standardwerte von Ollama, keine Systemanweisung");
        report.AppendLine(CultureInfo.InvariantCulture, $"- Wiederholungen je nichtdeterministischem Eval: {Repetitions}");
        report.AppendLine();
        report.AppendLine("| Eval | Bestanden | Beobachtungen |");
        report.AppendLine("|---|---|---|");
        lock (results)
        {
            foreach (var group in results.GroupBy(r => r.Eval))
            {
                var passed = group.Count(r => r.Passed);
                var notes = string.Join("<br>", group.Select(r => $"#{r.Run}: {(r.Passed ? "ok" : "FEHLER")} – {Escape(r.Observation)}"));
                report.AppendLine(CultureInfo.InvariantCulture, $"| {group.Key} | {passed}/{group.Count()} | {notes} |");
            }
        }

        File.WriteAllText(path, report.ToString());
    }

    private static string Escape(string text)
    {
        var singleLine = text.Replace('\r', ' ').Replace('\n', ' ').Replace("|", "\\|", StringComparison.Ordinal);
        return singleLine.Length <= 160 ? singleLine : string.Concat(singleLine.AsSpan(0, 160), "…");
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Astra.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    private sealed record EvalResult(string Eval, int Run, bool Passed, string Observation);
}
