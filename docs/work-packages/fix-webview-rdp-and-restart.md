# Fix: Bild verrutscht nach Start/Minimieren, Text hinkt (GPU über RDP, Neustart der Aufnahme)

Branch `claude/repoboard-ui-alignment-fix-d1d774`, 2026-11-30. ADR 0019.

Meldung des Nutzers: Nach dem Start oder nach Minimieren/Maximieren sind die UI-Elemente verrutscht, Text kommt nur langsam an – „genau dasselbe haben wir in FerretSharp schon behoben“. Hinweis des Nutzers: FerretSharp schaltet zusätzlich die Hardware-Beschleunigung ein.

## Abgleich mit FerretSharp (Stand `origin/main`, 3.72.0)
- Schon da (ADR 0009): `CopyFence` (RepoBoard mit zusätzlicher Prüfung des Query-Werts) und der Bild-Teil von `WebViewCapture` – bis auf Kommentare gleich.
- Fehlte: ADR 0043 (GPU in Remote-Sitzungen, `--rdp-software`, `DisplayWatch`) und der Neustart-Teil von ADR 0038 mit den Nachträgen Sitzungswechsel (2026-11-03) und leeres Fenster über RDP (2026-11-06).
- Der Größenfehler („Bild eine Größe hinterher“ über RDP) ist in FerretSharp in der Ursache offen (`fix-webview-size-diagnostics.md` dort); der Ausweg ist der Neustart der Aufnahme beim Wiederherstellen aus minimiert. Kein neuerer Fix in FerretSharp.

## Gebaut
- `Core/CommandLine`: `--rdp-software`, `GpuInRemoteSession` (Test, auch nach `Restart`).
- `App/Program`: setzt `Switch.System.Windows.Media.EnableHardwareAccelerationInRdp` vor `new App`.
- `App/Services/DisplayWatch` aus FerretSharp, gestartet vor dem Fenster.
- `App/Services/WebViewCapture` auf dem FerretSharp-Stand; behalten aus RepoBoard: `MissingMembers` (um die neuen Member erweitert), Dispatcher am Prüf-Timer des Bildpuffers. Weggelassen: `FramesArrived` (nur für `WebViewSizeWatch`).
- `App`: Neustart 3 s nach Resume und nach Sitzungswechsel (`WatchSleep`, wie FerretSharp), Abmelden in `OnExit`.
- `MainWindow`: Neustart beim Wiederherstellen aus minimiert und – über FerretSharp hinaus, Vorschlag (nicht bestätigt) – beim Zeigen aus dem Infobereich.

## Geprüft
- `dotnet build -warnaserror`, `dotnet test`: 799 grün (inkl. `The_pinned_WebView2_has_every_member_used` mit den neuen Membern).
- E2E (Testinstanz im Scratch, Konsole, Tier 2, 1440×900): Start, minimieren/wiederherstellen, maximieren, minimieren/wiederherstellen, wiederherstellen, schließen (versteckt), zweiter Start (zeigt). Log: „Display: remote session no, … render tier 2, GPU in a remote session on“, „front buffer at the start: available“, „Display changes … taken over“, „Frames … taken over“; je ein „Restarting the WebView's capture (back from minimized)“ bzw. „(shown from the notification area)“ mit „taken over“ danach; 0 Warnungen/Fehler. Bild danach in richtiger Größe.
- **Nicht geprüft:** eine echte RDP-Sitzung, Ruhezustand, Sitzungswechsel (nicht im E2E auslösbar). Beim Nutzer prüfen.

## Zu testen beim Nutzer
- Über RDP: im Log „render tier 2“ und „GPU in a remote session on“; Tippen und Klicks flüssig.
- Steht das Bild nach dem Start oder Maximieren in der alten Größe: einmal minimieren und wiederherstellen; der Größenfehler selbst ist auch in FerretSharp noch offen.
