# Feature: Farbe je Gruppe

Branch `feat/group-colors`, 2026-12-01, noch nicht veröffentlicht (CHANGELOG › Unreleased). Nachtrag zu ADR 0018.

Frage des Nutzers nach PR #31 (eigene Hintergrund-Tokens für die Gruppenköpfe): kann jede Gruppe optional eine eigene Farbe bekommen?

## Entscheidungen des Nutzers (2026-12-01)
- Feste Palette mit **acht Farben** (Blau, Grün, Orange, Rot, Lila, Türkis, Pink, Grau) plus „Keine“ – keine freie Farbwahl.
- Anzeige: **Streifen am linken Rand des Gruppenkopfs plus leichte Tönung** des Kopfs; die Repo-Zeilen bleiben ohne Farbe.
- Auf Claudes Vorschläge („Vorschläge bestätigt, Version 2 und Menü offen lassen“):
  - **Keine neue Version der Konfiguration** (`BoardConfig.CurrentVersion` bleibt 2): ein älteres RepoBoard ignoriert `color` beim Lesen und verwirft es erst beim Speichern. Mit Version 3 zeigte RepoBoard ≤ 1.2 ein leeres Board und speicherte nichts (`JsonFileState.Newer`) – für eine Farbe zu viel.
  - Das Menü **bleibt offen**, wenn man eine Farbe wählt: der Kopf dahinter zeigt sie gleich, ein weiterer Klick probiert die nächste. Alle anderen Menüeinträge schließen vorher.
- Auf Claudes weitere Vorschläge („Die anderen auch bestätigt“):
  - Unbekannter Farbname, Zahl außerhalb der Palette, Objekt oder Liste → keine Farbe, die Gruppe bleibt (`LenientEnumConverter`, `ConfigStore.Normalize`).
  - Zusammenlegen beim Umbenennen: die Zielgruppe behält ihre Farbe (wie Platz und Zuklapp-Zustand).
  - Farbwerte: hell an Open-Color angelehnt, Grün/Orange/Blau dunkler gewählt; jede Farbe hat als Streifen mindestens 3:1 gegen den getönten Kopf (gerechnet gegen `--surface-2`, `--hover` und das `--group-head` aus PR #31, hell und dunkel), der Gruppenname auf der Tönung mindestens 11:1.
  - Streifen und Tönung als `background-image` über der Hintergrundfarbe: so bleiben Hover, das offene Menü und die Hintergründe aus PR #31 darunter sichtbar; ein `box-shadow` hätte die Einfügelinie beim Ziehen (`drop-line`) verdrängt. Beim Ablegen eines Repos (`drop-into`) entfällt die Tönung.

## Gebaut
- `Core/Repos/BoardConfig`: `GroupColor` (Namen sind die Werte in der Datei und im `data-color`), `RepoGroup.Color`; `ConfigStore.Normalize` setzt Unbekanntes auf `null`.
- `Core/Board/BoardService.Groups.SetGroupColorAsync` (unter `_groupsLock`, wie Einklappen; ein Wert außerhalb der Palette wirft).
- `UI/State/GroupColors` (Reihenfolge, Name, Attributwert), `GroupMenu` (Abschnitt „Farbe“: Chip „Keine“ und runde Felder, `menuitemradio` mit `aria-checked`, Tooltip mit dem Namen), `GroupHeader` (`data-color`), `repoboard.css` (Tokens `--group-<farbe>` hell und dunkel, Regeln je `data-color`, Streifen und Tönung, Felder im Menü), Texte in `BoardText` (Englisch, Deutsch).
- Tests: `BoardGroupTests.A_groups_color_is_kept_and_can_be_taken_away`, `ConfigStoreTests.A_groups_color_is_written_as_its_name_and_an_unknown_one_reads_as_none`, `GroupColorsTests` (Name je Farbe, Attribut, Token hell/dunkel und Regel je Farbe im CSS).

## Geprüft
- `dotnet build -warnaserror`, `dotnet test`: 842 grün; `tools/linux/Test-Linux.ps1` grün.
- E2E (Testinstanz im Scratch, vier Scratch-Repos, drei Gruppen, 1440×900, eingeschleuste Eingabe kommt durch): hell/Deutsch – Streifen und Tönung an „Work“ (Blau) und „Tools“ (Türkis), „Private“ ohne; Menü per echtem Klick auf „⋯“, Türkis markiert, Tönung bleibt bei offenem Menü; Klick auf Pink → Kopf pink, `config.json` `"color": "pink"`, Menü offen mit Pink markiert; Klick auf „Keine“ → `color` fehlt in der Datei. Dunkel/Englisch – Kopf und Menü (Texte „Color“, „None“). Log: 0 Warnungen/Fehler.
- **Nicht geprüft:** die Tastatur im Farbabschnitt (↑/↓/Tab laufen über alle Knöpfe des Menüs, `menuKeys`); mit PR #31 zusammen (dort andere Kopf-Hintergründe – Kontrast gerechnet, nicht angesehen).

## Zu testen beim Nutzer
- Farben im eigenen Board ansehen (hell und dunkel), ob die Tönung stark genug ist (12 %) und die acht Farben gut unterscheidbar sind.
- Nach dem Merge von PR #31: Köpfe mit und ohne Farbe nebeneinander.
