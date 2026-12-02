---
paths:
  - "tests/RepoBoard.Core.Tests/Git/**"
  - "tests/RepoBoard.Core.Tests/Board/**"
  - "tests/RepoBoard.Core.Tests/Sync/**"
  - "tests/RepoBoard.Core.Tests/Watch/**"
  - "tests/RepoBoard.Core.Tests/Repos/**"
  - "tests/Shared/GitSandbox.cs"
---

# Git-Tests

Aus `git.md` abgetrennt (Review 0.5.0, D3): die Tests von Board, Sync und Watch laden so nicht mehr alle Befehlsfallen.
- Git-Tests laufen gegen echte Repos in `GitSandbox` (Bare-Remote, `Mine`, `Theirs`) – die globale und System-Konfiguration der Maschine ist per Umgebung abgeschaltet (Signieren, Hooks, Standard-Branch des Entwicklers), Identität fest, git-Variablen eines Elternprozesses entfernt. Neue Git-Tests nutzen sie, nie ein eigenes `git init` mit der Konfiguration der Maschine. Ein Board für Tests: `Boards.New(folder, time)`.
- Ohne git überspringen sie, in der CI (`CI=true`) scheitern sie.
- Die CI hat ein neueres git als die Maschine (2026-11: 2.56 gegenüber 2.41/2.43): seit 2.48 legt `fetch` `refs/remotes/<remote>/HEAD` selbst an. Ein Test, der ein Remote ohne `HEAD` braucht, nimmt es nach dem Fetch weg (`remote set-head <remote> --delete`; CI WP-08).
- Zwei Commits mit gleichem Baum, Eltern, Nachricht und Zeit in derselben Sekunde sind derselbe Commit: ein Cherry-Pick auf den eigenen Elternteil ergibt im Test denselben Hash. Vorher den Branch weiterlaufen lassen (WP-09).
- In Literalen von Tests `\u001f` statt `\x1f` schreiben: C# liest `\x` mit bis zu vier Hex-Ziffern, `"\x1f2 hours"` ist U+01F2 (im Spike passiert).
- Was git ohne die Prüfung des Boards täte, vor dem Test nachstellen: git verweigert manches selbst (gestagt, Merge-Commit ohne `-m`); ein Test, der nur „irgendein Fehler“ erwartet, bleibt dann ohne die Prüfung grün. Den erwarteten Text des Boards prüfen (Review 0.4.0, C4).
- Ein Test, der das Zusammenspiel mit Toren prüft, hält das Tor selbst, wo die App es hält: `git worktree remove` scheiterte sonst ab und zu mit „Permission denied“, weil ein Status, den der Wächter gestartet hatte, den Ordner hielt (Review 0.5.0, C1).
- Gemeinsamer Aufbau für Historie und Pick-Tests: `BoardGitTest`; große Klassen teilen, xUnit führt die Tests einer Klasse nacheinander aus (Review 0.5.0, C12).
