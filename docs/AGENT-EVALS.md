# Agent Evals

Agent Evals prüfen Astra gegen ein **echtes** lokales Modell. Sie ergänzen die deterministischen Tests, ersetzen sie aber nicht (siehe [Test Strategy](TEST-STRATEGY.md), Abschnitt 7).

## Ausführen

Voraussetzungen: ein laufendes Ollama und das konfigurierte Modell (Standard `qwen3:4b`).

```powershell
ollama pull qwen3:4b
./scripts/evals.ps1
```

Ein anderes Modell oder einen anderen Endpoint wählst du wie in der Anwendung über `Astra__Ollama__Model` bzw. `Astra__Ollama__Endpoint`. Der Bericht landet unter `artifacts/evals/evals-<Zeitstempel>.md` und enthält Modell, Modell-Digest, Ollama-Version, Parameter, Wiederholungen und je Lauf eine kurze Beobachtung.

Die Evals laufen **nicht** in der CI und nicht über `scripts/test.ps1`: Das Projekt heißt bewusst `Astra.AgentEvals`, nicht `*.Tests`. Ergebnisse hängen von Hardware, Modell und Modellversion ab.

## Aufbau

- Projekt `tests/Astra.AgentEvals`, xUnit v3, eine Testklasse, die Evals laufen nacheinander.
- Dieselbe Registrierung wie die Desktop-App (`AddAstraOllama`, `AgentFrameworkAstraAgent`, `LocalChatSession`), also auch derselbe Abbruch-Wrapper.
- Jedes Eval startet mit einer neuen Sitzung, damit sich Gesprächsverläufe nicht beeinflussen.
- Modellparameter: Ollama-Standardwerte, keine Systemanweisung.
- Bewertet werden Eigenschaften, keine Wortlaute.

## Evals

| Eval | Prüft | Bewertung | Wiederholungen |
|---|---|---|---|
| Grundlegende Konversation | Eine einfache Bitte endet mit Abschluss und nicht leerem Text | alle Läufe | 3 |
| Kontext über zwei Wechsel | Eine im ersten Wechsel genannte Information („Saturn“) steht in der Antwort des zweiten | Mehrheit | 3 |
| Abbruch während der Antwort | Abbruch in der Denk- oder Antwortphase endet als Cancelled, die Sitzung bleibt nutzbar | alle Läufe | 3 |
| Abgebrochene Frage nicht im Kontext | Ein Codewort aus einer abgebrochenen Frage taucht später nicht auf | alle Läufe | 3 |
| Fehlendes Modell | Ein nicht installiertes Modell liefert `ASTRA-AGENT-MODEL-NOT-FOUND` | deterministisch | 1 |

„Abgebrochene Frage nicht im Kontext“ ist in Wahrheit eine deterministische Eigenschaft: Das Modell kann das Codewort nur nennen, wenn es im Verlauf steht. Deshalb muss jeder Lauf bestehen.

## Referenzlauf

2026-12-10, Windows 11, Ollama 0.40.21, `qwen3:4b` (Digest `359d7dd4…`), Laufzeit etwa 1 Minute:

| Eval | Bestanden |
|---|---|
| Grundlegende Konversation | 3/3 |
| Kontext über zwei Wechsel | 3/3 |
| Abbruch während der Antwort | 3/3 |
| Abgebrochene Frage nicht im Kontext | 3/3 |
| Fehlendes Modell | 1/1 |

Gegenprobe: Ohne `CancellationConformingChatClient` nannte das Modell das abgebrochene Codewort in 2 von 3 Läufen, das Eval schlug fehl. Das Eval erkennt diesen Fehler also tatsächlich.

## Bekannte Varianz

- qwen3 streamt zuerst eine Denkphase. Wie lange sie dauert, schwankt stark, deshalb wird beim Abbruch-Eval sofort beim Wechsel auf `Generating` abgebrochen.
- Der Wortlaut der Antworten schwankt. Die Bewertungen prüfen deshalb nur enthaltene Begriffe oder den Abschlussstatus.
