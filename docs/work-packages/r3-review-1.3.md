# R3 Gesamt-Review 1.3.0 umgesetzt

Branch `wp/r3-review-1.3`, 2026-12-01/02, Release 1.4.0 (geplant; der Release läuft getrennt über `/release`).

## Anlass
- Gesamt-Review nach `/complete-code-review`: acht Agenten nach Themen auf `29b22c7` (= v1.3.0), ohne eigenen Schwerpunkt, besonders das seit 0.5.0 Neue (R2, Fix 1.0.1, WP-11, WP-26, WP-27, WP-28, die Pakete von 1.3). Befunde, Vorschläge und Fragen in [`docs/review-1.3.0.md`](../review-1.3.0.md).
- **Entscheidungen des Nutzers (2026-12-01):** stehen im Review-Dokument; kurz: alles in einem Paket R3 und einem Release; git liest Konfiguration und Index des Scans aus einem leeren Ordner von RepoBoard, `http.sslCAInfo` im Repo ist nicht harmlos (A1, A8, A9); Gitlinks aus dem Index, sonst Durchsuchen (A2); Enter bei „Zusammenlegen“ fokussiert den Knopf (A11); beim Beenden kein Fenster, keine neue Arbeit, zweiter Start wartet ~35 s (A4); TFM `net10.0-windows` mit E2E (A27); `Shell.razor` später teilen (B10). Nach dem Review: PR öffnen, Empfehlungen weiterer Review-Durchgänge umsetzen.

## Gebaut
- **Reine Verschiebungen zuerst:** „Alles aktualisieren“ aus `BoardService.Groups.cs` nach `BoardService.Update.cs` (B1), `UpdateSettings.razor` nach `Components/Settings` (B7).
- **Teil A – Scan (ADR 0014, Nachtrag):**
  - A8: `ScanReader` mit eigenem, leerem Git-Ordner im Temp-Ordner; `GitClient.ConfigFileAsync` (`config --file --list --null --no-includes`) ersetzt den eigenen Leser samt `Unsure`; eine Datei, die git ablehnt, ist „andere Einstellungen“. `RepoScanner` ist dafür asynchron (`InspectAsync`, `CandidatesAsync`).
  - A1: Positivliste je Schlüssel für `http` (`sslVerify` nur `true`; `proxy`, eigene CA, Cookie-Datei … nicht harmlos), `fetch` (ohne `bundleURI`), `gc` (ohne `recentObjectsHook`), `maintenance`.
  - A2: `GitClient.GitlinksAsync` (`ls-files --stage -z` auf einer Kopie des Index im eigenen Git-Ordner); Gitlinks und `.gitmodules` (jetzt auch von git gelesen) zusammen; auch die Gitlinks eines Submoduls in `modules`. Vorher nachgestellt: Kopie des Index, v4 gelesen, geteilter Index scheitert (→ „andere Einstellungen“).
  - A9: `PathsIn` löst eine gequotete Zeile C-artig auf (`UnquoteC`), eine nicht auflösbare gilt als Freigabe. A10: `GitDirElsewhere` auch im Scan-Ordner.
- **Teil A – Git und Sync (ADR 0003, Nachtrag):**
  - A3: `IgnoredAmongAsync` mit `:(literal,icase)` je Pfad, wo Dateinamen Groß/Klein ignorieren; Vergleich der Treffer mit `Paths.Comparison` (git-Teil von Hand nachgestellt).
  - A5/B1: `PullPlanAsync` – eine Prüfung für Pull per Klick, Auto-Pull und „Alles aktualisieren“ (Status wie das Board, gelöschter Upstream, `PullCheck` mit frisch gelesener Operation, ignorierte Dateien); HEAD im Tor gelesen; der gestartete Fast-Forward des Klicks bekommt `CancellationToken.None`.
  - A6: Mit Auto-Pull holt Auto-Sync zuerst das Remote des Upstreams, entscheidet, holt danach die anderen; `LastAutoError` wird erst am Ende eines fehlerfreien Laufs geleert. A7: `FailureKey` (Meldung ohne Ziffern).
  - A4: `RunAsync` lehnt nach `BeginClosing` ab (vor dem Tor und im Tor); `App.ShowWindow` nach `_shutdownRequested` nichts; Signal früh entsorgt; `SecondStartWait` 40 s. A14: `_closing` vor dem Fast-Forward. A15: `RemoveAsync` wartet aufs Tor, Knopf bei `Busy` gesperrt. A16: Worktrees nur nach einem Fetch lesen.
  - A17: `PathsToAsync` mit `GitCallMode` und Netzwerk-Zeitlimit (Auto-Pull: `Background`). A18: `GitRunner` liest die Ausgabe in eigenen Schleifen und wartet nach dem Ende von git höchstens 2 s (vorher nachgestellt: 20 s Hänger). A19: Push-Ziel zwischengespeichert (`RepoState.PushTarget`; gemessen 53 ms je Abfrage neben 63 ms Status).
- **Teil A – UI und Host:** A11 (Enter fokussiert „Zusammenlegen“), A12 (`Shell.Current` – das Rechtsklick-Menü zeigt die aktuelle Gruppe), A13 (`dom.js` `guardDoubleClicks`, nach Nachstellung), A20 (`WEBVIEW2_DEFAULT_BACKGROUND_COLOR` nach dem Erzeugen gelöscht), A21 (`VisibleText` für Pfad und Sperrgrund), A22 (`BoardSections.MoveIndex`: vor dem Ziel), A23 (Herunterladen/Abbrechen ignorieren `Detail >= 2`), A24 (Lucide `move-up`/`move-down`, Summaries), A25 („hinterher“ als `warn`, helles `--accent` `#3563d4`, 4,6:1), A26 (Tooltip am gesperrten Knopf, neuer Text `GroupName_NothingToSave`), A27 (TFM `net10.0-windows`, Nachtrag ADR 0020, Notices ohne C#/WinRT).
- **Teil B:** B2 `BoardSections.ShownRows` (ersetzt das tote `BoardFilter.ShownWorktrees`, kennt zugeklappte Gruppen), B3 (eine Kopplung Auto-Fetch/Auto-Pull), B4 `RepoGroup.Find`/`IndexIn` und `InvalidName`, B5 (`BoardOrder` im Zuordnen-Dialog), B6 (`SettingsCatalog.Of`: Zeilen holen Label, Hinweis und Knopf aus dem Katalog), B7 (`CommandLine.ThemeOverride`), B8 (zwei tote Texte entfernt, `ResourceChecks.Unused` und Test je Textklasse), B9 (Reste, Leerzeilen, Summary von `DomModule`), B11 (Serilog gepinnt, Notices-Test vergleicht ganze Versionen).
- **Teil C:** C1 (`FlakyTime` ohne den virtuellen Umweg; Test prüft, welcher `catch` loggte), C2 (drei UI-Tests ohne git: 3,8 s → 0,3 s), C3 (Speichern scheitert), C4 (`BranchCleanupTests` in drei Klassen auf `BranchTestBase`, ein Push/Merge-Durchgang/Löschen; der Wächter-Test wartet auf `SkippedReads`), C5–C9, C10 (`TestFolder` wiederholt auch bei „Zugriff verweigert“ – nachgestellt: der Junction-Test ließ je Lauf einen Ordner liegen), C12/C13 zusammengelegt; neue Tests zu jedem Fix aus Teil A.
- **Teil D:** D1 (README-Satz), D2/D5/D6/D14 (Backlog), D3 (Roadmap), D4 (Protokoll und Indexzeile 1.0.1, Tabelle geschlossen), D7/D8 (`board.md`, `git.md`: Tor-Hälften nach `board.md`), D9 (Globs), D10, D11 (entfernter Code gekennzeichnet, `IAppearance`, Ausnahme reiner Bausteine), D12 (CLAUDE.md kürzer), D13 (`ship-wp`: Review vor dem Push); Nachträge ADR 0003, 0014, 0018, 0020; Regeln `board.md`, `git.md`, `ui.md`, `app-host.md`, `tests.md`; README, CHANGELOG.

## Nicht umgesetzt, mit Grund
- **B10** (`Shell.razor` teilen): Entscheidung des Nutzers, später; Backlog.
- **B1-Rest:** der Fast-Forward selbst samt Notiz steht noch dreimal (die Prüfung davor ist eins); Backlog.
- **C14** (Push-Ziel als Parse-Theory): optional; Backlog.
- **B9-Rest:** `MenuButton`/`ContextMenuHost.OpenAsync` ohne `Guard` – `JsModule` fängt „Seite weg“; Backlog, die Ausnahme reiner Bausteine steht in `ui.md`.
- **A23** nicht nachgestellt (kein Update-Feed im E2E); umgesetzt nach der bestehenden Regel für Bestätigungsknöpfe in `ui.md`.
- **Linux-Lauf** (`Test-Linux.ps1`): Docker ist auf diesem Rechner nicht installiert – die CI des PR prüft unter Linux.

## Geprüft
- `dotnet build -warnaserror` ohne Warnung; `dotnet test` 917 grün (Core 667, UI 250; vorher 876), Wandzeit 98 s (Core); UI-Tests 0,3 s.
- Neue Tests gegen die alte Fassung rot gesehen: A2 (Gitlinks), A18 (20-s-Hänger), C13 (Attribut kurz gebrochen, CSS-Test rot); A1–A10 und A3 vorher mit git 2.41 nachgestellt (Agenten bzw. von Hand).
- **E2E** (Testinstanz im Scratchpad, `--lang=de`, dunkel, 1440×900, echte Windows-Eingabe – `Test-InjectedInput.ps1` ließ sie durch):
  - A27: Start mit `net10.0-windows`, ohne WinRT-DLLs im Build; dunkles Schema, Deutsch, Infobereich (Menü „Beenden“), Einstellungsseite; Log ohne Warnung und Fehler.
  - A22: Gruppe A mit echter Maus auf den Kopf von C gezogen → B, A, C (auch in `config.json`).
  - A11: „Work“ → „tools“ mit echtem Enter: der Hinweis steht, der Fokus liegt auf „Zusammenlegen“, nichts zusammengelegt; das zweite Enter legt zusammen.
  - A12: Rechtsklick auf „Tools“, Blau, dann Grün: die Markierung springt jeweils mit, das Menü bleibt offen.
  - A13: Nachgestellt mit 16 Zeilen – ein echter Doppelklick auf „1 Repo nach „Tools“ verschieben“ schaltete den Auto-Fetch der Zeile darunter ein; mit dem Schutz nicht mehr, ein einzelner Klick danach wirkt. Bei geöffneter Zeile (Branch löschen) lag unter dem Knopf nur die Fläche.
  - A4: Push mit 15-s-`pre-push`-Hook, „Beenden“ im Infobereich: das Fenster bleibt versteckt, auch nach einem Klick aufs Symbol; RepoBoard endet nach dem Push (≈ 12 s), der Push ist durch. Ein zweiter Start während des Wartens wartet und übernimmt 0,3 s nach dem Ende.
  - B6: Suche „Benachrichtigung“ und „aufräumen“ findet die Zeilen, Label, Hinweis und Knopf aus dem Katalog.
- Nicht mit echter Eingabe geprüft: Scan (nativer Ordnerdialog; durch Tests abgedeckt), A23 (kein Update-Feed). **Offen für A27 vor dem Release** (entschieden war ein E2E auch mit Benachrichtigungen und Update): eine Windows-Benachrichtigung (sieht nur der Nutzer) und ein Update 1.3.0 → 1.4.0 mit gepackter Testversion.

## Nachtrag: Code-Review (2026-12-02)

Ein unabhängiger Reviewer über `29b22c7..84aac08`; keine schweren Befunde, fünf mittlere (drei nachgestellt), sieben kleine. Entscheidung des Nutzers vorab: „Wenn in der zweiten/xten Runde neue Sachen hochkommen, setze bitte deine Empfehlungen um.“ – alle umgesetzt:

1. **M** `GitRunner`: nach der 2-s-Frist hingen die beiden Leser weiter (je ein Pool-Thread, solange das Programm des Hooks lief) – behoben (eigener Abbruch des Lesens), der A18-Test prüft, dass die Leser enden (`GitRunner.Reading`).
2. **M** `IgnoredAmongAsync`: Teile an den rohen Pfaden gemessen, mit `:(literal,icase)` sprengten ~1500 kurze Pfade die Kommandozeile → Pull/Auto-Pull abgelehnt – behoben, Test mit 2500 Dateien.
3. **M** `GitlinksAsync`: ein `core.fsmonitor=true` des Nutzers startete je Scan einen Daemon auf dem Hilfsordner – behoben (`-c core.fsmonitor=false`, `core.untrackedCache=false`), Test prüft Argumente und dass der Ordner weg ist.
4. **M** Scan: `index` ohne Prüfung auf einen Link zu einer Freigabe kopiert – behoben, Fall `index-link`.
5. **M** Positivliste nur für `http`, `fetch`, `maintenance` – jetzt auch `gc` (`repackFilterTo`), `push`, `index`, `checkout`, `extensions`, `user`; die übrigen Sektionen Schlüssel für Schlüssel durchgesehen und begründet ganz harmlos (Kommentar, ADR 0014).
6. **K** Doppel-Fetch des Upstream-Remotes mit Auto-Pull – `FetchRemotesAsync` holt nur die übrigen. 7. **K** `UpstreamRemoteAsync` vor der Prüfung „noch ein Repo?“ – behoben. 8. **K** zweiter Start wartete 40 s auch bei erhöht laufender Instanz – meldet es sofort. 9. **K** Temp-Ordner des Scans nach Abbruch – alte werden beim nächsten Scan entfernt, Löschen wiederholt. 10. **K** Doku-Kommentar am falschen Member. 11. **K** Knopftext an `Words[0]` – eigenes Feld `Button`, Eintrag einmal je Render. 12. **K** A27: Benachrichtigungen und Update standen als geprüft – korrigiert, als offen vor dem Release notiert.

Zweiter Durchgang (derselbe Reviewer über die Fixes `84aac08..9af54c5`): alle 13 Fixes decken ihre Befunde, die Tests scheitern ohne sie. Neu und umgesetzt:
- **N1 M** (nachgestellt): `fetch --multiple -- <namen>` holte auch ein Remote mit `skipFetchAll` – `GitClient.RemotesForAllAsync` lässt es weg wie `--all`; Test mit Spiegel- und VPN-Remote (je Remote ein Fetch, keins doppelt, keins ausgelassenes).
- **N2 M** (Verdacht, nicht nachgestellt – SSH-Signieren hier nicht eingerichtet; Änderung nach der bestehenden Freigabe-Regel): `user.signingKey` auf einer Freigabe ist nicht harmlos.
- **N3 K**: `extensions.relativeWorktrees` (git ≥ 2.48) in der Positivliste – sonst ein falscher Treffer bei relativen Worktrees; Fall „harmlos“ ergänzt.
- **N4 K**: Test zum Doppel-Fetch (oben). Für `denied` des zweiten Starts kein Test (der Host hat kein Testprojekt).
