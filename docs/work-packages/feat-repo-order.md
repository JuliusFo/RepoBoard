# Feature: Reihenfolge der Repos

Branch `feat/repo-order`, 2026-12-01, noch nicht veröffentlicht (CHANGELOG › Unreleased). Nachtrag zu ADR 0018.

Frage des Nutzers: lassen sich Repos innerhalb einer Gruppe verschieben? Bisher nicht – innerhalb einer Gruppe nach Namen sortiert (Backlog-Eintrag aus WP-11).

## Entscheidungen des Nutzers (2026-12-01)
- Plan freigegeben, mit Claudes Vorschlägen zu den offenen Fragen („Ja, so umsetzen“):
  - Die Reihenfolge der Liste `repos` in `config.json` ist die Reihenfolge auf dem Board; **keine neue Version** der Konfiguration, kein eigenes Feld. Bisher gespeicherte Dateien sind nach Namen sortiert (das Board speicherte seine sortierte Liste) und lesen sich wie vorher.
  - Ziehen auf die Zeile eines anderen Repos: davor oder dahinter, nach der Hälfte unter dem Zeiger, in dessen Gruppe – auch über Gruppengrenzen. Ziehen auf einen Kopf wie bisher, dann ans Ende der Gruppe.
  - Ohne Maus: „Nach oben“/„Nach unten“ im Menü der Repo-Zeile, innerhalb der Gruppe.
  - Neue Repos kommen ans Ende (ans Ende von „Ohne Gruppe“), nicht an ihre alphabetische Stelle.
  - Ziehen auch ohne Gruppen.
  - „Nach Namen sortieren“ im Menü jeder Gruppe und von „Ohne Gruppe“.
  - Beim Zusammenlegen (Umbenennen auf einen vorhandenen Namen) kommen die Repos hinter die der Zielgruppe.
  - Wer über „In Gruppe verschieben“ (auch „Neue Gruppe …“) in eine Gruppe kommt, steht dort zuletzt.

## Vorschläge von Claude (nicht bestätigt)
- Ebenso zuletzt: über die Liste zum Anhaken („Repos holen …“) und beim Entfernen einer Gruppe (ans Ende von „Ohne Gruppe“). Wer schon in der Gruppe ist, behält seinen Platz.
- „Nach Namen sortieren“ setzt die Repos der Gruppe auf die Plätze, die sie in der Liste hatten; ist die Gruppe schon sortiert, ist der Eintrag aus (Tooltip sagt es).
- Linie beim Ziehen als `box-shadow` innen (3 px, `--accent`) oben oder unten an der Zielzeile; der Kopf bekommt weiter `drop-into`.
- Ein älteres RepoBoard sortiert beim Laden wieder nach Namen und speichert so: es verliert nur die eigene Reihenfolge.

## Gebaut
- `Core/Board/BoardService`: `_repos` wird nicht mehr sortiert (Laden, Hinzufügen am Ende).
- `Core/Board/BoardService.Groups`: `MoveRepoAsync` (vor/hinter ein Ziel, in dessen Gruppe; nichts für sich selbst, Worktrees, Repos, die nicht mehr auf dem Board sind), `MoveRepoByAsync` (innerhalb der Gruppe, an der Liste zum Zeitpunkt des Zugs – schnelle Klicks addieren sich), `SortByNameAsync`; `SetGroupAsync`, `SetNewGroupAsync`, `RemoveGroupAsync` und das Zusammenlegen in `RenameGroupAsync` setzen ans Ende (`ToEnd`). Alles unter `_groupsLock`, die Liste über `ImmutableInterlocked.Update`.
- `UI/wwwroot/js/dom.js` `dragToDrop`: ein Ziel mit `data-drop-sides` bekommt `drop-before`/`drop-after` nach der Hälfte unter dem Zeiger, das Ergebnis beginnt mit `<` oder `>`.
- `UI/State/BoardSections`: `RepoDrop`, `ParseRepoDrop`, `HeaderDrop`, `RowDrop`, `IsSortedByName`; `RepoRow` (`data-drop`, `data-drop-sides`, ziehbar ohne Gruppen), `Shell.DragRepoAsync`, `RepoMenu` (Leiste mit „Nach oben“/„Nach unten“), `GroupMenu` („Nach Namen sortieren“), `Icons.SortByName` (Lucide `arrow-down-a-z` 1.55.0), `repoboard.css`, Texte in `BoardText` (Englisch, Deutsch).
- Tests: `BoardGroupTests` (Ziehen auf eine Zeile samt Lesen ohne Sortieren, nach oben/unten mit schnellen Klicks und Grenzen, Sortieren nur der Gruppe; die bisherigen Tests prüfen jetzt die Reihenfolge nach Zuordnen, Entfernen und Zusammenlegen), `BoardSectionsTests` (Drop auswerten, sortiert erkennen).

## Geprüft
- `dotnet build -warnaserror`, `dotnet test`: 876 grün; `tools/linux/Test-Linux.ps1` grün.
- E2E (Testinstanz im Scratch, fünf Scratch-Repos, `config.json` absichtlich nicht nach Namen, 1440×900, eingeschleuste Eingabe kommt durch, echte Maus über `Invoke-RealClick.ps1`): die Datei liest sich in ihrer Reihenfolge; charlie auf die obere Hälfte von echo → davor; delta auf die untere Hälfte von bravo → in „Work“ dahinter, Linie unter bravo im Bild während des Ziehens; Rechtsklick auf alpha → „Up“ (Down aus mit „It is at the bottom already“) → eine Stelle höher; Gruppenmenü „Work“ → „Sort by name“ → alpha, bravo, delta, `config.json` in dieser Reihenfolge; charlie auf den Kopf „Work“ → ans Ende von Work. Nach Neustart dieselbe Reihenfolge. Log: 0 Warnungen/Fehler.
- **Nicht geprüft:** Ziehen bei aktiver Suche oder Filter (die Platzierung bezieht sich auf das Ziel in der ganzen Liste, ausgeblendete Repos bleiben, wo sie sind); Ziehen auf die Zeile eines geöffneten Repos mit Detailbereich darunter; Deutsch im E2E (Texte nur über `ResourceTests`).

## Zu testen beim Nutzer
- Im eigenen Board ziehen: ob die Hälfte der Zeile als Grenze für „davor/dahinter“ gut trifft und die Linie deutlich genug ist.

## Nachtrag: Code-Review (2026-12-01)

Unabhängiger Reviewer über `e0df507..36aa350`, jeder Befund am Code nachgeprüft. Entscheidung des Nutzers: alle beheben, mit Claudes Vorschlägen zu den offenen Fragen („Jo deine Vorschläge passen“).
1. M – ohne Gruppen kein „Nach Namen sortieren“ (kein Gruppenmenü): **behoben**, „Alle nach Namen sortieren“ im Menü der Repo-Zeile, solange es keine Gruppen gibt (Frage A).
2. K – `MoveRepoByAsync` warf (`Math.Clamp` mit min > max) für ein Repo, das nicht mehr auf dem Board ist, in einer leeren Gruppe: **behoben**, erst `from < 0` prüfen; `SortByNameAsync` liest die Zugehörigkeit einmal. Test scheitert ohne den Fix.
3. K – „Alles aktualisieren“ listete in der Reihenfolge der Liste (Gruppen gemischt): **behoben**, `BoardSections.BoardOrder`.
4. K – Kommentar im Dialog „Repos holen“ („each by name“): **behoben**.
5. K – ADR führte „Entfernen einer Gruppe → ans Ende“ als entschieden, das Protokoll als Vorschlag: **behoben**, ADR und Code-Kommentar angeglichen.
6. K – kein Test für „neue Repos ans Ende“ und „schon in der Gruppe behält seinen Platz“: **behoben** (Asserts in `BoardTests.Scan_finds…` und `BoardGroupTests`; beide scheitern ohne den Code).
7. K – Texte reden von „seiner Gruppe“ ohne Gruppen: **behoben**, eigene Texte für Tooltip und „Nach oben/unten“.
8. K – Ziehen auf den Kopf der eigenen Gruppe tat nichts, obwohl der Kopf aufleuchtete: **behoben**, das Repo wandert ans Ende (`MoveToEndOfGroupAsync`, Frage B).
9. K – die gezogene Zeile markierte sich selbst als Ziel: **behoben**, `dragAfter` nimmt das Element unter dem Startpunkt vom Ziel aus (auch beim Ziehen einer Gruppe). Die Linie „dahinter“ an einer aufgeklappten Zielzeile sitzt weiter über dem Detailbereich, das Repo landet darunter – **so gelassen** (nur optisch).
- Vorher schon da: `SetEntry` (Schalter) schreibt `Entry` ohne `_groupsLock`; praktisch synchron auf dem UI-Thread, nicht verschärft – nicht in den Backlog (keine Entscheidung dazu).

Geprüft nach den Fixes: `dotnet build -warnaserror`, `dotnet test` 876 grün. E2E mit echter Maus: alpha über der eigenen Zeile gehalten → Tabelle `dragging`, keine Zeile markiert; alpha auf den Kopf „Work“ → ans Ende von Work; „Update all“ listet bravo, delta, charlie, alpha, echo (Board-Reihenfolge, die Datei beginnt mit echo); Board ohne Gruppen: Tooltip „Drag onto another repository …“, Menü mit „Move the repository up/down“ und „Sort all by name“ → alpha, bravo, charlie, delta, echo. Log: 0 Warnungen/Fehler.
- Zweiter Durchgang über die Fix-Commits: alle neun abgedeckt, nichts anderes kaputt. Neuer Befund K-a (Regel in `board.md` nannte den Drop auf den eigenen Kopf nicht): **ergänzt** („Ergänz das ruhig“).
