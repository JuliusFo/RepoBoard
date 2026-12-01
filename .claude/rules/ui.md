---
paths:
  - "src/RepoBoard.UI/Components/**"
  - "src/RepoBoard.UI/*.razor*"
---

# UI – Muster und Fallen

Zustand und testbare Logik: `ui-state.md`; CSS: `ui-css.md`; WPF-Host: `app-host.md`. Die Fallen unten stammen aus FerretSharp (dort mit echter Maus gefunden).

## Ordner
- Komponenten liegen nach Bereich in `Components/` (Common, Board, Update, Settings); der Ordner ist der Namespace, ein neuer Ordner kommt in `_Imports.razor`. Die `.cs`-Helfer (`BoardComponent`, `Icons`) behalten `RepoBoard.UI.Components`.

## Ausnahmen und Rendern
- Komponenten erben von `BoardComponent`. Click-Handler laufen über `GuardAsync`/`Guard` (Fehler ins Aktivitätsprotokoll statt Blazor-Fehlerleiste); Arbeit, die nicht aus einem Blazor-Event startet (Timer, Dienst-Ereignis), über `Fire(...)`, nie `_ = …`. Ein Abbruch darf nie entkommen: der WPF-Dispatcher wirft ihn sonst als „Unerwarteter Fehler“ neu (FerretSharp `fixes-guard-cancel`).
- Ein Kind, das einen Wert des Elternteils zeigt und ändert (Schalter), meldet die Änderung als `EventCallback<T>`, nicht als `Func<T, Task>`: nur der Callback rendert den Empfänger neu (FerretSharp R6b, `Toggle`).
- `BoardService.Changed` feuert von beliebigen Threads und in Schüben: nur die Shell abonniert, rendert einmal je Schub (`OnBoardChanged`); Kinder rendern mit ihr. Wer selbst abonniert, meldet sich im `Dispose` ab.
- „Kinder rendern mit ihr“ gilt nur für Kinder **mit Parametern**: ein Kind ohne Parameter, das `Board` selbst liest, bleibt beim Rendern der Shell stehen. Was es vom Board zeigt, als Parameter übergeben (Review WP-02, `SettingsMenu`).
- Lange Listen (Diff bis 5 000 Zeilen): die Zeile als eigene Komponente mit `ShouldRender`, sonst rendert jede kleine Änderung (eine gewählte Zeile) alle Zeilen samt neuer Event-Handler neu (~110 ms je Klick, Review WP-25, `DiffLineView`).

## Bausteine
- Icons nur aus `Icons.cs` (`@Icons.X`), nie als eigenes SVG im Markup. Ein Icon steht für genau eine Bedeutung (Summary in `Icons.cs`); neue aus Lucide 1.55 unverändert kopieren, möglichst aus FerretSharps `Icons.cs`.
- Tooltips immer als `title`-Attribut (auch an deaktivierten Knöpfen), keine eigenen Tooltip-Komponenten.
- Ein `string`-Parameter einer Komponente bekommt seinen Wert mit `@`: `Error="@_error"`. Ohne `@` übergibt Razor den Text wörtlich – nur bei Parametern anderer Typen ist `Diff="_diff"` ein Ausdruck. Der Diff zeigte so „_error“, und es baute ohne Warnung (E2E Review 0.4.0).
- Ohne Gruppen hat das Board weder Köpfe noch Gruppenmenü: was dort steht, braucht dann einen anderen Platz (Menü der Repo-Zeile), und Texte reden dann nicht von „seiner Gruppe“. Repos in der Reihenfolge des Boards zeigen über `BoardSections.BoardOrder`, nicht `Board.Repos` – die Liste mischt die Gruppen (Code-Review feat/repo-order).
- Jeder sichtbare Text aus `BoardText` (bzw. Core-Sätze direkt aus `SyncText`), nie im Markup festgeschrieben.
- Knöpfe, die erst beim Hover erscheinen, kommen **links** vom festen Knopf dazu; der Knopf, den die Maus ansteuert, bleibt stehen – sonst rutschte in der Branch-Liste „Löschen“ unter die Maus, die auf „Wechseln“ zielte (Hinweis des Nutzers, 2026-12-01). Im DOM steht der feste Knopf trotzdem zuerst (`flex-direction: row-reverse`): Tab springt sonst von ihm in die nächste Zeile, an den Knöpfen vorbei, die erst sein Fokus zeigt (Code-Review des Fixes). Rückwärts (Shift+Tab) erreicht man sie nur über den festen Knopf, nicht aus der nächsten Zeile – gewollt, eine Richtung genügt (Entscheidung des Nutzers, 2026-12-01). Vorschlag (nicht bestätigt): gefährliche Knöpfe stehen dabei abgesetzt am weitesten vom festen Knopf weg.

## Blazor im WPF-Host (WebView2)
- **Kein `@ondblclick`:** der Host reicht beim zweiten Klick das Mouse-down doppelt weiter, `dblclick` feuert nie. Doppelklick über `@onclick` mit `e.Detail >= 2`.
- Kein `auxclick`-Event: `@onauxclick` wird still als HTML-Attribut ausgegeben. Mittelklick über `@onmouseup` mit `e.Button == 1`.
- Native `<select>`: die Auswahl über `value` am `<select>` setzen, nicht `selected=` an der Option.
- Listen, deren Einträge Eingabefelder haben (Checkbox) und wandern oder verschwinden, bekommen `@key` – sonst setzt Blazor das Element eines verschwundenen Eintrags für den nächsten ein, samt dem Häkchen, das der Klick gesetzt hat (E2E Review WP-05, Dateiliste). Schlüssel müssen unter dem gemeinsamen Elternteil eindeutig sein (`s:`/`u:` + Pfad).
- **UI-Kultur nur synchron setzen** (`Program.Main`): `CurrentUICulture` gehört zum `ExecutionContext`, eine Änderung in einer async-Methode wird beim Verlassen zurückgenommen.
- Text aus einem Repo (Diff, Commit-Nachricht, Pfade, Branch- und Ref-Namen, Autoren – auch in Dialogen) über `VisibleText.Of` anzeigen: Unicode-Richtungszeichen ordnen eine Zeile sonst um (Review 0.4.0, A24) – nur auf dem Bildschirm, nie im Diff, aus dem ein Patch entsteht.
- Ein Dialog oder Menü nimmt beim Öffnen den Fokus (`FocusQuietlyAsync`) und schließt mit Esc; ein Fokus auf ein Element, das ein neuer Status gerade entfernt hat, wirft – daher immer über `FocusQuietlyAsync` (Review 0.4.0, A27, A30).
- Jeder Dialog steht in `ModalFrame` (Hintergrund, Rolle, Esc, Fokus beim Öffnen, Tab bleibt drin über zwei Fokuswächter) – Tab lief sonst auf die Knöpfe der Zeilen dahinter, Enter startete einen Pull (Review 0.5.0, A25, B8). Wechselt ein Dialog seinen Inhalt (zweiter Schritt), ruft er `ModalFrame.FocusAsync`. Pfade in einer Rückfrage über `PathList` (immer mit `VisibleText`).
- Ein Bestätigungsknopf, an dessen Stelle nach dem Klick ein zweiter erscheint, ignoriert `MouseEventArgs.Detail >= 2`: sonst beantwortet der zweite Klick eines Doppelklicks die zweite Frage ungelesen (Review 0.5.0, A7). Ebenso der Hintergrund des `ModalFrame`: mit echter Maus zeichnet Blazor zwischen den Klicks neu, ein kleinerer zweiter Schritt ließ den zweiten Klick auf den Hintergrund fallen und schloss den Dialog – per CDP nicht zu sehen (E2E R2). Eine Rückfrage, die vorher liest, ersetzt nie eine offene (`Asking`/`Open` in `RepoDetailsPanel`, A8), und sie trägt ihre Aktion selbst (B10).
- Häkchen-Listen über `PickSelection<T>` in `UI/State` (B9).
- **Menüs wie in FerretSharp** (WP-27): „⋯“ über `MenuButton`, Rechtsklick über `ContextMenuHost` (beide in `PopoverMenu`: Hintergrund, Esc, ↑ ↓, im Fenster gehalten); Inhalt aus `QuickBar`/`QuickAction` (Symbol mit Beschriftung), `MenuEntry` und `.menu-chip`. Ein Menüeintrag schließt das Menü, bevor er handelt. `PopoverMenu` hält Klick, Rechtsklick, Pointer-Down und Tasten im Menü – sonst klappte die Zeile darunter auf oder begann zu ziehen; Tab kreist im Menü (sonst Enter auf den Zeilenknöpfen dahinter), und ein leeres `title` an Menü und Hintergrund, weil ein Menü in einer Zeile sonst deren Tooltip erbt (Code-Review WP-27). Icons an diese Bausteine über `Icons.Fragment(…)` (`MarkupString` nur in `Icons.cs`, `ArchitectureTests`).
- **Einstellungsseite** (WP-28, wie FerretSharp): eine neue Einstellung ist eine Zeile `SettingsChoice` (Werte) oder `SettingsAction` (Knopf) mit eigenem `SettingKey` **und** ein Eintrag in `SettingsCatalog.Entries` – sonst verschwindet sie bei jeder Suche (`SettingsCatalogTests` prüft jeden Schlüssel). Hinweise unter einer Zeile tragen `Filter.HideClass(key)`. Die Seite liegt nur über Kopfzeile und Tabelle (`.board-area`, `inert`), nicht über dem Aktivitätsprotokoll: dort erscheinen Fehler aus `Guard` und Meldungen der Seite – verdeckt waren sie unsichtbar (Code-Review WP-28). Dialoge (z-index 20) und Menüs liegen über ihr (5).
- Ein Dialog mit Eingabefeld gibt `ModalFrame.InitialFocus` das Feld: im eigenen `OnAfterRender` fokussiert, holte `ModalFrame` den Fokus danach auf die Box zurück (E2E WP-27).
- **Ziehen mit Pointer-Events, nicht HTML5-Drag-and-drop** (`wwwroot/js/dom.js` `dragToDrop`/`dragAfter`, über `DomModule`; aus FerretSharp, wo die WebView in einem Composition-Control ohne OLE-Ziehen sitzt; mit dem HWND-WebView2 aus ADR 0020 bleiben sie, gleicher Code wie dort). Was auch Klicks nimmt (der Name einer Repo-Zeile), zieht erst ab 5 px (`dragAfter`). Ein Ziel mit `data-drop-sides` (Repo-Zeile) nimmt „davor/dahinter“ nach der Hälfte unter dem Zeiger, das Ergebnis beginnt mit `<`/`>` (`BoardSections.ParseRepoDrop`). Die Maus hält das HWND-WebView2 selbst wie ein Browser, auch außerhalb des Fensters (`HoldMouseWhileDragging` ging mit ADR 0020). Ziehen mit echter Maus prüfen (`Invoke-RealClick.ps1 -ToX/-ToY`; WP-11).
