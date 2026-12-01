# Fix: Gruppenköpfe heben sich ab, Push aus ohne Commits (`fix/group-heads-and-push`)

Branch `fix/group-heads-and-push`, 2026-12-01, nach Release 1.2.0.

Beobachtung des Nutzers (2026-12-01, Bildschirmfoto): „Die Gruppenköpfe heben sich fast nicht von den Repos ab; ich kann Push drücken, auch wenn gar keine lokalen Commits da sind.“ Entscheidung des Nutzers: „Ja, beides“ umsetzen.

## Gebaut
- Gruppenkopf (`repoboard.css`): eigener Hintergrund in beiden Farbschemata (`--group-head`, `--group-head-hover`), kräftige Linie oben und unten, Name fett 14 px, Zähler auf `--surface`. Die Schiene eines ausgeschalteten Schalters im Kopf bekommt eine eigene Farbe (`--group-head-track`); zwei zugeklappte Gruppen hintereinander teilen sich eine Linie.
- Push (`BoardFilter.HasToPush`/`PushOffReason`, `RepoRow`): aus, wenn nichts zu pushen ist, mit Grund im Tooltip (nichts voraus, detached HEAD, noch kein Commit). An bleibt er für einen nie gepushten Branch, einen gelöschten Upstream und einen Branch, der an ein anderes Remote pusht, als er pullt (`RepoStatus.PushesElsewhere`).
- `PushesElsewhere` liest das Board beim Status, den es zeigt (`BoardService.RefreshCoreAsync` → `GitClient.PushesElsewhereAsync`), nur bei einem Branch mit Upstream, der 0 voraus ist: `for-each-ref` mit `%(upstream:remotename)` und `%(push:remotename)`. Nicht `%(push)`/`@{push}`: bei `push.default=simple` mit eigenem Push-Remote antwortet git 2.41 „cannot resolve 'simple' push to a single destination“, obwohl `git push` pusht.

## E2E (Testinstanz, Scratch-Repos)
- Repos ahead, clean, behind, unpushed, forked (`remote.pushDefault=fork`), detached; Gruppen Alpha, Beta, Gamma zugeklappt, dunkles Schema. Push-Zustände und Tooltips stimmen, Schienen der Schalter sichtbar, eine Linie zwischen zugeklappten Gruppen, 0 Warnungen im Log. Das helle Schema nach den Review-Fixes nur nachgerechnet, nicht angesehen.

## Nachtrag: Code-Review (2026-12-01)

Entscheidung des Nutzers: „Alle, Variante a“ (Push-Ziel beim Status-Lesen mitlesen statt Push immer klickbar zu lassen); zum Befund des zweiten Durchgangs: „Ja, N1 beheben“.

- **M1** Push war bei einem Fork (`remote.pushDefault`, `branch.<n>.pushRemote`) aus, obwohl ein Push Commits schickte – „voraus“ zählt git nur gegen den Upstream: behoben (`PushesElsewhere`, `PushTargetTests`).
- **K1** Der Tooltip „keine lokalen Commits vor dem Upstream“ stand auch bei detached HEAD und ohne Commit: behoben, eigene Texte (`PushOffReason`, `BoardFilterTests`).
- **K2** `architecture.md` sagte nicht, dass Push aus sein kann: behoben.
- **K3** Ausgeschalteter Schalter im Gruppenkopf kaum sichtbar (Kontrast 1,2:1): behoben, eigene Schienenfarbe.
- **K4** Doppelte kräftige Linie zwischen zugeklappten Gruppen: behoben.
- **N1** (zweiter Durchgang) Die Push-Ziel-Abfrage lief in `GitClient.StatusAsync`, also bei jedem Status-Lesen in den Toren (Stash, Pull, „Alles aktualisieren“, Worktrees) – ein zweiter git-Prozess je Repo, den niemand las: behoben, nur noch in `BoardService.RefreshCoreAsync`; der Test läuft über ein Board.
- **N2** (dritter Durchgang) Der erste Schritt verlegte die Abfrage nach `ReadStatusAsync`, das auch die Prüfung nach dem Fetch in „Alles aktualisieren“ liest: als Rest von N1 mitbehoben, die Abfrage steht jetzt in `RefreshCoreAsync`.
- Vorher schon da bzw. Grenze des Wegs, in den Backlog: Fork nur über `remote.origin.pushurl` (beide Seiten heißen `origin`), `push.followTags` mit neuem Tag auf gepushtem Commit. Push bei gelöschtem Upstream legt den Remote-Branch wieder an (stand schon im Backlog). Nach einem Commit im Terminal bleibt Push bis zum nächsten Status-Lesen aus (mit Wächter 1–3 s) – hingenommen.
