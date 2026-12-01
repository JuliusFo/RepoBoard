# Klein: Update-Dialog mit den Notizen aller Versionen seit der installierten (`feat/update-notes-from-feed`)

Branch `feat/update-notes-from-feed`, 2026-12-01, noch nicht released.

Auftrag des Nutzers (2026-12-01): den Update-Mechanismus von FerretSharp übernehmen, „insbesondere, dass angezeigt wird, was sich zwischen der User-Version und der Remote-Version geändert hat, nicht nur seit dem letzten Update“.

## Ausgangslage
- Der Mechanismus war schon übernommen (WP-10 aus FerretSharp WP-32 und `small-update-notes-all-versions`): `AppUpdate.From(target, DeltasToTarget)`, Dialog mit je einer Überschrift je Version, Hinweis bei unvollständigen Notizen. Code von `VelopackUpdater`, `IAppUpdater`, `UpdateDialog` war bis auf Namen gleich.
- Die Releases auf GitHub haben alle Delta-Pakete, und in `releases.win.json` trägt jedes Paket (voll und Delta) die Notizen seiner Version (1.1.0 und 1.2.0 nachgesehen).
- Die Lücke liegt in Velopack (1.2.161, Quelltext geprüft): `UpdateManager.CreateDeltaUpdateStrategy` füllt `DeltasToTarget` nur, wenn lokal ein volles Paket liegt und das Ziel ein Delta hat. Portable hat kein lokales Paket (bis zum ersten Update), eine Setup-Installation verliert es u. U. – dann kamen nur die Notizen der neuesten Version mit dem Hinweis „nur die Notizen von …“. Zudem nahm `DeltasToTarget` die Versionen ab dem lokalen vollen Paket, nicht ab der installierten.

## Gebaut
- **Notizen aus dem Feed statt aus den Deltas:** `VelopackUpdater.FeedRecorder` umhüllt die `IUpdateSource` und reicht den Feed, den `CheckForUpdatesAsync` ohnehin liest, an die Prüfung zurück (Box über `AsyncLocal`: eine nach dem Zeitlimit aufgegebene Prüfung füllt nur ihre eigene). Keine zweite Anfrage gegen GitHubs Limit von 60 je Stunde – der Grund, warum FerretSharp das nicht gebaut hatte.
- `AppUpdate.FromFeed(installed, target, feed)` (`UI/State/IAppUpdater.cs`): alle Versionen des Feeds nach der installierten bis zum Ziel, je Version einmal, neueste zuerst (über `From`). **Vollständig**, wenn der Feed bis zur installierten Version zurückreicht (sie selbst oder eine ältere enthält): `GithubSource` liest nur die letzten 10 Releases.
- Ohne Feed oder ohne installierte Version fällt `CheckAsync` auf die Deltas zurück; `Downloaded` (Download wartet auf den Neustart) kennt weiter nur das Ziel.
- **Dialog:** Ist die Liste unvollständig und zeigt mehr als eine Version, sagt `UpdateText.NotesNotAll` „Versionen älter als {0}, die nach deiner erschienen sind, fehlen hier; sie stehen auf GitHub.“ ({0} = älteste gezeigte Version); mit nur dem Ziel bleibt `NotesOnlyTarget`.
- Tests: `AppUpdateTests.The_feed_brings_every_version_after_the_installed_one_up_to_the_target` (Theory: Feed wie GitHub mit vollen und Delta-Einträgen, Feed reicht nicht zurück, installierte Version fehlt im Feed, sie ist die älteste im Feed, nur das Ziel). Gegenprobe: `<=` → `<` in der Vollständigkeit lässt einen Fall scheitern.

## E2E (2026-12-01)
- Testversion wie `docs/e2e-testing.md` › Updates: einmal `dotnet publish -p:Version=0.1.90`, mit Pack-Id `RepoBoardE2E` als 0.1.90, 0.1.91 und 0.1.92 (je eigene Notizen) in einen Feed im Scratch-Ordner gepackt; das Portable-Zip von 0.1.90 entpackt, Testinstanz mit `--update-source=<feed> --lang=de`.
- Der Dialog zeigt „Installiert ist Version 0.1.90“, dann 0.1.92 und 0.1.91 mit ihren Notizen, ohne Hinweis (vorher bei Portable: nur 0.1.92 mit Hinweis, WP-10). „Herunterladen“ lädt 0.1.92 („ist heruntergeladen – ein Neustart installiert sie“), Log ohne Warnungen und Fehler. Neustart nicht geprüft (unverändert).

## Offen / nicht geprüft
- `NotesNotAll` nur im Test: der Fall braucht mehr als 10 übersprungene Releases auf GitHub.
- Wirkt erst beim Update **von** einem Release, das diese Änderung enthält – den Dialog zeigt die installierte Version.
- FerretSharp hat dieselbe Lücke (Portable, mehr als 10 Releases ohne Hinweis); dort nicht geändert.
- „Vollständig“ heißt vollständig, soweit der Feed reicht: Fehlt einem Release auf GitHub die `releases.win.json` (von Hand veröffentlicht, `vpk upload` gescheitert), überspringt `GitBase.GetReleaseFeed` es still – dessen Notizen fehlen ohne Hinweis. `release.yml` veröffentlicht erst nach einem erfolgreichen `vpk upload`.
- `FeedRecorder` und die Wahl zwischen Feed und Deltas in `CheckAsync` haben keinen automatischen Test (`RepoBoard.App` hat kein Testprojekt); der E2E lief gegen `SimpleFileSource`. Der Weg über GitHub (je Release ein Feed, zusammengefügt) zeigt sich erst beim ersten echten Update von einem Release mit dieser Änderung: dann prüfen, dass alle übersprungenen Versionen erscheinen.

## Nachtrag: Code-Review (2026-12-01)
Reviewer-Agent, Stand `abd3f40`: kein S-, kein M-Befund. Entscheidung des Nutzers: „Alle drei“.
- K1 `AppUpdate.From`: Doku nannte noch die Deltas als Quelle → behoben (Feed über `FromFeed`, Deltas als Rückfall).
- K2 Release ohne `releases.win.json` fehlt still → kein Code, in der Doku von `FromFeed` und oben unter „Offen“ festgehalten.
- K3 kein Test für `FeedRecorder` → kein eigenes Testprojekt, oben unter „Offen“ festgehalten.
- Vorher schon da, nicht geändert: Velopacks Prüfung nimmt keinen `CancellationToken` (abgefangen über `WaitAsync` und `_found` je Version); scheitert der Download einer `releases.win.json`, scheitert die ganze Prüfung.
