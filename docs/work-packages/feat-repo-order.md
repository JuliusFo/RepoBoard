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
