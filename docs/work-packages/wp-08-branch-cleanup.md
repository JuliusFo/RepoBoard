# WP-08 Branches aufräumen

Branch `wp/08-branch-cleanup`, 2026-11-29, Release 0.5.0.

## Planung (aus `docs/roadmap.md`)
- Lokalen Branch löschen (`branch -d`, nur gemergt), Remote-Branch löschen (`push --delete`), alle Branches mit Upstream „gone“ auf einmal (Liste, Häkchen).
- Invariante: `branch -D` (ungemergt) nur mit eigener Rückfrage, ADR.
- Offen war: auch über alle Repos auf einmal („gone“-Branches überall)?

## Entscheidungen des Nutzers (2026-11-29)
Der Nutzer hat den Plan mit diesen Antworten freigegeben („Ja, umsetzen“):
- **Auch über alle Repos:** neben „Aufräumen …“ je Repo ein Aufräumen über alle Repos (Claudes Empfehlung war „erst nur je Repo“).
- **`-D` mit Rückfrage:** Branches mit gelöschtem Upstream, die nicht gemergt sind, sind nicht vorangehakt, bekommen eine zweite Bestätigung mit Anzahl der Commits, und das Aktivitätsprotokoll behält die Commit-ID.
- **Worktree mit Branch:** im Worktree-Dialog ein Häkchen „Branch mitlöschen“ für gemergte Branches (aus dem Backlog übernommen; Claudes Empfehlung war, ihn dort zu lassen).

## Vorschläge (nicht bestätigt)
- Einzelheiten nach ADR 0017:
  - **Immer `-D` nach eigener Prüfung** statt `-d`: `-d` lehnt Squash-Merges und Branches ab, die nur `origin/main` enthält, wenn HEAD ein anderer Branch ist.
  - „Verliert nichts“ = keine Commits nur auf diesem Branch, oder Inhalt per `merge-tree` schon im Standardbranch (Squash-Merge). Nur „verliert Commits“ bekommt „Trotzdem löschen“.
  - Vorangehakt nur mit gelöschtem Upstream und ohne Verlust; ein gemergter Branch mit lebendem Upstream (`develop`) steht unangehakt in der Liste.
  - Nicht gelistet: der lokale Standardbranch und ein Branch genau auf dessen Commit.
  - Remote-Branch mit Lease auf den Commit des letzten Fetch; nie der Standardbranch des Remotes.
  - Ein Branch, der hier oder in einem Worktree ausgecheckt ist, zeigt nur den Grund (Rückfrage ohne Knopf).
  - Das Häkchen „Branch mitlöschen“ gibt es nur für Branches ohne Verlust; einer mit eigenen Commits bleibt mit Hinweis. Vorangehakt wie beim Aufräumen, auch beim Entfernen eines einzelnen Worktrees.
- Der Knopf „Branches aufräumen“ sitzt in der Kopfzeile neben „Alle fetchen“; der Löschknopf in der Branchliste erscheint beim Überfahren wie Merge und Rebase.

## Gebaut
- **Core:**
  - `GitClient`: `DeleteBranchAsync`, `CountOnlyOnAsync`, `IsContentInAsync`, `DeleteRemoteBranchAsync`, `DefaultBranchOfAsync`, `CommonDirAsync`.
  - `BranchCleanup.cs`: `BranchCandidate` (`LosesCommits`, `Ticked`), `BranchMerge`, `BranchBlock`, `BranchCleanup`.
  - `BoardService`: `InspectBranchAsync`, `FindBranchCleanupAsync`, `FindAllBranchCleanupAsync`, `DeleteBranchAsync`/`DeleteBranchesAsync` (Prüfung im Tor), `DeleteRemoteBranchAsync`, `BranchBlockText`; `InspectWorktreeAsync`/`FindCleanupAsync` lesen den Branch des Worktrees mit, `RemoveWorktreeAsync(…, withBranch)`.
  - `WorktreeCandidate.Branch`, `CanDeleteBranch`, `BranchTicked`.
  - Texte in `SyncText`.
- **UI:**
  - `BranchCleanupDialog` (ein Repo oder alle, zweite Rückfrage für Branches mit Verlust).
  - `RepoDetailsPanel`: Löschknopf je Branch (lokal und remote), „Aufräumen …“ über der Branchliste, Rückfragen.
  - `Shell`: „Branches aufräumen“ in der Kopfzeile.
  - `WorktreeDialog`: „Branch … mitlöschen“ bzw. „Branch … bleibt“; die Karte ist kein Label mehr, damit das zweite Häkchen nicht den Worktree an- oder abwählt.
  - `ConfirmDialog` ohne Bestätigungsknopf, wenn er nur einen Grund zeigt.
  - `UI/State/BranchTools` (`DeleteQuestion`, `Lines`, `LosingLine`, `BranchSelection`), CSS, Texte in `BoardText`, Summary von `Icons.Trash`.
- **Doku:** ADR 0017, `CLAUDE.md` §2, README, CHANGELOG, Regel `git.md`, Backlog, Roadmap.

## Geprüft
- `dotnet build -warnaserror` und `dotnet test`.
  - Neu sind `BranchCleanupTests` (Core) und `BranchToolsTests` (UI).
  - `BranchCleanupTests` gegen echte Repos (`GitSandbox`):
    - Aufräumen erkennt gemergt, per Squash gemergt, verlassen (Commits nur hier), gemergt mit lebendem Upstream, Konflikt mit `main` (kein Squash-Merge), in einem Worktree ausgecheckt; nicht gelistet sind eigene ungepushte Arbeit, ein frischer Branch und `main`. Vorangehakt sind nur „gemergt“ und „Squash“; nach dem Löschen nennt das Protokoll Commit und Befehl.
    - Ein Branch mit Commits nur hier wird nach seiner Rückfrage gelöscht und mit dem Befehl aus dem Protokoll zurückgeholt.
    - Das Tor lehnt ab: Branch hat seit der Rückfrage neue Commits; der Remote-Branch, der seine Commits hielt, ist inzwischen gelöscht; der Branch ist ausgecheckt (auch wenn die Rückfrage nichts gesperrt hätte).
    - Remote: ein Commit, den der letzte Fetch nicht sah, verhindert das Löschen (Lease); nach dem Fetch geht es, der Remote-Tracking-Branch ist weg. `origin/main` wird nie gelöscht.
    - Worktree mit Branch: gemergt und gone → Häkchen angeboten und vorangehakt, beide weg; mit eigenem Commit → nicht angeboten, `withBranch` wirft.
    - Über alle Repos: Mine, ein verknüpfter Worktree davon als eigenes Repo und Theirs → ein Eintrag (gemeinsamer Git-Ordner einmal, Theirs ohne Kandidaten).
