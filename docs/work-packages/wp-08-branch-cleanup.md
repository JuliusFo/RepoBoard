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
- **Worktree mit Branch:** im Worktree-Dialog ein Häkchen „Branch mitlöschen“ für gemergte Branches (aus dem Backlog übernommen; Claudes Empfehlung war, ihn dort zu lassen). Gebaut für jeden Branch, der nichts verliert (auch gepusht, nicht gemergt) – als Abweichung bestätigt (Review 0.5.0, D9, 2026-11-30).

## Vorschläge (nicht bestätigt)
- Einzelheiten nach ADR 0017:
  - **Immer `-D` nach eigener Prüfung** statt `-d`: `-d` lehnt Squash-Merges und Branches ab, die nur `origin/main` enthält, wenn HEAD ein anderer Branch ist.
  - „Verliert nichts“ = keine Commits nur auf diesem Branch, oder Inhalt per `merge-tree` schon im Standardbranch (Squash-Merge). Nur „verliert Commits“ bekommt „Trotzdem löschen“.
  - Vorangehakt nur mit gelöschtem Upstream und ohne Verlust; ein gemergter Branch mit lebendem Upstream (`develop`) steht unangehakt in der Liste.
  - Nicht gelistet: der lokale Standardbranch und ein Branch genau auf dessen Commit.
  - Remote-Branch mit Lease auf den Commit des letzten Fetch; nie der Standardbranch des Remotes.
  - Ein Branch, der hier oder in einem Worktree ausgecheckt ist, zeigt nur den Grund (Rückfrage ohne Knopf).
  - Das Häkchen „Branch mitlöschen“ gibt es nur für Branches ohne Verlust; einer mit eigenen Commits bleibt mit Hinweis. Vorangehakt wie beim Aufräumen, auch beim Entfernen eines einzelnen Worktrees.
- Der Löschknopf in der Branchliste erscheint beim Überfahren wie Merge und Rebase.

## Entscheidung des Nutzers aus dem E2E (2026-11-29)
- Der Knopf „Branches aufräumen“ (alle Repos) stand zuerst in der Kopfzeile neben „Alle fetchen“ und schob bei 1440 px „Ordner scannen“, „Repo hinzufügen“ und das Einstellungsmenü aus dem Fenster (vorher fehlten schon ~30 px, damit ~180 px). Entscheidung des Nutzers: **ins Einstellungsmenü** – Abschnitt „Branches“, Zeile „Branches aller Repos“ mit „Aufräumen …“.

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
  - `SettingsMenu`: „Branches aller Repos – Aufräumen …“; `Shell` öffnet den Dialog.
  - `WorktreeDialog`: „Branch … mitlöschen“ bzw. „Branch … bleibt“; die Karte ist kein Label mehr, damit das zweite Häkchen nicht den Worktree an- oder abwählt.
  - `ConfirmDialog` ohne Bestätigungsknopf, wenn er nur einen Grund zeigt.
  - `UI/State/BranchTools` (`DeleteQuestion`, `Lines`, `LosingLine`, `BranchSelection`), CSS, Texte in `BoardText`, Summary von `Icons.Trash`.
- **Doku:** ADR 0017, `CLAUDE.md` §2, README, CHANGELOG, Regel `git.md`, Backlog, Roadmap.

## Geprüft
- `dotnet build -warnaserror` und `dotnet test` (663 Tests), unter Linux grün (`Test-Linux.ps1`: 494 Core, 167 UI).
  - Neu sind `BranchCleanupTests` (Core) und `BranchToolsTests` (UI).
  - `BranchCleanupTests` gegen echte Repos (`GitSandbox`):
    - Aufräumen erkennt gemergt, per Squash gemergt, verlassen (Commits nur hier), gemergt mit lebendem Upstream, Konflikt mit `main` (kein Squash-Merge), in einem Worktree ausgecheckt; nicht gelistet sind eigene ungepushte Arbeit, ein frischer Branch und `main`. Vorangehakt sind nur „gemergt“ und „Squash“; nach dem Löschen nennt das Protokoll Commit und Befehl.
    - Ein Branch mit Commits nur hier wird nach seiner Rückfrage gelöscht und mit dem Befehl aus dem Protokoll zurückgeholt.
    - Das Tor lehnt ab: Branch hat seit der Rückfrage neue Commits; der Remote-Branch, der seine Commits hielt, ist inzwischen gelöscht; der Branch ist ausgecheckt (auch wenn die Rückfrage nichts gesperrt hätte).
    - Remote: ein Commit, den der letzte Fetch nicht sah, verhindert das Löschen (Lease); nach dem Fetch geht es, der Remote-Tracking-Branch ist weg. `origin/main` wird nie gelöscht.
    - Worktree mit Branch: gemergt und gone → Häkchen angeboten und vorangehakt, beide weg; mit eigenem Commit → nicht angeboten, `withBranch` wirft.
    - Über alle Repos: Mine, ein verknüpfter Worktree davon als eigenes Repo und Theirs → ein Eintrag (gemeinsamer Git-Ordner einmal, Theirs ohne Kandidaten).
- E2E (2026-11-29, Testinstanz mit `--data-dir` im Scratchpad, Repos `proj` und `other` mit Bare-Remote und einem Klon „theirs“ dort; `Test-InjectedInput.ps1`: Eingaben kommen durch). Alle Klicks mit echter Maus (`Invoke-RealClick.ps1`), Text per CDP:
  - Überfahren von `feat-abandoned` zeigt den Löschknopf; die Rückfrage hat den Fokus, nennt den Commit ohne andere Kopie und hat „Trotzdem löschen“. Bestätigt: Branch weg, das Protokoll nennt Commit und `git branch …`.
  - `feat-wt` (im Worktree ausgecheckt): die Rückfrage nennt nur den Grund, einziger Knopf „Schließen“.
  - `origin/feat-remote-only`: „Auf dem Remote löschen“ löscht ihn im Bare-Remote; das Protokoll nennt den Befehl zum erneuten Pushen.
  - „Aufräumen …“ in `proj`: `develop` (gemergt, Upstream lebt) nicht angehakt, `feat-merged` und `feat-squash` angehakt, `feat-wt` gesperrt mit Grund. An- und Abhaken per Klick auf Name und Häkchen ändert den Zähler, der gesperrte reagiert nicht. „2 Branches löschen“ löscht genau diese.
  - Worktree-Dialog: „Branch feat-wt mitlöschen“ angehakt; Klick darauf und auf sein Häkchen schaltet nur den Branch, nicht den Worktree. Entfernen löscht Worktree und Branch.
  - Über alle Repos: nach Repo gruppiert, `old-fix` angehakt, `spike` (je ein Commit ohne Kopie) nicht. Beide `spike` angehakt: zweite Rückfrage mit „spike in other – 1 Commit“ und „spike in proj – 1 Commit“; „Zurück“ behält die Häkchen. Während die zweite Rückfrage offen war, per CLI ein Commit auf `proj/spike`: „Trotzdem löschen“ löscht `other/old-fix` und `other/spike`, `proj/spike` bleibt mit „hat seit der Rückfrage neue Commits“.
  - Log: eine Warnung „Cannot watch …proj-wt … Zugriff verweigert“ beim Entfernen des Worktrees (Wächter-Abgleich während Windows den Ordner löscht; Weg von WP-04, Backlog).
- Aus dem E2E behoben:
  - „1 Commit von … liegen“: die Texte mit Anzahl sind jetzt für einen und mehrere Commits richtig („hat 1 Commit ohne Kopie auf einem anderen Branch“).
  - Der Knopf in der Kopfzeile kam ins Einstellungsmenü (Entscheidung oben); die Kopfzeile ist wieder so breit wie vorher (24 px zu breit bei 1440 px, Backlog).
  - Der Worktree-Dialog scrollte seitlich: die Karte ist eine Spalte, das alte `align-items: flex-start` ließ das Label so breit wie den Pfad werden; jetzt `stretch`, der Pfad endet wieder mit „…“.
  - Nachgeprüft mit neuer Testinstanz: Menüeintrag öffnet den Dialog über alle Repos und schließt das Menü; Text und Worktree-Dialog wie oben.

## Nachtrag: Code-Review (2026-11-29)
Ein eigener Reviewer-Agent hat den Branch geprüft (Skill `branch-code-review`). Entscheidung des Nutzers: „Alle beheben“.
1. **M – Rücknahme nach Squash-Merge galt als „drin“:** behoben. Ein lokaler Folgecommit, der einen Teil des gemergten Stands zurücknimmt, fiel beim Merge des ganzen Branches auf die Seite von `main`; der Branch war vorangehakt und ging ohne „Trotzdem löschen“. Jetzt wird zusätzlich jeder Commit einzeln von seinem Elternteil aus auf `main` gespielt (`merge-tree --merge-base`). Test „taken-back“ scheitert ohne den Fix.
2. **M – Remote-Rückfrage ohne festen Commit:** behoben. `InspectRemoteBranchAsync` liest Commit, Commits ohne Kopie und Standardbranch beim Öffnen; das Tor vergleicht, die Lease nimmt diesen Commit. Test (Fetch bei offener Rückfrage) scheitert ohne den Fix; im E2E nachgestellt: Rückfrage offen, Kollege pusht, Fetch, „Trotzdem löschen“ → abgelehnt, Branch bleibt.
3. **M – Standardbranch des Remotes ungeschützt:** behoben. (a) Remote ohne lokales `HEAD` (`remote add`): der Server wird gefragt (`ls-remote --symref`). (b) Lokaler Branch `origin/main`: voller Ref statt `--short`. Tests scheitern ohne die Fixes.
4. **M – Remote-Rückfrage nannte verlorene Commits nicht:** behoben. Die Commits ohne Kopie (sie gehen mit dem Remote-Tracking-Branch) stehen in der Rückfrage, dann mit „Trotzdem löschen“; im E2E geprüft.
5. **K – Zwei Branches auf demselben Squash-Commit:** behoben. Das Tor lehnt nur ab, was die Rückfrage nicht nannte und wirklich verloren ginge. Test scheitert mit der alten Bedingung.
6. **K – Fenster zwischen Prüfung und `branch -D` (Verdacht):** nicht nachgestellt (Millisekunden, nur über `update-ref` von außen); als hingenommenes Restrisiko im Code und in ADR 0017.
7. **K – Branch eines laufenden Rebase in einem Worktree:** behoben, zählt als dort ausgecheckt. Test scheitert ohne den Fix.
8. **K – Aufräumen über alle Repos:** behoben. Über `EachAsync` (nur lesend: Fehler ins Log), `MaxParallelReads`, `Paths`, Hauptworktree bevorzugt, Repos mit `origin` ohne `origin/HEAD` bleiben mit Hinweis. Test scheitert ohne die Bevorzugung.
9. **K – UI:** behoben. Die zweite Rückfrage hat ihren Titel („Commits löschen, die es sonst nirgends gibt?“, im E2E geprüft), Dialogtitel laufen über `VisibleText.Of`.
- Vorher schon da: `DefaultBranchAsync` mit `--short` (mitbehoben mit 3b); veralteter Remote-Tracking-Branch zählt bis zum nächsten Fetch als Kopie (unvermeidbar, in ADR 0017).
- Regeln: `git.md` (Inhalt drin, Remote mit Lease auf den Commit der Rückfrage, kurze Ref-Namen mehrdeutig).

### Zweiter Durchgang
Derselbe Reviewer hat die Fix-Commits geprüft: die Fixes zu 2–9 decken ihre Befunde. Drei neue Punkte; Entscheidung des Nutzers: „Ja, alle drei beheben“.
- **A (M) – Fix 1 verfehlte Squash-Merges mit Review-Fixes:** behoben. Je Commit allein ergab ein überholter Zwischenstand (Datei angelegt, im Review geändert) einen Konflikt → „nicht gemergt“. Jetzt: ganzer Branch gemergt ändert nichts **und** kein einzelner Commit ändert `main`; ein Konflikt eines einzelnen Commits gilt als überholt. Restlücke (Rücknahme, die selbst kollidiert) in ADR 0017. Test „reviewed“ scheitert mit der alten Behandlung, „taken-back“ bleibt nicht gemergt.
- **B (K) – Worktree-Aufräumen am lokalen Branch `origin/main` gemessen:** behoben, `refs/remotes/` davor. Dabei gefunden: `%(upstream:short)` der Branchliste hat dieselbe Mehrdeutigkeit (ein Worktree, der `origin/main` folgt, galt als gemergt) – jetzt der volle Ref. Beides scheitert im Test ohne den Fix.
- **C (K) – veraltetes lokales `HEAD` (Verdacht):** nachgestellt (`origin/HEAD` zeigt auf ein gelöschtes `origin/master`) und behoben: vor dem Remote-Löschen fragt das Tor immer den Server. Test scheitert ohne den Fix.
- Der Reviewer sah einen von 496 Core-Tests einmal rot (welcher, ist nicht festgehalten); in allen anderen Läufen, auch hier, grün. Im Blick behalten.
