# ADR 0020: BlazorWebView mit dem HWND-WebView2 (Scarlet-Paket) statt Microsofts Composition-Control

- Status: **Vorschlag (nicht bestätigt)**. Der Nutzer hat das Paket in Auftrag gegeben („Ja, Paket vorbereiten“, 2026-12-01); die Entscheidung selbst steht aus.
- Datum: 2026-12-01
- Paket: WP-26 (`docs/roadmap.md`), Branch `wp/26-hwnd-webview`
- Bezug: ersetzt bei Annahme ADR 0009 und den Aufnahme-Teil von ADR 0019; ändert ADR 0001 (Stack, Zeile UI); Spike-Branch `spike/scarlet-webview` (lokal, Commit 246e827)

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
- **Neue Schwäche:** Beim Holen aus dem Infobereich ist das erste Bild 60–80 ms leer (10 von 11 Läufen). Das ist so lang wie das Aufblitzen, das ADR 0019 durch den Neustart vermeidet.
- **RDP**, Test des Nutzers mit der Testversion 1.1.1-spike.1 ohne GPU-Schalter: „Das funktioniert gut!“ (2026-12-01).
- **Nicht geprüft:** Ruhezustand und Sitzungswechsel an der Konsole, DPI- und Monitorwechsel, Neustart nach einem Update.

## Entscheidung (Vorschlag)

- **Paket:** RepoBoard nimmt `Scarlet.AspNetCore.Components.WebView.Wpf` statt `Microsoft.AspNetCore.Components.WebView.Wpf`. Den Kern `Microsoft.AspNetCore.Components.WebView` pinnt RepoBoard selbst auf die Version, die Microsofts WPF-Paket zieht, damit Fixes am Kern nicht vom Fork abhängen. WebView2 steigt auf die Mindestversion des Forks (1.0.4314.35).
- **Entfernt:**
  - `WebViewCapture`, `CopyFence` und `CaptureRestartPlan` mit ihren Tests;
  - `HoldMouseWhileDragging`;
  - die Neustart-Haken in `App` (Ruhezustand, Sitzungswechsel) und `MainWindow` (Wiederherstellen, Zeigen);
  - der Pin-Kommentar, der an den privaten Membern hängt.

  ADR 0009 und der Aufnahme-Teil von ADR 0019 gelten dann als ersetzt.
- **Bleibt:** `DisplayWatch` (Diagnose im Log) und `WindowTheme`, das über `CoreWebView2` arbeitet.
- **Airspace:** Über dem HWND kann WPF nichts zeichnen. RepoBoard hat über der WebView nichts Eigenes (`MainWindow.xaml` enthält nur die `BlazorWebView`), alle Dialoge sind Blazor. Neue WPF-Elemente über der Seite sind damit ausgeschlossen.

## Folgen und Risiken

- **Ein Maintainer.** Der Fork muss jeder .NET-Version von `BlazorWebView` folgen. Bleibt er stehen, ist der Rückweg ein Revert dieses Pakets; die Umgehungen bleiben in der Git-Historie. Beim Heben des Forks seine Release-Notizen lesen und die Prüfliste aus WP-26 abarbeiten.
- **Leeres erstes Bild** beim Zeigen aus dem Infobereich (siehe Spike). Das Paket untersucht es; bleibt es, wird es hier als bekannte Grenze vermerkt.
- **GPU-Schalter über RDP** (ADR 0019): Die Seite rendert dann der WebView2-Prozess, nicht WPF. Ob der Schalter und `--rdp-software` dann noch etwas bringen, klärt das Paket (offene Frage).
- **FerretSharp:** bekommt dort einen eigenen ADR, erst nachdem RepoBoard eine Weile so gelaufen ist. In FerretSharp spielt mehr Fläche mit der WebView zusammen, dort ist Airspace eigens zu prüfen.

## Verworfen

- **Eigenes gemeinsames Paket für RepoBoard und FerretSharp mit den Umgehungen:** Die Reflection läge dann nur an einer statt an zwei Stellen, aber die Ursache bliebe und das Aufblitzen beim Neustart auch.
- **Auf Microsoft warten:** Es gibt keinen Termin, die Issues sind seit Monaten offen.
