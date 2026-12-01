# ADR 0019: GPU auch über RDP, Aufnahme der WebView neu starten

- Status: akzeptiert (Auftrag des Nutzers, 2026-11-30: „was wir übernehmen müssen, damit es läuft“; in FerretSharp vom Nutzer entschieden: ADR 0043 „einbauen“, ADR 0038 Weg am 2026-11-12)
- Datum: 2026-11-30
- Fix: Protokoll `docs/work-packages/fix-webview-rdp-and-restart.md`
- Bezug: FerretSharp ADR 0043 (GPU in Remote-Sitzungen) und ADR 0038 mit Nachträgen (Neustart der Aufnahme); ergänzt ADR 0009
- **Nachtrag 2026-12-01:** Der Aufnahme-Teil (Neustart, `CaptureRestartPlan`, Haken in `App` und `MainWindow`) ist durch ADR 0020 ersetzt (bei Annahme) und in WP-26 entfernt. GPU-Schalter, `--rdp-software` und `DisplayWatch` bleiben vorerst; ob der Schalter noch etwas bringt, ist offen (ADR 0020).

## Kontext

Meldung des Nutzers (2026-11-30): Nach dem Start oder nach Minimieren/Maximieren sind die UI-Elemente verrutscht, Text kommt nur langsam an – dieselben Fehler wie in FerretSharp, dort behoben. RepoBoard hatte aus FerretSharp nur den Bild-Teil von `WebViewCapture` übernommen (ADR 0009); es fehlten:

- **GPU über RDP** (FerretSharp ADR 0043): WPF rendert in einer Remote-Sitzung von sich aus in Software (Tier 0) und liest dabei jedes Bild der WebView von der GPU zurück – das Bild hinkt, Bilder warten auf die Sperre. Der AppContext-Schalter `Switch.System.Windows.Media.EnableHardwareAccelerationInRdp` lässt WPF auch dort die GPU nehmen; in FerretSharp danach „deutlich flüssiger“.
- **Neustart der Aufnahme** (FerretSharp ADR 0038): nach Ruhezustand, Sitzungswechsel, zurückkehrendem Front Buffer und Wiederherstellen aus minimiert; Wiederholungen des Wiederaufbaus nach jeder Ausnahme (Direct3D 9 meldet beim Wechsel RDP → Konsole `E_NOTIMPL`); Software-Anzeige ohne Front Buffer (RDP-Fenster im Hintergrund). Das „Bild eine Größe hinterher“ (leer nach dem Start, nach dem Maximieren das alte Bild oben links, nach dem Verkleinern abgeschnitten) ist in FerretSharp in der Ursache offen; Minimieren und Wiederherstellen – also der Neustart – bringt dort das richtige Bild.

## Entscheidung

- **Schalter gesetzt** in `Program.Main` vor `new App` (WPF liest ihn einmal beim Start seines Mediensystems), entschieden von `CommandLine.GpuInRemoteSession`. Notausgang **`--rdp-software`**: WPF rendert in einer Remote-Sitzung wieder in Software. Außerhalb einer Remote-Sitzung ändert der Schalter nichts. Eine Neustart-Kopie der Argumente (Update) behält ihn.
- **`DisplayWatch`** aus FerretSharp: beim Start Remote-Sitzung, Monitore, Render-Tier und „GPU in a remote session on/off“ ins Log, danach jede Änderung der Bildschirmeinstellungen und jeden Sitzungswechsel. Gestartet vor dem Fenster.
- **`WebViewCapture` auf dem Stand von FerretSharp** (Neustart, Wiederholungen, Handler der Anzeigeänderung ersetzt, `_useSoftwareRendering` ohne Front Buffer). `App` startet die Aufnahme 3 s nach `PowerModes.Resume` und nach `ConsoleConnect`/`RemoteConnect`/`SessionUnlock` neu, `WebViewCapture` außerdem, wenn der Front Buffer zurückkommt, `MainWindow` beim Wiederherstellen aus minimiert.
- **Abweichung von FerretSharp – im Infobereich erst beim Zeigen** (Entscheidung des Nutzers, 2026-11-30, Code-Review #3/#5: „Nur wenn nachgeholt“): RepoBoard liegt meist versteckt im Infobereich (ADR 0006), FerretSharp nie. Kommt ein Anlass (Resume, Sitzungswechsel, Front Buffer zurück), während das Fenster versteckt ist, wird er nur vorgemerkt und beim nächsten Zeigen nachgeholt; ein Zeigen ohne vorgemerkten Anlass startet nichts neu. Die Entscheidung trifft `CaptureRestartPlan` (ohne WPF, getestet). Grund: Jeder Neustart verwirft das gezeigte Bild; gemessen (PrintWindow alle ~16 ms nach dem Zeigen, je 3 Läufe) war das Fenster mit einem Neustart bei jedem Zeigen 60–90 ms schwarz, ohne ihn sofort vollständig. Verworfen: Neustart bei jedem Zeigen (das Aufblitzen) und gar keiner beim Zeigen (ein Aufwachen im versteckten Zustand bliebe ohne Neustart).
- **Prüfung der privaten Member erweitert** (`WebViewCapture.MissingMembers`, `RepoBoard.App.Tests`): auch `OnDisplaySettingsChanging/Changed`, `RecoverAfterDisplayChange`, `_displayChangePending`, `_useSoftwareRendering`.
- **Nicht übernommen:** `WebViewSizeWatch` (nur Diagnose des Größenfehlers über RDP), `UiHangWatch`, `WebViewCrashGuard` (Backlog).

## Folgen

- Über RDP rendert der Rechner, auf dem RepoBoard läuft, mit seiner GPU. Ohne GPU (VM) bleibt WPF bei Tier 0. Zeigt ein Fenster über RDP Fehler beim Zeichnen, zuerst mit `--rdp-software` vergleichen.
- Jedes Wiederherstellen aus minimiert nimmt das Bild neu auf (Geräte, Aufnahme, Back Buffer), im Log „Restarting the WebView's capture (…)“, gleich danach „Frames of the WebView's capture taken over“ (Debug). Bis zum ersten neuen Bild ist das Fenster schwarz (60–90 ms gemessen) – deshalb kein Neustart ohne Anlass.
- Ein Anlass im versteckten Fenster steht als „Restarting the WebView's capture (…) left to the next show: the window is hidden“ im Log, beim Zeigen „Restarting … (<Anlass>, left out while hidden)“. Mehrere Anlässe ergeben einen Neustart mit dem letzten Grund; ein Wiederherstellen aus minimiert deckt einen vorgemerkten mit ab.
- Bleibt das Bild beim nachgeholten Neustart länger als 1 s gesperrt, fällt er aus und die Vormerkung ist weg (wie beim sichtbaren Neustart); der Ausweg bleibt Minimieren und Wiederherstellen (Code-Review #7, so belassen).
- Beim Heben von WebView2/BlazorWebView zusätzlich zur Prüfliste in ADR 0009: keine Warnung „cannot be restarted/shown without a front buffer“, „Display changes of the WebView's capture taken over“ (Debug) im Log, einmal minimieren/wiederherstellen.
- Hängt die App nach einem Dock- oder Anzeigewechsel: in der Zeile von `DisplayWatch` davor nachsehen; das Control sperrt dann blockierend (`ClearBackBuffer` → `D3DImage.Lock`, FerretSharp ADR 0038).
- FerretSharp und RepoBoard haben `WebViewCapture`, `CopyFence` und `DisplayWatch` jetzt fast gleich: Nachträge dort hier prüfen und umgekehrt.
