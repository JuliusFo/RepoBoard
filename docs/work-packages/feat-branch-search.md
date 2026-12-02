# Feature: Suche in der Branch-Liste

Branch `claude/branch-list-search-c2c1d9` (PR #38), 2026-12-02, noch nicht released.

Wunsch des Nutzers: „Ich hätte gerne dass man in der Branch-Liste auch suchen kann.“

## Entscheidungen
- Vom Nutzer: nur der Wunsch oben; die Form hat Claude als einfachste Variante gebaut (CLAUDE.md §6).
- Vorschlag (nicht bestätigt): ein Suchfeld in eigener Zeile unter „Neuer Branch“ (zuerst im Kopf neben „Aufräumen …“, nach dem Code-Review verschoben, siehe unten).
- Vorschlag (nicht bestätigt): Treffer, wenn der Name den Text enthält – ohne Groß-/Kleinschreibung, Leerzeichen außen zählen nicht, wie die Suche des Boards (`BoardFilter.MatchesSearch`). Entfernte Branches mit Remote-Präfix: „origin/“ findet nur sie.
- Vorschlag (nicht bestätigt): der aktuelle Branch wird mitgefiltert, er bleibt nicht immer stehen.
- Vorschlag (nicht bestätigt): Esc leert das Feld; die Suche ist Seitenzustand je geöffneter Zeile (Zuklappen leert sie), Anlegen eines Branches leert sie.

## Gebaut
- `UI/State/BranchTools.Matching` (Filter, gleiche Liste bei leerer Suche) und `BranchTools.Key` (`@key` der Zeile, `l:`/`r:` + Name).
- `UI/Components/Board/RepoDetailsPanel`: Feld (`.search`-Optik, `.branch-search`), Leermeldung, Esc, Leeren nach dem Anlegen, `@key` an den Zeilen.
- Texte `BranchSearch_Placeholder`, `BranchSearch_Label`, `BranchSearch_NoMatch` (Englisch, Deutsch); README, CHANGELOG, `docs/architecture.md` §2.
- Tests: `BranchToolsTests.The_branch_search_finds_names_that_contain_it_case_ignored_in_the_order_of_the_list`, `A_local_branch_named_like_a_remote_one_gets_a_row_key_of_its_own`.

## Geprüft
- `dotnet build -warnaserror`, `dotnet test`: 926 grün.
- E2E (Testinstanz im Scratch, ein Scratch-Repo mit lokalen und entfernten Branches, Deutsch/dunkel): Tippen filtert, Esc leert, Leermeldung; bei 1000 px Breite ist das Feld 326 px breit (Bereich 348 px); Suche „zzz“, dann Branch anlegen → Suche leer, neuer Branch sichtbar; Tastatur auf „Mergen“ von `fix/crash`, Branch darüber per git angelegt → Fokus bleibt (ohne `@key` gegengeprüft: Fokus sprang auf „Mergen“ von `feat/search`). Log ohne Warnungen/Fehler.
- **Nicht geprüft:** echte Windows-Eingabe (getippt und Tab per CDP; neue Mausinteraktion gibt es nicht); hell.

## Zu testen beim Nutzer
- Ob die Suche in eigener Zeile gut sitzt oder lieber in den Kopf soll, und ob der aktuelle Branch immer stehen bleiben soll.

## Nachtrag: Code-Review (2026-12-02)
Entscheidung des Nutzers: „All, incl. @key“; den zweiten Durchgang selbstständig umsetzen.
1. Feld im Kopf bei 1000 px nur ~70 px breit (geschätzt) → behoben: eigene Zeile unter „Neuer Branch“ (gemessen 326 px). Gemessen war der Bereich bei 1000 px 348 px breit (die Tabelle wird breiter als das Fenster), im Kopf wären also ~160 px geblieben – der Befund war zu hoch geschätzt, die eigene Zeile bleibt trotzdem.
2. `aria-label` übernahm das „…“ des Platzhalters → behoben: eigener Text `BranchSearch_Label`.
3. Neuer Branch blieb unsichtbar, wenn die Suche ihn ausfilterte → behoben: Anlegen leert die Suche (E2E).
4. Kein Protokoll → behoben: diese Datei.
5. `Trim()` je Branch → behoben: einmal.
6. (vorher schon da) Zeilen ohne `@key`, Fokus auf „Mergen“ wanderte zu einem anderen Branch → behoben, E2E reproduziert und mit Fix geprüft; Schlüssel mit `l:`/`r:` getestet.
- Zweiter Durchgang: `docs/architecture.md` nannte noch das Feld im Kopf, CHANGELOG und Regel waren enger als der Fehler (jeder fokussierte Knopf, auch bei gelöschten Branches und nach einem Fetch) → beide angepasst.
- Verworfen: `role="status"` an der Leermeldung – die App nutzt es nirgends, auch nicht an der gleichen Meldung des Boards.
