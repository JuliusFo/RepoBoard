# Fix: Beim Hover liegt „Löschen“ unter der Maus (`claude/branch-selection-delete-icon-c14a1a`)

Branch `claude/branch-selection-delete-icon-c14a1a`, 2026-12-01, PR JuliusFo/RepoBoard#32, Release 1.3.0.

Hinweis des Nutzers (2026-12-01, mit Bildschirmfoto): In der Branch-Liste steht „Wechseln“ am rechten Rand. Fährt die Maus darauf, erscheinen Mergen, Rebasen und das Löschen-Symbol – und das Symbol liegt genau dort, wo die Maus ist. „Die Gefahr ist groß, dass man einen Branch löscht.“ (Löschen fragt seit WP-08 nach, ADR 0017; ein Fehlklick löschte also nie direkt.)

## Ursache
- Löschen war der letzte Knopf der Hover-Aktionen und nahm damit den rechten Rand ein.
- Beim Hover fallen Tracking und Datum weg (Review 0.5.0, A26); `.b-actions` rutschte per Auto-Placement eine Grid-Spalte nach links, rechts blieben 2×8 px Abstand der leeren Spalten. „Wechseln“ verschob sich dadurch selbst.

## Gebaut
- `RepoDetailsPanel.razor` und `repoboard.css`: sichtbar Löschen · Mergen · Rebasen · **Wechseln**; „Wechseln“ bleibt am rechten Rand, die Hover-Knöpfe kommen links dazu, Löschen ganz links mit 8 px Abstand (Vorschlag, nicht bestätigt). `.b-actions` steht immer in der letzten Spalte (`grid-column: -2`).
- Im DOM steht „Wechseln“ zuerst (`flex-direction: row-reverse`): Tab erreicht von „Wechseln“ aus Rebasen, Mergen, Löschen, dann die nächste Zeile.
- Regel in `.claude/rules/ui.md` (Bausteine): Hover-Knöpfe kommen links vom festen Knopf dazu, der feste steht im DOM zuerst.

## E2E (2026-12-01)
Testinstanz (`--data-dir` im Scratch-Ordner, Deutsch, 1440×900, DPR 1), ein Test-Repo mit Bare-Remote und vier Branches (einer mit langem Namen, einer auf dem Remote). Echte Maus über `Invoke-RealClick.ps1 -MoveOnly`, Lage per `getBoundingClientRect`.

| Zeile | „Wechseln“ ohne Hover | „Wechseln“ mit Hover | Löschen | Name mit Hover |
|---|---|---|---|---|
| lokaler Branch | 839–908 px | 839–908 px | 670–703 px | 94 px |
| Remote-Branch | 839–908 px | 839–908 px | 670–703 px | 94 px |

- Aktuelle Zeile: keine Knöpfe, unverändert.
- Tab (erstes Tab echt nach Klick auf den Namen, weitere per CDP): Wechseln → Rebasen → Mergen → Löschen → Wechseln der nächsten Zeile.
- Log der Testinstanz: 0 Warnungen/Fehler.

## Nachtrag: Code-Review (2026-12-01)
Der Nutzer: „Alle vier“.
1. K – Tab vorwärts erreichte Löschen nicht mehr (Hover-Knöpfe im DOM vor „Wechseln“): behoben, DOM umgedreht mit `row-reverse`, im E2E geprüft.
2. K – `grid-column: 4` hing an der Spaltenzahl: behoben, `grid-column: -2`.
3. K – Protokoll und Prüfung mit echter Maus fehlten: diese Datei, Zeile im Index, E2E oben.
4. K – Regel stand unter „Blazor im WPF-Host“: nach „Bausteine“ verschoben.

Zweiter Durchgang: alle vier Fixes bestätigt. Neu: 5. K – Shift+Tab aus der nächsten Zeile erreicht die Hover-Knöpfe nicht (vorher rückwärts Mergen und Rebasen). Der Nutzer: „Nur Regel ergänzen“ – kein Code, die Regel nennt es als gewollt.

Vorher schon da – der Nutzer: „Ja, beide hier erledigen“ (statt Backlog):
- V1 – „Verwerfen“ in der Dateiliste erschien beim Hover am rechten Ende der Zeile, der Pfad-Knopf (bis zum Zeilenende) schrumpfte. Nachgestellt mit echter Maus: Maus bei x = 500 auf dem Ende des Pfads, ohne Hover Pfad 126–510 px; mit Hover Pfad 126–479 px, „Verwerfen“ 485–510 px, unter der Maus `f-discard`. Gilt auch für kurze Pfade. Behoben: `visibility: hidden` statt `display: none` – der Knopf behält seinen Platz (Pfad immer 126–479 px), nimmt unsichtbar weder Klick noch Tab; Fokus auf dem Pfad zeigt ihn, Tab erreicht ihn als nächstes (geprüft).
- V2 – Hover über die aktuelle Branch-Zeile blendete Tracking und Datum aus, obwohl dort keine Knöpfe erscheinen. Behoben: `.branch-item:not(.current)`; mit echter Maus geprüft (aktuelle Zeile zeigt das Datum, andere Zeilen blenden es weiter aus).
