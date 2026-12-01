# ADR 0014: Ein Scan fragt, bevor git in seinen Funden läuft

- Status: akzeptiert (Entscheidung des Nutzers, 2026-11-22, Review 0.4.0, A9)
- Datum: 2026-11-22
- Paket: R1 (`docs/work-packages/r1-review-0.4.md`)

## Kontext

RepoBoard ruft git mit der Konfiguration des Repos auf (ADR 0002): `status` startet ein `core.fsmonitor`, Fetch und Push ein `core.sshCommand`, Auto-Pull den `post-merge`-Hook. Ein Repo hinzuzufügen heißt also, seiner Konfiguration zu vertrauen. Bis 0.4.0 fügte „Ordner scannen“ jeden Fund sofort hinzu und las gleich danach seinen Status – ein entpacktes Archiv mit `.git/config` und `core.fsmonitor = <Programm>` hätte beim Scan das Programm gestartet, ohne dass der Nutzer das Repo je gesehen hätte. Seit WP-04 reichte das weiter: ein verknüpfter Worktree im Ordner setzt sein Hauptrepo aufs Board, auch außerhalb des gescannten Ordners, und Worktree-Einträge aus `.git/worktrees/*/gitdir` wurden eigene Zeilen. Geklonte Repos sind nicht betroffen (`.git` lässt sich nicht einchecken).

## Entscheidung

- Der Scan startet kein git. `RepoScanner.Inspect` liest aus dem Git-Ordner (auch hinter einer `.git`-Datei und über `commondir`), was die Konfiguration ausführen würde: `core.fsmonitor` (außer `true`/`false`, git’s eigener Dienst), `core.hooksPath`, `core.sshCommand`, eigene Hooks in `hooks/` (nicht `*.sample`), `include`/`includeIf` (kann alles davon setzen). Dazu, ob das Repo eines Worktrees außerhalb des Ordners liegt.
- Ein Dialog listet die Funde, die noch nicht auf dem Board sind; je Fund die Hinweise. Angehakt ist zu Beginn nur ein Repo im Ordner, das nichts Eigenes ausführt; der Nutzer hakt die anderen bewusst an. Erst „Hinzufügen“ ruft git dort auf.
- Nachtrag (Code-Review R1, 2026-11-22): Die Prüfung ist eine Positivliste. Was sie nicht als harmlos kennt (Filter, Diff-Treiber, Credential-Helper, `ext::`-Remotes, LFS-Transfer-Agenten und -Erweiterungen, eine Remote- oder LFS-URL auf einer fremden Freigabe), heißt „weitere eigene Einstellungen“. Mitgelesen werden `config.worktree` und die Konfiguration der Submodule (`.git/modules/**`, alte Submodule über `.gitmodules`), denn `git status` startet in jedem Submodul ein eigenes git. Ein Git-Ordner auf einer fremden Freigabe (über eine `.git`-Datei, `commondir` oder einen `.git`-Link) wird erst gelesen, wenn der Nutzer angehakt hat; er bekommt einen eigenen Hinweis.
- Ein Worktree-Eintrag auf einer Freigabe (`\\host\…`) wird nur übernommen, wenn das Repo selbst auf einer Freigabe liegt: sonst schickte jeder Status eine Anmeldung an einen Host, den eine Datei im Repo genannt hat.
- Das README sagt es in einem Satz: ein Repo hinzuzufügen heißt, seiner Konfiguration zu vertrauen.

## Konsequenzen

- Ein Scan zeigt jetzt immer einen Dialog, wenn er etwas Neues findet; „nichts Neues“ steht wie bisher in der Aktivität.
- „Hinzufügen“ eines einzelnen Ordners fragt nicht: den hat der Nutzer selbst gewählt.
- Die Leseregeln für git’s Konfiguration sind bewusst einfach (Abschnitt und Schlüssel ohne Groß-/Kleinschreibung, `#`/`;` als Kommentar). Eine Datei, die git anders liest, kann einen Hinweis verfehlen. Deshalb gibt es auch den Hinweis auf eingebundene Konfiguration, und Unbekanntes zählt nie als harmlos.
- Mehr Repos sind zu Beginn nicht angehakt als mit einer Negativliste: jedes mit einer Einstellung, die die Liste nicht kennt.

## Nachtrag Review 0.5.0 (2026-11-30, Entscheidung des Nutzers)

- **Der Leser liest wie git oder gar nicht:** Zeilen nur an `\n`; eine Datei mit einzelnem `\r`, NUL, einer Fortsetzung (`\` am Zeilenende) oder einem offenen Anführungszeichen zählt als „andere Einstellungen“ – .NET las dort einen `[user]`-Abschnitt, git ein `core.fsmonitor` (A1, nachgestellt). Entscheidung: eigener vorsichtiger Leser, der Scan startet weiter kein git.
- `core.protectNTFS`/`protectHFS` sind nur mit `true` harmlos, und `GitRunner` setzt `core.protectNTFS=true` für jeden Aufruf (A2, nachgestellt: sonst schrieb ein Pull `.git./hooks/post-merge` und führte ihn aus).
- Freigaben auch als Gerätepfad (`\??\UNC\…`, `\?\`, `\.\`) und als `file:////host/…` (A12); `worktrees/*/gitdir`, `objects/info/alternates`, `core.excludesFile`/`attributesFile` und die Dateien unter `http` werden mitgeprüft (A13); ein `.git`, das auf den Git-Ordner eines fremden Repos außerhalb des Scan-Ordners zeigt, ist ein eigener Hinweis (A11).

## Nachtrag Review 1.3.0 (2026-12-01, Entscheidung des Nutzers)

- **git liest die Formate, nie im Repo:** Der eigene Leser las zum vierten Mal anders als git (A1 von 0.5.0, zweiter Kopf in einer Zeile, Teilstücke in Anführungszeichen – `excludesFile = "/"/host/share` ist für git `//host/share` –, ein NBSP nach `true`; A8, nachgestellt). Jetzt liest git die Konfigurationsdateien (`git config --file <f> --list --null --no-includes`) und den Index (`ls-files --stage -z` auf einer Kopie) – mit einem eigenen, leeren Git-Ordner von RepoBoard im Temp-Ordner (`ScanReader`), nie im gefundenen Repo: dessen Einstellungen und Hooks laufen nicht, und git sucht kein Repo um den Ordner. Eine Datei, die git ablehnt, und ein Index, den es nicht lesen kann (geteilt, sparse), zählen als „andere Einstellungen“. Aus „der Scan startet kein git“ wird „der Scan startet git nie im Repo“.
- **Submodule über den Index:** `git status` geht in jeden Gitlink des Index, mit oder ohne Eintrag in `.gitmodules` – ein verschachteltes Repo dort startete sein `core.fsmonitor` (A2, nachgestellt). Gelesen werden beide.
- **Positivliste je Schlüssel auch für `http`, `fetch`, `gc`, `maintenance`:** ein `http.proxy` mit `sslVerify = false` brachte das Token aus dem Credential Manager zum Betreiber des Proxys (A1, nachgestellt); `fetch.bundleURI` holt, woher es will; `gc.recentObjectsHook` startet ein Programm. Eine eigene CA in der Repo-Konfiguration (`http.sslCAInfo`) ist nicht harmlos.
- Eine C-gequotete Zeile in `alternates` wird wie von git aufgelöst (`\057` ist `/`, A9); ein `.git`, das auf den Git-Ordner eines anderen Repos zeigt, ist auch im Scan-Ordner ein eigener Hinweis (A10 – das Szenario von A11 selbst).
- Code-Review R3: Positivliste je Schlüssel jetzt auch für `gc` (`repackFilterTo` schreibt, wohin es nennt), `push`, `index`, `checkout`, `extensions`, `user`. Ganz harmlos bleiben – Schlüssel für Schlüssel durchgesehen – `gui`, `pull`, `init`, `difftool`, `mergetool` (RepoBoard ruft diese Befehle nie) und `color`, `advice`, `status`, `log`, `pack`, `rerere`, `receive` (kein Schlüssel startet ein Programm oder nennt einen Pfad oder Host). Der Index wird mit `core.fsmonitor=false` gelesen und vorher auf einen Link zu einer Freigabe geprüft.
