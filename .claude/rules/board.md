---
paths:
  - "src/RepoBoard.Core/Board/**"
  - "src/RepoBoard.Core/Sync/**"
  - "src/RepoBoard.Core/Watch/**"
  - "src/RepoBoard.Core/Repos/**"
  - "tests/RepoBoard.Core.Tests/Board/**"
  - "tests/RepoBoard.Core.Tests/Sync/**"
  - "tests/RepoBoard.Core.Tests/Watch/**"
  - "tests/RepoBoard.Core.Tests/Repos/**"
---

# Board, Auto-Sync, Dateiwächter, Scan

Invarianten: `CLAUDE.md` §2; Begründungen: ADR 0003 (Auto-Sync), ADR 0011 (Dateiwächter), ADR 0014 (Scan). Git-Aufrufe: `git.md`.

## Tore und Netzwerk
- Jede Operation läuft durch das Tor ihres Repos (`RepoState.Gate`); `RefreshAsync` und `AutoSyncAsync` überspringen ein belegtes Repo statt zu warten, Klicks warten – auch „mehr laden“/„alle Branches“ der Historie (`SetLogAsync`), sonst behielt ein laufendes Lesen die alte Historie (Review 0.4.0, A13).
- Netzwerk über die Familie (`RepoState.FamilyNetwork`: ein Repo und seine Worktrees schreiben dieselben Remote-Refs, sonst „cannot lock ref“) und dann `_network` (höchstens vier) – immer in dieser Reihenfolge (Review 0.4.0, A15, nachgestellt).
- Wer viele Repos auf einmal anstößt (Auto-Sync, „Alle fetchen“, „Alles aktualisieren“), startet nie mehr als Netzwerkplätze frei sind (`Parallel.ForEachAsync`), Auto-Sync einen weniger – ein Repo, das auf einen Platz wartet, hielt sonst sein Tor (Spinner, Commit gesperrt, kein Status) minutenlang (Review 0.4.0, A3).
- `Parallel.ForEachAsync` bricht sein eigenes Token beim ersten Fehler ab: nur über `EachAsync` (fängt je Repo, reicht das Token des Aufrufers weiter), sonst beendet der Fehler eines Repos git in den anderen mitten im Checkout (Code-Review R1).
- `RepoState`-Properties werden nur als Ganzes ersetzt (die UI liest sie von einem anderen Thread); keine Listen darin verändern.
- Zustand des Boards, den mehr als ein Thread ändert, liest und ändert unter einer Sperre: `UpdateSettingsAsync` kommt auch vom Thread-Pool (Update-Prüfung), sonst geht eine Änderung des Nutzers verloren (Review WP-10).
- Eine Board-Operation, die einen Diff liest und parst, läuft über `Task.Run` (`ReadDiffAsync`): Klicks kommen aus dem Renderer-Kontext, und ohne Thread-Wechsel parst sie auf dem UI-Thread (Review WP-05 und WP-25).
- Ein Ordner ohne `.git` ist „fehlt“ und bekommt keinen git-Aufruf: git suchte sonst nach oben und arbeitete im Repo darum herum (Review 0.4.0, A6). `RepoState.Missing` ist der Stand des letzten Lesens: wer im Tor git aufruft, prüft den Ordner selbst (Code-Review WP-11, K-a).

## Fehler und Meldungen
- Ein Fehler steht in `RepoState.Error` bis zum nächsten Erfolg. Derselbe Fehler bei jedem Auto-Sync kommt nur einmal ins Aktivitätsprotokoll – verglichen mit `RepoState.LastAutoError`, nicht mit `Error`: der erfolgreiche Fetch davor leert `Error` (Review 0.4.0, A2). Ein übersprungener Auto-Pull nur, wenn sich der Grund ändert; ein gescheiterter Fetch lässt den Grund stehen.
- Die Regeln stehen einmal, für die Knöpfe und die Prüfung im Tor: Revert, Cherry-Pick und Amend in `PickCheck` (Review 0.4.0, B2), Verwerfen und Stash in `StashCheck`, Merge, Rebase und Fortsetzen in `OperationCheck` (Review 0.5.0, B3). Der Name einer Operation und „… läuft noch“ kommen aus `OperationText`.
- Eine Aktion, die sich auf einen gezeigten Stand bezieht (Amend auf den Commit, dessen Nachricht vorgefüllt ist), nimmt diesen Stand mit und vergleicht ihn im Tor (`expectedHead`) – eine parallele Session committet zwischen Anzeige und Klick (Review WP-09).
- Eine Aktion auf eine angehaltene Operation, die etwas verwirft (`--abort`, `--skip`), nimmt den Schlüssel (`OperationInfo.Key`, mit `HEAD` – ein Commit im Terminal ändert sonst weder Schritt noch `REBASE_HEAD`) und die Dateiliste der Rückfrage mit; das Tor vergleicht beide (ADR 0015, Review WP-07).
- Vor allem, was Dateien oder Refs entfernt: was die Rückfrage geprüft hat, unmittelbar vor dem git-Aufruf noch einmal prüfen (Status, laufende Operation mit frisch gelesenem Git-Ordner, Commits eines detached HEAD ohne Ref, Liste dessen, was mitgelöscht wird) – zwischen Frage und Klick arbeitet eine Session weiter (Review WP-04).
- Texte für den Nutzer aus `SyncText`, nie zusammengeklebt (`TextFormat`, Plural über `CommitsOne`/`CommitsOther`).

## Dateiwächter und Takt
- Ein lesender git-Aufruf kann trotzdem in den Git-Ordner schreiben – mit Erweiterungen der Repo-Konfiguration: fsmonitor legt bei jedem `status` ein Cookie an, Git LFS Dateien in `lfs/tmp` (Review WP-03). Der Dateiwächter (ADR 0011) zählt im Git-Ordner daher nur eine Positivliste (`WatchMap.StateFiles`/`StateFolders`), nie „alles außer …“; Tests mit Wächtern auch mit `core.fsmonitor=true` (`RepoWatchTests.Reading_the_status_does_not_read_it_again`).
- Ein übersprungenes Lesen kommt mit der Zeit seiner Änderung zurück (`ChangeDebouncer.Retry`), nicht mit der des neuen Versuchs: das Lesen am Ende der Operation deckt es dann schon ab (Review 0.4.0, A14). Der Takt liest ein Repo ohne Wächter erst, wenn sein Status `UnwatchedRefresh` alt ist, und wartet nie auf den Auto-Sync (offline dauert der Minuten; Code-Review R1).

## Reihenfolge
- Die Reihenfolge von `_repos` ist die des Nutzers (die Liste `repos` in `config.json`, Nachtrag ADR 0018): nie sortieren, neue ans Ende. Wer die Gruppe wechselt, kommt ans Ende der Liste (`ToEnd`) – sonst stünde er in der neuen Gruppe dort, wo die Liste ihn zufällig hat. Auf den eigenen Gruppenkopf gezogen ebenfalls (`MoveToEndOfGroupAsync`, sonst leuchtete der Kopf auf und nichts geschah); über Menü oder Dialog behält ein Repo, das schon drin ist, seinen Platz (`SetGroupAsync`; Code-Review feat/repo-order). Reihenfolge ändern nur unter `_groupsLock` und über `ImmutableInterlocked.Update` (das Hinzufügen und Entfernen läuft ohne die Sperre).

## Pfade und Scan
- „Derselbe Pfad?“ und „liegt darunter?“ nur über `Core/IO/Paths`; die Konfiguration hält volle Pfade (Review 0.4.0, B3, A23).
- Ein Enum in `config.json` bekommt `[JsonConverter(typeof(LenientEnumConverter<T>))]`, und `Normalize` setzt bei `!Enum.IsDefined` den Standard: mit dem einfachen `JsonStringEnumConverter` machte ein von Hand eingetragener unbekannter Name (`"language": "de"`) die ganze Datei kaputt, das Board begann leer (Code-Review WP-28). An einem Parameter eines Positions-Records als `[property: JsonConverter(…)]` (das Attribut gehört an die Property); bei einem `Enum?` (Gruppenfarbe) reicht der Konverter für `T`, `null` bleibt `null` (`ConfigStoreTests`).
- Ein Pfad aus dem Status, mit dem RepoBoard selbst eine Datei anfasst (Papierkorb): `GetFullPath` streicht unter Windows Punkt und Leerzeichen am Namensende – aus `foo.` wird das danebenliegende `foo`. Nur einen Pfad nehmen, der nach dem Normalisieren exakt so bleibt (Code-Review WP-06, nachgestellt).
- Ein Scan startet kein git: `RepoScanner.Inspect` liest aus dem Git-Ordner, was die Konfiguration des Repos ausführen würde, und der Nutzer hakt an (ADR 0014). Harmlos ist nur, was die Positivliste kennt – eine Liste der gefährlichen Schlüssel verfehlte Filter, Diff-Treiber und LFS-Agenten. Alles, was ein git-Aufruf im Repo liest, gehört dazu: `config.worktree`, die Submodule (Code-Review R1).
- Ein Pfad, der aus einer Datei im Repo kommt (Worktree-Einträge, `gitdir:`, `commondir`, `.gitmodules`, ein `.git`-Link), ist nicht vom Nutzer gewählt: nichts auf einer fremden Freigabe lesen, solange das Repo nicht selbst auf einer liegt – Lesen schickt eine Anmeldung an den Host. Links auf dem Weg **von oben nach unten** prüfen und beim ersten Link auf eine Freigabe aufhören (`LinkedToShareOnTheWay`): das Link-Ziel eines tieferen Pfads zu lesen löst unter Windows die Links darüber schon auf (Code-Review R2, nachgestellt); einen Ordner nicht nur mit `EnumerateDirectories` aufzählen – unter Linux ist ein Link auf ein fehlendes Ziel kein Ordner. Links nur Schritt für Schritt auflösen (`LinkTarget`), nie über `ResolveLinkTarget` (öffnet das letzte Ziel); was durch einen Link liest (`ReadAllLines`, `EnumerateFiles`), meldet sich am Ziel an. Lokalen Links folgen wie git, aber mit Obergrenze (`WalkBudget`), sonst hängt ein Link im Kreis den Scan. Ein Test der Liste nimmt, was git selbst schreibt (`submodule add` schreibt `core.worktree`), nicht eine Datei von Hand (Code-Review R1).
- Der Konfigurationsleser des Scans liest wie git oder gar nicht: Zeilen nur an `\n`; ein einzelnes `\r`, NUL, eine Fortsetzung (`\` am Zeilenende) oder ein offenes Anführungszeichen macht die Datei zu „anderen Einstellungen“ – .NET las dort einen Abschnitt, git ein `core.fsmonitor` (Review 0.5.0, A1, nachgestellt). Ein Schalter ist nur mit seinem sicheren Wert harmlos (`protectNTFS`, A2); Pfade, die git bei jedem Status liest (`worktrees/*/gitdir`, `alternates`, `excludesFile`, Dateien unter `http`), gehören zur Prüfung auf Freigaben, ebenso Gerätepfade (`\??\UNC`, A12, A13).

## Ignorierte Dateien, Beenden (Review 0.5.0)
- git überschreibt ignorierte Dateien ohne Rückfrage. Vor allem, was Dateien schreibt (Merge, Rebase, Revert, Cherry-Pick, Branchwechsel, Pull, Auto-Pull, „Alles aktualisieren“, `stash apply`), prüft das Board die Pfade mit `IgnoredInTheWayAsync` – beim Rebase die aller nachgespielten Commits (A3), beim Fast-Forward die zum Upstream (`CheckFastForwardAsync`; Auto-Pull überspringt, ein Klick lehnt ab, A4).
- Ein gestarteter Fast-Forward bekommt nicht das Stopp-Token der App, nur sein Zeitlimit: abgebrochen blieb ein halber Checkout mit `index.lock` (A5). Beim Beenden `BeginClosing` (Auto-Sync und „Alles aktualisieren“ starten nichts mehr – wer viele Repos abarbeitet, prüft `_closing` vor jedem und noch einmal nach dem Warten auf den Netzwerkplatz; Code-Review WP-11, M2, K-b), dann `WaitUntilIdleAsync` mit Obergrenze; „Jetzt neu starten“ nur ohne laufende Operation (`UpdateState.CanRestart`).
- Auto-Sync prüft im Tor erneut Pause, Schalter und ob das Repo noch auf dem Board ist – die Liste der fälligen entsteht vorher, ein Lauf offline dauert Minuten (A9) –, und es wartet nicht mit gehaltenem Tor auf Familie oder Netzwerkplatz (A15).
- Status-Lesen vieler Repos oder Worktrees nur über `EachAsync` mit `MaxParallelReads` (A17).
