---
paths:
  - "tests/**"
---

# Tests

Aus FerretSharp übernommen, soweit es hier gilt; Git-Tests: `git-tests.md`.

- Stack: `CLAUDE.md` §3 (xUnit v3 auf MTP, kein VSTest – also weder `Microsoft.NET.Test.Sdk` noch `xunit.runner.visualstudio`).
- Helfer in `tests/Shared` (Namespace `RepoBoard.Testing`, in jedes Testprojekt verlinkt): `TestFolder`, `GitSandbox`, `Boards`, `Wait`, `UiCulture`, `ResourceChecks`, `Repository`. Ordner nur über `TestFolder` (`CLAUDE.md` §6).
- Was ein Zusammenspiel mehrerer Repos oder Threads prüft (wie viele Fetches gleichzeitig, wer welches Tor hält), mit einem `GitRunner`, der nur zählt (`AutoSyncQueueTests.CountingGit`) – echte git-Prozesse machen solche Tests langsam und zeitabhängig.
- Die Tests laufen mit deutscher UI-Kultur (`UiCulture`), englische Texte mit `using (UiCulture.Use("en")) { … }`. Zahlen in Texten (`{0:N0}`) folgen dagegen der Kultur der Maschine: die erwartete Zahl mit `ToString("N0", CultureInfo.CurrentCulture)` bauen (FerretSharp WP-59, CI rot). `ResourceTests` (Core, UI) prüfen beide Sprachen je Schlüssel.
- **Die CI testet zuerst unter Linux**, lokal läuft nur Windows: Pfade in Erwartungen über `Path.Combine`, nie mit `\` oder Laufwerksbuchstaben; Dateinamen sind dort case-sensitiv; Sperren über `FileShare` sind unter Linux nur beratend; kein Test hängt von Reihenfolge oder Zustand eines anderen ab. Vor dem Push `pwsh -NoProfile -File tools/linux/Test-Linux.ps1`.
- Zeit über `TimeProvider` (`FakeTimeProvider`), nicht mit festen `Task.Delay` abwarten. Auf etwas warten, das ein anderer Thread wahr macht: `Wait.UntilAsync(…, what)`.
- Der WPF-Host (`RepoBoard.App`) hat kein Testprojekt mehr: `RepoBoard.App.Tests` prüfte nur die WebView-Aufnahme und ging mit ihr (ADR 0020). Braucht der Host wieder Tests (nur Windows), ein neues Projekt anlegen und in `ci.yml` (Job „Solution (Windows)“) eintragen.
- Testbare UI-Logik liegt in `UI/State` und wird ohne Rendern geprüft (`RepoBoard.UI.Tests`); Tests liegen im Ordner des Bereichs, den sie prüfen.

## Redundante Tests (aus FerretSharp, Review 3.54.0/3.70.0)
Jeder Test kostet Laufzeit und Pflege; ein neuer Test muss einen Fehler fangen, den kein anderer fängt.
- Gleicher Aufruf, andere Eingabe → ein Fall mehr im bestehenden `[Theory]`, kein neuer `[Fact]`. Der Name sagt die Regel.
- Kein Test für Sprache oder Bibliothek (Record-Gleichheit, Setter, Standardverhalten von `System.Text.Json`) und keiner, dessen Assert nicht scheitern kann.
- Die Standardwerte der Einstellungen sind Entscheidungen des Nutzers und stehen in **einem** Test (`ConfigStoreTests.A_missing_file_gives_the_decided_defaults`).
- Vor dem Zusammenlegen jeden Assert der alten Tests abhaken; vor dem Entfernen prüfen, dass der verbleibende Test scheitert, wenn der Code kaputt ist (kurz brechen, laufen lassen, zurück).
- Nie weg: Tests, die einen Review-Befund oder Bugfix festhalten, und die Invarianten-Tests (`ArchitectureTests`, `SafeDeleteTests`, `ResourceTests`, die Auto-Sync-Fälle aus ADR 0003).
- Aus Review 0.5.0: ein Test, der nur den Aufbau eines anderen wiederholt, geht in diesen auf (dessen Assert mitnehmen, C14); vor dem Zusammenlegen eines Tests den Code kurz brechen und den verbleibenden scheitern sehen – ein `-v q`-Build kann eine Änderung auslassen, die Bestätigung „RepoBoard.Core ->“ zeigt, dass neu gebaut wurde.
- Aus Review 1.3.0: ein Fall, dessen Eingabe erst zur Laufzeit entsteht (ein Pfad im Testordner), geht trotzdem als `InlineData` mit Platzhalter in die Theory (`<NUL>`, C12); ein Test, der nur eine Abbildung prüft (Farbe → Attribut), geht in den Test auf, der die Abbildung benutzt (CSS-Regel je Attribut, C13) – dort fällt ein falscher Wert ebenso auf, kurz gebrochen geprüft. Ein Test-Fake, der eine Methode der Basisklasse ruft, prüft, ob die intern eine andere virtuelle aufruft: `FakeTimeProvider.GetTimestamp` ruft `GetUtcNow`, der „Lauf“-Fall traf den Takt (C1). `Task.WhenAll` zweier Aufrufe, die synchron unter einer Sperre arbeiten, überlappt nicht – kein Sperrtest (C9).
- Aus Review 0.4.0: zwei Tests mit demselben Aufruf und anderem Scheitern (wirft / antwortet nicht) als ein `[Theory]` mit allen Asserts beider (`UpdateStateTests`); ein Assert, während der Test selbst das Tor hält, kann nicht scheitern – weg statt behalten (C13); eine Wartezeit, die „gleichzeitig“ herstellen soll, so schreiben, dass eine langsame Maschine nur länger wartet und nie ohne die Sperre grün wird (C6).
