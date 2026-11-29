# ADR 0017: Branches löschen und aufräumen

- Status: teilweise entschieden. **Entscheidungen des Nutzers (2026-11-29, WP-08)** – er hat den Plan mit diesen Antworten freigegeben („Ja, umsetzen“):
  - Lokale Branches löschen, Remote-Branches löschen, Aufräumen mit Liste und Häkchen.
  - Aufräumen je Repo **und über alle Repos** auf einmal.
  - Branches mit gelöschtem Upstream, die nicht gemergt sind (typisch nach einem Squash-Merge, wenn der Inhalt nicht erkannt wird): `-D` **mit eigener Rückfrage** – nicht vorangehakt, zweite Bestätigung mit Anzahl der Commits, Commit-ID im Aktivitätsprotokoll.
  - Beim Entfernen eines Worktrees seinen Branch mitlöschen können (Häkchen), wenn er gemergt ist.
  - Das ist die dritte Ausnahme zu `CLAUDE.md` §2 nach ADR 0015 und ADR 0016.

  **Vorschlag (nicht bestätigt):** die Einzelheiten unten.
- Datum: 2026-11-29

## Kontext

`CLAUDE.md` §2 verbietet `branch -D` und alles andere, was ungesicherte Arbeit verwerfen kann. Nach jedem gemergten Pull Request bleibt der lokale Branch stehen; sein Upstream ist „gone“. Bei Squash-Merges (GitHub) ist der Branch nach Git-Abstammung nie gemergt: `branch -d` lehnt ihn ab. Wer aufräumen wollte, musste ins Terminal und dort `-D` tippen – ohne zu sehen, ob dabei Commits verloren gehen.

## Entscheidung

### Was „verliert nichts“ heißt

- **Commits nur auf diesem Branch** (`GitClient.CountOnlyOnAsync`): `rev-list --count refs/heads/<name> --not --exclude=<name> --branches --remotes --tags`. Ein Branch-Name enthält keines von `*?[` (`check-ref-format`), `--exclude` nimmt ihn also wörtlich. 0 heißt: jeder Commit liegt auch auf einem anderen Ref, Löschen entfernt nur den Namen.
- **Gemergt** (`BranchMerge.Merged`): `merge-base --is-ancestor <tip> <origin/HEAD>`.
- **Inhalt schon drin** (`BranchMerge.ContentMerged`, `GitClient.IsContentInAsync`): `merge-tree --write-tree --no-messages <origin/HEAD> <tip>` (git ≥ 2.38) ergibt den Baum des Standardbranches – ein Merge änderte nichts. Das erkennt Squash-Merges, auch mehrerer Commits. Exit 1 (Konflikt) heißt „nein“, ein Fehler (älteres git) „weiß nicht“ (wie nicht gemergt). `merge-tree` schreibt nur Objekte, keinen Index und keinen Worktree.
- **Verliert Commits** (`BranchCandidate.LosesCommits`): Commits nur auf diesem Branch **und** Inhalt nicht im Standardbranch. Nur dann gibt es die eigene Rückfrage mit „Trotzdem löschen“.

Warum `branch -D` statt `-d`: `-d` misst „gemergt“ am Upstream des Branches oder sonst an HEAD. Ein Branch, dessen Upstream gelöscht ist und den nur `origin/main` enthält, fällt durch, sobald HEAD ein anderer Feature-Branch ist; ein Squash-Merge fällt immer durch. RepoBoard prüft selbst (oben) und löscht dann mit `-D` – die Prüfung von git ersetzt die eigene, sie ergänzt sie nicht.

### Lokalen Branch löschen

- Eine Methode: `GitClient.DeleteBranchAsync` (`branch -D -- <name>`), der Name vorher über `IsBranchNameAsync`.
- **Rückfrage** (`RepoDetailsPanel`, `BranchTools.DeleteQuestion`), gelesen beim Öffnen (`BoardService.InspectBranchAsync`):
  - alle Commits liegen auch woanders → „Branch löschen“;
  - Commits nur hier, Inhalt aber im Standardbranch → „Branch löschen“ mit Hinweis auf den Squash-Merge;
  - Commits nur hier → „Trotzdem löschen“, mit Anzahl;
  - hier oder in einem Worktree ausgecheckt → nur der Grund, kein Knopf (git lehnt das ohnehin ab).
- **Im Tor** (`BoardService.DeleteBranchAsync`), unmittelbar vor git: noch auf dem Commit der Rückfrage (`Tip`), nirgends ausgecheckt, nicht mehr Commits nur hier als die Rückfrage nannte, und nicht neu „verliert Commits“ (der Remote-Branch wurde inzwischen gelöscht). Sonst lehnt es ab und sagt warum (Regel `board.md`: zwischen Frage und Klick arbeitet eine Session weiter).
- **Zurückholen:** Das Aktivitätsprotokoll nennt den Commit und den Befehl `git branch <name> <id>`. Der Commit bleibt vorhanden, bis `git gc` nicht mehr erreichbare Objekte aufräumt (`gc.pruneExpire`, Standard zwei Wochen); steht er im Reflog von HEAD (war der Branch einmal ausgecheckt), hält der ihn länger (`gc.reflogExpireUnreachable`, 30 Tage). Der Reflog des Branches selbst geht mit ihm. Ein Knopf „Wiederherstellen“ steht im Backlog.

### Aufräumen

- **Kandidaten** (`BoardService.FindBranchCleanupAsync`): lokale Branches mit gelöschtem Upstream, gemergt oder mit Inhalt im Standardbranch. Nicht: der lokale Branch des Standardbranches (`main`), ein Branch genau auf dessen Commit (gerade angelegt).
- **Vorangehakt** (`BranchCandidate.Ticked`): Upstream gelöscht und nichts verloren – wie bei den Worktrees nur, was auf dem Remote weg ist (WP-04). Ein gemergter Branch, dessen Upstream noch existiert, kann ein langlebiger sein (`develop`): gelistet, nicht angehakt.
- **Zweite Rückfrage** (`BranchCleanupDialog`, `BranchSelection.Losing`): sind Branches angehakt, die Commits verlieren, nennt eine zweite Ansicht sie mit Anzahl; erst „Trotzdem löschen“ löscht.
- **Über alle Repos** (`FindAllBranchCleanupAsync`): jedes Repo auf dem Board, das nicht fehlt; Repos mit demselben Git-Ordner (`rev-parse --git-common-dir` – ein verknüpfter Worktree, der vor WP-04 selbst aufs Board kam) nur einmal. Höchstens vier gleichzeitig; ein Repo, in dem git scheitert, fehlt in der Liste und steht im Log.
- Ohne `origin/HEAD` erkennt RepoBoard nichts als gemergt; der Dialog sagt das je Repo (wie bei den Worktrees).

### Remote-Branch löschen

- Eine Methode: `GitClient.DeleteRemoteBranchAsync`: `push --force-with-lease=refs/heads/<name>:<id> <remote> --delete refs/heads/<name>`, interaktiv (Anmeldung möglich), Netzwerk-Zeitlimit.
  - **Lease:** nur wenn der Branch auf dem Remote noch auf dem Commit steht, den der letzte Fetch sah. Was ein anderer inzwischen gepusht hat, löscht RepoBoard nie ungesehen. Die Lease macht das Löschen strenger, nicht freier – kein `--force`.
  - Der volle Ref (`refs/heads/…`), damit nie ein gleichnamiger Tag gemeint ist.
  - Remote und Name über `GitClient.LocalNameOf` (längster Remote, wie beim Wechseln).
- Nie der Standardbranch des Remotes (`refs/remotes/<remote>/HEAD`).
- Rückfrage: der Branch verschwindet für alle; das Protokoll nennt Commit und Befehl zum erneuten Pushen.

### Worktree mit Branch entfernen

- `WorktreeCandidate.Branch`: der Branch, wie er nach dem Entfernen des Worktrees wäre (sein Auschecken dort zählt nicht).
- Das Häkchen „Branch … mitlöschen“ gibt es nur, wenn der Branch nichts verliert (`CanDeleteBranch`) – ein Branch mit eigenen Commits braucht die eigene Rückfrage in der Branchliste; der Dialog sagt dann „Branch … bleibt“. Vorangehakt, wenn Aufräumen ihn anhaken würde.
- Erst der Worktree (ADR 0010, unverändert), dann der Branch mit derselben Prüfung im Tor wie oben.

## Folgen

- Löschen eines Branches ist mit dem Protokoll umkehrbar, solange git den Commit nicht aufgeräumt hat.
- Je Branch drei bis vier git-Aufrufe beim Lesen (`rev-parse`, `rev-list`, `merge-base`, ggf. `merge-tree`); bei sehr vielen Branches dauert das Aufräumen über alle Repos spürbar. Messen, wenn es stört (Backlog).
- `merge-tree` kann einen Merge-Treiber aus der Konfiguration des Repos starten (`merge.<treiber>.driver`), wenn der Branch und der Standardbranch dieselbe Datei ändern – wie jeder Merge im Terminal. Repos auf dem Board sind vom Nutzer gewählt (ADR 0014).
