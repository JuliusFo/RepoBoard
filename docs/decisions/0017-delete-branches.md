# ADR 0017: Branches löschen und aufräumen

- Status: teilweise entschieden. **Entscheidungen des Nutzers (2026-11-29, WP-08)** – er hat den Plan mit diesen Antworten freigegeben („Ja, umsetzen“):
  - Lokale Branches löschen, Remote-Branches löschen, Aufräumen mit Liste und Häkchen.
  - Aufräumen je Repo **und über alle Repos** auf einmal.
  - Branches mit gelöschtem Upstream, die nicht gemergt sind (typisch nach einem Squash-Merge, wenn der Inhalt nicht erkannt wird): `-D` **mit eigener Rückfrage** – nicht vorangehakt, zweite Bestätigung mit Anzahl der Commits, Commit-ID im Aktivitätsprotokoll.
  - Beim Entfernen eines Worktrees seinen Branch mitlöschen können (Häkchen), wenn er gemergt ist. **Bestätigte Abweichung (Entscheidung des Nutzers, 2026-11-30, Review 0.5.0, D9):** angeboten, wenn der Branch nichts verliert (gemergt oder gepusht), vorangehakt nur bei gelöschtem Upstream – wie gebaut.
  - Eine Ausnahme zu `CLAUDE.md` §2, wie ADR 0010, ADR 0015 und ADR 0016.

  **Vorschlag (nicht bestätigt):** die Einzelheiten unten.
- Datum: 2026-11-29

## Kontext

`CLAUDE.md` §2 verbietet `branch -D` und alles andere, was ungesicherte Arbeit verwerfen kann. Nach jedem gemergten Pull Request bleibt der lokale Branch stehen; sein Upstream ist „gone“. Bei Squash-Merges (GitHub) ist der Branch nach Git-Abstammung nie gemergt: `branch -d` lehnt ihn ab. Wer aufräumen wollte, musste ins Terminal und dort `-D` tippen – ohne zu sehen, ob dabei Commits verloren gehen.

## Entscheidung

### Was „verliert nichts“ heißt

- **Commits nur auf diesem Branch** (`GitClient.CountOnlyOnAsync`): `rev-list --count refs/heads/<name> --not --exclude=<name> --branches --remotes --tags`. Ein Branch-Name enthält keines von `*?[` (`check-ref-format`), `--exclude` nimmt ihn also wörtlich. 0 heißt: jeder Commit liegt auch auf einem anderen Ref, Löschen entfernt nur den Namen.
- **Gemergt** (`BranchMerge.Merged`): `merge-base --is-ancestor <tip> <origin/HEAD>`.
- **Inhalt schon drin** (`BranchMerge.ContentMerged`, `GitClient.IsContentInAsync`): zwei Prüfungen, git ≥ 2.40.
  1. Den ganzen Branch in den Standardbranch zu mergen (`merge-tree --write-tree --no-messages <origin/HEAD> <tip>`) ändert nichts: seine Netto-Änderung ist drin. Das erkennt Squash-Merges, auch mehrerer Commits mit Review-Fixes.
  2. Kein Commit des Branches, den der Standardbranch nicht enthält, ändert ihn, wenn man ihn von seinem Elternteil aus darauf spielt (`--merge-base=<eltern> <origin/HEAD> <commit>`). Ohne das fiele ein späterer Commit, der einen Teil des gemergten Stands zurücknimmt, auf die Seite des Standardbranches und zählte als „drin“, obwohl er in keinem Ref liegt (Code-Review WP-08, nachgestellt). Ein Konflikt eines einzelnen Commits gilt dagegen als drin: das ist ein Zwischenstand, den ein späterer Commit des Branches ersetzt hat (eine Datei angelegt, im Review geändert). Ihn abzulehnen verfehlte fast jeden Squash-Merge mehrerer Commits (zweiter Review-Durchgang, nachgestellt).

  Ein Konflikt des ganzen Branches oder eine Änderung heißt „nein“; ein Merge-Commit auf dem Branch, mehr als 100 Commits oder ein älteres git „weiß nicht“ (wie nicht gemergt, also mit Rückfrage). **Restlücke:** eine Rücknahme, die selbst mit dem Standardbranch kollidiert, weil dieser dieselbe Stelle danach noch einmal geändert hat, gilt als drin. Das ist schmal und wird hingenommen; das Protokoll behält die Commit-ID. `merge-tree` schreibt nur Objekte, keinen Index und keinen Worktree.
- **Verliert Commits** (`BranchCandidate.LosesCommits`): Commits nur auf diesem Branch **und** Inhalt nicht im Standardbranch. Nur dann gibt es die eigene Rückfrage mit „Trotzdem löschen“.

Warum `branch -D` statt `-d`: `-d` misst „gemergt“ am Upstream des Branches oder sonst an HEAD. Ein Branch, dessen Upstream gelöscht ist und den nur `origin/main` enthält, fällt durch, sobald HEAD ein anderer Feature-Branch ist; ein Squash-Merge fällt immer durch. RepoBoard prüft selbst (oben) und löscht dann mit `-D` – die Prüfung von git ersetzt die eigene, sie ergänzt sie nicht.

### Lokalen Branch löschen

- Eine Methode: `GitClient.DeleteBranchAsync` (`branch -D -- <name>`), der Name vorher über `IsBranchNameAsync`.
- **Rückfrage** (`RepoDetailsPanel`, `BranchTools.DeleteQuestion`), gelesen beim Öffnen (`BoardService.InspectBranchAsync`):
  - alle Commits liegen auch woanders → „Branch löschen“;
  - Commits nur hier, Inhalt aber im Standardbranch → „Branch löschen“ mit Hinweis auf den Squash-Merge;
  - Commits nur hier → „Trotzdem löschen“, mit Anzahl;
  - hier oder in einem Worktree ausgecheckt → nur der Grund, kein Knopf (git lehnt das ohnehin ab).
- **Im Tor** (`BoardService.DeleteBranchAsync`), unmittelbar vor git: noch auf dem Commit der Rückfrage (`Tip`), nirgends ausgecheckt (auch nicht als Branch eines laufenden Rebase in einem Worktree, den `worktree list` als detached zeigt), und keine Commits, die er verlöre und die die Rückfrage nicht nannte (der Remote-Branch wurde inzwischen gelöscht). Mehr Commits ohne Kopie allein sind kein Grund, wenn ihr Inhalt im Standardbranch ist: zwei Branches auf demselben per Squash gemergten Commit gehen beide (Code-Review WP-08). Sonst lehnt es ab und sagt warum (Regel `board.md`: zwischen Frage und Klick arbeitet eine Session weiter).
- **Restrisiko:** `branch -D` nimmt keinen alten Wert. Zwischen der Prüfung und git könnte ein Ref-Update eines anderen Werkzeugs liegen (Millisekunden); einen Commit auf einen Branch, den kein Worktree ausgecheckt hat, gibt es dort nicht. Hingenommen.
- **Veralteter Remote-Tracking-Branch:** Ist der Branch auf dem Server schon gelöscht, aber noch nicht gefetcht, zählt sein Remote-Tracking-Branch als Kopie der Commits („liegt auch woanders“); der nächste Fetch mit `--prune` nimmt diese Kopie weg. Das lässt sich nicht vermeiden; das Protokoll behält die Commit-ID.
- **Zurückholen:** Das Aktivitätsprotokoll nennt den Commit und den Befehl `git branch <name> <id>` (bzw. `git push <remote> <id>:refs/heads/<name>`), und die Logdatei unter `%APPDATA%\RepoBoard\logs` hält beides 14 Tage – das Aktivitätsprotokoll gilt nur bis zum Ende der Sitzung (Review 0.5.0, A10, Entscheidung des Nutzers). Der Commit bleibt vorhanden, bis `git gc` nicht mehr erreichbare Objekte aufräumt (`gc.pruneExpire`, Standard zwei Wochen); steht er im Reflog von HEAD (war der Branch einmal ausgecheckt), hält der ihn länger (`gc.reflogExpireUnreachable`, 30 Tage). Der Reflog des Branches selbst geht mit ihm. Ein Knopf „Wiederherstellen“ steht im Backlog.

### Aufräumen

- **Kandidaten** (`BoardService.FindBranchCleanupAsync`): lokale Branches mit gelöschtem Upstream, gemergt oder mit Inhalt im Standardbranch. Nicht: der lokale Branch des Standardbranches (`main`), ein Branch genau auf dessen Commit (gerade angelegt).
- **Vorangehakt** (`BranchCandidate.Ticked`): Upstream gelöscht und nichts verloren – wie bei den Worktrees nur, was auf dem Remote weg ist (WP-04). Ein gemergter Branch, dessen Upstream noch existiert, kann ein langlebiger sein (`develop`): gelistet, nicht angehakt.
- **Zweite Rückfrage** (`BranchCleanupDialog`, `BranchSelection.Losing`): sind Branches angehakt, die Commits verlieren, nennt eine zweite Ansicht sie mit Anzahl; erst „Trotzdem löschen“ löscht.
- **Über alle Repos** (`FindAllBranchCleanupAsync`): jedes Repo auf dem Board, das nicht fehlt; Repos mit demselben Git-Ordner (`rev-parse --git-common-dir` – ein verknüpfter Worktree, der vor WP-04 selbst aufs Board kam) nur einmal. Höchstens `MaxParallelReads` (acht) gleichzeitig (Review 0.5.0, D11); ein Repo, in dem git scheitert, fehlt in der Liste und steht im Log.
- Ohne `origin/HEAD` erkennt RepoBoard nichts als gemergt; der Dialog sagt das je Repo (wie bei den Worktrees).

### Remote-Branch löschen

- Eine Methode: `GitClient.DeleteRemoteBranchAsync`: `push --force-with-lease=refs/heads/<name>:<id> <remote> --delete refs/heads/<name>`, interaktiv (Anmeldung möglich), Netzwerk-Zeitlimit.
  - **Lease:** nur wenn der Branch auf dem Remote noch auf dem Commit steht, den die Rückfrage zeigte. Was ein anderer inzwischen gepusht hat, löscht RepoBoard nie ungesehen. Die Lease macht das Löschen strenger, nicht freier – kein `--force`.
  - Der volle Ref (`refs/heads/…`), damit nie ein gleichnamiger Tag gemeint ist.
  - Remote und Name über `GitClient.LocalNameOf` (längster Remote, wie beim Wechseln).
- **Rückfrage** (`BoardService.InspectRemoteBranchAsync`, `RemoteBranchCandidate`), gelesen beim Öffnen: der Commit, die Commits ohne andere Kopie (`rev-list … --not --exclude=<remote>/<name> --remotes --branches --tags`; `--exclude` gilt nur für das nächste `--remotes`) – git entfernt mit dem Remote-Branch auch den Remote-Tracking-Branch, sie sind dann auch lokal weg: dann „Trotzdem löschen“ wie beim lokalen Branch (Code-Review WP-08).
- **Im Tor** (`DeleteRemoteBranchAsync`): noch auf dem Commit der Rückfrage – ein Auto-Fetch kann bei offener Rückfrage fremde Commits geholt haben –, nicht mehr Commits ohne Kopie, nicht der Standardbranch. Die Lease nimmt denselben Commit.
- **Nie der Standardbranch des Remotes:** verglichen über den vollen Ref von `refs/remotes/<remote>/HEAD` (`--short` antwortete `remotes/origin/main`, sobald ein lokaler Branch `origin/main` heißt). Im Tor fragt RepoBoard außerdem immer den Server (`ls-remote --symref <remote> HEAD`): ein Remote aus `git remote add` hat kein lokales `HEAD`, und ein lokales kann veraltet sein – nach der Umbenennung von `master` in `main` auf dem Server nennt es weiter `origin/master` (Code-Review WP-08, zweiter Durchgang). Antwortet der Server nicht, löscht RepoBoard nichts.
- Rückfrage: der Branch verschwindet für alle; das Protokoll nennt Commit und Befehl zum erneuten Pushen.

### Worktree mit Branch entfernen

- `WorktreeCandidate.Branch`: der Branch, wie er nach dem Entfernen des Worktrees wäre (sein Auschecken dort zählt nicht).
- Das Häkchen „Branch … mitlöschen“ gibt es nur, wenn der Branch nichts verliert (`CanDeleteBranch`) – ein Branch mit eigenen Commits braucht die eigene Rückfrage in der Branchliste; der Dialog sagt dann „Branch … bleibt“. Vorangehakt, wenn Aufräumen ihn anhaken würde.
- Erst der Worktree (ADR 0010, unverändert), dann der Branch mit derselben Prüfung im Tor wie oben.

## Folgen

- Löschen eines Branches ist mit dem Protokoll umkehrbar, solange git den Commit nicht aufgeräumt hat.
- Je Branch drei bis vier git-Aufrufe beim Lesen (`rev-parse`, `rev-list`, `merge-base`), bei einem nicht gemergten dazu ein `merge-tree` je eigenem Commit; bei sehr vielen Branches dauert das Aufräumen über alle Repos spürbar. Messen, wenn es stört (Backlog).
- `merge-tree` kann einen Merge-Treiber aus der Konfiguration des Repos starten (`merge.<treiber>.driver`), wenn der Branch und der Standardbranch dieselbe Datei ändern – wie jeder Merge im Terminal. Repos auf dem Board sind vom Nutzer gewählt (ADR 0014).
