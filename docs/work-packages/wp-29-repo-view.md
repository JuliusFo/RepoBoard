# WP-29: Detailansicht eines Repos

Branch `wp/29-repo-view`, 2026-12-02. ADR 0021 (Vorschlag).

Wunsch des Nutzers (2026-12-02): Bei Merge-Konflikten, langen Dateilisten oder beim Durchsehen eines Merges ist die geöffnete Zeile „einfach nicht groß genug“; Idee des Nutzers: eine Detailansicht je Repo. Claude empfahl eine Seite über dem Board wie die Einstellungen statt eines zweiten Fensters; zwei Mockups (Konflikt, Commit durchsehen) gingen vorab an den Nutzer.

## Entscheidungen des Nutzers (2026-12-02, „Ja, wie empfohlen“ auf den Plan)
1. Die geöffnete Zeile **bleibt** für schnelle Arbeit; die Detailansicht kommt dazu.
2. **Kein Doppelklick** als Zugang (der Klick klappt die Zeile, `dblclick` feuert im Host nicht).
3. **Kein automatisches Öffnen** bei einem Konflikt; stattdessen „Konflikte lösen“ an der Zeile.
4. **Worktrees** bekommen die Detailansicht ebenso.
5. ↑/↓ durch die Dateiliste gehört ins Paket. **Nicht** im Paket: Diff ours/theirs einer Konfliktdatei, Umschalten auf den zweiten Elternteil eines Merge-Commits, ↑/↓ durch die Historie (Backlog).
6. **Eine** Detailansicht zugleich, keine Reiter für mehrere Repos.

## Entscheidungen in der Umsetzung
Vorschläge von Claude (nicht bestätigt), wo der Plan nichts sagte:
- **Seite statt Fenster** (ADR 0021): über Kopfzeile und Tabelle, Board `inert`, Aktivitätsprotokoll sichtbar, wie WP-28.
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
- ADR 0021 (Seite statt Fenster) wartet auf die Bestätigung des Nutzers.
- Backlog: Diff ours/theirs einer Konfliktdatei, zweiter Elternteil eines Merge-Commits, ↑/↓ durch die Historie, vorige/nächste Datei als Knöpfe im Diff-Kopf.
