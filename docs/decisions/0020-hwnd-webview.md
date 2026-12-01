# ADR 0020: BlazorWebView mit dem HWND-WebView2 (Scarlet-Paket) statt Microsofts Composition-Control

- Status: **akzeptiert** (Entscheidung des Nutzers, 2026-12-01, auf die offenen Fragen aus WP-26: „1 - Ja. 2 - Ja. 3 - Ja. 4 - Ja. 5 -Haben wir ja. 6 - Ich schreib mir das auf.“). Zuvor in Auftrag gegeben: „Ja, Paket vorbereiten“, „Ja, umsetzen“.
- Datum: 2026-12-01
- Paket: WP-26 (Protokoll `docs/work-packages/wp-26-hwnd-webview.md`), Branch `wp/26-hwnd-webview`
- Bezug: ersetzt ADR 0009 und den Aufnahme-Teil von ADR 0019; ändert ADR 0001 (Stack, Zeile UI); Spike-Branch `spike/scarlet-webview` (lokal, Commit 246e827)

## Kontext

Seit .NET 10 zeigt Microsofts `BlazorWebView` für WPF die Seite über `WebView2CompositionControl`. Das Bild wird per `GraphicsCaptureSession` aufgenommen, auf der GPU in eine geteilte Textur kopiert und als `D3DImage` (Direct3D 9) in WPF gezeigt. Diese Kette verursacht alle WebView-Fehler in RepoBoard und FerretSharp:

- Klicks und Hover erscheinen verspätet. Umgehung in ADR 0009: auf die GPU-Kopie warten.
- Das Bild hängt eine Größe hinterher oder friert nach Ruhezustand, Sitzungswechsel oder RDP ein. Umgehung in ADR 0019: die Aufnahme neu starten und die GPU auch über RDP nutzen. Jeder Neustart zeigt 60–90 ms schwarz.
- Ziehen braucht `HoldMouseWhileDragging`.

Die Umgehungen greifen per Reflection auf 11 private Member von `GraphicsItemD3DImage` zu (`WebViewCapture.MissingMembers`) und hängen an einer festgepinnten WebView2-Version. Microsoft hat bisher nichts behoben; die passenden Issues sind offen (WebView2Feedback #5566, #5653, #5792, #5814, #5816). Recherche vom 2026-11-30: Die Notizen zu SDK 1.0.4370.26 und 1.0.4392-prerelease erwähnen nichts davon.

`Scarlet.AspNetCore.Components.WebView.Wpf` (ScarletKuro, Apache-2.0, 1.2.2) ist ein Fork von Microsofts WPF-`BlazorWebView`. Er nutzt das klassische, HWND-basierte `WebView2`-Control wie bis .NET 9. Die Seite zeichnet in ein eigenes Kindfenster: keine Aufnahme, kein `D3DImage`, keine Kopie.

## Spike (2026-11-30 bis 2026-12-01)

Der Paketwechsel betrifft drei Dateien: `Directory.Packages.props`, `RepoBoard.App.csproj` und `MainWindow.xaml.cs`. XAML und Namespace bleiben gleich.

- **Konsole, gemessen** (PrintWindow, echte Klicks über `Invoke-RealClick`): Hover und Klick sind gleich schnell oder schneller als mit ADR 0009. Ziehen funktioniert ohne `HoldMouseWhileDragging`.
- **Neue Schwäche:** Beim Holen aus dem Infobereich ist das erste Bild 60–80 ms leer (10 von 11 Läufen, gemessen mit `PrintWindow`). Auf dem Bildschirm ist es ein einzelnes Bild (siehe Ergebnis).
- **RDP**, Test des Nutzers mit der Testversion 1.1.1-spike.1 ohne GPU-Schalter: „Das funktioniert gut!“ (2026-12-01).
- **Nicht geprüft:** Ruhezustand und Sitzungswechsel an der Konsole, DPI- und Monitorwechsel, Neustart nach einem Update.

## Entscheidung

- **Paket:** RepoBoard nimmt `Scarlet.AspNetCore.Components.WebView.Wpf` 1.2.2 statt `Microsoft.AspNetCore.Components.WebView.Wpf`. Den Kern `Microsoft.AspNetCore.Components.WebView` pinnt RepoBoard selbst auf den Servicing-Stand von `Microsoft.AspNetCore.Components.Web` (10.0.14; Microsofts WPF-Paket zog nur die Mindestversion 10.0.0, der Fork referenziert 9.0.22), damit Fixes am Kern nicht vom Fork abhängen. WebView2 steigt auf die Mindestversion des Forks (1.0.4314.35).
- **Entfernt:**
  - `WebViewCapture`, `CopyFence` und `CaptureRestartPlan` mit ihren Tests;
  - `HoldMouseWhileDragging`;
  - die Neustart-Haken in `App` (Ruhezustand, Sitzungswechsel) und `MainWindow` (Wiederherstellen, Zeigen);
  - der Pin-Kommentar, der an den privaten Membern hängt;
  - `RepoBoard.App.Tests`: Es prüfte nur die Aufnahme, ohne sie bliebe kein Test.

  ADR 0009 und der Aufnahme-Teil von ADR 0019 gelten dann als ersetzt.
- **Bleibt:** `DisplayWatch` (Diagnose im Log) und `WindowTheme`, das über `CoreWebView2` arbeitet; `WEBVIEW2_DEFAULT_BACKGROUND_COLOR` gilt auch für das HWND-Control. Ebenso das TFM `net10.0-windows10.0.19041.0` (nötig war es für das Composition-Control; es bleibt, damit der Rückweg ein Revert ist).
- **GPU-Schalter über RDP** (`EnableHardwareAccelerationInRdp`, `--rdp-software`, ADR 0019) **bleibt** (Entscheidung des Nutzers, 2026-12-01: „Ja“). Die Seite rendert jetzt der WebView2-Prozess in sein eigenes Kindfenster; der Schalter wirkt nur noch auf das, was WPF selbst zeichnet (Fensterhintergrund, Rahmen).
- **Airspace:** Über dem HWND kann WPF nichts zeichnen. RepoBoard hat über der WebView nichts Eigenes (`MainWindow.xaml` enthält nur die `BlazorWebView`), alle Dialoge sind Blazor. Neue WPF-Elemente über der Seite sind damit ausgeschlossen.

## Ergebnis (WP-26, Konsole, 2026-12-01)

Einzelheiten im Protokoll.
- Hover 29 von 29 und Klick 20 von 20 sichtbar, je Median 18 ms, höchstens 27 ms (`Measure-PictureDelay.ps1`, echte Eingabe; mit ADR 0009 vorher Hover Median 28–31 ms, Klick 1 von 70 verloren).
- Ziehen mit echter Maus, auch aus dem Fenster heraus und zurück; Auswahlfeld per Maus und Tastatur; Tab-Fokus.
- Maximieren, Wiederherstellen, Minimieren: Viewport der Seite gleich der Client-Größe nach jedem Wechsel.
- Start dunkel ohne weißes, hell ohne schwarzes Bild.
- **Leeres erstes Bild beim Zeigen aus dem Infobereich:** WebView2 setzt die Seite beim Verstecken des Elternfensters selbst auf `hidden` (auch mit abgeschalteter Verdeckungsberechnung), beim Zeigen braucht Chromium ein neues Bild. Auf dem Bildschirm gemessen: in 7 von 11 Läufen **ein** Bild in der Hintergrundfarbe des Themes (etwa 6–14 ms), Inhalt 32–46 ms nach dem Sichtbarwerden. `PrintWindow` zeigt dasselbe als 64–87 ms – daher die Zahl aus dem Spike. Nicht behoben (Ausweg nur über ein anderes Verstecken des Fensters); **bekannte Grenze**, kürzer und unauffälliger als das Schwarz beim Neustart der Aufnahme (60–90 ms, ADR 0019).
- RDP: geprüft vom Nutzer mit der Spike-Version (siehe Spike; „RDP hatte Ich ja schon getestet und hatte funktioniert.“, 2026-12-01).
- Nicht geprüft: Ruhezustand, Sperren, DPI- und Monitorwechsel, Tippen mit echter Tastatur, Alt+Tab, Neustart nach einem Update.

## Folgen und Risiken

- **Lizenz:** Der Fork ist Apache-2.0; `THIRD-PARTY-NOTICES.txt` liegt neben `RepoBoard.exe` im Paket (Entscheidung des Nutzers, 2026-12-01), ein Test hält die Liste vollständig.
- **Ein Maintainer.** Der Fork muss jeder .NET-Version von `BlazorWebView` folgen. Bleibt er stehen, ist der Rückweg ein Revert dieses Pakets; die Umgehungen bleiben in der Git-Historie. Beim Heben des Forks seine Release-Notizen lesen und die Prüfliste aus WP-26 abarbeiten. Vom Nutzer als Abhängigkeit angenommen (2026-12-01: „Ja“).
- **Leeres erstes Bild** beim Zeigen aus dem Infobereich: ein Bild in Themenfarbe (siehe Ergebnis), bekannte Grenze – vom Nutzer hingenommen (2026-12-01: „Ja“).
- **GPU-Schalter über RDP** (ADR 0019): Die Seite rendert der WebView2-Prozess, nicht WPF. Schalter und `--rdp-software` bleiben (Entscheidung des Nutzers); `--rdp-software` ist der Vergleich, wenn über RDP etwas falsch zeichnet.
- **Airspace auch für Werkzeuge:** Eine CDP-Aufnahme zeigt die Seite, `PrintWindow` das Fenster mit Kindfenster; für „was sieht der Nutzer“ zählt eine Bildschirmaufnahme mit dem Fenster vorn (`docs/e2e-testing.md`).
- **FerretSharp:** bekommt dort einen eigenen ADR, erst nachdem RepoBoard eine Weile so gelaufen ist. In FerretSharp spielt mehr Fläche mit der WebView zusammen, dort ist Airspace eigens zu prüfen. Wann, notiert sich der Nutzer selbst (2026-12-01); hier nichts geplant.

## Verworfen

- **Eigenes gemeinsames Paket für RepoBoard und FerretSharp mit den Umgehungen:** Die Reflection läge dann nur an einer statt an zwei Stellen, aber die Ursache bliebe und das Aufblitzen beim Neustart auch.
- **Auf Microsoft warten:** Es gibt keinen Termin, die Issues sind seit Monaten offen.

## Nachtrag Review 1.3.0 (2026-12-01, Entscheidung des Nutzers)

- **TFM `net10.0-windows`** statt `net10.0-windows10.0.19041.0`: RepoBoard ruft kein WinRT auf, die Projektion (`Microsoft.Windows.SDK.NET.dll`, 23,7 MB, und `WinRT.Runtime.dll`) lag trotzdem in jedem Build und Paket – ein Preis, den dieser ADR nicht nannte (A27). Der Absturz mit `net10.0-windows` kam von Microsofts Paket mit dem Composition-Control, nicht vom Fork. Geprüft im E2E von R3: Start, Farbschema, Sprache, Infobereich (Menü, Klick aufs Symbol), Einstellungsseite; die Notices nennen C#/WinRT nicht mehr. Noch offen: Windows-Benachrichtigungen (sieht nur der Nutzer) und ein Update mit gepackter Testversion (`docs/e2e-testing.md` › Updates) – vor dem Release.
- `WEBVIEW2_DEFAULT_BACKGROUND_COLOR` wird nach dem Erzeugen der WebView gelöscht: jedes Programm, das RepoBoard danach startete, erbte sie (A20).