# Fix: Bild verrutscht nach Start/Minimieren, Text hinkt (GPU über RDP, Neustart der Aufnahme)

Branch `claude/repoboard-ui-alignment-fix-d1d774`, 2026-11-30, Release 1.2.0. ADR 0019.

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
- `MainWindow`: Neustart beim Wiederherstellen aus minimiert; beim Zeigen aus dem Infobereich nur, wenn im versteckten Zustand ein Anlass ausgelassen wurde (`CaptureRestartPlan`, siehe Nachtrag).

## Geprüft
- `dotnet build -warnaserror`, `dotnet test`: 799 grün, nach dem Code-Review 801 (inkl. `The_pinned_WebView2_has_every_member_used` mit den neuen Membern).
- E2E (Testinstanz im Scratch, Konsole, Tier 2, 1440×900): Start, minimieren/wiederherstellen, maximieren, minimieren/wiederherstellen, wiederherstellen, schließen (versteckt), zweiter Start (zeigt). Log: „Display: remote session no, … render tier 2, GPU in a remote session on“, „front buffer at the start: available“, „Display changes … taken over“, „Frames … taken over“; je ein „Restarting the WebView's capture (back from minimized)“ mit „taken over“ danach; 0 Warnungen/Fehler. Bild danach in richtiger Größe. (Der erste Stand startete auch bei jedem Zeigen aus dem Infobereich neu – geändert im Code-Review, siehe Nachtrag.)
- **Nicht geprüft:** eine echte RDP-Sitzung, Ruhezustand, Sitzungswechsel (nicht im E2E auslösbar). Beim Nutzer prüfen.

## Zu testen beim Nutzer
- Über RDP: im Log „render tier 2“ und „GPU in a remote session on“; Tippen und Klicks flüssig.
- Steht das Bild nach dem Start oder Maximieren in der alten Größe: einmal minimieren und wiederherstellen; der Größenfehler selbst ist auch in FerretSharp noch offen.

## Nachtrag: Code-Review (2026-11-30)
Unabhängiger Reviewer, drei Durchgänge. Entscheidungen des Nutzers: zu #1 „Per RDP.“; zu #3 nach dem Vorschlag „Ja, so umsetzen“, nach der Messung „Nur wenn nachgeholt“; zum zweiten Durchgang „5, 6 und 8“.
1. M (Verdacht) – Behebt der Fix das gemeldete Symptom an der Konsole? Die Meldung stammt aus einer RDP-Sitzung, dort greift der GPU-Schalter. Kein Code geändert; der Größenfehler selbst ist auch in FerretSharp offen (Backlog).
2. K – CHANGELOG versprach, das Maximieren selbst sei behoben. **Behoben:** „… once the window is minimized and restored“.
3. K – Neustart nach Resume/Entsperren auch im versteckten Fenster, beim Zeigen ein zweiter. **Behoben:** im versteckten Fenster nur vorgemerkt. Gemessen (PrintWindow alle ~16 ms nach dem Zeigen aus dem Infobereich, je 3 Läufe, Gegenprobe mit einem Build ohne Neustart beim Zeigen): Neustart bei jedem Zeigen → erstes sichtbares Bild ganz schwarz, 60–90 ms später vollständig; ohne → sofort vollständig. Deshalb beim Zeigen nur noch, wenn ein Anlass vorgemerkt ist. Nachher gemessen: 15 von 16 Mal sofort vollständig, kein Neustart im Log; einmal war das erste Bild schwarz – beim ersten Zeigen 2 s nach einem Neustart durch Minimieren/Wiederherstellen (Ursache offen, vermutlich die frisch aufgebaute Aufnahme). Mit Neustart bei jedem Zeigen: 5 von 5 schwarz.
4. K – Kommentar am WebView2-Pin nannte nur ADR 0009. **Behoben:** „(ADR 0009, 0019)“.
5. K (zweiter Durchgang, Verdacht) – „Front buffer available again“ startete auch im versteckten Fenster neu, 3 s später merkte der Sitzungswechsel zusätzlich vor: zwei Neustarts, beim Zeigen wieder schwarz. **Behoben:** derselbe Weg wie Resume/Sitzungswechsel (`RestartOrWhenShown`). Über RDP nicht nachgestellt (im E2E nicht auslösbar); die Reihenfolge deckt der Test ab.
6. K (zweiter Durchgang) – Doku und Kommentare beschrieben den Neustart bei jedem Zeigen. **Behoben:** CHANGELOG, ADR 0019, dieses Protokoll, Index, `app-host.md`, `tests.md`, Kommentar an `WatchSleep`.
7. K (zweiter Durchgang) – Fällt der nachgeholte Neustart nach 1 s gesperrtem Bild aus, ist die Vormerkung weg. **So belassen** (wie beim sichtbaren Neustart, selten; Ausweg Minimieren), in ADR 0019 unter Folgen.
8. Test (zweiter Durchgang, Vorschlag) – **Gebaut:** `CaptureRestartPlan` (Entscheidung „jetzt oder beim Zeigen“ ohne WPF) mit `CaptureRestartPlanTests` (sichtbar; mehrere Anlässe versteckt, ein Neustart mit dem letzten Grund; ein Neustart deckt die Vormerkung). Gegenprobe: `Now` immer sofort, `Shown` nie, `Restarting` ohne Wirkung – je ein Test rot.
9. K (dritter Durchgang) – Kommentar in `MainWindow` und die Log-Zeile „postponed“ nannten den Front Buffer bzw. das versteckte Fenster nicht. **Behoben.**
10. K (dritter Durchgang) – Ohne die Member für den Neustart (nach einem WebView2-Update) schrieb das Log „left to the next show“, nachgeholt wurde nie etwas, die Vormerkung blieb stehen (entstanden mit #5). **Behoben:** `RestartOrWhenShown` kehrt ohne Neustart-Möglichkeit still zurück. Ohne Test: die Member fehlen nur nach einem Paket-Update, das prüft schon `The_pinned_WebView2_has_every_member_used`.
11. K (dritter Durchgang) – Das schwarze erste Bild ohne Neustart (1 von 16) stand nur hier. **In den Backlog.**
- Vorher schon da (nicht durch diesen Fix): `App.OnExit` wartet ohne Zeitlimit auf das Stoppen des Hosts (FerretSharp: 8 s); die Timer in `WebViewCapture` werden nie gestoppt (wie FerretSharp). Entscheidung des Nutzers zum dritten Durchgang („Ja, alles“): **in den Backlog**, ebenso #9–#11 umgesetzt.
