# ADR 0005: Oberfläche in Englisch und Deutsch

- Status: akzeptiert (Entscheidung des Nutzers, 2026-11-22, Review 0.4.0); übernommen aus FerretSharp (ADR 0017 dort)
- Datum: 2026-11-20

## Entscheidung

- Jeder sichtbare Text steht in typisierten resx-Dateien: `Resources/<Bereich>Text.resx` (Englisch, neutrale Sprache) und `<Bereich>Text.de.resx` (Deutsch). Der Build erzeugt die Klassen (`Directory.Build.targets`), ein fehlender Schlüssel ist ein Compilerfehler. `ResourceTests` prüfen beide Sprachen, gleiche Platzhalter und Kommentare an Platzhaltern.
- Die Sprache: `--lang=en|de`, sonst Deutsch auf einem deutschen Windows und Englisch sonst (`CommandLine.UiCulture`). Eine Einstellung in der App kam mit der Einstellungsseite (Nachtrag WP-28).
- Nur `CurrentUICulture` wird gesetzt, synchron in `Program.Main`; Zahlen und Daten behalten das Format von Windows.
- Git-Begriffe bleiben auch im Deutschen englisch (Branch, Commit, Fetch, Pull, Push, Stage).

## Nachtrag WP-28 (2026-12-01, Entscheidung des Nutzers)

- Die Sprache ist in den Einstellungen wählbar (Darstellung › Sprache): Wie Windows, English, Deutsch; sie gilt nach einem Neustart. Reihenfolge: `--lang`, dann die Einstellung, dann Windows (`CommandLine.UiCulture`). `Program.Main` liest die Einstellung vor der UI-Kultur (`ConfigStore.ReadSettingsAsync`), weiter synchron.
- Die Namen der Sprachen stehen in ihrer eigenen Sprache („English“, „Deutsch“), „Wie Windows“ ist übersetzt (Vorschlag, nicht bestätigt; wie FerretSharp).
