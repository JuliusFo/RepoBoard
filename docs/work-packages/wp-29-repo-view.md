# WP-29: Detailansicht eines Repos

Branch `wp/29-repo-view` (PR #39), 2026-12-02, Release 1.5.0. ADR 0021.

Wunsch des Nutzers (2026-12-02): Bei Merge-Konflikten, langen Dateilisten oder beim Durchsehen eines Merges ist die geöffnete Zeile „einfach nicht groß genug“; Idee des Nutzers: eine Detailansicht je Repo. Claude empfahl eine Seite über dem Board wie die Einstellungen statt eines zweiten Fensters; zwei Mockups (Konflikt, Commit durchsehen) gingen vorab an den Nutzer.

## Entscheidungen des Nutzers (2026-12-02, „Ja, wie empfohlen“ auf den Plan)
1. Die geöffnete Zeile **bleibt** für schnelle Arbeit; die Detailansicht kommt dazu.
2. **Kein Doppelklick** als Zugang (der Klick klappt die Zeile, `dblclick` feuert im Host nicht).
3. **Kein automatisches Öffnen** bei einem Konflikt; stattdessen „Konflikte lösen“ an der Zeile.
4. **Worktrees** bekommen die Detailansicht ebenso.
5. ↑/↓ durch die Dateiliste gehört ins Paket. **Nicht** im Paket: Diff ours/theirs einer Konfliktdatei, Umschalten auf den zweiten Elternteil eines Merge-Commits, ↑/↓ durch die Historie (Backlog).
6. **Eine** Detailansicht zugleich, keine Reiter für mehrere Repos.
7. **Seite statt Fenster** (ADR 0021): über Kopfzeile und Tabelle, Board `inert`, Aktivitätsprotokoll sichtbar, wie WP-28 – von Claude empfohlen, nach dem Paket bestätigt („ADR 0021 bestätigt“).

## Entscheidungen in der Umsetzung
Vorschläge von Claude (nicht bestätigt), wo der Plan nichts sagte:
- **Aufbau:** Kopf (Zurück „Board“, Name und Pfad, Branch-Badge, Sync, Fetch/Pull/Push, Explorer/Terminal/VS Code); laufende Operation über die ganze Breite; links Änderungen mit Commit-Box, rechts Reiter **Diff**, **Historie**, **Branches**, **Stash (n)**. Die Änderungen falten sich zu einem schmalen Streifen mit Zählern (`PanelLayout.ChangesFolded`, für die Laufzeit gemerkt). Gefaltet bleibt die Commit-Box gezeichnet, nur versteckt: eine angefangene Nachricht bleibt.
- **Erster Reiter:** Diff bei laufender Operation oder Änderungen, sonst Historie (`RepoPageTabs.Initial`). Ein Klick auf eine Datei wechselt in den Diff-Reiter; der Fokus bleibt in der Liste (↑/↓ gehen weiter, Esc geht zurück). Historie: Liste oben, darunter der gewählte Commit mit Dateien und Diff (markiert in der Liste).
- **Zugänge:** Knopf (Maximize-Symbol) nach Explorer/Terminal/VS Code in der Zeile, erster Eintrag im Repo-Menü „Detailansicht“, „Konflikte lösen“ als Badge unter dem Branch, solange eine Operation Konflikte hat. Die Aktionsspalte ist dafür 36 px breiter.
- **Zurück:** „Board“ oder Esc, danach Fokus und Scroll auf die Zeile des Repos. Die Seite schließt, wenn ihr Repo vom Board geht (auch ein entfernter Worktree), und bei einem Klick auf eine Benachrichtigung.
- **Esc-Fallen:** Diff, Commit-Details, Eingabefelder und `ModalFrame` halten Esc mit `stopPropagation`; die Rückfrage (`QuestionDialog`) steht außerhalb des Seiten-Elements. Fällt der Fokus auf den Body, holt die nächste Taste ihn auf die Seite (`pageKeys`, siehe E2E).
- **↑/↓** über einen delegierten Listener (`dom.js` `listKeys`) statt Handlern je Zeile: die Listen werden mit jedem Status neu gezeichnet. In der geöffneten Zeile gilt das auch; dort geht der Fokus nach einem **Mausklick** wie bisher in den Diff (dessen Tasten), nach einem Klick per Tastatur bleibt er in der Liste (`FilePick.ByMouse` aus `MouseEventArgs.Detail`).
- **Icons** aus Lucide 1.55: `maximize-2` (Detailansicht), `arrow-left` (Zurück), `panel-left-close`/`panel-left-open` (Falten).

## Gebaut
- **Refactor (eigener Commit):** `RepoDetailsPanel` in Abschnitte zerlegt – `OperationBar`, `ChangeList`, `CommitBox`, `StashSection`, `BranchList`, `HistoryList`; `RepoQuestions` und `QuestionDialog` für die Rückfragen (Ticket aus Review 0.5.0 A8 bleibt); `HistoryRow` mit `Selected`.
- **UI-State:** `DetailsDemand<T>` (Zeile oder Seite will Details), `RepoPageTabs`, `PanelLayout.ChangesFolded`, `FilePick`, `ListKeys`/`PageKeys` (`JsModule`).
- **Komponenten:** `RepoPage`; aus `RepoRow` gelöst: `BranchState` (mit „Konflikte lösen“), `SyncState`, `SyncButtons`, `OpenButtons`, `ChangeCounts`; `RepoMenu` mit Eintrag; `Shell` (Seite, `BoardHidden`, Fokus zurück, Schließen bei entferntem Repo).
- **Texte** EN/DE (15 Schlüssel `RepoPage_*`, `Stash_Empty`), CSS-Block „detail view (WP-29)“.
- **Tests:** `RepoQuestionsTests`, `DetailsDemandTests`, `RepoPageTabsTests`. Insgesamt 936 Tests grün.

## E2E (2026-12-02, Testinstanz mit `--data-dir` im Scratch-Ordner, echte Maus und Tastatur über `Invoke-RealClick`)
Zwei Scratch-Repos: `conflict` (Merge mit zwei Konflikten, gestagte, geänderte und neue Dateien) und `history` (sauber, zwei Branches).
- Board: der neue Knopf schob die Aktionen über den Auto-Pull-Schalter → Spalte verbreitert (Fix).
- „Konflikte lösen“ → Seite mit Diff-Reiter, Operationsleiste, Konfliktgruppe. Klick auf `File1.cs`, ↓ → `File2.cs` mit seinem Diff, Fokus in der Liste.
- Historie: Commit gewählt (markiert), Dateien und Diff darunter; Klick auf die erste Datei, ↓ → zweite mit Diff.
- Falten und Aufklappen über Streifen bzw. Knopf; eine Nachricht in der Commit-Box bleibt.
- „Abbrechen“ → Rückfrage; Esc schließt nur die Rückfrage, die Seite bleibt. **Befund:** danach lag der Fokus auf dem Body, ein zweites Esc ging nicht mehr zurück. Behoben (`pageKeys`), nachgeprüft: zweites Esc → Board, Fokus auf der Zeile `conflict`.
- Repo-Menü „Detailansicht“ an `history` → Seite mit Historie-Reiter; Branches- und Stash-Reiter („Keine Stash-Einträge.“). „Board“ → Fokus auf der Zeile `history`.
- Knopf in der Zeile → Seite; beide Konflikte „Gelöst“ (Rückfrage „Noch Konfliktmarker“ → „Trotzdem markieren“), „Fortsetzen“ → „Merge abgeschlossen“, Seite bleibt, Badge weg. Esc danach (Fokus auf dem Body, der Knopf ist weg) → Board.
- Geöffnete Zeile unverändert: Diff neben der Liste, Stash eingeklappt.
- Log ohne `[ERR]`/`[WRN]`.
- **Nicht geprüft:** Detailansicht eines Worktrees (kein Worktree im Scratch – gleicher Weg über `Board.Repos[].Worktrees`), Schließen bei entferntem Repo, Klick auf eine Benachrichtigung, dunkles Theme.

## Offen
- Backlog: Diff ours/theirs einer Konfliktdatei, zweiter Elternteil eines Merge-Commits, ↑/↓ durch die Historie, vorige/nächste Datei als Knöpfe im Diff-Kopf.

## Nachtrag: Code-Review (2026-12-02)
Unabhängiger Reviewer-Agent über f17fe49..476e50d, zwei Durchgänge. Entscheidung des Nutzers: „Alle beheben“; nach dem zweiten Durchgang zu Nr. 8 „Ja, beheben“. Zu Nr. 1 kam keine Antwort auf die Rückfrage, umgesetzt ist der Vorschlag (Fokus ins Suchfeld statt Filter zurücksetzen).
1. M – Nach dem Zurück blieb die Fokus-Anfrage der Zeile stehen: neu gezeichnet (Suche, Filter, Gruppe) nahm sie den Fokus erneut, auch aus dem Suchfeld. Behoben: `FocusRequest<T>`, die Shell verwirft die Anfrage nach dem Render; ist die Zeile ausgefiltert, geht der Fokus ins Suchfeld. Test; E2E: Suche tippen und leeren, Fokus bleibt im Feld; Zeile beim Zurück ausgefiltert (Änderung von außen gestasht), Fokus im Suchfeld.
2. M – Klick auf die markierte Datei aus einem anderen Reiter zeigte einen leeren Diff-Reiter; ↑ auf die markierte Datei schloss ihren Diff. Behoben: `DiffSelection.Pick` – nur ein Mausklick im Diff-Reiter schließt. Test; E2E.
3. K – Seit der Aufteilung gingen neuer Branch-Name, Branch-Suche und Stash-Nachricht bei Diff oder Reiterwechsel verloren. Behoben: `RepoDrafts` in Zeile bzw. Seite. E2E.
4. K (Verdacht, nachgestellt mit echtem Doppelklick) – Der zweite Klick auf „Konflikte lösen“ bzw. den Zeilenknopf landete in der gerade gezeichneten Seite. Behoben: `data-opens-page` zählt für `guardDoubleClicks`. E2E: zweiter Klick verworfen.
5. K (Verdacht, nachgestellt) – „Abbrechen“ in der Zeile und gleich danach die Detailansicht: die Rückfrage erschien über der Seite im inerten Board. Behoben: `RepoQuestions.Cancel`, die Zeile verwirft ihre Fragen, solange eine Seite über dem Board liegt (`Behind`). Test; E2E vorher/nachher.
6. K – Der Stash-Reiter zeigte nur 130 px Liste. Behoben (CSS); E2E mit 12 Einträgen.
7. K – Die Regel in `ui.md` zu Dialogen der Seite stimmte nicht (der Aufräumen-Dialog steht in ihr). Berichtigt.
8. K (2. Durchgang) – Mit der Tastatur ging ein Diff in der Zeile kaum noch zu (Fokus bleibt seit WP-29 in der Liste, Enter schließt seit Nr. 2 nicht mehr). Behoben: Esc auf der Dateiliste schließt Diff bzw. Commit. E2E mit echten Tasten.
- Verworfen (2. Durchgang): Fokus des Ersatzwegs von Nr. 1 nach `Task.Yield` statt in `OnAfterRender` – im E2E nicht nachstellbar, dasselbe Muster wie beim Schließen der Einstellungen.
- Vorher schon da: `ConfirmDialog` ignoriert den zweiten Klick eines Doppelklicks am Bestätigungsknopf nicht; `Repo.Error` ohne `VisibleText` (Zeile und Seite).
- Tests: 942 grün; jeder neue Test scheitert ohne seinen Fix (kurz gebrochen und laufen lassen).
