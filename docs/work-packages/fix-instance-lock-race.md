# Fix: Instanzsperre beim Neustart in ein Update

Branch `fix/instance-lock-race` (PR #21), Release 1.0.1 (2026-11-30). Protokoll nachgetragen mit Review 1.3.0 (D4): das Paket hatte keins, und wer `InstanceLock.cs` ändert, fand über den Index die Falle nicht.

## Was gebaut wurde

- `Core/IO/InstanceLock.TryAcquire`: Ein Start in dem Moment, in dem eine andere Instanz auf demselben Datenordner endet (Neustart in ein Update), lief ohne Sperre. Die Sperrdatei, die Windows gerade löscht, öffnet mit „Zugriff verweigert“, `File.Exists` sieht sie aber noch – der Start hielt sie für eine fremde Datei, die er nicht öffnen darf, und machte ohne Sperre weiter wie bei einem schreibgeschützten Ordner. Zwei Instanzen fetchten und pullten dann dieselben Repos.
- Jetzt: Eine Sharing Violation (`IOException`) oder ein laufender Prozess hinter der Datei heißt „läuft“. „Zugriff verweigert“ ohne Prozess wird wiederholt; erst eine Datei, die zu bleibt, gilt als fremd.

## Falle

- „Zugriff verweigert“ beim Öffnen einer Datei, die `File.Exists` noch sieht, ist unter Windows auch eine Datei, die gerade gelöscht wird (Delete Pending) – nicht nur eine fremde ACL. Erst nach einem weiteren Versuch entscheiden (CI unter Last, Release 1.0.0).
