# WP-28: Einstellungsseite wie in FerretSharp

Branch `wp/28-settings-page`, 2026-12-01, noch ohne Release. Nachtrag zu ADR 0005.

Wunsch des Nutzers (2026-12-01, im Backlog seit WP-27): die Einstellungen wie in FerretSharp. Vorbild ist FerretSharps `SettingsPage` (WP-34 dort: Bereichsliste und Suche; R6b: je Abschnitt eine Komponente, `SettingsChoice`).

## Entscheidungen des Nutzers (2026-12-01)
- **Eigene Seite** statt des Popovers am Zahnrad, wie FerretSharp: Bereichsliste links mit Suche, rechts ein Bereich, „Zurück zum Board“. (Die Alternative war ein großer Dialog über dem Board.)
- **Farbschema und Sprache** kommen in die Einstellungen: Farbschema Wie Windows/Hell/Dunkel wirkt sofort, Sprache Wie Windows/English/Deutsch nach einem Neustart; `--theme`/`--lang` haben Vorrang.
- **Auto-Sync-Intervall und Pause** in den Bereich „Auto-Sync“: das Intervall verlässt die Kopfzeile, die Pause bleibt zusätzlich im Menü des Infobereichs.
- Plan vom Nutzer freigegeben („Ja, starten“).

## Entscheidungen in der Umsetzung
Vorschläge von Claude (nicht bestätigt), wo der Plan nichts sagte:
- **Die Seite liegt über dem Board** (`position: fixed`, unter Dialogen und Menüs); das Board bleibt darunter stehen, `inert` und `aria-hidden` – offene Zeilen, Worktrees und Scroll-Position bleiben, Tab erreicht es nicht. Esc beendet erst eine Suche, dann die Seite. Ein Klick auf eine Benachrichtigung schließt die Seite (die Zeile liegt dahinter). Das Suchfeld hat beim Öffnen den Fokus; der zuletzt gewählte Bereich bleibt für die Laufzeit (wie FerretSharp).
- **Bereiche:** Darstellung (Farbschema, Sprache), Allgemein (Infobereich, Autostart, Benachrichtigungen), Auto-Sync (Intervall, Pause), Repos (Ordner scannen), Branches (Branches aller Repos aufräumen), Updates (Version, automatisch prüfen, Intervall, Stand). Scannen und Aufräumen sind Aktionen, keine Werte: eine Zeile mit Knopf (`SettingsAction`); Dialog und Ordnerwahl öffnen über der Seite.
- **Alle Werte als Segmente** (`SettingsChoice`, aus FerretSharp) statt Schalter und Auswahllisten – auch die sieben Intervalle. Ein/Aus heißt „An/Aus“.
- **Sprache:** `UiLanguage` (System, English, German) und `ColorScheme` (System, Light, Dark) in `AppSettings`, ohne Feld „System“ (ältere Dateien unverändert, Konfiguration bleibt Version 2 – ein älteres RepoBoard liest die Datei und verliert die beiden Felder erst, wenn es speichert). `Program.Main` liest die Einstellungen vor der UI-Kultur über `ConfigStore.ReadSettingsAsync` – ohne Kopie einer kaputten Datei; die meldet wie bisher das Laden des Boards. Reihenfolge: `--lang`, Einstellung, Windows (`CommandLine.UiCulture`). Die Optionen stehen in ihrer eigenen Sprache („English“, „Deutsch“, mit `lang`); „Wie Windows“ übersetzt.
- **Hinweise** unter der Sprache: „nach einem Neustart“, solange die gewählte Sprache nicht die gezeigte ist (`SettingsOptions.LanguageNoteOf`, die Sprache von Windows kommt aus `Program.Main` über `IAppearance`); mit `--lang` bzw. `--theme` ein Hinweis, dass die Option diese Sitzung festlegt.
- **Farbschema:** `WindowTheme.SetScheme` (wie FerretSharp) setzt Fenster, Titelleiste und `PreferredColorScheme` der WebView; vor dem Fenster aus der geladenen Konfiguration, damit beim Start nichts im anderen Schema aufblitzt. Erst zeigen, dann speichern – scheitert das Schreiben, meldet das Board es wie jede Einstellung im Aktivitätsprotokoll.
- **Texte:** neuer Bereich `SettingsText` (UI); die Texte des alten Menüs (`Settings_*`, `Interval_*` in `BoardText`) sind weg; Scan, Aufräumen, Benachrichtigungsstufen und Updates nutzen ihre vorhandenen Texte.
- **Icons** aus FerretSharps `Icons.cs` (Lucide 1.55): `palette` (Darstellung), `house` (Allgemein), `history` (Auto-Sync), `database` (Repos), `circle-arrow-up` (Updates); Branches nimmt `git-branch`.
- `Start-TestInstance.ps1 -Lang none -Theme none` lässt die Optionen weg, damit die gespeicherten Einstellungen gelten.

## Gebaut
- **Core:** `ColorScheme`, `UiLanguage`, `AppSettings.ColorScheme`/`Language` (bereinigt beim Lesen), `ConfigStore.ReadSettingsAsync`, `CommandLine.UiCulture(args, setting, windows)`, `CultureOf`, `LanguageOverride`.
- **Host:** `Program.Main` (Einstellungen vor der UI-Kultur, nach `--exit`), `WindowTheme` mit Schema zur Laufzeit, `WpfAppearance` (`IAppearance`).
- **UI-State:** `SettingsCatalog` (`SettingsPart`, `SettingKey`, `SettingsEntry`), `SettingsFilter`, `SettingsSearch`, `SettingsOptions`, `IAppearance`.
- **UI:** `Components/Settings` (`SettingsPage`, `SettingsChoice`, `SettingsAction`, `AppearanceSettings`, `GeneralSettings`, `AutoSyncSettings`), `UpdateSettings` als Abschnitt, `Shell` (Zahnrad öffnet die Seite, Intervall aus der Kopfzeile), `Icons.For(SettingsPart)`, CSS (Seite, Segmente). `SettingsMenu` ist weg.
- **Tests:** Core `CommandLineTests` (Sprache aus `--lang`, Einstellung, Windows), `ConfigStoreTests` (Standardwerte, Rundweg, bereinigte Werte, Lesen beim Start ohne Kopie); UI `SettingsCatalogTests` (jede Zeile und jeder Bereich im Katalog, ohne Installation keine Update-Prüfung zu finden, Suche über Wörter, Optionen, Bereich, Umlaute, Hinweis unter der Sprache). Insgesamt 833 Tests grün.

## E2E (2026-12-01, Testinstanz mit `--data-dir` im Scratch-Ordner, zwei Test-Repos)
- Ohne `--lang`/`--theme` (Windows deutsch, hell): Zahnrad → Seite, Board `inert`, Fokus im Suchfeld, „Darstellung“ mit „Wie Windows“. Dunkel → `prefers-color-scheme: dark` sofort; English → Hinweis „nach einem Neustart“; `config.json` hat `colorScheme: dark`, `language: english`. Suche „infobereich“ → nur „Allgemein“ mit zwei Zeilen, übrige Bereiche gedimmt; „xyzzy“ → kein Treffer; Esc leert die Suche. Auto-Sync: 5 min, Pause aus; Pause an und „Zurück“ (CDP-Mausereignisse) → Kopfzeile „Auto-Sync pausiert“.
- Neustart ohne Optionen: Englisch und dunkel, keine Hinweise, Optionen mit `lang="en"`/`"de"`.
- Neustart mit `--lang=de --theme=light`: hell und deutsch, Hinweise zu beiden Optionen.
- „Branches aufräumen …“ öffnet den Dialog über der Seite mit Fokus darin; Esc schließt nur den Dialog. Updates in einem Build: nur die Version mit „Nicht installiert“.
- Log ohne `[ERR]`/`[WRN]`.
- **Nicht mit echter Maus geprüft:** `Test-InjectedInput.ps1` meldete gefilterte Klicks (Rohdaten ja, Fenster nein) – geklickt wurde per CDP-Eingabe. Die Seite hat nur Knöpfe, kein Ziehen und keine Menüs; ein Klick des Nutzers steht noch aus.

## Offen
- Echter Mausklick durch die Seite (siehe E2E).
- „Ordner scannen“ öffnet den nativen Ordnerdialog über der Seite – per CDP nicht bedienbar, nicht geprüft.
