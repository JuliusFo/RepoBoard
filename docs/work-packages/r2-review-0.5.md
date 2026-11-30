# R2 Gesamt-Review 0.5.0 umgesetzt

Branch `wp/r2-review-0.5`, 2026-11-30, noch ohne Release.

## Anlass
- Vor einem Release 1.0 ein Gesamt-Review nach `/complete-code-review`: acht Agenten nach Themen auf `2ed398e` (= v0.5.0), Schwerpunkt auf dem seit 0.4.0 Neuen (R1, WP-07, WP-06, WP-08). Befunde, Vorschläge und Fragen in [`docs/review-0.5.0.md`](../review-0.5.0.md).
- **Entscheidungen des Nutzers (2026-11-30):** stehen im Review-Dokument; kurz: alles in einem Paket R2, danach 1.0; eigener vorsichtiger Konfigurationsleser (A1); Pull per Klick und Branchwechsel lehnen eine ignorierte Datei im Weg ab (A4); Beenden wartet bis 30 s, „Jetzt neu starten“ gesperrt (A5); die Rückfrage nennt die Commits einer Folge (A6); Löschungen ins Serilog-Log (A10); Mindestversion git 2.40 mit Hinweis (D1); Worktree-Branch wie gebaut („verliert nichts“, D9); `BoardService` jetzt teilen (B1).

## Gebaut
- **B1 zuerst** (reine Verschiebung): `BoardService` in `partial`-Dateien (`.Clicks`, `.Unfinished`, `.Stash`, `.AutoSync`, `.Branches`, `.Worktrees`), geprüft über die sortierten Zeilen vorher/nachher.
- **Teil A – schwer (alle vorher nachgestellt):**
  - A1/A2 (ADR 0014): `RepoScanner.ConfigRuns` trennt nur an `\n`, `Unsure` erkennt einzelnes `\r`, NUL, Fortsetzung, offenes Anführungszeichen; `protectNTFS/HFS` nur mit `true` harmlos; `GitRunner` setzt `-c core.protectNTFS=true`.
  - A3: `GitClient.ReplayedPathsAsync` (Differenz plus `log --name-only onto..HEAD`), Rebase auf die geprüfte ID (A19 für den Rebase).
  - A4: `CheckFastForwardAsync`/`IgnoredOnTheWayToAsync`/`GitClient.PathsToAsync`; Auto-Pull überspringt mit `Pick_Ignored` als Grund, Pull per Klick ist Fetch plus geprüfter Fast-Forward auf den Commit von `@{u}`, `SwitchAsync` prüft vorher. `GitClient.PullAsync` entfällt.
- **Teil A – mittel:**
  - A5: der gestartete Fast-Forward bekommt `CancellationToken.None`; `BoardService.BeginClosing`, `Working`, `WaitUntilIdleAsync`; `App.ExitApp` wartet bis 30 s mit Hinweis im Infobereich; `UpdateState.CanRestart` (abonniert `Board.Changed`, damit die Knöpfe neu zeichnen).
  - A6 (ADR 0015): `OperationInfo.SequenceStart` aus `sequencer/head`, im Schlüssel; `AbortedCommitsAsync`, `GitClient.SubjectsSinceAsync`; Rückfrage (`OperationTools.AbortText`) und Aktivität (`Aborted_Commits`) nennen die Commits bzw. den alten HEAD.
  - A7: Bestätigungsknöpfe des Aufräum-Dialogs ignorieren `Detail >= 2`, der zweite Schritt nimmt den Fokus. A8: `Asking`/`Open` in `RepoDetailsPanel` (eine offene Frage wird nie ersetzt, späte Antworten verfallen), `@key` am `ConfirmDialog`.
  - A9: Pause, Schalter und „noch auf dem Board“ im Tor von `AutoSyncAsync`. A10 (ADR 0017): Löschungen mit Repo, Branch, ID und Befehl über `ILogger` ins Serilog-Log.
  - A11–A13 (ADR 0014): `RepoRuns.GitDirElsewhere`; `Paths.IsShare` erkennt Gerätepfade, `IsShareUrl` `file:////`; `GitReadsFromShare` liest `worktrees/*/gitdir` und `alternates`; `excludesFile`/`attributesFile` und die Dateien unter `http` nur lokal harmlos.
  - A14: `StashCheck.DiscardTracked`, `StashTools.DiscardBlocker(repo, tracked)` – zweimal je Render statt einmal je Datei.
- **Teil A – klein:** A15 (Auto-Sync lässt ein Repo dem nächsten Takt, wenn Familie oder Netz belegt sind), A16 (`LastAutoError` beim Einschalten zurück), A17 (`EachAsync` mit `MaxParallelReads` für Worktrees und neu hinzugefügte Repos), A21 (`GitRunner.Inherited` ergänzt), A23 (`DesktopPaths.FreshPath` aus der Registry), A25 (Fokusfang über `ModalFrame`), A26 (Datum und Upstream-Text weichen beim Überfahren), A27 (`--faint` dunkel 4,1:1), A28 (Gründe an gesperrten Knöpfen, eine Schreibweise für „…“), A29 (Summary von `Icons.Check`), A30 (`VisibleText` an allen Stellen mit Text aus dem Repo und in Benachrichtigungen; U+200B, U+2060, U+FEFF), A31 (`Paths.FileIn` für Papierkorb und Editor, `EditorPath` entfällt).
- **Teil B – Struktur:** B1 (oben), B2 (`FindCleanupAsync` aus dem Branch-Kontext), B3 `OperationCheck`, B5 `OperationText` (ersetzt `PullCheck.Name` und die acht gebauten Sätze), B6 (`PickCheck.Before` ohne `isMerge`), B8 `ModalFrame` und `PathList` für alle fünf Dialoge (`.wt-ignored` → `.path-list`, leerer Zweig in `CommitPanel` weg), B9 `PickSelection<T>` und `WorktreeSelection`, B10 (die Rückfrage trägt ihre Aktion), B12 (`StashEntry.Ref` gelöscht).
- **Teil C – Tests:** C1 (Wächter-Test hält das Tor), C2 (`FlakyTime` erreicht beide `catch` von `AutoSyncService`), C3 (mehr Commits ohne Kopie als in der Rückfrage, lokal und remote), C4 (Abbrechen/Überspringen für Cherry-Pick, Revert, Rebase), C5 (jeder Freigabe-Zweig des Scans), C6 (abgebrochenes Warten auf den Netzwerkplatz, Kopie einer kaputten Konfiguration scheitert), C7 (lokaler Branchwechsel), C8 (gescheiterter Fetch zwischen zwei übersprungenen Auto-Pulls), C9 (Sperre der Einstellungen über das Gelesene), C10 (Git-Konfiguration der Sandbox nur anlegen, wenn sie fehlt), C11 (Zeitlimit je `GitClient`-Methode), C12 (`HistoryTests`/`PickTests` und `OperationTests`/`AbortTests` auf `BoardGitTest`; ein Fetch weniger in `TheyDelete`), C14 (Test in „…logged_once“ aufgegangen).
- **Teil D – Doku:** D1 (git 2.40, Hinweis beim Laden über `GitClient.VersionAsync`), D2 (CLAUDE.md §2 mit ADR 0010 und dem Papierkorb), D3 (`git.md` ohne Test-Teil und ohne Tor-Fallen; neu `git-tests.md`), D4 (Backlog), D5, D6 (Stand-Zeilen im Release-Skill), D7, D8, D9 (Abweichung in ADR 0017 und WP-08 bestätigt), D10, D11; Nachträge in ADR 0003, 0014, 0015, 0016, 0017; Regeln `board.md`, `ui.md`, `tests.md`; README, CHANGELOG.

## Nicht umgesetzt, mit Grund
- **Verdachtsfälle ohne Nachstellung** (nach der Regel ohne Änderung, im Backlog „Aus Review 0.5.0“): A18 (Stash-Liste und Tore, Fenster ~100 ms), A20 (alter Worktree mit eigener Familie), A22 (Arbeitsfläche bei zwei Bildschirmen – kein zweiter Bildschirm), A24 (`ShellRecycleBin`: ein Test legte eine echte Datei in den Papierkorb des Nutzers).
- **A19 für den Merge:** git bekommt den Namen (für die Nachricht), die Prüfung den Commit; Backlog. Für den Rebase umgesetzt.
- **A25 (b):** Fokus nach dem Schließen zurück zum Auslöser braucht ein Skript, RepoBoard hat keins; Backlog.
- **B4, B7, B11** (Vorspann im Tor, kurze ID/Plural, Muster in `GitClient`): Kleinkram ohne Fehlerbild, aus Zeitgründen nicht in R2; Backlog.
- **C13** nur zum Teil mit echter Eingabe (siehe Geprüft).

## Geprüft
- `dotnet build -warnaserror` ohne Warnung; `dotnet test` 736 grün (vorher 669). Linux wie die CI (`Test-Linux.ps1`): Core 559 (9 nur unter Windows, übersprungen), UI 175 grün.
- Jeder neue Test für A3, A4, A5, A9, A15, C3, C4 gegen die alte Fassung gebrochen und rot gesehen (dabei gelernt: ein `-v q`-Build ließ eine Änderung aus, siehe `tests.md`). A1, A2, A3, A4 vorher mit git 2.41 nachgestellt (SE2: der eingeschleuste Hook lief).
- **E2E** (Testinstanz im Scratchpad, `--lang=de --theme=light`, Test-Repos mit Bare-Remote, Fenster 1440×900): Windows holte das Testfenster nicht nach vorn (der Nutzer arbeitete in einem anderen Fenster) – `Invoke-RealClick.ps1` brach vor jeder Eingabe ab wie vorgesehen; geprüft mit CDP-Eingabe (Stufe 2, am WPF-Host vorbei):
  - A7: Doppelklick auf „2 Branches löschen“ öffnet nur die zweite Frage „Commits löschen, die es sonst nirgends gibt?“, kein Branch gelöscht; der Dialog hat danach den Fokus.
  - A25: sechsmal Tab bleibt im Dialog (X → Zurück → Trotzdem löschen → Dialog → X …); Esc schließt ihn (C13), ebenso die Rückfrage „Branch spike löschen?“ (`alertdialog`, Fokus beim Öffnen).
  - A26: beim Überfahren des Branches „feature-with-a-long-name-for-the-hover“ hat der Name 102 px (vorher nach Rechnung 0), Mergen, Rebasen, Wechseln und Löschen passen, keine seitliche Rolle.
  - Log der Instanz: 0 Warnungen/Fehler.
- **Nachgeholt mit echter Eingabe** (`Invoke-RealClick.ps1`, 2026-11-30, nachdem kein Spiel mehr im Vordergrund lag):
  - Doppelklick auf „2 Branches löschen“: im ersten Lauf **gefunden** – mit echter Maus zeichnet Blazor zwischen den Klicks neu, die zweite Frage ist kleiner, und der zweite Klick traf den Hintergrund und schloss den Dialog (nichts gelöscht). `ModalFrame` übergeht jetzt den zweiten Klick eines Doppelklicks auf dem Hintergrund; im zweiten Lauf blieb die zweite Frage stehen, beide Branches da, Fokus im Dialog.
  - Tab sechsmal mit echter Taste kreist im Dialog (X → Zurück → Trotzdem löschen → Endpunkt → Dialog → X), Esc schließt ihn. Shift+Tab nur per CDP (das Skript kombiniert Shift nur mit Klicks).
  - Beenden über `--exit` während eines Auto-Pulls, dessen `post-merge`-Hook 25 s schläft: Log „Exit waits for Auto-Pull in …beta“ um 10:36:07, „RepoBoard ended“ um 10:36:13 – erst nach dem Hook; danach kein `index.lock`, `git status` sauber, kein git-Prozess übrig. Den Hinweis im Infobereich sieht nur der Nutzer.

## Nachtrag: Code-Review (2026-11-30)

`/branch-code-review` mit einem eigenen Reviewer auf `2ed398e..30d50b5`. Entscheidung des Nutzers: „Alle beheben“; nach dem zweiten Durchgang: „Alle drei beheben“.

- **1 (S) behoben:** `[user] [core]` – git liest den zweiten Kopf, der Scan nahm ihn als Schlüssel; ein `core.fsmonitor` darunter galt als harmlos (nachgestellt). Ein `[` nach dem schließenden `]` macht die Zeile unsicher (`Unsure`).
- **2 (M) behoben:** Pull holt nur das Remote des Upstreams (`UpstreamRemoteAsync`, `FetchRemoteAsync`) – mit `fetch --all` ließ ein totes Zweit-Remote jeden Pull scheitern.
- **3 (M) behoben** (Verdacht, mit dem neuen Test bestätigt): Links unter `worktrees/` und auf dem Weg relativer und verschachtelter `alternates` werden erkannt; jeder Eintrag unter `worktrees`, nicht nur Ordner (unter Linux ist ein Link auf ein fehlendes Ziel keiner).
- **4 (K) behoben:** die Pfadprüfung vor Pull nur, wenn HEAD Vorfahr des Upstreams ist – sonst nannte sie eine Datei der eigenen Commits „im Weg“.
- **5 (K) behoben:** `UpdateState` folgt dem Board in jeder Phase.
- **6 (K) als Ausnahme notiert:** Merge und Wechsel auf einen Remote-Branch geben git den Namen (Nachricht, Upstream); `git.md` und Backlog.
- **7 (K) behoben:** Endpunkt in `ModalFrame`, Shift+Tab kreist (mit CDP-Tasten geprüft).
- **8 (K) behoben:** `Editor_OddName`; `VisibleText` im Hinweis beim Beenden, Fenster beim Warten versteckt; Abbrechen/Überspringen melden ein Lesen, das scheitert; `CheckGitAsync` nach dem Start statt in `LoadAsync`; mehr unsichtbare Zeichen; Doku.
- **Zweiter Durchgang** (Fix-Commits `30d50b5..6837047`): 1, 2, 4, 5, 7, 8 gedeckt. Neu und behoben: **A (M)** – die Links auf dem Weg wurden von unten geprüft, und das Lesen von `worktrees/x/gitdir` löste unter Windows `x` schon auf (eine Anmeldung, bevor der Link erkannt war; mit Junctions nachgestellt). Jetzt von oben, Abbruch beim ersten Link; gilt auch für die älteren Aufrufer (`gitdir:`, `commondir`). **B (K)** – der Endpunkt hat einen Namen statt `aria-hidden`. **C (K)** – `UpdateState` übernimmt beim Abonnieren, ob schon etwas läuft.
- **Vorher schon da, in den Backlog:** `cmd /c code` ohne eigenen Arbeitsordner; Auto-Pull wartet zwischen Fetch und Fast-Forward mit gehaltenem Tor. Außerdem: ein relativer Inhalt in `worktrees/*/gitdir` (`worktree.useRelativePaths`, git ≥ 2.48) wird nicht über Links verfolgt.
- Jeder Fix mit einem Test, der gegen die Fassung davor rot war (außer 6, 7, B und dem Kleinkram aus 8). `dotnet test` danach 745 grün, Linux (Core 566, UI 177) grün.
