# Astra

Astra ist ein C#/.NET-Projekt für einen lokal betriebenen persönlichen KI-Agenten unter Windows. Geplant sind lokale Sprachmodelle, kontrollierte Tools, persistente Sitzungen, langfristiges Gedächtnis und später optionale Wahrnehmung über Kamera und Sprache.

## Status

Astra befindet sich in der Architektur- und Bootstrap-Phase. Der frühere Python-Prototyp bleibt im separaten Repository `ASTRA-OS` als Ideenarchiv, Fehlerkatalog und Referenz erhalten. Dieses Repository ist kein 1:1-Port, sondern ein kontrollierter Neuaufbau.

Der erste Meilenstein aus [ADR-013](docs/adr/0013-first-local-chat.md) ist umgesetzt und lokal mit Ollama 0.40.21 und `qwen3:4b` geprüft: eine bedienbare WPF-Chatoberfläche, die den Ollama-Status anzeigt, Antworten über das Microsoft Agent Framework streamt, einen laufenden Lauf abbrechen kann und den Gesprächskontext behält, solange die Anwendung läuft. Ist Ollama nicht erreichbar oder das Modell nicht installiert, zeigt die Oberfläche eine sichere Meldung mit Fehlercode und Diagnose-ID. Abgebrochene oder fehlgeschlagene Fragen werden nicht Teil des Gesprächsverlaufs; die Oberfläche sagt das auch so.

Abgesichert ist das durch:

- Application-Tests: Streaming, Abbruch, nur ein Lauf gleichzeitig, Fehlerfall
- Agent Contract Tests mit Fake-`IChatClient` und echtem Agent Framework: Reihenfolge, Denkphase, Multi-Turn-Kontext, Abbruch auch bei still endendem Datenstrom, nicht erreichbarer Dienst, fehlendes Modell, Timeout, unbekannte Fehler
- Infrastructure-Tests der Ollama-Anbindung ohne Netzwerk
- ViewModel-Tests ohne Fenster sowie Tests für Markdown-Renderer, Syntaxhervorhebung, Formeln und Linkregeln
- Architekturtests für Projektverweise, erlaubte NuGet-Pakete und verbotene Namespaces je Schicht

Zusätzlich gibt es [Agent Evals](docs/AGENT-EVALS.md) gegen das echte Modell: Konversation, Kontext, Abbruch, abgebrochene Fragen nicht im Kontext und fehlendes Modell. Sie laufen lokal über `./scripts/evals.ps1`, nicht in der CI.

Antworten von Astra werden als Markdown dargestellt ([ADR-014](docs/adr/0014-markdown-rendering.md)): Überschriften, Listen, Hervorhebungen, Tabellen, Formeln (LaTeX, lokal gesetzt) und Codeblöcke mit Syntaxhervorhebung. Aus Sicherheitsgründen lädt Astra keine Bilder und führt kein HTML aus. Links öffnen sich nur nach Rückfrage und nur für `http`/`https`.

Noch nicht vorhanden: Persistenz der Gespräche (SQLite), Gedächtnis sowie Tools und Freigaben. Die CI prüft ausschließlich deterministisch.

## Loslegen

Voraussetzungen: Windows, das .NET SDK aus [`global.json`](global.json) und [Ollama](https://ollama.com).

```powershell
ollama pull qwen3:4b
./scripts/verify.ps1
dotnet run --project src/Astra.Desktop
```

Standardmäßig verbindet sich Astra mit `http://localhost:11434` und dem Modell `qwen3:4b`. Beides lässt sich über `Astra:Ollama:Endpoint` und `Astra:Ollama:Model` ändern, etwa per Umgebungsvariable `Astra__Ollama__Model`. Diagnose-Logs liegen unter `%LOCALAPPDATA%\Astra\logs` und enthalten weder Prompts noch Antworten.

## Leitprinzipien

- Agent-first statt später nachgerüsteter Agentenlogik
- Local-first und offline-fähig mit Ollama
- Ein kontrollierter Agent vor Multi-Agent-Orchestrierung
- Tools statt freier Shell-Befehle
- Explizite Freigaben für verändernde und riskante Aktionen
- Klare Schichten und austauschbare Infrastruktur
- Vertikale, vollständig getestete Funktionen statt vieler halb verbundener Module
- Datenschutz als durchgesetzte Systemregel, nicht nur als UI-Schalter
- Korrektheit und begrenzter Blast Radius vor Entwicklungsgeschwindigkeit
- Root-Cause-Fixes statt Symptombehandlung
- Verhalten, Verträge, Sicherheit und Architektur vor Implementierungsdetails testen

## Geplanter Techstack

- .NET 10 LTS
- C#
- WPF und MVVM
- CommunityToolkit.Mvvm
- Microsoft.Extensions.Hosting und Dependency Injection
- Microsoft Agent Framework
- Microsoft.Extensions.AI
- OllamaSharp als erster lokaler Modellprovider
- Model Context Protocol für externe Integrationen
- SQLite für lokale Persistenz
- xUnit und Test-Doubles für Agent Contract Tests
- Microsoft.Extensions.Logging und OpenTelemetry für strukturierte Diagnose

## Zielarchitektur

```text
Astra.Desktop (WPF-Startpunkt und Composition Root)
  ├─ Astra.Presentation → Astra.Application → Astra.Domain
  ├─ Astra.AgentFramework
  ├─ Astra.Infrastructure
  └─ Astra.Tools
```

`Astra.Presentation` referenziert ausschließlich `Astra.Application`. `Astra.Desktop` bindet die konkreten Adapter ein. Der geplante Agent Loop läuft im Microsoft Agent Framework. Astra behält die Kontrolle über Fachlogik, Tool-Berechtigungen, Daten, Lifecycle, Sicherheitsrichtlinien und Providerkonfiguration. Die Aufteilung ist in [ADR-012](docs/adr/0012-separate-presentation-and-composition-root.md) festgehalten.

## Teststrategie

Astra verwendet je nach Problem drei Ansätze:

- Test-first für deterministische Fachlogik, Policies, Pfade, Persistenz und Lifecycle
- Contract-first für Agent Runtime, Provider, Speicher- und Tool-Verträge
- Eval-first für nichtdeterministisches Modellverhalten

Tests dürfen nicht geändert werden, nur damit eine Implementierung grün wird. Verfassungsverträge wie Architekturgrenzen, Sicherheitsregeln, Freigaben, Datenverlustschutz und Cancellation sind besonders geschützt. Die vollständigen Regeln stehen in [Test Strategy](docs/TEST-STRATEGY.md) und [ADR-011](docs/adr/0011-test-first-and-contract-testing.md).

## Build- und Laufzeitgrundlage

- Das .NET SDK ist über `global.json` reproduzierbar festgelegt.
- Gemeinsame Compiler-, Analyzer-, Lockfile- und Artefaktregeln liegen in `Directory.Build.props`.
- NuGet-Versionen werden zentral über `Directory.Packages.props` verwaltet.
- Reproduzierbare Build-Ausgaben liegen ausschließlich unter `artifacts/`.
- Laufzeit- und Nutzerdaten liegen ausschließlich unter `%LOCALAPPDATA%\Astra`.
- Für die erste Veröffentlichung ist ein selbstenthaltener `win-x64`-Ordner vorgesehen.
- Die Skripte unter `scripts/` bilden Restore, Build, Test, Verify und Publish reproduzierbar ab.

Aus dem Repository-Stamm unter Windows mit der SDK-Linie aus [`global.json`](global.json) prüfen.

```powershell
./scripts/verify.ps1
```

Das Skript führt Restore mit Lockfiles, Format- und Analyzerprüfung, Release-Build und die Testhosts aus. Der [CI-Workflow](.github/workflows/ci.yml) führt diese Schritte auch auf GitHub aus.

## Erster Meilenstein

[ADR-013](docs/adr/0013-first-local-chat.md) beschreibt den ersten lokalen Chat als vertikalen Slice von WPF über Application-Verträge und Microsoft Agent Framework bis Ollama. Er ist umgesetzt (siehe Status). SQLite-Persistenz, Gedächtnis, Tools und Freigaben sind für spätere Schritte vorgesehen.

## Repository-Regelwerk

Die Regeln gelten für Menschen, Copilot, Coding-Agenten und automatisierte Änderungen:

- [Mitwirkung und Änderungsprozess](CONTRIBUTING.md)
- [Sicherheitsregeln](SECURITY.md)
- [Technische Entwicklungsstandards](docs/DEVELOPMENT.md)
- [Verbindliche Architekturregeln](docs/ARCHITECTURE_RULES.md)
- [Teststrategie](docs/TEST-STRATEGY.md)
- [Agent Evals](docs/AGENT-EVALS.md)
- [Logging und Observability](docs/LOGGING-AND-OBSERVABILITY.md)
- [Fehlerbehandlung](docs/ERROR-HANDLING.md)

Korrektheit, Nachvollziehbarkeit und begrenzte Auswirkungen haben Vorrang vor Geschwindigkeit. Warnungen werden nicht versteckt, Bugfixes beheben die identifizierte Root Cause und Tests dürfen nicht manipuliert werden, um einen grünen Zustand zu erzeugen.

## Weitere Dokumentation

- [Vision](docs/VISION.md)
- [Architektur](docs/ARCHITECTURE.md)
- [Techstack](docs/TECH-STACK.md)
- [Daten- und Zustandslogik](docs/DATA-AND-STATE.md)
- [Build und Release](docs/BUILD-AND-RELEASE.md)
- [Pfade und Speicherung](docs/PATHS-AND-STORAGE.md)
- [Installation und Erststart](docs/INSTALLATION-AND-FIRST-RUN.md)
- [Architecture Decision Records](docs/adr/README.md)
- [Repository Skills](.github/skills/README.md)

## Lizenz

Astra steht unter der [MIT-Lizenz](LICENSE).

## Entwicklungsregel

Jede neue Fähigkeit wird als vollständiger vertikaler Ablauf umgesetzt und getestet. Eine Funktion gilt erst als vorhanden, wenn UI, Application Use Case, Agent- oder Tool-Pfad, Persistenz, Fehlerbehandlung, Diagnose und Tests zusammen funktionieren.
