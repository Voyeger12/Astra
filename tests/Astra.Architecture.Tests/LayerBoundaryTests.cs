using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Astra.Architecture.Tests;

/// <summary>
/// Schützt die Schichtgrenzen aus docs/ARCHITECTURE_RULES.md auf Paket- und Quelltextebene.
/// Projektverweise allein reichen nicht: Ein NuGet-Paket oder ein transitiv sichtbarer Namespace
/// könnte sonst unbemerkt in der falschen Schicht landen.
/// </summary>
public sealed partial class LayerBoundaryTests
{
    private static readonly string Root = FindRepositoryRoot();

    /// <summary>Erlaubte direkte NuGet-Pakete je Projekt. Neue Pakete werden hier bewusst freigegeben.</summary>
    private static readonly Dictionary<string, string[]> AllowedPackages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Astra.Domain"] = [],
        ["Astra.Application"] = [],
        ["Astra.AgentFramework"] = ["Microsoft.Agents.AI"],
        ["Astra.Infrastructure"] = ["Microsoft.Extensions.Hosting", "OllamaSharp", "Serilog.Extensions.Hosting", "Serilog.Formatting.Compact", "Serilog.Sinks.File"],
        ["Astra.Tools"] = [],
        ["Astra.Presentation"] = ["CommunityToolkit.Mvvm", "Markdig", "WpfMath"],
        ["Astra.Desktop"] = ["Microsoft.Extensions.Hosting", "Serilog.Extensions.Hosting"],
        ["Astra.AgentEvals"] = ["xunit.v3.mtp-v2"],
        ["Astra.AgentFramework.Tests"] = ["xunit.v3.mtp-v2"],
        ["Astra.Application.Tests"] = ["xunit.v3.mtp-v2"],
        ["Astra.Architecture.Tests"] = ["xunit.v3.mtp-v2"],
        ["Astra.Infrastructure.Tests"] = ["xunit.v3.mtp-v2"],
        ["Astra.Presentation.Tests"] = ["xunit.v3.mtp-v2"]
    };

    private static readonly string[] ProviderNamespaces = ["OllamaSharp", "Microsoft.Extensions.AI", "Microsoft.Agents", "Microsoft.Data.Sqlite", "ModelContextProtocol"];

    /// <summary>Namespaces, die im Quelltext eines Projekts nicht per using-Direktive vorkommen dürfen.</summary>
    private static readonly Dictionary<string, string[]> ForbiddenNamespaces = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Astra.Domain"] = [.. ProviderNamespaces, "System.Windows", "Microsoft.Extensions", "Astra.Application", "Astra.AgentFramework", "Astra.Infrastructure", "Astra.Tools", "Astra.Presentation", "Astra.Desktop"],
        ["Astra.Application"] = [.. ProviderNamespaces, "System.Windows", "Astra.AgentFramework", "Astra.Infrastructure", "Astra.Tools", "Astra.Presentation", "Astra.Desktop"],
        ["Astra.AgentFramework"] = ["OllamaSharp", "Microsoft.Data.Sqlite", "System.Windows", "Astra.Infrastructure", "Astra.Presentation", "Astra.Desktop"],
        ["Astra.Infrastructure"] = ["Microsoft.Agents", "System.Windows", "Astra.AgentFramework", "Astra.Presentation", "Astra.Desktop"],
        ["Astra.Tools"] = [.. ProviderNamespaces, "System.Windows", "Astra.Infrastructure", "Astra.Presentation", "Astra.Desktop"],
        ["Astra.Presentation"] = [.. ProviderNamespaces, "Astra.AgentFramework", "Astra.Infrastructure", "Astra.Tools", "Astra.Desktop", "Microsoft.Extensions.DependencyInjection", "Microsoft.Extensions.Hosting"],
        ["Astra.Desktop"] = ProviderNamespaces
    };

    [Fact]
    public void EveryProjectHasAPackageRule()
    {
        foreach (var project in FindProjects())
        {
            var name = Path.GetFileNameWithoutExtension(project);
            Assert.True(AllowedPackages.ContainsKey(name), $"Project {name} has no package rule in {nameof(LayerBoundaryTests)}.");
        }
    }

    [Fact]
    public void ProjectsOnlyReferenceApprovedPackages()
    {
        foreach (var project in FindProjects())
        {
            var name = Path.GetFileNameWithoutExtension(project);
            var actual = XDocument.Load(project).Descendants("PackageReference")
                .Select(x => (string?)x.Attribute("Include"))
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var unexpected = actual.Except(AllowedPackages[name], StringComparer.OrdinalIgnoreCase).ToArray();
            Assert.True(unexpected.Length == 0, $"{name} references unapproved packages: {string.Join(", ", unexpected)}");
        }
    }

    [Fact]
    public void SourceFilesRespectLayerNamespaces()
    {
        var violations = new List<string>();
        foreach (var (project, forbidden) in ForbiddenNamespaces)
        {
            var directory = Path.Combine(Root, "src", project);
            foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
                         .Where(path => !IsBuildOutput(path)))
            {
                foreach (Match match in UsingDirective().Matches(File.ReadAllText(file)))
                {
                    var used = match.Groups["namespace"].Value;
                    if (forbidden.Any(prefix => used == prefix || used.StartsWith(prefix + ".", StringComparison.Ordinal)))
                    {
                        violations.Add($"{project}: {Path.GetRelativePath(Root, file)} uses {used}");
                    }
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void NamespaceRuleDetectsForbiddenUsing()
    {
        // Selbsttest: Die Regel darf nicht still nichts prüfen.
        var sample = "using System;\nusing OllamaSharp.Models;\nglobal using static Microsoft.Agents.AI.Foo;\n";
        var found = UsingDirective().Matches(sample).Select(m => m.Groups["namespace"].Value).ToArray();

        Assert.Equal(["System", "OllamaSharp.Models", "Microsoft.Agents.AI.Foo"], found);
    }

    [GeneratedRegex(@"^\s*(?:global\s+)?using\s+(?:static\s+)?(?:\w+\s*=\s*)?(?<namespace>[A-Za-z_][\w.]*)\s*;", RegexOptions.Multiline)]
    private static partial Regex UsingDirective();

    private static bool IsBuildOutput(string path)
    {
        var normalized = path.Replace('\\', '/');
        return normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> FindProjects() =>
        Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(Root, "tests"), "*.csproj", SearchOption.AllDirectories));

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Astra.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
