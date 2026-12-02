# ADR 0018: Gruppen von Repos und „Alles aktualisieren“

- Status: teilweise entschieden. **Entscheidungen des Nutzers (2026-11-30, WP-11):**
  - Gruppen legt der Nutzer **von Hand** an, nicht automatisch nach Ordner.
  - Ein Repo ist in **höchstens einer** Gruppe.
  - Den Plan (unten) hat er freigegeben („Ja, umsetzen“).
  - Nach dem PR, auf Claudes Vorschläge („Ja, umsetzen“): Repos mit lokalen Änderungen werden aktualisiert; liegt eine Änderung im Weg, wird das Repo **übersprungen** (mit Grund), nicht als fehlgeschlagen gemeldet. Die Kopfzeile passt bei 1440 px wieder in **eine Zeile**: „Ordner scannen“ ins Einstellungsmenü, „Alle fetchen“ nur als Symbol, „Alles aktualisieren“ bleibt sichtbar; die zweite Zeile bleibt als Rückfall. **Worktrees** aktualisiert „Alles aktualisieren“ nicht.

  **Vorschlag (nicht bestätigt):** die Einzelheiten unten.
- Datum: 2026-11-30

## Kontext

Mit vielen Repos (unter `C:\Dev-Repos` dutzende, dazu Worktrees) ist eine nach Namen sortierte Liste lang. Der Nutzer will Repos ordnen (Arbeit, Privat, FerretSharp-Umfeld), Teile zuklappen und eine Gruppe auf einmal fetchen, aktualisieren und für Auto-Sync schalten. Dazu kommt „Alles aktualisieren“: alle Repos holen, ohne jedes einzeln anzuklicken.

## Entscheidung

### Konfiguration Version 2
- `config.json` bekommt `groups` (Liste in der Reihenfolge des Boards: `name`, `collapsed`) und je Repo `group` (Name oder nichts). Die Gruppe steht am Repo, nicht als Liste von Pfaden an der Gruppe: so kann ein Repo gar nicht in zwei Gruppen stehen.
- Namen sind ohne Groß-/Kleinschreibung eindeutig (`RepoGroup.Names`), getrimmt, ohne Steuerzeichen, höchstens 60 Zeichen (`RepoGroup.Clean`). Von Hand Bearbeitetes wird beim Lesen bereinigt: doppelte und leere Gruppen fallen weg, ein Repo in einer unbekannten Gruppe ist in keiner, „work“ am Repo findet „Work“.
- **Migration:** Version 1 liest sich als Datei ohne Gruppen; gespeichert wird Version 2. RepoBoard 1.0 liest Version 2 als „neuer“ und speichert nie darüber (`VersionedJsonFile`) – wer zurückgeht, verliert die Gruppen nicht, sieht aber ein leeres Board, bis er wieder die neue Version startet.
- Zugeklappt wird gespeichert (die Gruppen bleiben so, wie der Nutzer sie verlassen hat); „Ohne Gruppe“ zugeklappt gilt nur für diesen Lauf (wie die Worktrees eines Repos).

### Board
- `BoardService.Groups` hält die Reihenfolge; `AddGroupAsync`, `RenameGroupAsync` (nimmt die Repos mit), `RemoveGroupAsync` (die Repos bleiben, ohne Gruppe – keine Rückfrage, nichts geht verloren), `MoveGroupAsync`, `SetGroupCollapsedAsync`, `SetGroupAsync` (ein oder mehrere Repos; eine inzwischen gelöschte Gruppe nimmt nichts). Namensprobleme kommen als Satz für den Nutzer zurück.
- Innerhalb einer Gruppe bleiben die Repos nach Namen sortiert; ihre Reihenfolge per Ziehen ist nicht gebaut (Backlog). *Ersetzt durch den Nachtrag „Reihenfolge der Repos“ unten.*
- Die Schalter im Kopf einer Gruppe setzen Auto-Fetch bzw. Auto-Pull **jedes** Repos darin (mit der Paarregel aus ADR 0003) und speichern einmal; sind die Repos unterschiedlich geschaltet, zeigt der Schalter „gemischt“, ein Klick schaltet alle ein. Eine eigene Einstellung der Gruppe (Vererbung, eigenes Intervall) gibt es nicht – das wäre WP-12.

### „Alles aktualisieren“
- Für das Board (Kopfzeile) und je Gruppe (Kopf, auch „Ohne Gruppe“). Je Repo im Tor: Status lesen; ohne Branch oder Upstream übersprungen, ohne Netz; sonst das Remote des Upstreams fetchen (interaktiv, wie Pull per Klick), Status neu, nichts Neues → „schon aktuell“; sonst `PullCheck.Blocker` mit der frisch aus dem Git-Ordner gelesenen Operation und die Prüfung auf ignorierte Dateien (`CheckFastForwardAsync`) → übersprungen mit Grund; sonst derselbe Fast-Forward wie Auto-Pull, einmal gestartet nicht abbrechbar (Review 0.5.0, A5).
- Lokale Änderungen halten das Aktualisieren nicht ab (wie `PullCheck` und Pull per Klick), **entschieden**. Liegt eine im Weg, überspringt das Board das Repo mit diesem Grund, bevor git abbricht (`PullCheck.LocalChangeInTheWay`: eine geänderte, gestagte oder neue Datei an einem Pfad, den der Fast-Forward schreibt, oder Datei gegen Ordner; auch der alte Pfad einer Umbenennung). „Fehlgeschlagen“ bleibt für echte Fehler (offline, Anmeldung). Auto-Pull bleibt, wie ADR 0003 es sagt: dort bricht git ab und meldet es.
- Ein Upstream, den es auf dem Remote nicht mehr gibt, ist ein Grund zum Überspringen (nicht „schon aktuell“); ein Klon eines leeren Repos zählt den ersten Push wie der Status des Boards (Review 0.4.0, A18). Beim Beenden fängt es kein weiteres Repo an (`_closing`, wie Auto-Sync). Ohne Branch oder Upstream wird übersprungen, bevor ein Netzwerkplatz belegt ist (Code-Review WP-11).
- Höchstens vier gleichzeitig (`EachAsync` mit `MaxParallelNetwork`, wie „Alle fetchen“). Übersprungen ist kein Fehler in der Zeile; das Aktivitätsprotokoll sagt „Nicht aktualisiert: …“ (Art `Skipped`, nicht automatisch – keine Benachrichtigung).
- Das Ergebnis als Dialog: fehlgeschlagen, übersprungen, aktualisiert, schon aktuell – je mit Repo und Text. Schließen während des Laufs hält nichts an.
- Worktrees werden nicht aktualisiert, nur die Repos selbst (**entschieden**): sie liegen meist auf Feature-Branches von Claude-Sessions, und ein Fast-Forward änderte Dateien unter einer laufenden Session. Pull an der Zeile des Worktrees geht weiter.

### Oberfläche
- Ohne Gruppen sieht das Board aus wie vorher. Mit Gruppen hat jeder Abschnitt einen Kopf; „Ohne Gruppe“ steht immer am Ende, auch leer – dort lässt man ein Repo fallen, um es aus seiner Gruppe zu nehmen.
- Filter und Suche wie bei Worktrees: Treffer erscheinen auch in einer zugeklappten Gruppe; Abschnitte ohne Treffer fallen weg. Eine geöffnete Zeile, die eine zugeklappte Gruppe versteckt, wird geschlossen (sie läse sonst mit jedem Status Branches und Historie). Ein Klick auf eine Benachrichtigung klappt die Gruppe des Repos auf.
- **Ziehen mit Pointer-Events statt HTML5-Drag-and-drop** (`wwwroot/js/dom.js`, aus FerretSharp WP-50/WP-66): die WebView saß in einem `WebView2CompositionControl`, das kein OLE-Ziehen weiterreicht (seit ADR 0020 das HWND-Control; der Code bleibt). Eine Gruppe zieht man am Griff (`dragToDrop`), ein Repo an seinem Namen (`dragAfter`: erst ab 5 px, sonst bleibt es ein Klick). Ziel ist der Kopf eines Abschnitts (`data-drop`); eine Gruppe nimmt den Platz der Zielgruppe ein (seit Review 1.3.0, A22: sie landet vor ihr, wo die Linie steht). Der Host hielt die Maus, solange die linke Taste unten war (`MainWindow.HoldMouseWhileDragging`, aus FerretSharp; mit ADR 0020 entfallen – das HWND-Control hält sie selbst). Das erste eigene Skript von RepoBoard; die CSP erlaubt `script-src 'self'`.
- Ohne Maus: „+“ im Kopf öffnet eine Liste zum Anhaken (alle Repos außerhalb der Gruppe, nach ihrer bisherigen Gruppe); bei „Ohne Gruppe“ nimmt sie Repos aus ihren Gruppen. Die Reihenfolge der Gruppen geht nur per Ziehen (Backlog).
- Die Kopfzeile wurde mit „Alles aktualisieren“ 184 px zu breit für 1440 px. **Entschieden:** „Ordner scannen“ steht im Einstellungsmenü (Abschnitt „Repos“; selten gebraucht, auf dem leeren Board weiter als Knopf), „Alle fetchen“ ist nur ein Symbol mit Tooltip; dazu Suche 210 px und 8 px zwischen den Knöpfen – auf Deutsch passt die Zeile bei 1440 px. Ist das Fenster schmaler, rutschen die Knöpfe rechts als Ganzes in eine zweite Zeile, statt abgeschnitten zu werden.

## Folgen
- Ein Downgrade auf 1.0 zeigt ein leeres Board mit dem Hinweis auf die neuere Datei, bis die neue Version wieder läuft.
- Neue Regeln für Gruppen (Intervall, Branches für Auto-Pull) gehören zu WP-12 und können an `RepoGroup` anknüpfen.

## Nachtrag: Menüs wie in FerretSharp (WP-27, 2026-12-01)

Wunsch des Nutzers: die Gruppenverwaltung wie in FerretSharp (WP-66 dort), damit sich beide Programme ähnlich anfühlen. Den Plan hat er freigegeben („Ja, umsetzen“); Einzelheiten der Umsetzung sind **Vorschlag (nicht bestätigt)**, Protokoll: `docs/work-packages/wp-27-group-menus.md`.
- **Entschieden (Plan):** Gruppenkopf schlank – der Kopf selbst wird gezogen, „⋯“ und Rechtsklick öffnen das Gruppenmenü (Fakten, Umbenennen, Repos holen, nach oben/unten, entfernen); Schalter, Fetch und „Aktualisieren“ bleiben im Kopf. Umbenennen im Dialog, ein vorhandener Name legt nach einem Hinweis zusammen. Die Repo-Zeile hat ein Menü mit „In Gruppe verschieben“. „Neue Gruppe“ unter der Tabelle, leere Gruppen und die Liste zum Anhaken bleiben.
- Ersetzt damit oben: „eine Gruppe zieht man am Griff“ (jetzt am Kopf, ab 5 px über `dragAfter`), das „+“ im Kopf (jetzt „Repos holen …“ im Menü) und „die Reihenfolge der Gruppen geht nur per Ziehen“ (jetzt auch „Nach oben/unten“).
- Zusammenlegen: die Zielgruppe behält Schreibweise, Platz und Zuklapp-Zustand; nur mit der Zustimmung aus dem Dialog (`mayMerge`) – eine Gruppe des Namens, die erst danach entstand, lehnt den Namen ab.

## Nachtrag: Farbe je Gruppe (2026-12-01)

Frage des Nutzers nach PR #31 (Gruppenköpfe mit eigenen Hintergrund-Tokens): kann jede Gruppe optional eine eigene Farbe bekommen? Protokoll: `docs/work-packages/feat-group-colors.md`.
- **Entschieden (Nutzer, 2026-12-01):** eine feste Palette mit acht Farben (Blau, Grün, Orange, Rot, Lila, Türkis, Pink, Grau) und „Keine“, keine freie Farbwahl – Farben stehen nur als Tokens mit Dunkel-Variante im CSS, freie Farben hätten in einem Modus keinen geprüften Kontrast. Am Kopf ein Streifen von 4 px links und eine leichte Tönung (12 %); die Repo-Zeilen bleiben ohne Farbe (kollidiert sonst mit `.row.repo.open` und den Statusfarben).
- **Entschieden (Nutzer, 2026-12-01, „Vorschläge bestätigt“):** `RepoGroup.Color` ohne neue Version der Konfiguration (bleibt 2): ein älteres RepoBoard liest die Datei weiter und verwirft nur die Farben, wenn es speichert. Mit Version 3 zeigte es ein leeres Board und speicherte nichts – für eine Farbe zu viel. Das Menü bleibt beim Wählen offen, damit der Kopf dahinter jede Farbe gleich zeigt.
- **Entschieden (Nutzer, 2026-12-01, „Die anderen auch bestätigt“):** `GroupColor?` mit `LenientEnumConverter`, ein unbekannter Wert liest sich als keine Farbe; beim Zusammenlegen behält die Zielgruppe ihre Farbe; Farbwerte und Darstellung wie im Protokoll.

## Nachtrag: Reihenfolge der Repos (2026-12-01)

Frage des Nutzers: lassen sich Repos innerhalb einer Gruppe verschieben? Plan mit Claudes Vorschlägen zu den offenen Fragen freigegeben („Ja, so umsetzen“). Protokoll: `docs/work-packages/feat-repo-order.md`.
- **Entschieden (Plan):** Die Reihenfolge der Liste `repos` in `config.json` ist die Reihenfolge auf dem Board; `BoardService` sortiert nicht mehr nach Namen. Kein eigenes Feld, **keine neue Version** (bleibt 2): bisher gespeicherte Dateien sind nach Namen sortiert und lesen sich wie vorher; ein älteres RepoBoard sortiert beim Laden wieder und speichert so – es verliert nur die Reihenfolge.
- **Entschieden (Plan):** Ziehen auf die Zeile eines anderen Repos setzt es davor oder dahinter (die Hälfte unter dem Zeiger, eine Linie zeigt es) und in dessen Gruppe; Ziehen auf einen Kopf wie bisher, das Repo kommt ans Ende der Gruppe. Ohne Maus „Nach oben“/„Nach unten“ im Menü der Zeile, innerhalb der Gruppe.
- **Entschieden (Vorschläge zu den offenen Fragen):** ein neues Repo kommt ans Ende (also ans Ende von „Ohne Gruppe“); Ziehen geht auch ohne Gruppen; „Nach Namen sortieren“ im Menü jeder Gruppe und von „Ohne Gruppe“; wer über das Menü der Zeile in eine Gruppe kommt, steht dort zuletzt – auch beim Zusammenlegen (hinter den Repos der Zielgruppe).
- **Entschieden (Code-Review, 2026-12-01):** ohne Gruppen steht „Alle nach Namen sortieren“ im Menü der Repo-Zeile (es gibt dann kein Gruppenmenü); ein Repo, das auf den Kopf der eigenen Gruppe gezogen wird, wandert ans Ende dieser Gruppe.
- Vorschlag (nicht bestätigt): auch über die Liste zum Anhaken und beim Entfernen einer Gruppe (ans Ende von „Ohne Gruppe“) zuletzt.
