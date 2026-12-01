# WP-27: Gruppenverwaltung wie in FerretSharp

Branch `wp/27-group-menus`, 2026-12-01, noch ohne Release. Nachtrag zu ADR 0018.

Wunsch des Nutzers (2026-12-01): „Können wir die Gruppen-Verwaltung wie in FerretSharp machen, damit sich die beiden Programme ähnlich anfühlen?“ Vorbild ist FerretSharp WP-66 (Verbindungsgruppen, `docs/work-packages/wp-66-connection-groups.md` dort). Der zweite Gedanke des Nutzers – die Einstellungen wie in FerretSharp – steht als eigenes Paket im Backlog.

## Plan (vom Nutzer freigegeben: „Ja, umsetzen“, 2026-12-01)
1. Menü-Bausteine aus FerretSharp übernehmen: `PopoverMenu`, `MenuButton`, `ContextMenuHost`, `QuickBar`, `QuickAction`, `MenuEntry` und das CSS dazu.
2. Gruppenkopf schlank wie in FerretSharp: der Kopf selbst wird gezogen (kein Griff), „⋯“ und Rechtsklick öffnen das Menü. Die Schalter für Auto-Fetch/Auto-Pull sowie Fetch und „Aktualisieren“ bleiben im Kopf (oft gebraucht, in FerretSharp ohne Gegenstück).
3. Gruppenmenü: Fakten im Kopf, Leiste mit Umbenennen, Repos holen…, Nach oben, Nach unten; „Gruppe entfernen“ als Zeile.
4. Umbenennen im Dialog statt im Kopf; ein vorhandener Name legt nach einem Hinweis zusammen.
5. Menü an der Repo-Zeile (Rechtsklick und „⋯“), vorerst nur „In Gruppe verschieben“: Chips, „Ohne Gruppe“, „+ Neue Gruppe…“.
6. Bewusst anders als FerretSharp: „Neue Gruppe“ unter der Tabelle und leere Gruppen bleiben (Ziel zum Hineinziehen); der Dialog mit Häkchen bleibt als „Repos holen…“.

## Entscheidungen in der Umsetzung
Vorschläge von Claude (nicht bestätigt), wo der Plan nichts sagte:
- **Core:** `BoardService.PlanRename` rechnet, was ein Umbenennen täte (`GroupRename`: Ziel in der Schreibweise der anderen Gruppe, zusammenlegen ja/nein, wie viele Repos). `RenameGroupAsync(…, mayMerge, …)` legt nur zusammen, wenn der Dialog es angekündigt hat; eine Gruppe dieses Namens, die erst danach entstand, lehnt den Namen ab (wie die Regel „was die Rückfrage zeigte, prüft das Tor noch einmal“). Die Zielgruppe behält Platz und Zuklapp-Zustand. `MoveGroupByAsync` rechnet „nach oben/unten“ in der Sperre vom aktuellen Stand aus – zwei schnelle Klicks zählen beide (FerretSharp, Review WP-66, K4). `SetNewGroupAsync` legt die Gruppe am Ende an oder nimmt eine vorhandene gleichen Namens.
- **Menüs:** wie FerretSharp; „Nach oben/unten“ schließt das Menü (der Kopf wandert sonst unter dem offenen Menü weg). Das Repo-Menü zeigt Branch, Gruppe und Pfad im Kopf. Worktrees haben kein Menü (sie gehen mit ihrem Repo).
- **Ziehen:** der Gruppenkopf über `dragAfter` (erst ab 5 px), sodass ein Klick weiter zuklappt; Schalter und Knöpfe im Kopf starten kein Ziehen.
- **Icons in Menüs:** `QuickAction`/`MenuEntry` nehmen ein `RenderFragment` (`Icons.Fragment`), weil `ArchitectureTests.Markup_comes_only_from_the_icons` `MarkupString` außerhalb von `Icons.cs` verbietet.
- **Fokus im Dialog:** `ModalFrame.InitialFocus` – das Feld bekam den Fokus sonst nicht zuverlässig, weil `ModalFrame` danach die Box fokussierte.
- **Aktionsspalte** 300 → 330 px (Tabelle mindestens 1270 px): mit „⋯“ stieß der Fetch-Knopf an den Auto-Pull-Schalter.
- `GroupNameInput` und das Griff-Icon sind weg; neu aus Lucide 1.55 (über FerretSharps `Icons.cs`): `ellipsis`, `arrow-up`, `arrow-down`.

## Gebaut
- **Core:** `BoardService.PlanRename`, `RenameGroupAsync(mayMerge)`, `MoveGroupByAsync`, `SetNewGroupAsync`, `GroupRename`.
- **UI-State:** `MenuPlacement`, `BoardSections.Facts`.
- **UI:** `Components/Common` (`PopoverMenu`, `MenuButton`, `ContextMenuHost`, `QuickBar`, `QuickAction`, `MenuEntry`, `ModalFrame.InitialFocus`, `Icons`), `Components/Board` (`GroupHeader` umgebaut, `GroupMenu`, `GroupNameDialog`, `RepoMenu`, `RepoRow` mit Menü), `Shell` (Rechtsklick-Menüs, Dialog, Ziehen am Kopf), `dom.js` (`viewportSize`, `placeBelow`, `menuKeys`), CSS.
- **Tests:** Core `BoardGroupTests` (Zusammenlegen nur mit Zustimmung, nach oben/unten mit schnellen Klicks, neue Gruppe für ein Repo); UI `BoardSectionsTests` (Fakten).

## E2E (2026-12-01)
Eigene Instanz (`--data-dir`, Scratch-Repos `api`, `web`, `blog`, `tools`, Gruppen Work/Private, `--lang=de`, dunkel), Klicks und Ziehen mit echter Windows-Eingabe (`Invoke-RealClick.ps1`, Stufe 3), Text per CDP:
- Rechtsklick auf den Kopf „Work“ öffnet das Gruppenmenü (Fokus im Menü, „Nach oben“ deaktiviert), der Kopf klappt dabei nicht zu. „Nach unten“ → Reihenfolge Private, Work in Seite und `config.json`.
- Kopf „Work“ auf „Private“ gezogen → Work wieder vorn, nicht zugeklappt; ein einfacher Klick klappt zu und wieder auf (gespeichert).
- „⋯“ der Zeile „tools“ öffnet das Repo-Menü, die Zeile klappt nicht auf. Rechtsklick → „Neue Gruppe…“ → Dialog mit Fokus im Feld, „work“ → Hinweis „gibt es schon“, „Verschieben“ → tools in Work.
- „Umbenennen“ von Work auf „private“ → Hinweis zum Zusammenlegen mit 3 Repos, „Zusammenlegen“ → eine Gruppe Private mit allen vier.
- Rechtsklick + ↓ fokussiert „Umbenennen“; Rechtsklick + Esc schließt.
- **Gefunden und behoben:** Aktionsspalte zu schmal (siehe oben); das Feld im Dialog hatte keinen Fokus.
- Log ohne `[ERR]`/`[WRN]`.
- **Nicht geprüft:** „Gruppe entfernen“ und „Repos holen…“ aus dem Menü (unveränderte Wege aus WP-11), helles Theme, Englisch.

## Nachtrag: Code-Review (2026-12-01)
Unabhängiger Reviewer über den Branch (`6bf0011..6accd84`), ein zweiter Durchgang über die Fixes (`6accd84..5963614`). Kein S-Befund. Entscheidung des Nutzers: „Alle beheben“.
1. **M1 – Doppelklick auf einen Menüeintrag trifft die Zeile darunter (Verdacht):** nicht nachgestellt, nichts geändert. Auf dem alten Build mit echter Windows-Eingabe (`Invoke-RealClick.ps1 -Clicks 2`, Abstand 60, 200 und 400 ms über das neue `-GapMs`) auf einen Gruppen-Chip und „Nach unten“ gedoppelt; unter dem Punkt lag danach der Pull-Knopf einer Zeile ohne Upstream, der beim Einzelklick sichtbar „kein Upstream“ meldet – beim Doppelklick nie. Ein schon gebauter Klickschutz in `dom.js` ist wieder heraus.
2. **K1 – Menü erbt Tooltip, Mauszeiger und Hover seiner Zeile:** behoben (`title=""` an Hintergrund und Menü, `cursor: default`, `:hover:has(.popover)`); mit echter Eingabe nachgeprüft.
3. **K2 – lange Namen ohne Tooltip:** behoben (Kopfname, Menüköpfe, über `VisibleText`).
4. **K3 – `MenuPlacement` ohne Test:** `MenuPlacementTests`.
5. **K4 – Tab verließ das offene Menü:** behoben, Tab und Shift+Tab kreisen in `menuKeys`; mit echter Taste nachgeprüft.
6. **K5 – Leerzeile im CHANGELOG:** behoben.
7. **Vorher schon da – abgelehnter Name roh in der Meldung:** behoben, `GroupNameDialog` zeigt die Meldung über `VisibleText`.
8. **Zweiter Durchgang:** Leerzeile am Ende von `dom.js` entfernt; dieser Nachtrag und zwei Halbsätze in `.claude/rules/ui.md`.

## Offen
- Weitere Einträge im Repo-Menü (Ordner, Terminal, Editor, Entfernen) wie in FerretSharps Verbindungsmenü? – Backlog.
- Einstellungen wie in FerretSharp – eigenes Paket (Backlog).
