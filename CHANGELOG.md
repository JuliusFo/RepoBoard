# Changelog

All notable changes to this project are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), versions follow [SemVer](https://semver.org/).

## [Unreleased]

## [1.5.0] - 2026-12-03

### Added

- The branch list of an opened row has a search field: it shows only the branches whose name contains the text, local and remote ones (“origin/” finds the remote ones); Esc empties it.
- A detail view of one repository over the whole window, for conflicts and long file lists: open it from the row’s new button, the row’s menu, or “Resolve conflicts” at the branch while a merge, rebase, cherry-pick or revert has conflicts. The changes and the commit box sit at the left (fold them to a strip to give the diff the width), the right has a tab each for the diff, the history with a commit’s files and diff, the branches and the stash. “Board” or Esc go back, to the repository’s row.
- ↑ and ↓ on a file of the changes or of a commit move to the next file and show its diff – in the detail view and in the opened row.

### Fixed

- With the keyboard on a branch’s button (Switch, Merge, Rebase, Delete), a branch created or deleted meanwhile (in another window or terminal, or by a fetch) no longer moves the focus to another branch’s button.

## [1.4.0] - 2026-12-02

### Security

- “Scan folder” lets git itself read each repository’s configuration and index – from an empty git folder of RepoBoard’s own, never in the repository – instead of its own reader, which read them differently from git four times; a value like `"/"/host/share` for a file on another computer’s share no longer passes. A proxy, a certificate authority of the repository’s own, `sslVerify = false`, a bundle URI and a gc hook are no longer called harmless: with a proxy and `sslVerify = false` a repository from an archive could pass your GitHub token to whoever runs the proxy. A nested repository at a submodule entry without `.gitmodules` (its fsmonitor ran on the first status), a quoted object folder on a share and a `.git` naming a neighbouring repository are named too.
- An ignored file whose name differs only in case from an incoming one (`.ENV` against `.env`) is no longer overwritten by a pull, auto-pull, branch switch, merge or rebase on Windows.

### Changed

- A pull by click is checked like auto-pull: it no longer fast-forwards under a stopped revert or rebase, and says why for a detached HEAD or a deleted upstream; a click that waited for an auto-pull no longer reports its commits a second time.
- Auto-pull fetches the upstream’s remote first and the other remotes after it: a second remote that does not answer no longer keeps every auto-pull out.
- A dragged group lands right before the group it is dropped on, where the line shows (dragged down it went below it).
- Renaming a group onto another group’s name and pressing Enter moves the focus to “Merge” first; a second Enter merges.
- Smaller packages: the app no longer ships the Windows Runtime projection (24 MB) it never used.

### Fixed

- Exiting while a git operation runs keeps the window away and starts nothing new; a second start meanwhile waits and takes over once RepoBoard has ended, instead of being lost.
- The second click of a double click on a dialog’s button no longer lands on the board behind it (it switched on a row’s auto-fetch).
- The right-click menu of a group shows the color just picked; repeated connection failures over HTTPS are reported once, not with every auto-fetch; a hook that leaves a program running no longer holds the repository for three minutes and fails a pull that worked; taking a repository off the board waits for its running operation; “Move up/down” have icons of their own; “behind” in a group’s menu has the color of the table.
- Programs RepoBoard starts (terminal, VS Code, git hooks) no longer inherit its WebView background color.

## [1.3.0] - 2026-12-01

### Added

- Your own order of the repositories: drag a repository by its name onto another one’s row – a line shows whether it goes above or below, and it joins that row’s group – or use “Up” and “Down” in its menu. “Sort by name” in a group’s menu (also “No group”) puts a group back in the order of names; without groups, “Sort all by name” is in a repository’s menu. Dropped onto its own group’s header, a repository goes last there. A repository put into a group goes last there, a new one last in “No group”. The order is kept in `config.json` as the order of its repositories; it reads as before, since that was sorted by name. An older RepoBoard sorts by name again when it saves.
- A color for each group, if you like: “Color” in a group’s menu offers eight (blue, green, orange, red, purple, teal, pink, gray) and “None”. The group’s header shows it as a stripe at its left edge and a light tint, in the light and the dark mode. The menu stays open while you try colors.

### Changed

- The update dialog lists what is new in every version since yours, not only in the newest – now also in the portable zip and when no delta packages are at hand: the notes come from the release list the check reads anyway. If you skipped more releases than GitHub lists at once (10), it says older ones are on GitHub. This shows from the update after the release that contains it.
- A group’s header stands apart from the repositories in it: its own background in both color schemes, a stronger line below and a bolder name.
- Push is off when there is nothing to push (no local commits ahead of the upstream, a detached HEAD, no commit yet); its tooltip says why. A branch never pushed, one whose upstream is gone on the remote and one that pushes to another remote than it pulls from (a fork with `remote.pushDefault` or `pushRemote`) can still be pushed.

### Fixed

- Hovering a branch no longer puts the delete button where “Switch” was: “Switch” keeps its place at the right edge, merge, rebase and delete appear to its left, delete set apart.
- Hovering a changed file no longer puts “Discard” where the path ended: the button keeps its room, the path does not shrink.
- Hovering the current branch keeps its tracking and date: it has no buttons that need the room.

## [1.2.0] - 2026-12-01

### Added

- `THIRD-PARTY-NOTICES.txt` next to `RepoBoard.exe` (installer and portable zip): the components RepoBoard ships and their licenses.
- Group menus as in FerretSharp: “⋯” or a right-click on a group’s header shows how many of its repositories have changes, are behind or sync on their own, and renames the group, adds repositories, moves it up or down (also without a mouse) and removes it. Renaming a group onto another’s name merges both after saying so.
- A repository’s menu (“⋯” or a right-click on its row): move it into another group, out of its group, or into a new one.
- Settings as a page of their own, as in FerretSharp: the sections at the left, a search over every setting, Esc or “Back to the board” returns. The activity log stays in view below it.
- Color scheme (as Windows, light, dark – switches at once) and language (as Windows, English, Deutsch – after a restart) in the settings. `--theme` and `--lang` still win for their session.

### Changed

- The settings menu at the top right is gone: the gear opens the settings page. The auto-sync interval moved from the top bar into the settings (Auto-sync), next to the pause.
- A group’s header is slimmer: no grip, rename and remove buttons – the header itself is dragged to reorder, a click still folds it. Renaming and “New group” open a small dialog instead of a field in the header.
- The page is shown by the classic WebView2 window again (from the `Scarlet.AspNetCore.Components.WebView.Wpf` package instead of Microsoft’s), not as a captured picture: hover and clicks show at once, dragging a group or repository works beyond the window. Showing the window from the notification area can show one frame of empty background before the page.

### Fixed

- A notification level edited by hand into `config.json` with a name RepoBoard does not know no longer makes the whole file unreadable (an empty board): it takes the default, as does a color scheme or language it does not know.
- Over Remote Desktop the window renders on the GPU like at the console: typed text and clicks no longer show late. `--rdp-software` goes back to software rendering.
- The window’s picture no longer stands still, keeps the old size after maximizing or freezes after sleep or after switching between Remote Desktop and the console: there is no captured picture any more.

### Internal

- The workarounds for the captured picture (waiting for the GPU copy, restarting the capture, holding the mouse while dragging) and `RepoBoard.App.Tests`, which tested only them, are removed. `Measure-PictureDelay.ps1` sees an opened row again; `Invoke-RealClick.ps1 -ViaX/-ViaY` drags out of the window and back.
- A test checks that every shipped package stands with its version in `THIRD-PARTY-NOTICES.txt`.
- `Start-TestInstance.ps1 -Lang none -Theme none` starts a test instance without `--lang` and `--theme`, so the saved settings apply.

## [1.1.0] - 2026-11-30

### Added

- Groups: make groups by hand and put each repository into one – by dragging its name onto a group’s header or ticking it in a list. Fold a group, drag it to another place, rename or remove it (its repositories stay). A group’s header switches auto-fetch and auto-pull for every repository in it, fetches them and updates them.
- “Update all” – of the board or of a group: fetches each repository and fast-forwards those that have only fallen behind, by the rules of a pull; a repository with a local change in the way is left alone. The result lists what was updated, already up to date, left alone (with the reason) or failed.

### Changed

- The configuration file is now version 2. RepoBoard 1.0 does not save over it – going back shows an empty board until the newer version runs again.
- The top bar fits a 1440 px window again: “Scan folder” is in the settings menu (and on the empty board), “Fetch all” is an icon. In a narrower window the buttons move to a second line instead of being cut off.

## [1.0.1] - 2026-11-30

### Fixed

- A start at the moment another RepoBoard on the same data folder ends (a restart into an update) no longer runs without the instance lock: it took the lock file Windows was still deleting for one it may not open, and two instances could fetch and pull the same repositories.

## [1.0.0] - 2026-11-30

### Security

- “Scan folder” no longer calls a repository harmless that git reads differently: a configuration with a lone carriage return, a line ending in a backslash, an open quote or a NUL character hid a `core.fsmonitor` from it. It also names `core.protectNTFS` switched off (a pull could then write a hook into `.git/hooks` and run it – RepoBoard now keeps that protection on for every git call), files git reads on each status from another computer’s share (worktree entries, alternates, ignore and attributes files, certificates), shares written as device paths or `file:////host`, and a `.git` that points to another repository’s git folder.
- Names and paths from a repository show their hidden characters also in the scan, clean-up and worktree dialogs, the row, tooltips and Windows notifications; zero-width spaces are marked too.

### Changed

- Pull fetches and then makes the same checked fast-forward as auto-pull.
- Exiting waits up to 30 seconds for a running git operation, with a notification; “Restart now” waits until none runs.
- Tab stays inside a dialog; a closed button says why it is closed; the dark mode’s faint text is easier to read.
- RepoBoard names a git older than 2.40 in the activity log at start (squash-merged branches need 2.40).
- A deleted branch’s commit id and the command that brings it back are in the log file too, for 14 days.

### Fixed

- Pull, auto-pull, a branch switch and a rebase no longer overwrite or delete a file you keep ignored (a local `.env`): auto-pull skips and names it, the others refuse. A rebase also checks the files of every commit it replays – one a commit added and a later one removed deleted your ignored file of that name.
- Aborting a cherry-pick or revert of several commits started in the terminal names the commits already made that leave the branch, and the activity log keeps where the branch was.
- Exiting or restarting into an update no longer stops an auto-pull halfway, which could leave a half-updated worktree and `index.lock`.
- Pausing auto-sync, switching it off or removing a repository now stops repositories still waiting in a running auto-sync.
- Auto-sync no longer locks a repository for minutes while a push of one of its worktrees waits for a sign-in.
- A double click in branch clean-up no longer answers the second question unread; a question that reads first no longer replaces one that is open.
- The opened row no longer slows down with many new files (the discard buttons were checked per file against the whole list).
- The same auto-sync failure is reported again after switching auto-sync off and on.
- A scan that adds many repositories, and a fetch of a repository with many worktrees, read the status of at most eight at once.
- “Open” of a conflicted file whose name ends in a dot opened the file beside it; VS Code and PowerShell get the PATH Windows has now, not the one from RepoBoard’s start.
- A hovered branch keeps room for its name.

### Internal

- Review 0.5.0 (R2): `BoardService` in partial files by area; `OperationCheck`, `OperationText`, `ModalFrame`, `PathList`, `PickSelection`, `Paths.FileIn`; the question carries its action; tests for every share path of the scan, abort and skip of each operation, the auto-sync service’s catches and more; history and pick tests split for a shorter run.

## [0.5.0] - 2026-11-29

### Security

- “Scan folder” no longer runs git in what it finds before you agree: it lists the repositories with what each one’s own configuration would run on RepoBoard’s git calls – a program on every status (`core.fsmonitor`), hooks, an ssh command, included configuration, any other setting it does not know as harmless (a filter, a diff driver, an LFS transfer agent, a remote on another computer’s share …), also in submodules, and a git folder on another computer’s share, which it does not read – and whether a worktree’s repository lies outside the folder. Only plain repositories inside the folder are ticked; you tick the others.
- Unicode direction controls in a diff or commit message show as ⟨U+202E⟩ instead of reordering the line (“Trojan Source”).
- A commit whose subject or author holds the old field separators can no longer add a made-up commit to the history or shift the fields of its row.
- Opening a folder whose name contains “;” in Windows Terminal no longer runs the rest of the name as a command.
- A worktree entry pointing at another computer’s share is left out unless the repository itself is on a share.

### Added

- Clean up branches (WP-08): hover a branch in an opened row for its delete button. A local branch asks first and says whether any of its commits are on no other branch (“Delete anyway”) or why it stays (checked out here or in a worktree); a remote branch is deleted on its remote – the question says if its commits would be gone here too – only while nobody pushed to it since the question opened, and never the remote’s default branch. “Clean up …” in the branch list and, for every repository, in the settings menu list the branches whose upstream is gone, that are merged into the default branch or whose changes are in it after a squash merge; ticked are those whose upstream is gone and that lose nothing, and branches with commits of their own ask a second time. The activity log keeps the commit id of every deleted branch with the command that brings it back.
- Removing a worktree can delete its branch too (“Delete branch … too”), offered when the branch loses no commits and ticked when its upstream is gone.
- Discard changes (WP-06): hover an unstaged file for its discard button, or use “Discard all” in the head of the unstaged files. RepoBoard asks first with every file and where its changes go: changed tracked files go back to their staged version (or the last commit’s) and their changes are kept as an entry in the stash list, from where “Apply” brings them back; new files go to the recycle bin. Staged changes stay. If a file was staged or committed in the meantime, nothing is discarded.
- Stash (WP-06): below the commit box in a section that is collapsed until you open it (it stays open or closed for every repository while RepoBoard runs), stash all changes with an optional message, with new files if you tick it. The stash list shows each entry with its time and – on a click – its files, with “Apply” (keeps the entry), “Pop” (drops it, unless a conflict comes up) and drop (asks first). An entry is found by its commit, so a stash made meanwhile in another worktree or terminal does not make a click hit the wrong entry.
- Finish a merge or rebase (WP-07): an unfinished merge, rebase, cherry-pick or revert – started in RepoBoard, the IDE or the terminal – shows as a bar above the files of the opened row: what runs, the rebase’s step (“commit 2 of 5”) and how many conflicts are left. “Continue” commits what is staged with git’s message and goes on (a rebase stops again at the next conflict), “Skip” leaves out the commit it stopped at, “Abort” goes back to the state before; skip and abort ask first and list every changed file that may go back, and do nothing if the operation or the files changed since. Conflicted files have their own group with the kind of conflict, “Open” (VS Code, with its merge editor) and “Resolved”, which asks first if git still finds conflict markers in the file.
- Merge and rebase: hover a branch in an opened row for “Merge” (into the current branch – a fast-forward, or a merge commit with git’s message) and “Rebase” (the current branch onto it). Only with no staged, changed or conflicted files and no ignored file git would overwrite; a rebase only of commits no remote has, so never a force push.

### Changed

- Removing a repository from the board has its own icon and an activity entry; the X only hides or closes.
- Dialogs and the settings menu close with Esc.
- The folder dialog starts where your repositories are.
- The window fits the screen’s work area; the page’s language follows the app’s, as does Blazor’s error bar.
- Light mode: warning, error and green texts have more contrast; the backdrop behind a dialog darkens in the dark mode.
- The tick no longer reads a status another reader just read; fewer git processes at start.
- A revert or cherry-pick that stops at a conflict is finished in the row now instead of the IDE or terminal; a cherry-pick that comes out empty (after a squash merge) ends with “Skip”.
- While an operation is unfinished, the commit box is closed (“Continue” commits), “Stage all” leaves conflicted files alone and “Unstage all” waits until the operation is finished.

### Fixed

- Auto-pull and Pull never use git’s autostash: with `merge.autoStash` (or `pull.rebase` with `rebase.autoStash`) set, a fast-forward over overlapping local changes put them back with conflict markers and reported success. Now git refuses and your file stays as it was.
- A failing auto-pull (local changes in the way) is reported once instead of on every interval, with a Windows notification each time.
- Auto-sync and “Fetch all” no longer hold every repository busy while they wait for the network: offline, all rows showed a spinner and commit was locked for minutes. A network slot stays free for your clicks.
- Switching to a remote branch creates a local branch that tracks exactly that one; it used to switch to the local `main` of another remote or to an unrelated local branch of the same name.
- A repository folder whose `.git` was deleted counts as missing; before, RepoBoard showed, auto-synced and committed the repository around it.
- The auto-pull’s fast-forward has the network time limit and never asks for credentials in the background (Git LFS, partial clones).
- A clone of an empty repository no longer shows “upstream deleted” and gets the first commit pushed to it.
- A second start while RepoBoard is still starting (autostart at sign-in) brings the window instead of saying “already running”; an elevated running instance no longer crashes it.
- A fetch of a repository and a pull in its worktree at the same time no longer fail with “cannot lock ref”.
- “All branches” or “Load 50 more” while the status is read is no longer lost.
- Dates in the branch list and history, and how a branch stands to its upstream, are in the app’s language.
- Adding a repository git refuses (`safe.directory`, a broken config) shows git’s reason.
- A missing repository folder says so instead of “git was not found”.
- “In VS Code” without VS Code on the PATH says so.
- The checkbox of a file whose stage or unstage failed shows the file’s real state again, on both lists.
- A repository without a commit no longer counts as “ahead”.
- The amend tooltip says “unknown” instead of “already pushed” when git cannot tell.
- A commit message whose first paragraph spans two lines shows the same subject everywhere.

### Internal

- Review 0.4.0 (R1): `Paths` for path comparisons, `PickCheck` for the commit tools’ rules, `DiffBody`, `CommitText`, `UpdateComponent`, FerretSharp leftovers removed; the CI builds the self-contained release publish before a tag; tests for the auto-sync cases of ADR 0003, config states, `GitRunner`, the scanner and more.
- git’s messages show as a terminal shows them: a progress line git rewrote (“Rebasing (1/2)”) no longer runs into the error after it.
- `OperationInfo` reads an unfinished operation from the git folder, with a key per step that abort and skip check inside the gate (ADR 0015). git never opens an editor for RepoBoard (`GIT_EDITOR=:`); merge, rebase and continue run with a three-minute limit, enough for signing.
- Discard and stash (ADR 0016): `StashCheck` holds the rules for buttons and gate, `IRecycleBin` is the host’s recycle bin (`SHFileOperation` with undo, Windows asks before a permanent delete); the file watcher also reads the stash’s reflog, which alone changes when an older entry is dropped.

## [0.4.0] - 2026-11-22

### Added
- Stage hunks and lines (WP-25): each hunk of the diff view has a button “Stage hunk” (“Unstage hunk” on the staged side). A click on a changed line at the left edge selects it, Shift+click selects a range; the button then stages or unstages only the selected lines. Works for new files (the index gets a new file with just those lines) and deleted ones. Only the index is changed, never the file on disk; if the file changed since the diff was read, git refuses the patch and nothing is staged.
- History and commit tools (WP-09): the history of an opened row shows a graph of branches and merges, “All branches” adds every local and remote branch, “Load 50 more” goes further back (up to 1,000 commits). A click on a commit shows its whole message, author and committer, parents (click to go there), refs, the files it changed and their diff against the first parent, in place of branches and history.
- Revert a commit of the current branch or cherry-pick one of another branch – only without staged, changed or conflicted files, not for merge commits and not when an ignored file lies at one of the commit’s paths (git would overwrite it without a word); a change the branch already has is not picked again. If git stops at a conflict – or a cherry-pick comes out empty, as after a squash merge – it stays unfinished for the IDE or terminal and the row says how to go on.
- “Amend last commit” in the commit box: starts from the last commit’s message and replaces that commit with the staged changes and the new message – only while no remote branch has it, so never a force push, and only the commit whose message it started from: if another commit becomes the last one meanwhile, the box unticks and says so.

### Internal
- Partial staging through `git apply --cached` (ADR 0012): `HunkPatch` builds the patch from the shown hunk and the selected lines, `GitRunner` can now pass input on stdin.
- Commit graph and commit tools (ADR 0013): `CommitGraph` lays out lanes from `git log --topo-order` with parents, `GitClient` reads commit details and diffs through `git show --diff-merges=first-parent`; commit ids are checked to be hex before any command takes them.

## [0.3.0] - 2026-11-21

### Added
- Instant refresh (WP-03): RepoBoard watches each repository’s folder and git folder and reads its status about a second after something changed – a commit, branch switch, fetch, staged or saved file in the IDE or terminal, or a new worktree. Build output (`bin`, `obj`, `node_modules`, `.vs`, `.idea`, `TestResults`) is left out; during a long series of changes the status is read at most every three seconds.

### Changed
- The status tick reads watched repositories and worktrees only every two minutes as a fallback instead of every 20 seconds, so many worktrees no longer mean a git process each every 20 seconds; repositories that cannot be watched (a network drive, a folder that is gone) are still read every 20 seconds.

### Internal
- File watchers (ADR 0011): `RepoWatchService`, `WatchMap` and `ChangeDebouncer` in Core; in the git folder only a positive list of files counts, so what RepoBoard's own `git status` writes with fsmonitor or Git LFS never triggers the next read. Git tests stop looking for a repository at the temp folder (`GIT_CEILING_DIRECTORIES`).

## [0.2.0] - 2026-11-21

### Added
- Worktrees (WP-04): a repository’s linked worktrees show as rows below it, closed behind a count in its row – each with its branch, ahead and behind, changes and an unfinished merge or rebase, and the same actions as a repository (open, stage, commit, diff, switch branch, pull, push, Explorer, terminal, VS Code). Worktrees made by Claude Code sessions are marked “Claude”, locked ones “locked”. The chips and the search look at worktrees too. A worktree you add or scan shows below its repository instead of on its own.
- Remove a worktree, or “Clean up …” the worktrees of a repository that look done – branch merged into the remote’s default branch, upstream deleted, detached on a merged commit, folder gone. RepoBoard asks first and lists, per worktree, every ignored file git deletes with it, and checks again right before removing; a worktree with changed or new files, a locked one, one with an unfinished merge or rebase and a detached one with commits no branch holds are shown but never removed. Only worktrees whose upstream was deleted or whose folder is gone are ticked from the start. The branch always stays.
- Diff view (WP-05): a click on a changed file in an opened row shows its staged or unstaged changes next to the list, in place of branches and history – git’s own diff, inline, with old and new line numbers, the changed words highlighted, Windows line endings and a missing newline at the end marked, binary files named. The diff follows the file when you stage or unstage it and is read again with each new status; Esc, the X or a second click closes it.

### Fixed
- A branch whose upstream was deleted on the remote (as after a merged pull request) showed “up to date”; it now shows “upstream deleted”.
- Hover effects and the result of a click often showed late or only with the next mouse move: RepoBoard now waits until each picture of the page is really copied before the window shows it.

### Internal
- `RepoBoard.App.Tests` (Windows): the Direct3D interfaces of the copy wait and the WebView2 members it relies on; `tools/e2e/Measure-PictureDelay.ps1` measures how long a hover or click takes to show in the window.

## [0.1.0] - 2026-11-21

### Security
- Credentials in git’s messages are masked before they reach the row, the activity log and Windows notifications: the password or token in a remote URL (`https://user:***@host`, `https://***@host`) and GitHub and GitLab tokens in a server’s `remote:` lines.

### Added
- One page for all repositories (WP-01): branch, commits ahead and behind, staged, changed, new and conflicted files, the time of the last fetch (also from the IDE or terminal) and a merge or rebase still in progress. Filter chips with counts (changes, behind, ahead, auto-sync, problems) and a search over name, path and branch.
- Fetch, pull (fast-forward only) and push per repository, fetch all; the first push of a branch sets its upstream.
- An opened row stages and unstages files, commits the staged files or everything, commits and pushes, switches to a local or remote branch and creates a new one, and shows the last 15 commits.
- Auto-fetch and auto-pull per repository, switched on and off in the table, at an interval of 1 to 60 minutes. Auto-pull only fast-forwards a branch that has only fallen behind; it leaves a detached HEAD, a branch without upstream or with local commits, conflicts and an unfinished merge or rebase alone and says why. Background syncs never ask for credentials.
- An activity log of what happened, above all what auto-sync did; the same failure is logged once.
- Add a repository or scan a folder for repositories (three levels deep); open a repository in the Explorer, a terminal or VS Code.
- English and German (`--lang=en|de`, otherwise the language of Windows), light and dark following Windows (`--theme=dark|light`).
- Notification area (WP-02): closing the window keeps RepoBoard and auto-sync running; the icon’s menu opens the window, fetches all, pauses auto-sync until the next start and exits, its tooltip counts repositories behind or with problems. Starting RepoBoard again brings the hidden window back.
- Windows notifications for auto-pulls, failures and skipped auto-pulls, one per auto-sync run; a click on the notification opens the repository’s row. Choose auto-pulls and problems, problems only or off.
- Start with Windows in the notification area (`--minimized`), and a settings menu for closing, start with Windows, notifications and the pause.
- `--exit` ends the RepoBoard running on a data folder; a program icon.
- Installer and updates (WP-10): `RepoBoard-win-Setup.exe` installs for your user without admin rights, `RepoBoard-win-Portable.zip` runs without installing; both update themselves. RepoBoard checks the GitHub releases at start and while it runs (hourly, every 4 hours or daily; switch off or “Check now” in the settings) and only reports: a button in the top bar, once a Windows notification per new version, a dialog with what is new. Downloading and the restart into the new version wait for your click.

### Internal
- Project set up like FerretSharp: .NET 10, WPF host with BlazorWebView, Razor class library, Core without Windows APIs; rules, skills, ADRs, CI on Linux and Windows.
- Release workflow on a version tag: Velopack packages (full and delta), release notes from this changelog.
- E2E: `Start-TestInstance.ps1 -Exe` starts a portable Velopack test version; `Invoke-TrayIcon.ps1` drives the notification-area icon without injected input; `Stop-TestInstance.ps1` ends through `--exit`.
