# WP-26: WebView ohne Aufnahme (HWND-WebView2)

Branch `wp/26-hwnd-webview`, 2026-12-01, noch ohne Release. ADR 0020 (akzeptiert, 2026-12-01).

Auftrag des Nutzers: „Ja, Paket vorbereiten“ und „Ja, umsetzen“ (2026-12-01), nachdem die Spike-Testversion über RDP „gut funktioniert“ hat. Der Branch zweigt vom Stand von PR #25 (`fix-webview-rdp-and-restart.md`) ab und kommt nach dessen Merge auf `main` (Rebase).

## Planung
Aus `docs/roadmap.md` übernommen. Zuschnitt und Plan sind Vorschläge von Claude (nicht bestätigt).
- **Braucht** den Fix `fix-webview-rdp-and-restart.md` (PR #25). Der Branch zweigt von dessen Stand ab und kommt nach dem Merge auf `main`.
- **Plan:**
  1. Paketwechsel wie im Spike: `Scarlet.AspNetCore.Components.WebView.Wpf` 1.2.2, `Microsoft.AspNetCore.Components.WebView` selbst gepinnt, WebView2 1.0.4314.35.
  2. Aufnahme-Code entfernen (`WebViewCapture`, `CopyFence`, `CaptureRestartPlan`, `HoldMouseWhileDragging`, Neustart-Haken in `App`/`MainWindow`) samt Tests.
  3. Das leere erste Bild beim Zeigen aus dem Infobereich untersuchen.
  4. Doku: ADR 0001 (Stack), ADR 0009/0019 als ersetzt, `CLAUDE.md` §3, `.claude/rules/app-host.md`, `docs/architecture.md`, Backlog-Einträge zur Aufnahme, `CHANGELOG.md`.
- **Prüfliste** (Konsole und RDP, Testinstanz mit `--data-dir`):
  - Start, Maximieren/Verkleinern, Minimieren/Wiederherstellen, Infobereich zeigen/verstecken;
  - Ruhezustand, Sperren/Entsperren, RDP trennen und verbinden;
  - DPI- und Monitorwechsel;
  - Hover/Klick (`Measure-Click`), Tippen, Ziehen (auch aus dem Fenster heraus), Tab-Fokus und Alt+Tab, Auswahlfelder;
  - helles/dunkles Theme ohne weißes Aufblitzen;
  - Neustart nach einem Update (Testpaket, nie mit packId `RepoBoard`).
- **Offen:**
  - Den GPU-Schalter über RDP und `--rdp-software` behalten, oder entfernen (Option fällt weg)?
  - Gilt das leere erste Bild als hinnehmbar, falls es sich nicht beheben lässt?
  - Ist ein einzelner Maintainer als Abhängigkeit akzeptabel (Rückweg: Revert)?
  - Wann folgt FerretSharp (eigener ADR, Airspace dort prüfen)?

## Gebaut
- **Pakete** (`Directory.Packages.props`, `RepoBoard.App.csproj`): `Scarlet.AspNetCore.Components.WebView.Wpf` 1.2.2 statt `Microsoft.AspNetCore.Components.WebView.Wpf` 10.0.120. Der Fork behält Namespace und Assemblynamen (`Microsoft.AspNetCore.Components.WebView.Wpf`): XAML und `AddWpfBlazorWebView` bleiben. Den Kern `Microsoft.AspNetCore.Components.WebView` pinnt RepoBoard auf **10.0.14** (wie `Components.Web`; Microsofts WPF-Paket zog nur die Mindestversion 10.0.0, der Fork referenziert 9.0.22). WebView2 1.0.4314.35 (Mindestversion des Forks, darunter NU1109). Pin-Kommentare neu.
- **Entfernt:** `WebViewCapture`, `CopyFence`, `CaptureRestartPlan`; in `MainWindow` `HoldMouseWhileDragging` und die Neustart-Haken (`StateChanged`, `IsVisibleChanged`), in `App` `WatchSleep` (`PowerModeChanged`, `SessionSwitch`) samt Abmelden in `OnExit`.
- **`RepoBoard.App.Tests` entfernt:** Das Projekt prüfte nur `CopyFence`, die privaten WebView2-Member und `CaptureRestartPlan`; ohne sie bliebe kein Test. Ein Wächter, dass die WebView das HWND-Control ist, wäre ein Typvergleich – `BlazorWebViewInitializedEventArgs.WebView` ist im Fork `Microsoft.Web.WebView2.Wpf.WebView2`. Aus `RepoBoard.slnx`, `ci.yml`, `tests/coverage.config`, `.claude/rules/tests.md`, `docs/release.md`, `CLAUDE.md` §4 genommen; der Backlog-Eintrag zu `ShellRecycleBin` nennt jetzt ein neues Testprojekt.
- **Bleibt:** `DisplayWatch` (Kommentar ohne den Bezug auf das Control), `WindowTheme` (über `CoreWebView2`, `WEBVIEW2_DEFAULT_BACKGROUND_COLOR` wirkt auch beim HWND-Control), GPU-Schalter über RDP und `--rdp-software` (offene Frage). `ArchitectureTests` unverändert: Der Host darf weiter Prozesse starten, sonst betrifft ihn nichts.
- **TFM** `net10.0-windows10.0.19041.0` bleibt (Kommentar angepasst): Der Rückweg bleibt ein Revert.
- **Kommentare:** `dom.js` und `.claude/rules/ui.md` – Ziehen bleibt bei Pointer-Events (gleicher Code wie FerretSharp), die Maus hält das HWND-Control selbst.
- **`THIRD-PARTY-NOTICES.txt`** (Entscheidung des Nutzers, 2026-12-01: „Ja, THIRD-PARTY-NOTICES ins Paket legen.“): Der Fork ist Apache-2.0 – wie schon Serilog – und verlangt beim Weitergeben eine Kopie der Lizenz; Installer und Zip enthielten bisher keine Lizenztexte. Die Datei liegt in der Wurzel des Repos, `RepoBoard.App.csproj` kopiert sie neben `RepoBoard.exe` (Build und Publish, also auch in `vpk pack`; im Publish-Ordner geprüft). Inhalt: alle ausgelieferten Komponenten (Fork, Serilog, Velopack, WebView2, .NET mit ASP.NET-Core- und Extensions-Paketen, C#/WinRT, Lucide) mit Lizenz und Copyright, danach die vollen Texte (Apache-2.0, MIT von .NET und Velopack, WebView2-Lizenz und -NOTICE aus dem Paket, ISC). Der Fork hat keine eigene Copyright-Zeile, dort steht der Autor laut Paket. Die Hinweise **innerhalb** von .NET, ASP.NET Core, WPF und Windows Forms sind verlinkt, nicht kopiert (zusammen rund 190 KB, versionsabhängig; Entscheidung des Nutzers, 2026-12-01: „Verlinken reicht so.“). `ThirdPartyNoticesTests` (Core) verlangt jedes Paket aus `Directory.Packages.props` außer der Gruppe „Tests“ mit Version in der Datei; Gegenprobe: eine falsche Version von `Serilog.Sinks.File` macht ihn rot. README (License) verweist darauf.
- **E2E-Werkzeuge:** `Measure-PictureDelay.ps1` vergleicht jeden Streifen in 16 Zellen (seit WP-11 öffnen die Details der ersten Zeile über dem Platz der zweiten mit fast gleicher mittlerer Helligkeit – jeder Klick galt als verloren); `Invoke-RealClick.ps1 -ViaX/-ViaY` für ein Ziehen, das das Fenster verlässt.

## Untersucht: leeres erstes Bild beim Zeigen aus dem Infobereich
- **Ursache:** Beim Verstecken setzt WebView2 die Seite selbst auf `document.visibilityState = 'hidden'` (per CDP gesehen), beim Zeigen wieder auf `visible`; bis Chromium das erste neue Bild liefert, zeigt das Kindfenster den Hintergrund. Weder der Fork noch das WPF-Control schalten dabei `CoreWebView2Controller.IsVisible` um (dekompiliert: `WebView2.SyncControllerWithParentWindow` folgt nur `Visibility` des Controls, `Window.Hide` ändert die nicht). Auch mit `--disable-features=CalculateNativeWinOcclusion` geht die Seite auf `hidden` – WebView2 folgt dem Elternfenster.
- **Gemessen** (Testinstanz 1440×900, dunkel, Konsole, 2560×1440): 
  - **Auf dem Bildschirm** (`CopyFromScreen` eines Streifens alle ~7–14 ms, Fenster nachweislich vorn): 7 von 11 Läufen zeigen **ein** leeres Bild in der Hintergrundfarbe des Themes (#141518), etwa 6–14 ms lang; Inhalt 32–46 ms nach dem Sichtbarwerden des Fensters.
  - **Mit `PrintWindow`** (`PW_RENDERFULLCONTENT`, wie im Spike): 11 von 11 Läufen ein leeres Bild, Inhalt nach 64–87 ms (Median 75 ms); nach 20 s versteckt 75–102 ms. `PrintWindow` übertreibt die Lücke: Die 60–80 ms aus dem Spike sind auf dem Bildschirm ein einzelnes Bild.
  - Falle beim Messen: Ohne Vordergrundrecht holt der Tray-Klick per Nachricht (`Invoke-TrayIcon.ps1 -Click left`) das Fenster nicht nach vorn, eine Bildschirmaufnahme misst dann das Fenster darüber. Das Messskript gibt der Testinstanz vorher `AllowSetForegroundWindow` und prüft danach den Vordergrund.
- **Nicht behoben:** Ein Ausweg wäre, das Fenster beim Verstecken nicht zu verstecken (Cloaking, außerhalb des Bildschirms) oder beim Zeigen erst nach dem ersten Bild aufzudecken – beides greift in das Verhalten des Infobereichs ein und ist nicht „klein und sauber“. Als bekannte Grenze in ADR 0020 vermerkt; Idee im Backlog.

## Geprüft (Konsole, 2026-12-01)
Testinstanz per `Start-TestInstance.ps1` mit `--data-dir` im Scratch-Ordner, sechs Test-Repos (Bare-Remote plus Clone) in zwei Gruppen; eingeschleuste Eingabe kommt durch (`Test-InjectedInput.ps1`). Keine git-Aktion in den Repos des Nutzers. Log jeder Instanz: 0 Warnungen/Fehler.
- **Start** dunkel und hell (`PrintWindow` ab dem ersten Bild, 4 s): dunkel kein Bild mit überwiegend Weiß, hell keins mit überwiegend Schwarz.
- **Infobereich** verstecken/zeigen: siehe oben.
- **Maximieren, Wiederherstellen, Minimieren** (`ShowWindow` von außen, auch Minimieren aus maximiert): `innerWidth`/`innerHeight` der Seite gleich der Client-Größe (2560×1377 bzw. 1424×861) nach jedem Wechsel, Fensterbild passt.
- **Hover/Klick** (`Measure-PictureDelay.ps1`, echte Eingabe): Hover 29 von 29 sichtbar, Median 18 ms, höchstens 27 ms; Klick 20 von 20, Median 18 ms, höchstens 27 ms (ADR 0009 vorher: Hover Median 28–31 ms, Klick 1 von 70 verloren).
- **Ziehen** mit echter Maus: Repo auf „Ohne Gruppe“, Gruppe vor eine andere, Repo **aus dem Fenster heraus** (über der Titelleiste) und zurück auf einen Gruppenkopf – alles kommt an, ohne `HoldMouseWhileDragging`.
- **Auswahlfeld** „Auto-Sync alle“: echter Klick öffnet das Popup, Pfeil runter und Enter wählen 10 min, in `config.json` gespeichert.
- **Tab-Fokus:** echte Tab-Taste wandert in der Seite von Feld zu Feld.

## Nicht geprüft
- Ruhezustand, Sperren/Entsperren (Rechner des Nutzers). RDP hat der Nutzer mit der Spike-Version 1.1.1-spike.1 geprüft (dort noch ohne GPU-Schalter): „Das funktioniert gut!“, später „RDP hatte Ich ja schon getestet und hatte funktioniert.“ (2026-12-01).
- DPI- und Monitorwechsel (drei Monitore, aber das Verschieben auf einen anderen Monitor hätte den Arbeitsplatz des Nutzers gestört).
- Tippen von Text mit echter Tastatur (`Invoke-RealClick.ps1` kennt nur Escape, Enter, Tab, Pfeil runter) und Alt+Tab.
- Neustart nach einem Update (Velopack-Testpaket): Der Weg ändert sich durch das Paket nicht; vor dem nächsten Release mitprüfen.
- Wiederherstellen aus minimiert auf dem Bildschirm gemessen (nur `ShowWindow` und Bild danach); die Seite blieb beim Minimieren `visible`.

## Entscheidungen des Nutzers (2026-12-01)
Auf die offenen Fragen (1 ADR annehmen, 2 GPU-Schalter behalten, 3 leeres erstes Bild hinnehmbar, 4 ein Maintainer, 5 Apache-2.0-Hinweise, 6 wann FerretSharp folgt): „1 - Ja. 2 - Ja. 3 - Ja. 4 - Ja. 5 -Haben wir ja. 6 - Ich schreib mir das auf.“
- ADR 0020 ist akzeptiert.
- GPU-Schalter über RDP und `--rdp-software` bleiben.
- Das leere Bild beim Zeigen aus dem Infobereich bleibt als bekannte Grenze.
- Der Fork mit einem Maintainer ist als Abhängigkeit angenommen; der Rückweg bleibt ein Revert.
- Apache-2.0: erledigt mit `THIRD-PARTY-NOTICES.txt` (siehe Gebaut).
- FerretSharp: notiert sich der Nutzer selbst, hier nichts geplant.
