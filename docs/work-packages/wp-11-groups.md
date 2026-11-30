# WP-11 Gruppen und „Alles aktualisieren“

Branch `wp/11-groups`, 2026-11-30, noch nicht released.

## Planung (aus `docs/roadmap.md`)
- Repos in Gruppen (z. B. Arbeit, Privat, FerretSharp-Umfeld), zuklappbar, Reihenfolge per Ziehen; Fetch/Pull/Auto-Sync je Gruppe.
- „Alles aktualisieren“: alle sauberen, nur hinterherhängenden Repos fast-forwarden (dieselben Regeln wie `PullCheck`), Rest mit Grund überspringen, Ergebnis als Liste.
- Konfiguration Version 2 (Migration aus Version 1).
- Offen waren: Gruppen von Hand oder automatisch nach Ordner? Ein Repo in mehreren Gruppen?

## Entscheidungen des Nutzers (2026-11-30)
- **Von Hand:** Gruppen legt der Nutzer selbst an, nicht automatisch nach Ordner.
- **Eine Gruppe je Repo:** ein Repo ist in höchstens einer Gruppe.
- Den Plan hat er freigegeben („Ja, umsetzen“).

## Vorschläge (nicht bestätigt)
Einzelheiten in ADR 0018, kurz:
- Gruppe am Repo (`RepoEntry.Group`), Gruppenliste mit Reihenfolge und „zugeklappt“ in `config.json` Version 2; Namen ohne Groß-/Kleinschreibung eindeutig, höchstens 60 Zeichen.
- „Ohne Gruppe“ immer am Ende, auch leer (Ziel zum Herausnehmen); zugeklappt nur für den Lauf.
- Gruppe löschen ohne Rückfrage – die Repos bleiben ohne Gruppe.
- Schalter im Kopf setzen jedes Repo der Gruppe, „gemischt“ bei unterschiedlichen; keine Vererbung.
- „Alles aktualisieren“ wie Pull per Klick: lokale Änderungen halten es nicht ab (git bricht ab, wenn eine im Weg liegt); Worktrees nicht.
- Ziehen per Pointer-Events (`dom.js` aus FerretSharp), Gruppe am Griff, Repo am Namen; zusätzlich „+“ im Kopf mit einer Liste zum Anhaken (statt der im Plan genannten Auswahl in der geöffneten Zeile: geht ohne Maus und für viele Repos auf einmal).
- Kopfzeile: Suche 210 px, 8 px zwischen den Knöpfen; zu schmal, rutschen die Knöpfe rechts als Ganzes in eine zweite Zeile.

## Entscheidungen des Nutzers nach dem PR (2026-11-30)
Auf Claudes Vorschläge zu den drei offenen Fragen („Ja, umsetzen“):
- **Lokale Änderungen:** Repos mit Änderungen werden aktualisiert; liegt eine im Weg, wird das Repo mit diesem Grund übersprungen statt als fehlgeschlagen gemeldet.
- **Kopfzeile:** wieder eine Zeile bei 1440 px – „Ordner scannen“ ins Einstellungsmenü, „Alle fetchen“ nur als Symbol, „Alles aktualisieren“ bleibt sichtbar; die zweite Zeile nur noch als Rückfall.
- **Worktrees:** nicht mit aktualisieren (Backlog).

## Gebaut
- **Core:**
  - `Repos/BoardConfig`: `RepoGroup` (`Names`, `Clean`, `MaxNameLength`), `RepoEntry.Group`, `BoardConfig.Groups`, Version 2; `ConfigStore.Normalize` bereinigt Gruppen.
  - `Sync/PullCheck.LocalChangeInTheWay`.
  - `Board/BoardService.Groups.cs`: Gruppen anlegen, umbenennen, entfernen, verschieben, zuklappen, Repos zuordnen (einzeln und mehrere); Auto-Fetch/Auto-Pull für viele Repos; `FetchManyAsync`; `UpdateManyAsync` mit `UpdateResult`/`UpdateOutcome`.
  - `BoardService`: lädt und speichert die Gruppen; `SetEntry` für einzelne und viele Schalter.
  - Texte in `SyncText` (`Group_NameInvalid`, `Group_NameTaken`, `Op_Update`, `Update_Skipped`, `Update_Missing`).
- **UI:**
  - `UI/State/BoardSections` (Abschnitte, Ziel beim Verschieben, Schalter „gemischt“), `UI/State/JsModule` + `DomModule` (aus FerretSharp).
  - `wwwroot/js/dom.js` (`dragToDrop`, `dragAfter` aus FerretSharp).
  - Komponenten `GroupHeader`, `GroupNameInput`, `GroupAssignDialog`, `UpdateAllDialog`; `Toggle` mit `Mixed` und `Disabled`; `RepoRow` am Namen ziehbar; `Shell` mit Abschnitten, „Neue Gruppe“ unter der Tabelle, „Alles aktualisieren“ in der Kopfzeile, „Alle fetchen“ als Symbol, Kopfzeile mit zweiter Zeile als Rückfall; `SettingsMenu` mit „Repos – Ordner scannen“; Icons `Grip`, `Rename` (Lucide 1.55, aus FerretSharp); CSS; Texte in `BoardText`.
- **Host:** `MainWindow.HoldMouseWhileDragging` (aus FerretSharp).
- **Doku:** ADR 0018, README, CHANGELOG, Architektur, Roadmap, Backlog, Regel `ui.md`.

## Geprüft
- `dotnet build -warnaserror` und `dotnet test` (784 Tests) grün, unter Linux grün (`Test-Linux.ps1`).
  - Neu: `BoardGroupTests` (Reihenfolge, Zustand und Mitglieder bleiben; Umbenennen nimmt Repos mit, Entfernen lässt sie auf dem Board; Namen leer/zu lang/vergeben; nur in eine bestehende Gruppe; Schalter der Gruppe), `UpdateAllTests` gegen echte Repos (nur hinterher → aktualisiert; nichts Neues → aktuell; auseinandergelaufen, detached, ohne Upstream, ignorierte Datei, gestagte oder neue Datei im Weg → übersprungen mit Grund, ohne Fehler in der Zeile, die Datei bleibt; Änderung anderswo → aktualisiert, Änderung bleibt), `PullCheckTests` (`LocalChangeInTheWay`), `ConfigStoreTests` (Gruppen hin und zurück, von Hand bearbeitet, Version 1 → 2), `BoardSectionsTests`.
  - Der Test zur ignorierten Datei scheitert, wenn `UpdateAsync` die Prüfung auslässt (kurz gebrochen).
- E2E (2026-11-30, Testinstanz mit `--data-dir` im Scratchpad, vier Repos mit Bare-Remote und je einem Klon „theirs“ dort; `Test-InjectedInput.ps1`: Eingaben kommen durch). Klicks und Ziehen mit echter Maus (`Invoke-RealClick.ps1`), Text per CDP:
  - Board mit Gruppen aus `config.json`: Köpfe mit Griff, Zahl, Schaltern und Knöpfen; „Ohne Gruppe“ am Ende.
  - „Alles aktualisieren“: alpha und delta je „1 Commit gepullt“, beta „bereits aktuell“, gamma (auseinandergelaufen) übersprungen mit Grund.
  - delta am Namen auf den Kopf „Work“ gezogen → in Work; „Private“ am Griff auf „Work“ gezogen → steht oben; keine Zeile öffnete sich dabei. Ein Klick auf einen Namen öffnet die Zeile weiter.
  - Klick auf einen Kopf klappt zu; eine geöffnete Zeile darin schließt sich.
  - Auto-Fetch im Kopf → alle drei Repos an; eins aus → Kopf „gemischt“.
  - „Neue Gruppe“ mit „work“ → „Es gibt schon eine Gruppe …“ (danach mit der Schreibweise der Gruppe); „Tools“ angelegt; „+“ im Kopf → Liste nach Gruppen, zwei angehakt, verschoben; Umbenennen per Stift und Enter; Entfernen der leeren Gruppe.
  - Nach Neustart: Gruppen, Reihenfolge, Zuordnung und Schalter wie verlassen. Log ohne `[ERR]`/`[WRN]`.
  - Nach den Entscheidungen: Kopfzeile bei 1440 px (Deutsch) in einer Zeile, 51 px hoch, Einstellungsknopf ganz sichtbar; das Menü hat „Repos – Ordner scannen“. „Alles aktualisieren“: beta (nicht committete Änderung an `a.txt`, Upstream ändert `a.txt`) übersprungen „eine lokale Änderung liegt im Weg (a.txt)“, die Änderung blieb; delta (Änderung an `a.txt`, Upstream bringt `c.txt`) aktualisiert.
  - Nicht geprüft: der Klick auf „Ordner scannen“ im Menü (öffnet den nativen Ordnerdialog, derselbe Aufruf wie vorher).
  - Nicht geprüft: Ziehen über den Fensterrand hinaus (Halten der Maus im Host).

## Nachtrag: Code-Review (2026-11-30)
Unabhängiger Reviewer-Agent über den ganzen Branch; Entscheidung des Nutzers: „Alle beheben“, nach dem zweiten Durchgang zu K-a und K-b „Ja, beide“, nach dem dritten zu K-c bis K-e „Ja, alle drei“.
- **M1** behoben: ein gelöschter Upstream (Branch nach dem PR entfernt) wird mit diesem Grund übersprungen statt „bereits aktuell“; ein Klon eines leeren Repos zählt den ersten Push (wie das Board, Review 0.4.0, A18).
- **M2** behoben: beim Beenden startet „Alles aktualisieren“ kein weiteres Repo (`_closing` vor jedem; Regel `board.md`).
- **K1** behoben: der Stand vor dem Fast-Forward wird im Tor gelesen – ein Auto-Pull dazwischen wird nicht mitgezählt.
- **K2** behoben (beide nachgestellt): „lokale Änderung im Weg“ vergleicht wie das Dateisystem (`readme.md` gegen `README.md` unter Windows) und lässt Submodule aus.
- **K3** behoben: was ohne Netz entschieden wird (Beenden, detached, ohne Upstream), fällt vor dem Netzwerkplatz.
- **K4** behoben: „Gruppe entfernen“ mit dem Symbol, das nichts löscht.
- **K5** behoben: Gruppenkopf per Tastatur zuklappbar (`aria-expanded` am Knopf); ein Schalter „gemischt“ gilt für Screenreader als aus, sein Titel sagt „bei einigen an“.
- **K6** behoben: das Namensfeld schließt über ein `EventCallback` (`OnSaved`).
- **K7** behoben: `CLAUDE.md`, Regel `board.md` und ADR 0018 nennen „Alles aktualisieren“.
- **K8** geprüft, nichts geändert: das Halten der Maus im Host stört andere Mausaktionen nicht – Auswahlliste, Textauswahl im Diff und Bildlaufleiste mit echter Maus geprüft.
- **K9** behoben: Tests für Worktrees, fehlenden Ordner und gescheiterten Fetch.
- **Vorher schon da**, behoben: die Aktivitätszeile zeigt Namen und Text auch zugeklappt über `VisibleText`.
- **K-a** (zweiter Durchgang) behoben: ein Ordner, dessen `.git` seit dem letzten Status fehlt, bekommt keinen git-Aufruf und gilt als „fehlt“.
- **K-b** (zweiter Durchgang) behoben: wer beim Beenden noch auf einen Netzwerkplatz wartet, fetcht nicht mehr; der Test zum Beenden während des Fetch hält die zweite Prüfung fest.
- **K-c** (dritter Durchgang) behoben: das Beenden wird auch unmittelbar vor dem Fast-Forward geprüft – es kann während der Prüfungen nach dem Fetch beginnen.
- **K-d** (dritter Durchgang) behoben: ein als „fehlt“ übersprungenes Repo zeigt das auch in seiner Zeile, nicht erst nach dem nächsten Lesen.
- **K-e** (dritter Durchgang) behoben: der Test-Runner erkennt den git-Befehl über `GitRunner.Command`.
- Jeder neue Test scheitert ohne seinen Fix (kurz gebrochen). 796 Tests grün, unter Linux grün.
