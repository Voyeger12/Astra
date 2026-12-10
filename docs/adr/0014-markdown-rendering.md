# ADR-014: Markdown-Darstellung mit Markdig und eigenem FlowDocument-Renderer

- Status: Accepted
- Datum: 2026-12-10

## Kontext

Lokale Modelle wie `qwen3:4b` antworten häufig in Markdown: Überschriften, Listen, Fettdruck, Codeblöcke, Tabellen, Formeln und Links. ADR-013 hat die Darstellung bewusst ausgeklammert; Astra zeigt diese Antworten bisher als Rohtext mit `**`, `#` und `$$`.

Modellantworten sind nicht vertrauenswürdiger Text. Eine Markdown-Darstellung darf daraus keine Aktionen ableiten: keine Bilder aus dem Netz laden (das würde die eigene IP-Adresse an fremde Server melden), kein HTML ausführen, keine Links ohne Zutun öffnen und keine lokalen Programme oder Dateien starten.

Geprüfte Optionen (NuGet, Stand 2026-12-10):

| Zweck | Option | Bewertung |
|---|---|---|
| Parser | **Markdig 1.6.0** | aktiv gepflegt, BSD-2-Clause, unter .NET 10 ohne weitere Abhängigkeiten. Liefert nur den Syntaxbaum |
| Darstellung | Markdig.Wpf 0.5.0.1 | letzte Version 2021, bindet Markdig 0.22. Nicht mehr gepflegt |
| Darstellung | MdXaml 1.27.0 | letzte stabile Version 2024, Version 2 nur als Vorabversion. Kann Bilder aus dem Netz laden |
| Formeln | **WpfMath 2.1.0** | MIT (mitgelieferte Schriften OFL-1.1), nur XamlMath.Shared als Abhängigkeit, für WPF gebaut. Letzte Version 2023, aber stabil |
| Syntaxhervorhebung | ColorCode.Core 2.0.15 | zielt auf .NET Standard 1.4 und zieht zahlreiche alte `System.*`-Pakete in die Lockfiles |

## Entscheidung

- Markdig parst den Text. Aktiv sind Tabellen (`UsePipeTables`), Durchstreichen (`UseEmphasisExtras`), Formeln (`UseMathematics`) und genaue Quellpositionen (`UsePreciseSourceLocation`). HTML ist abgeschaltet (`DisableHtml`).
- Ein eigener, kleiner Renderer in `Astra.Presentation` übersetzt den Syntaxbaum in ein WPF-`FlowDocument`: Überschriften, Absätze, Fett, Kursiv, Durchstreichen, Inline-Code, Codeblöcke, Listen, Zitate, Trennlinien, Tabellen und Formeln.
- **Formeln** setzt WpfMath lokal als Vektorgrafik (`Path`). Ungültige oder nicht unterstützte Formeln erscheinen als Quelltext. Eine Inline-Formel gilt nur, wenn direkt hinter dem öffnenden und vor dem schließenden `$` kein Leerraum steht (Regel wie bei Pandoc), damit Preise wie „5 $ und 10 $“ Text bleiben.
- **Syntaxhervorhebung** übernimmt ein eigener, verlustfreier Tokenizer (`CodeHighlighter`) für C#, JavaScript/TypeScript, Python, PowerShell, JSON, Shell und SQL. Er erkennt Schlüsselwörter, Zeichenketten, Kommentare und Zahlen. Bei unbekannter oder fehlender Sprache wird nichts geraten.
- **Links** sind anklickbar, aber nur unter drei Bedingungen:
  1. `ExternalLinkPolicy` (Application) erlaubt die Adresse: nur absolute `http`/`https`, keine eingebetteten Zugangsdaten, keine Netzwerkfreigaben, höchstens 2048 Zeichen.
  2. Vor jedem Öffnen fragt Astra mit vollständiger Adresse nach. „Nein“ ist vorausgewählt.
  3. `ExternalLinkService` prüft die Regel unmittelbar vor dem Öffnen erneut und gibt die Adresse über den Port `IExternalLinkLauncher` an Infrastructure weiter. Dort öffnet `ShellExternalLinkLauncher` den Standardbrowser und lehnt zusätzlich alles außer `http`/`https` ab.

  Der `Hyperlink` hat keine `NavigateUri`; WPF navigiert also nie selbst. Verbotene Links bleiben unterstrichener Text mit Ziel im Tooltip.
- Weitere Sicherheitsregeln, durch Tests abgesichert: Bilder werden nie geladen (nur `[Bild: Alternativtext]`), HTML erscheint als Text.
- Nur Antworten von Astra werden als Markdown dargestellt. Eigene Eingaben bleiben unveränderter Text.
- Während des Streamings wird höchstens einmal pro Leerlauf des UI-Threads neu gerendert.

## Folgen

- Neue Abhängigkeiten Markdig und WpfMath ausschließlich in `Astra.Presentation`; die Architekturtests erlauben sie nur dort.
- Renderer und Tokenizer sind eigener Code, den Astra pflegen muss. Dafür sind sie klein, getestet und vollständig unter Kontrolle der Sicherheitsregeln.
- Der Tokenizer ist kein vollständiger Parser. Grenzfälle wie verschachtelte Interpolation in C#-Zeichenketten werden vereinfacht eingefärbt, der Text bleibt aber immer unverändert.
- WpfMath unterstützt nicht jeden LaTeX-Befehl (etwa `\boxed`). Solche Formeln erscheinen als Quelltext.
