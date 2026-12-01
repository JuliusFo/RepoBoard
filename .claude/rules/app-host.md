---
paths:
  - "src/RepoBoard.App/**"
  - "src/RepoBoard.Core/CommandLine.cs"
  - "src/RepoBoard.Core/AppPaths.cs"
  - "src/RepoBoard.Core/Autostart.cs"
---

# WPF-Host (App)

Aus FerretSharp übernommen; die Blazor-Fallen im WebView2 stehen in `ui.md`.

- **Eigener Einstieg** `Program.Main`: zuerst Velopack (WP-10, ADR 0007: seine Hooks starten die App mit eigenen Argumenten und enden dort; `SetAutoApplyOnStartup(false)`, sonst installiert ein Start einen Download ungefragt), dann `--exit`, dann UI-Kultur synchron (die gespeicherte Sprache über `ConfigStore.ReadSettingsAsync` – ohne Nebenwirkung, eine kaputte Datei meldet das Laden des Boards; WP-28), dann die Instanzsperre. Was `Main` vor dem Log aufruft, wirft nie (eine Ausnahme dort beendet RepoBoard ohne Meldung und Log; Code-Review WP-28) (eine Instanz je Datenordner – zwei würden dieselben Repos gleichzeitig fetchen), dann WPF. `--data-dir`, `--lang`, `--theme` über `CommandLine`.
- **DPI:** der Host ist per `app.manifest` PerMonitorV2-aware; ohne wird das Fenster auf Monitoren mit anderer Skalierung unscharf und `<select>`-Popups falsch groß.
- Theme: `WindowTheme` setzt Titelleiste (DWM), Fensterhintergrund und `PreferredColorScheme` der WebView; der Hintergrund der WebView steht vor ihrem Erzeugen fest (`WEBVIEW2_DEFAULT_BACKGROUND_COLOR`, kein weißes Aufblitzen) – daher setzt `App` das gespeicherte Farbschema nach dem Laden des Boards und vor dem Fenster (WP-28). Zur Laufzeit wechselt es `WpfAppearance.ApplyAsync` auf dem Dispatcher; `--theme` gewinnt.
- Dienste werden beim Beenden auf einem Pool-Thread gestoppt und entsorgt (`App.OnExit` → `Task.Run`): an den Dispatcher gebundene Ereignisse dort nicht abmelden, kein `Invoke` – der UI-Thread wartet auf genau diesen Task.
- **Die Seite ist ein Kindfenster** (ADR 0020, akzeptiert 2026-12-01): `BlazorWebView` kommt aus dem Fork `Scarlet.AspNetCore.Components.WebView.Wpf` mit dem HWND-basierten `WebView2` (`BlazorWebViewInitializedEventArgs.WebView` ist `Microsoft.Web.WebView2.Wpf.WebView2`). Keine Aufnahme, keine Reflection, kein Neustart; die Maus hält das Control beim Ziehen selbst. **Airspace:** Über der WebView kann WPF nichts zeichnen – neue Oberfläche über der Seite gehört in Blazor. Den Fork nur mit seinen Release-Notizen und der Prüfliste aus `docs/work-packages/wp-26-hwnd-webview.md` heben, `Microsoft.AspNetCore.Components.WebView` mit `Components.Web` zusammen. Beim Verstecken setzt WebView2 die Seite auf `hidden`; beim Zeigen aus dem Infobereich ist ein Bild leer (Themenfarbe, bekannte Grenze, vom Nutzer hingenommen). Der Aufnahme-Code (ADR 0009, 0019) steht in der Git-Historie vor WP-26 – der Rückweg ist ein Revert.
- **RDP:** WPF rendert in einer Remote-Sitzung von sich aus in Software: `Program.Main` setzt `EnableHardwareAccelerationInRdp` vor `new App` (später wirkt er nicht), `--rdp-software` zurück (ADR 0019). Seit ADR 0020 zeichnet die Seite der WebView2-Prozess, der Schalter wirkt nur noch auf WPF selbst; er bleibt (Entscheidung des Nutzers, 2026-12-01), `--rdp-software` ist der Vergleich, wenn über RDP etwas falsch zeichnet. `DisplayWatch` schreibt Tier, Remote-Sitzung und Schalter beim Start ins Log.
- Programme startet der Host nur mit `ArgumentList` (Explorer, Terminal, VS Code) und einem Pfad vom Board. Ein Programm, das seine Argumente selbst zerlegt, bekommt den Pfad nicht als Argument: Windows Terminal liest `;` als Befehlstrenner, es bekommt den Ordner als Arbeitsordner (`-d .`, Review 0.4.0, A8); `cmd /c code` lehnt Pfade mit Shell-Zeichen ab und sagt, wenn `code` fehlt. Die Prüfungen stehen testbar in `UI/State/DesktopPaths`.
- `async void`-Handler im Host (Fenster aktiviert) fangen alles selbst und loggen – eine Ausnahme dort beendet sonst den Prozess bzw. landet im Dispatcher.

## Infobereich (WP-02, ADR 0006)
- `UseWindowsForms` nur für `NotifyIcon`: die impliziten Usings `System.Windows.Forms`/`System.Drawing` sind entfernt (sonst sind `Application`, `MessageBox` … mehrdeutig), WinForms-Typen über den Alias `Forms.`. `WFO0003` (DPI-Modus im Manifest) ist abgeschaltet: der Prozess ist WPF.
- `TrayIcon` entsteht und stirbt auf dem UI-Thread, **nicht** im DI-Container: der Host wird auf einem Pool-Thread entsorgt, das Symbol gehört einem versteckten Fenster des UI-Threads und bliebe sonst im Infobereich stehen (`App.OnExit`).
- `ShutdownMode=OnExplicitShutdown`: das Fenster zu schließen beendet nichts. Wer beenden will, ruft `ExitApp` (setzt `_exiting`, damit `Closing` nicht wieder versteckt).
- Ein verstecktes Fenster hat kein `Process.MainWindowHandle`: ein zweiter Start erreicht die laufende Instanz nur über `InstanceSignal`. Sie hört erst, wenn das Board geladen ist – der zweite Start versucht es daher bis zu 10 s (Review 0.4.0, A11); läuft sie erhöht, darf er ihr Ereignis nicht öffnen und sagt „läuft bereits“ (A33). `CloseMainWindow` von außen versteckt nur – Testinstanzen über `--exit` beenden.
- Ein Klick auf einen Balloon-Tip kommt nur als Popup an, nicht aus dem Benachrichtigungscenter.

## Updates (WP-10, ADR 0007)
- Der Updater startet erst, wenn die App wirklich endet: `AppExit.Exiting()` steht in `OnExit` **nach** dem Stoppen des Hosts. `WaitExitThenApplyUpdates` wartet bis 60 s auf das Prozessende; `ApplyUpdatesAndRestart` würde sofort beenden, ohne aufzuräumen.
- Die neue Version bekommt `CommandLine.Restart(args)`: volle Pfade (der Updater startet in einem anderen Arbeitsordner, FerretSharp A44), ohne `--minimized`/`--exit`. Eine neue Option mit Pfad gehört in `CommandLine.PathOptions`.
- Ein Build ist für Velopack nicht installiert (`IsInstalled` false): nichts wird geprüft. Updates nur mit einer gepackten Testversion prüfen (`docs/e2e-testing.md` › Updates).
