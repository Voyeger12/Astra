# ADR-014: Markdown-Darstellung mit Markdig und eigenem FlowDocument-Renderer

- Status: Accepted
- Datum: 2026-12-10

## Kontext

Lokale Modelle wie `qwen3:4b` antworten häufig in Markdown: Überschriften, Listen, Fettdruck, Codeblöcke, Tabellen. ADR-013 hat die Darstellung bewusst ausgeklammert; Astra zeigt diese Antworten bisher als Rohtext mit `**` und `#`.

Modellantworten sind nicht vertrauenswürdiger Text. Eine Markdown-Darstellung darf daraus keine Aktionen ableiten: keine Bilder aus dem Netz laden (das würde die eigene IP-Adresse an fremde Server melden), kein HTML ausführen, keine Links ohne Zutun öffnen.

Geprüfte Optionen (NuGet, Stand 2026-12-10):

| Option | Bewertung |
|---|---|
| Markdig 1.6.0 | aktiv gepflegt, BSD-2-Clause, unter .NET 10 ohne weitere Abhängigkeiten. Liefert nur den Syntaxbaum, keine WPF-Darstellung |
| Markdig.Wpf 0.5.0.1 | letzte Version 2021, bindet Markdig 0.22. Nicht mehr gepflegt |
| MdXaml 1.27.0 | letzte stabile Version 2024, Version 2 nur als Vorabversion. Kann Bilder aus dem Netz laden, das müsste man gezielt abschalten |
| eigener Parser | unnötiger Aufwand und Fehlerquelle; Markdown-Parsing ist gelöst |

## Entscheidung

- Markdig parst den Text. Aktiv sind die Erweiterungen für Tabellen (`UsePipeTables`) und Durchstreichen (`UseEmphasisExtras`), HTML ist abgeschaltet (`DisableHtml`).
- Ein eigener, kleiner Renderer in `Astra.Presentation` übersetzt den Syntaxbaum in ein WPF-`FlowDocument`. Unterstützt werden Überschriften, Absätze, Fett, Kursiv, Durchstreichen, Inline-Code, Codeblöcke, Listen, Zitate, Trennlinien und Tabellen.
- Sicherheitsregeln im Renderer, durch Tests abgesichert:
  - Bilder werden nie geladen, nur ihr Alternativtext wird als `[Bild: …]` angezeigt.
  - HTML erscheint als Text.
  - Links werden als unterstrichener Text mit Ziel im Tooltip angezeigt und sind nicht anklickbar.
- Nur Antworten von Astra werden als Markdown dargestellt. Eigene Eingaben bleiben unveränderter Text.
- Während des Streamings wird nicht bei jedem Textstück neu gerendert, sondern höchstens einmal pro Leerlauf des UI-Threads.
- Formeln (LaTeX) werden nicht gesetzt und erscheinen als Text.

## Folgen

- Eine neue Abhängigkeit (Markdig) ausschließlich in `Astra.Presentation`; die Architekturtests erlauben sie nur dort.
- Der Renderer ist eigener Code, den Astra pflegen muss. Dafür ist er klein und vollständig unter Kontrolle der Sicherheitsregeln.
- Anklickbare Links, Syntaxhervorhebung in Codeblöcken und Formelsatz sind spätere, eigene Entscheidungen.
