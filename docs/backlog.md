# Backlog

Ideen und Themen, die nicht zum aktuellen Paket gehören – nach Bereich. Geplante Pakete: `docs/roadmap.md`. Neue Einträge in den passenden Bereich, erledigte entfernen; was ein Paket offen ließ, steht hier als „Fortsetzung von WP-NN“.

## Bekannte Lücken

- Icon `Terminal` (Lucide `square-terminal`) ist nicht aus FerretSharp kopiert, sondern ohne Paket geschrieben – gegen `lucide-static` 1.55.0 prüfen (`wwwroot/lib/lucide/README.md`).
- Programmsymbol (WP-02, `tools/icon/New-AppIcon.ps1`) ist ein schlichter Entwurf – WP-10 hat es nicht überarbeitet; es steht jetzt auch in `Setup.exe` und im Startmenü.
- Kopfzeile: seit WP-11 passt sie bei 1440 px auf Deutsch knapp in eine Zeile (Scannen in den Einstellungen, „Alle fetchen“ als Symbol, Entscheidung des Nutzers); seit WP-28 ist das Intervall in den Einstellungen – wie viel Platz das schafft, ist nicht nachgemessen. Der Update-Knopf (WP-10) oder „Auto-Sync pausiert“ schoben die Knöpfe rechts in eine zweite Zeile.
- Installer und Updates unsigniert (WP-10, ADR 0007): SmartScreen warnt; Signieren wie in FerretSharp (Kosten, SignPath) im Blick behalten.
- Einstellungsseite (WP-28): nicht mit echter Maus geprüft (auf dem Testrechner filterte ein Treiber eingeschleuste Klicks), „Ordner scannen“ über der Seite (nativer Dialog) nicht geprüft; ebenso die Hintergrundfarbe der WebView nach einem Wechsel des Farbschemas (das leere Bild beim Zeigen aus dem Infobereich).
- Ein Repo-Pfad mit NUL-Zeichen in `config.json` lässt `ConfigStore.Normalize` werfen (`Path.GetFullPath`): der Start endet mit Meldung, statt den Eintrag zu verwerfen (Code-Review WP-28, vorher schon da). Solche Einträge beim Lesen auslassen, mit Test.
- Schwärzen in git-Meldungen (`GitSecrets`, vor v0.1.0) erkennt Tokens ohne festes Präfix nur in einer URL: ein Azure-DevOps-PAT oder ein anderes Geheimnis, das ein Server frei in eine `remote:`-Zeile schreibt, bliebe sichtbar. Weitere Muster ergänzen, wenn eines auftaucht.
- Repos ohne Dateiwächter (Netzlaufwerk, inotify-Grenze, Fehler) liest der Takt weiter alle 20 s (ADR 0011): bei sehr vielen solchen Repos messen.
- Aus FerretSharp noch nicht übernommen: `UiHangWatch` (UI-Hänger mit Stacks) und `WebViewCrashGuard` (abgestürzter Renderer lädt die Seite neu). Der Größenfehler der Aufnahme („Bild eine Größe hinterher“, `WebViewSizeWatch`) ist mit ADR 0020 weg (WP-26).
- Beim Zeigen aus dem Infobereich ist ein Bild leer (Themenfarbe, etwa 6–14 ms; WebView2 setzt die Seite beim Verstecken auf `hidden`, WP-26, ADR 0020; vom Nutzer hingenommen, 2026-12-01). Idee, falls es doch stört (Vorschlag, nicht bestätigt): das Fenster beim Zeigen erst nach dem ersten Bild der Seite aufdecken (DWM-Cloaking) – greift in Infobereich und Alt+Tab ein, vorher prüfen.
- `App.OnExit` wartet ohne Zeitlimit darauf, dass der Host stoppt (`GetAwaiter().GetResult()`); FerretSharp wartet höchstens 8 s. Hängt ein Dienst beim Entsorgen, endet der Prozess nie (Code-Review ADR 0019, vorher schon da).
- Ein Push ohne Remote `origin` (anderer Name) setzt keinen Upstream – Remote wählen lassen.
- Push-Knopf aus, obwohl ein Push etwas schickte (Code-Review `fix/group-heads-and-push`): ein Fork nur über `remote.origin.pushurl` (Upstream und Push-Ziel heißen beide `origin`, `PushesElsewhere` vergleicht die Namen) und `push.followTags` mit neuem Tag auf einem gepushten Commit. Wenn es auftritt: das Ziel per `ls-remote` vergleichen oder Push dort anlassen.

## Gruppen (Fortsetzung von WP-11)

- Menü der Repo-Zeile (WP-27) um weitere Einträge erweitern wie FerretSharps Verbindungsmenü (Ordner, Terminal, Editor, Entfernen als Leiste) – die Zeile würde schmaler. Vorschlag (nicht bestätigt).
- Menü auch für Worktree-Zeilen (heute keins; ein Rechtsklick zeigt das Menü der WebView).
- Beim Hinzufügen und Scannen gleich eine Gruppe wählen.
- „Alles aktualisieren“ auch für Worktrees – vom Nutzer erst einmal nicht gewollt (2026-11-30, ADR 0018): ein Fast-Forward änderte Dateien unter einer laufenden Session.
- Auto-Pull überspringt eine lokale Änderung im Weg wie „Alles aktualisieren“: `PullCheck.LocalChangeInTheWay` mit `Paths.Comparison` gibt es seit WP-11 – heute bricht git ab und meldet es als Fehler (ADR 0003; zusammengelegt mit A2 von Review 0.4.0, Review 1.3.0, D5).
- Regeln je Gruppe (Intervall, Branches für Auto-Pull) mit WP-12.

## Worktrees (Fortsetzung von WP-04)

- Worktree anlegen (Branch wählen oder neu, Ordner vorschlagen, z. B. neben dem Repo).
- Auto-Pull je Worktree (Fast-Forward seines Branches nach dem Auto-Fetch des Repos); ein neues Feld in `config.json`, ohne neue Version (wie `color`, ADR 0018) – vom Nutzer erst einmal nicht gewollt (2026-11-21).
- Status je Worktree: seit WP-03 nur bei Änderungen und alle 2 min als Rückfall; bei Repos mit sehr vielen Worktrees noch messen (Prozessstarts beim Start und bei „Status neu lesen“).
- Ein verknüpfter Worktree, der schon vor WP-04 selbst auf dem Board stand, erscheint doppelt (oben und unter seinem Repo); ihn entfernen oder automatisch übernehmen?
- Worktrees aller Repos auf einmal aufräumen (wie „Branches aufräumen“ über alle Repos seit WP-08).
- Push auf einem Branch mit gelöschtem Upstream (`HasUpstream`, also ohne `-u`) legt den gelöschten Remote-Branch wieder an – seit „Upstream gelöscht“ sichtbar (vorher schon da, Review WP-04).
- Lokale Commits eines Branches mit gelöschtem Upstream zählen nicht als „Voraus“ (Chip, Tray; vorher schon da, Review WP-04).

## Branches (Fortsetzung von WP-08)

- „Wiederherstellen“ als Knopf an der Zeile des Aktivitätsprotokolls (heute steht dort der Befehl `git branch <name> <id>`).
- Beim Löschen eines lokalen Branches auch seinen Remote-Branch löschen (Häkchen in der Rückfrage).
- Remote-Branches aufräumen: die Remote-Branches, die im Standardbranch stecken, als Liste mit Häkchen (heute nur einzeln per Klick).
- Aufräumen über alle Repos liest je Branch drei bis vier git-Aufrufe: bei Repos mit sehr vielen Branches messen.

## Diff (Fortsetzung von WP-05)

- Side-by-Side als zweite Ansicht neben inline (der Nutzer wollte erst nur inline, 2026-11-21); Auswahl merken.
- Zeilennummern beim seitlichen Scrollen stehen lassen (`position: sticky` links); heute scrollen sie mit.
- Syntax-Highlighting (ADR 0008: bewusst ohne Monaco) – z. B. ein kleiner Tokenizer je Sprache oder doch eine Bibliothek, dann per ADR.
- Kodierungen außer UTF-8 (Windows-1252, UTF-16): `GitRunner` liest UTF-8, solche Dateien erscheinen mit Ersatzzeichen.
- Diff im externen Werkzeug öffnen (`git difftool`, VS Code `--diff`).
- Mit Tastatur durch die Dateiliste (↑/↓ wechselt den Diff).
- Hunks und Zeilen stagen (Fortsetzung von WP-25): Zeilen per Ziehen am Rand wählen; mit der Tastatur (↑/↓, Leertaste, „s“ für stagen); Auswahl über mehrere Hunks auf einmal (heute ein Hunk je Patch).
- Teile eines Hunks stagen, dessen letzte Zeile keinen Zeilenumbruch hat und mit anderen Zeilen getauscht wird: manche Auswahl lehnt RepoBoard ab („mit den Zeilen daneben auswählen“, ADR 0012) – `git add -p` kann hier mehr.
- Größengrenze bei gelöschten Dateien (Review WP-05, Punkt 11): gemessen wird die Datei im Worktree – eine gelöschte große Datei hat keine, git liest ihren Diff bei offenem Diff alle 20 s ganz ein (geparst wird höchstens bis 5 000 Zeilen, nicht auf dem UI-Thread). Abhilfe: Größe aus Index bzw. HEAD (`git cat-file -s :<pfad>` / `HEAD:<pfad>`).

## Historie (Fortsetzung von WP-09)

- Amend eines gepushten Commits mit `push --force-with-lease` – eigene Rückfrage, ADR (Ausnahme zu `CLAUDE.md` §2).
- Revert und Cherry-Pick von Merge-Commits (`-m 1`), mehrere Commits auf einmal.
- Konflikt vorher erkennen (`git merge-tree --write-tree`, wie WP-17) statt erst beim Revert/Cherry-Pick.
- `git log --topo-order` geht ohne Commit-Graph-Datei die ganze Historie durch, mit jedem Status bei offener Zeile: bei sehr großen Repos messen; ggf. nur neu lesen, wenn sich HEAD oder Refs geändert haben.
- Graph: Spuren nach links rücken lassen (wie `git log --graph`), mehr als acht Spuren (seitlich scrollen), Spuren je Branch einfärben statt je Spalte.
- Umschalten auf den zweiten Elternteil eines Merge-Commits (Dateien und Diff gegen `^2` statt `^1`) – in der Detailansicht nicht in WP-29 (Entscheidung des Nutzers, 2026-12-02).
- Commit-Details: Tastatur (↑/↓ durch die Historie; in WP-29 bewusst nicht dabei, nur ↑/↓ durch die Dateien), Commit-ID kopieren, „im Terminal zeigen“, Suche in der Historie (mit WP-16).
- „Alle Branches“ je Repo merken (ein neues Feld in `config.json`, ohne neue Version – wie `color`, ADR 0018).
- Commit, Amend, Revert und Cherry-Pick laufen mit 30 s Zeitlimit (`Local`): wartet eine gpg-Passphrase (pinentry) oder ein langer `pre-commit`-Hook länger, bricht `GitRunner` git mitten im Schreiben ab – für Befehle, die signieren oder Hooks starten, ein längeres Limit (Review WP-09, vorher schon da; der Fast-Forward läuft seit Review 0.4.0 mit 3 min).

## Merge, Rebase und Konflikte (Fortsetzung von WP-07)

- Konfliktdatei im Mergetool öffnen (`git mergetool -- <pfad>`): wartet, bis das Werkzeug zu ist, und nimmt ohne `merge.tool` vimdiff (hängt ohne Konsole) – nur bei gesetztem `merge.tool` und dann in einem Terminalfenster? Der Befehlstext müsste aus `GitClient` kommen (ADR 0002). Nicht in WP-07 (Entscheidung des Nutzers, 2026-11-28).
- „Unsere/ihre Version nehmen“ (`checkout --ours/--theirs -- <pfad>`): überschreibt eine teilweise gelöste Datei im Worktree – eigene Methode, Rückfrage, ADR (`CLAUDE.md` §2). Nicht in WP-07.
- Nachricht beim Fortsetzen bearbeiten (heute die von git vorbereitete, `GIT_EDITOR=:`); auch die Nachricht eines selbst gestarteten Merges.
- Diff einer Konfliktdatei (combined diff, `git diff` auf dem unmerged Pfad) statt nur des Hinweises; in der Detailansicht (WP-29) ours/theirs nebeneinander. Nicht in WP-29 (Entscheidung des Nutzers, 2026-12-02).
- Detailansicht (WP-29): Knöpfe „vorige/nächste Datei“ im Diff-Kopf (heute nur ↑/↓ in der Liste); zwei Repos nebeneinander bräuchten ein zweites Fenster (ADR 0021).
- Interaktiver Rebase (Commits umsortieren, squashen, umbenennen).
- Merge/Rebase in mehreren Repos auf einmal (mit WP-15).
- „Mergen“ und „Rebasen“ erscheinen nur beim Überfahren eines Branches; immer sichtbar oder in ein Menü? (Vorschlag, nicht bestätigt.)
- Ein laufendes `git am` (`rebase-apply/applying`) erscheint als „Rebase“; „Fortsetzen“, „Überspringen“ und „Abbrechen“ führen `rebase --…` aus, das git verweigert – kein Schaden, aber Knöpfe ohne Wirkung. Erkennen und die Knöpfe sperren (Review WP-07, Nutzer: Backlog, 2026-11-28).
- `CommitAsync` prüft im Tor nicht auf eine laufende Operation, nur die UI sperrt die Commit-Box: ein Commit über einen veralteten Status mitten im Rebase legt einen Commit zu viel an (Review WP-07, vorher schon da).
- Ein Rebase eines Branches, dessen Commits schon auf einem *anderen* Remote-Branch liegen (jemand hat darauf aufgebaut), ist ebenfalls gesperrt – genauer wäre nur der eigene Upstream.

## Verwerfen und Stash (Fortsetzung von WP-06)

- Auto-Stash um den Auto-Pull je Repo (stash → Fast-Forward → pop; bei Konflikt beim pop bleibt der Eintrag, Meldung). Nicht in WP-06 (Entscheidung des Nutzers, 2026-11-28): er ändert den Worktree im Hintergrund, und einen Konflikt beim pop sieht niemand.
- Nur einen Teil einer Datei verwerfen (Hunk, Zeilen) aus der Diff-Ansicht, wie das Stagen (ADR 0012) – mit Sicherung.
- Stash mit `--index` anwenden (auch den gestagten Stand zurückholen); heute wird alles zu nicht gestagten Änderungen, wie gits Standard.
- Eine gestagte und weiter geänderte Datei, verworfen und wieder angewendet, kann einen Konflikt geben (git wendet gegen HEAD an, ADR 0016). Eine Rücknahme gegen den Index wäre sauberer – eigener Weg nötig.
- Stash-Eintrag als Branch auschecken (`stash branch`), den Diff eines Eintrags zeigen (heute nur seine Dateien).

## Dateiwächter (Fortsetzung von WP-03)

- Nach dem Entfernen eines Worktrees warnt das Log einmal „Cannot watch <worktree> … Zugriff verweigert“: der Wächter-Abgleich greift nach dem Ordner, während Windows ihn noch löscht (E2E WP-08; der Weg des Entfernens ist der von WP-04, vermutlich schon vorher so). Fehlende Ordner beim Abgleich still übergehen.
- Die Ordner, deren Änderungen nichts auslösen (`bin`, `obj`, `node_modules`, `.vs`, `.idea`, `TestResults`), sind fest: stattdessen die ignorierten Pfade von git fragen (`check-ignore --stdin`) oder die Liste einstellbar machen.
- Ein Repo mit eigenem Git-Ordner außerhalb (Submodul, `--separate-git-dir`) wird nur beobachtet, wenn auch dieser Ordner eine Wurzel ist – gelöst über `WatchMap.Roots`, aber nicht end-to-end geprüft.
- Ein erfolgreicher Status löscht einen Status-Fehler in der Zeile nicht; er steht bis zum Ausblenden oder zur nächsten erfolgreichen Operation (vorher schon da, Review WP-03). Bei Erfolg löschen?
- Unter Linux löst `git worktree lock` (nur `worktrees/<n>/locked` entsteht) kein Lesen des Repos aus, unter Windows schon (Review WP-03, ohne Belang für Windows).
- Wächter, die nicht starten oder scheitern, stehen nur im Log; im Board sieht man nicht, welches Repo nur mit dem Takt gelesen wird.

## Infobereich und Benachrichtigungen (Fortsetzung von WP-02)

- Klick auf eine Benachrichtigung im Benachrichtigungscenter tut nichts: Balloon-Tips melden Klicks nur als Popup. Abhilfe: echte Toasts (`Windows.UI.Notifications` bzw. Windows App SDK) mit eigener AUMID und COM-Aktivierung – dann auch Knöpfe in der Meldung („Öffnen“, „Pullen“).
- Symbol im Infobereich mit Zustand (pausiert grau, Problem mit Punkt), wie der Tooltip.
- Autostart verweist auf das Programm, das ihn eingeschaltet hat: nach einem Verschieben oder einem Build aus einem anderen Ordner bleibt der alte Pfad, bis man ihn neu einschaltet. Mit WP-10 (Installer, fester Pfad) erledigt sich das meist.
- „Neue Commits“ bei Auto-Fetch ohne Auto-Pull als vierte Stufe der Benachrichtigungen?

## Aus Review 0.4.0 (Entscheidungen des Nutzers, 2026-11-22)

- Die Repo-Zeile per Tastatur öffnen (`tabindex=0`, `role=button`, `aria-expanded`, Enter/Leertaste) (A30).
- Größe, Position und Maximiert des Fensters merken (`AppSettings`); heute nur auf die Arbeitsfläche begrenzt (A37) – und zwar auf die des Hauptbildschirms: `CenterScreen` stellt das Fenster auf den Bildschirm mit der Maus, und `MinWidth`/`MinHeight` schlagen die Begrenzung (Review 0.5.0, A22, Verdacht; nicht nachgestellt, ein zweiter Bildschirm fehlte). Dabei die Arbeitsfläche des eigenen Monitors nehmen (`MonitorFromWindow`).
- Paket-Patches mit FerretSharp zusammen heben: `Microsoft.AspNetCore.Components.Web` und `Components.WebView` (zusammen, `Directory.Packages.props`), `Extensions.Hosting` und `Hosting.Abstractions` 10.0.15, `TimeProvider.Testing` 10.11.1; den Fork `Scarlet.AspNetCore.Components.WebView.Wpf` (1.3.0 verfügbar) nur mit seinen Release-Notizen und der Prüfliste aus `wp-26-hwnd-webview.md` (B13; Stand nach WP-26: Review 1.3.0, D6).
- `RepoState.LastFetch`/`LastAutoSync` sind `DateTimeOffset?` ohne Schutz zwischen Threads (A16, Verdacht, nicht nachgestellt): bei einem gerissenen Lesen wie `StatusReadAt` als `long` speichern.
- Nach einem erfolgreichen Auto-Fetch steht die Fehlerzeile eines Auto-Pulls, der gleich wieder scheitert, kurz nicht da (A2, Flackern; gemeldet wird nur einmal).
- Ein Test, der die UI-Assembly gegen WPF-Referenzen prüft wie `ArchitectureTests.Core_does_not_reference_ui_assemblies` den Core (C9; der Linux-Build fängt es heute schon).
- Ein vorgefertigtes Sandbox-Template, das jeder Git-Test kopiert, statt init/clone/commit/push neu (C14, nicht gemessen).

## Aus Review 0.5.0 (nicht in R2)

- Stash-Liste und Tore: die Liste gehört der Familie, die Tore gelten je Worktree – ein Pop in einem Worktree und gleichzeitig Verwerfen/Stash im Hauptrepo könnten den falschen Eintrag treffen (A18, Verdacht, Fenster ~100 ms, nicht nachgestellt). Abhilfe: Stash-schreibende Operationen über eine Familiensperre wie `FamilyNetwork`.
- Merge im Worktree und Wechsel auf einen Remote-Branch: die Prüfung auf ignorierte Dateien liest den Commit, git bekommt den Namen (für die Nachricht „Merge branch 'x'“ bzw. den Upstream); ein Fetch der Familie dazwischen bewegt ihn (A19, Code-Review R2 Befund 6; schmal, der Rebase nimmt seit R2 die geprüfte ID). Abhilfe: nach dem Merge `MERGE_HEAD`/`HEAD^2` gegen den geprüften Commit vergleichen; beim Wechsel `switch -c <lokal> <id>` und den Upstream danach setzen.
- Ein Worktree, der vor WP-04 als eigenes Repo aufs Board kam, hat eine eigene `FamilyNetwork` und eigenes Auto-Sync – paralleler Fetch auf dieselben Remote-Refs (A20, Verdacht). Abhilfe: beim Laden zum Hauptrepo umziehen oder die Familie über das gemeinsame Git-Verzeichnis bilden; passt zum Worktree-Punkt „erscheint doppelt“ oben.
- `ShellRecycleBin`: kein Test (er legte eine echte Datei in den Papierkorb des Nutzers), `SHFileOperation` kann keine Pfade über `MAX_PATH` und meldet `DE_*`-Codes als „0x…“ (A24, Verdacht; die Datei bleibt, nichts geht verloren). Abhilfe: `IFileOperation`, Codes übersetzen, Test in einem neuen Testprojekt für den Host (nur Windows; `RepoBoard.App.Tests` ging mit ADR 0020) mit `Marshal.SizeOf == 56`.
- Nach dem Schließen eines Dialogs geht der Fokus auf die Seite, nicht zurück zum Auslöser (A25 b); ebenso nach Esc aus einem Rechtsklick-Menü (`MenuButton` gibt ihn zurück). Mit `dom.js` (seit WP-11) machbar: `document.activeElement` beim Öffnen merken (Review 1.3.0, D14).
- `git worktree remove` des Nutzers im Terminal kann scheitern, während RepoBoard im Worktree gerade einen Status liest (ein Prozess hält seinen Arbeitsordner; Verdacht aus C1, im Test über das Tor gelöst).
- Kleine Duplikate (Review 0.5.0, B4, B7, B11): der Vorspann im Tor (Status, Git-Ordner, laufende Operation) siebenmal, kurze Commit-ID und Plural „Commits“ mehrfach, wiederholte Muster in `GitClient` (NUL-Liste, Lesen in Teilen, `rev-list --count`).
- „In VS Code“ startet `cmd /c code` ohne eigenen Arbeitsordner: cmd sucht `code.cmd` zuerst im Arbeitsordner von RepoBoard – aus einem Repo-Ordner gestartet liefe ein `code.cmd` aus dem Repo (Code-Review R2, vorher schon da). Abhilfe: `WorkingDirectory` auf einen festen Ordner oder `NoDefaultCurrentDirectoryInExePath=1`.
- Auto-Pull: zwischen Fetch und Fast-Forward wartet `RunLockedAsync(network: true)` mit gehaltenem Tor auf Familie und Netz – die Prüfung aus A15 steht nur vor dem Fetch (Code-Review R2, vorher schon da).
- Ein relativer Inhalt in `worktrees/*/gitdir` (`worktree.useRelativePaths`, git ≥ 2.48) wird beim Scan nur auf Freigaben geprüft, nicht über Links auf dem Weg verfolgt (Code-Review R2, schmal).

## Aus Review 1.3.0 (nicht in R3)

- `Shell.razor` aufteilen (399 Zeilen: sechs Dialog-Anfragen, Ziehen, Navigation, Einstellungsseite) – ein `BoardDialogs`-Host oder eine `BoardTable`-Komponente, vor der nächsten Erweiterung von Kopfzeile oder Dialogen (B10, Entscheidung des Nutzers 2026-12-01).
- `PushTargetTests`: die vier Fälle über `GitClient.ParsePushesElsewhere` als reine Theory, zwei echte git-Fälle behalten (C14, optional).
- Fetch, Prüfen und Fast-Forward stehen seit R3 auf einem gemeinsamen `PullPlanAsync`; der Fast-Forward selbst samt Notiz steht noch in Pull, Auto-Pull und „Alles aktualisieren“ (B1, Rest).
- `MenuButton.OpenAsync`/`ContextMenuHost.OpenAsync` laufen ohne `Guard`: `JsModule` fängt „Seite weg“, ein anderer JS-Fehler käme in die Fehlerleiste (B9, Rest; Bausteine erben nicht von `BoardComponent`).

## Aus Code-Review WP-29 (vorher schon da)

- `ConfirmDialog` ignoriert `MouseEventArgs.Detail >= 2` am Bestätigungsknopf nicht: eine Rückfrage, die sofort erscheint (Verwerfen), könnte der zweite Klick eines Doppelklicks beantworten (vgl. Review 0.5.0, A7).
- `Repo.Error` wird in Zeile und Detailansicht ohne `VisibleText` gezeigt – eine git-Meldung mit Pfad oder Branch-Namen könnte Richtungszeichen enthalten (Review 0.4.0, A24).
