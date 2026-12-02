# ADR 0021: Detailansicht eines Repos als Seite über dem Board, kein zweites Fenster

- Status: **Vorschlag (nicht bestätigt)**. Die Detailansicht selbst und ihr Zuschnitt sind Entscheidungen des Nutzers (2026-12-02, „Ja, wie empfohlen“ auf den Plan); dass sie eine Seite ist und kein Fenster, hat Claude empfohlen – der Nutzer hat den Plan damit freigegeben, die Form aber nicht eigens bestätigt.
- Datum: 2026-12-02
- Paket: WP-29 (Protokoll `docs/work-packages/wp-29-repo-view.md`), Branch `wp/29-repo-view`
- Bezug: WP-28 (Einstellungsseite, dasselbe Muster), ADR 0020 (HWND-WebView2, Airspace)

## Kontext

Die geöffnete Zeile zeigt Änderungen, Diff, Branches, Historie und Stash in der Höhe einer Tabellenzeile. Bei Merge-Konflikten, langen Dateilisten oder beim Durchsehen eines Commits reicht der Platz nicht (Hinweis des Nutzers, 2026-12-02). Gebraucht wird eine Ansicht eines Repos mit der ganzen Fensterfläche.

## Entscheidung

- Die Detailansicht ist eine **Seite im selben Fenster** (`RepoPage`), wie die Einstellungen (WP-28): sie liegt über Kopfzeile und Tabelle, das Board bleibt dahinter stehen (`inert`, `aria-hidden`; offene Zeilen und Scroll-Position bleiben), das Aktivitätsprotokoll bleibt sichtbar. Dialoge und Menüs liegen über ihr.
- **Eine Seite zugleich**, keine Reiter für mehrere Repos (Entscheidung des Nutzers).
- Sie **ergänzt** die geöffnete Zeile, ersetzt sie nicht (Entscheidung des Nutzers); beide nutzen dieselben Abschnitts-Komponenten. Zeigen beide dasselbe Repo, liest das Board dessen Details, bis die letzte der beiden zu ist (`DetailsDemand<T>`).
- **Zugänge:** Knopf in der Zeile, Eintrag im Repo-Menü, „Konflikte lösen“ am Branch-Badge, solange eine Operation Konflikte hat. Kein Doppelklick (der Klick auf die Zeile klappt sie, `dblclick` feuert im Host nicht) und kein automatisches Öffnen bei einem Konflikt (Entscheidungen des Nutzers).
- **Zurück:** „Board“ oder Esc, der Fokus auf die Zeile des Repos (wie das Zahnrad nach den Einstellungen). Die Seite schließt, wenn ihr Repo vom Board geht oder ein Klick auf eine Benachrichtigung das Board braucht.

## Begründung

- **Kein zweites Fenster:** Ein WPF-Fenster bräuchte eine zweite `BlazorWebView` mit eigenem WebView2-Prozessbaum, eigener Kultur- und Theme-Übergabe, eigenem Infobereich-Verhalten und eigenem Fokus- und Schließ-Lebenszyklus; der `BoardService`-Takt (`Changed`, nur die Shell abonniert) müsste in zwei Renderer. Die Seite nutzt Shell, Dialoge, Benachrichtigungen und Aktivitätsprotokoll unverändert.
- **Gleiche Form wie die Einstellungen:** ein Muster für „Seite über dem Board“, mit denselben Fallen schon gelöst (`inert`, Protokoll sichtbar, Fokus zurück).
- **Kein Ersatz der Zeile:** Stagen, Commit oder ein kurzer Diff bleiben in der Liste möglich, ohne das Board zu verlassen.

## Folgen

- Die Abschnitte der geöffneten Zeile sind eigene Komponenten (`OperationBar`, `ChangeList`, `CommitBox`, `StashSection`, `BranchList`, `HistoryList`); `RepoDetailsPanel` ist der Behälter. Die offene Rückfrage hält `RepoQuestions` je Ansicht.
- Esc auf der Seite geht zurück; Bereiche mit eigenem Esc (Diff, Commit, Eingabefelder, Dialoge) halten die Taste mit `stopPropagation`, die Rückfrage steht außerhalb des Seiten-Elements. Fällt der Fokus auf den Body (Rückfrage zu, Knopf mit dem Status weg), holt die nächste Taste ihn auf die Seite (`dom.js` `pageKeys`, E2E WP-29).
- Zwei Fenster nebeneinander (ein Repo neben dem Board, zwei Repos nebeneinander) gehen damit nicht. Käme der Wunsch, wäre ein zweites Fenster ein neuer ADR.

## Verworfen

- **Zweites Fenster je Repo:** siehe Begründung; dazu Airspace-Fragen bei mehreren HWND-WebViews (ADR 0020) und ein zweiter Ort für Tastatur und Fokus.
- **Die geöffnete Zeile vergrößern** (bis zur Fensterhöhe): die Zeilen darunter rutschen weg, und Kopfzeile und Tabellenkopf nehmen weiter Platz; ein Konflikt mit vielen Dateien bleibt eng.
- **Dialog über dem Board:** ein Dialog fängt Tab und Esc (`ModalFrame`), die Seite braucht aber selbst Dialoge (Rückfragen) – zwei Ebenen Modal.
