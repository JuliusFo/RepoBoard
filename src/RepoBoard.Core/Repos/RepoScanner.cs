namespace RepoBoard.Core.Repos;

/// <summary>
/// Finds repositories below a folder without descending into one it found. Each one found becomes a folder the user's git
/// runs in (status, hooks and settings of the repository), so git never runs in one here: <see cref="InspectAsync"/>
/// reads what the repository's configuration would run – the files git's own way through <see cref="ScanReader"/>, with
/// a git folder of RepoBoard's (review 1.3.0, A8) –, and the user ticks which to add (review 0.4.0, A9). A linked
/// worktree is found like a repository; its main worktree goes on the board instead (WP-04) – when that lies outside the
/// scanned folder, the list says so.
/// </summary>
public static class RepoScanner
{
    /// <summary>The repositories below <paramref name="root"/>, each read as <see cref="InspectAsync"/> does.</summary>
    public static async Task<IReadOnlyList<ScanCandidate>> CandidatesAsync(string root, ScanReader reader, CancellationToken ct, int maxDepth = 3)
    {
        var found = new List<ScanCandidate>();
        foreach (var path in Find(root, maxDepth))
        {
            found.Add(await InspectAsync(path, root, reader, ct));
        }

        return found;
    }

    /// <summary>
    /// What <paramref name="repo"/> would make git run, read from its git folder: <c>.git</c> as a folder, or as a file
    /// naming one (<c>gitdir: …</c>); a linked worktree's settings and hooks are its repository's (<c>commondir</c>).
    /// </summary>
    public static async Task<ScanCandidate> InspectAsync(string repo, string scanRoot, ScanReader reader, CancellationToken ct)
    {
        var gitDir = GitDirOf(repo);
        // A git folder on another computer's share, named by a file in the folder: not read before the user ticks it – reading
        // sends a sign-in to that host, and what it serves can change after the scan (second review pass R1).
        if (gitDir is not null && IO.Paths.IsShare(gitDir) && !IO.Paths.IsShare(repo))
        {
            return new ScanCandidate(repo, repo, false, [RepoRuns.GitDirOnShare]);
        }

        var common = gitDir is null ? null : CommonDirOf(gitDir);
        if (common is not null && IO.Paths.IsShare(common) && !IO.Paths.IsShare(repo))
        {
            return new ScanCandidate(repo, repo, false, [RepoRuns.GitDirOnShare]);
        }

        // A folder on the way to them that links to a share (gitdir: sub/link/real): the same, unread (fourth review pass R1).
        if (!IO.Paths.IsShare(repo) && (LinkedToShareOnTheWayFrom(repo, gitDir) || LinkedToShareOnTheWayFrom(repo, common)))
        {
            return new ScanCandidate(repo, repo, false, [RepoRuns.GitDirOnShare]);
        }

        var board = repo;
        // A linked worktree: its git folder lies in <repository>/.git/worktrees/<name>, the repository is the common folder's parent.
        if (gitDir is not null && common is not null && !IO.Paths.Same(gitDir, common)
            && System.IO.Path.GetFileName(IO.Paths.Full(common)) == ".git" && System.IO.Path.GetDirectoryName(IO.Paths.Full(common)) is { } main)
        {
            board = main;
        }

        var runs = new List<RepoRuns>();
        if (common is not null)
        {
            runs.AddRange(await FolderRunsAsync(gitDir!, common, reader, ct));
            runs.AddRange(await SubmoduleRunsAsync(repo, gitDir!, common, 0, reader, ct));
        }

        // gitdir: ../other/.git – the row would show that repository's index against this folder (everything deleted) and a
        // commit would write it there (review 0.5.0, A11, reproduced) – also with the other repository next to it in the
        // scanned folder (review 1.3.0, A10). A linked worktree's repository is named as outside below.
        if (gitDir is not null && IO.Paths.Same(board, repo) && !IO.Paths.IsUnder(IO.Paths.Full(gitDir), IO.Paths.Full(repo)))
        {
            runs.Add(RepoRuns.GitDirElsewhere);
        }

        var outside = !IO.Paths.IsUnder(IO.Paths.Full(board), IO.Paths.Full(scanRoot));
        return new ScanCandidate(repo, board, outside, [.. runs.Distinct().Order()]);
    }

    /// <summary>
    /// What the settings and hooks of one git folder run (a linked worktree's: its own and its repository's). A folder or file
    /// in it that is a link to another computer's share is named, not read (third review pass R1).
    /// </summary>
    private static async Task<List<RepoRuns>> FolderRunsAsync(string gitDir, string common, ScanReader reader, CancellationToken ct)
    {
        if (LinkedToShare(gitDir) || LinkedToShare(common))
        {
            return [RepoRuns.GitDirOnShare];
        }

        var found = new List<RepoRuns>();
        // config.worktree too: with extensions.worktreeConfig git reads it on top (shared and per worktree).
        string[] configs = IO.Paths.Same(gitDir, common)
            ? [System.IO.Path.Combine(common, "config"), System.IO.Path.Combine(common, "config.worktree")]
            : [System.IO.Path.Combine(common, "config"), System.IO.Path.Combine(common, "config.worktree"), System.IO.Path.Combine(gitDir, "config.worktree")];
        foreach (var config in configs)
        {
            if (LinkedToShare(config))
            {
                found.Add(RepoRuns.GitDirOnShare);
                continue;
            }

            found.AddRange(await ConfigRunsAsync(config, reader, ct));
        }

        var hooks = System.IO.Path.Combine(common, "hooks");
        if (LinkedToShare(hooks))
        {
            found.Add(RepoRuns.GitDirOnShare);
        }
        else if (HasOwnHooks(hooks))
        {
            found.Add(RepoRuns.Hooks);
        }

        // Paths git itself reads on every status or worktree list, before RepoBoard can filter: the worktrees' git folders
        // (git worktree list checks each) and the object folders of alternates (review 0.5.0, A13, reproduced).
        if (GitReadsFromShare(common))
        {
            found.Add(RepoRuns.GitDirOnShare);
        }

        return found;
    }

    /// <summary>
    /// A path in <c>worktrees/*/gitdir</c> or <c>objects/info/alternates</c> on another computer's share, or a folder or file
    /// on the way to one of them linked to one – checked step by step from the git folder, before anything is read (a
    /// junction <c>worktrees/x</c> to a share signed in when its <c>gitdir</c> was read; code review R2). Relative alternates
    /// count from <c>objects</c>, and an alternate's own alternates are read too, as git does.
    /// </summary>
    private static bool GitReadsFromShare(string common)
    {
        var root = IO.Paths.Full(common);
        var worktrees = System.IO.Path.Combine(root, "worktrees");
        if (LinkedToShareOnTheWay(root, worktrees))
        {
            return true;
        }

        // Every entry, not only folders: a link whose target is not there (a share that does not answer) is no folder on Linux.
        var entries = new List<string>();
        try
        {
            if (Directory.Exists(worktrees))
            {
                entries.AddRange(Directory.EnumerateFileSystemEntries(worktrees));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        if (entries.Any(entry => LinkedToShare(entry)))
        {
            return true;
        }

        var gitdirs = entries.Select(entry => System.IO.Path.Combine(entry, "gitdir"));

        foreach (var file in gitdirs)
        {
            if (LinkedToShareOnTheWay(root, file) || PathsIn(file).Any(path => IO.Paths.IsShare(path) || IsShareUrl(path)))
            {
                return true;
            }
        }

        return AlternatesReachShare(System.IO.Path.Combine(root, "objects"), root, 0);
    }

    private const int MaxAlternateDepth = 5;

    /// <summary>The alternates of an object folder, and theirs, on a share – or linked to one on the way.</summary>
    private static bool AlternatesReachShare(string objects, string root, int depth)
    {
        var file = System.IO.Path.Combine(objects, "info", "alternates");
        if (LinkedToShareOnTheWayFrom(root, file))
        {
            return true;
        }

        foreach (var path in PathsIn(file))
        {
            if (IO.Paths.IsShare(path) || IsShareUrl(path))
            {
                return true;
            }

            string full;
            try
            {
                full = IO.Paths.Full(System.IO.Path.Combine(objects, path));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return true; // not a path this reader understands: not harmless
            }

            if (IO.Paths.IsShare(full) || LinkedToShareOnTheWayFrom(root, full)
                || (depth < MaxAlternateDepth && AlternatesReachShare(full, root, depth + 1)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The paths in a gitdir or alternates file (without comments); none if it cannot be read. A quoted line is read as git
    /// reads it, C-style (<c>"\057\057host\057share"</c> is <c>//host/share</c> – review 1.3.0, A9, reproduced); one git
    /// could not unquote comes back as a path on a share: not judged, so not harmless.
    /// </summary>
    private static IEnumerable<string> PathsIn(string file)
    {
        string[] lines;
        try
        {
            lines = File.Exists(file) ? File.ReadAllLines(file) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        return [.. lines.Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => line.StartsWith('"') ? UnquoteC(line) ?? Unjudged : line)];
    }

    /// <summary>What <see cref="PathsIn"/> gives for a line it cannot read as git does: a share, so the repository is named.</summary>
    private const string Unjudged = @"\\unreadable\line";

    /// <summary>
    /// git's <c>unquote_c_style</c>: a line in double quotes with <c>\a \b \f \n \r \t \v \\ \"</c> and three octal digits
    /// (bytes, read as UTF-8); null for anything else.
    /// </summary>
    internal static string? UnquoteC(string quoted)
    {
        if (quoted.Length < 2 || quoted[0] != '"' || quoted[^1] != '"')
        {
            return null;
        }

        var bytes = new List<byte>();
        var body = quoted[1..^1];
        for (var i = 0; i < body.Length; i++)
        {
            var c = body[i];
            if (c == '"')
            {
                return null; // a quote inside ends git's string early
            }

            if (c != '\\')
            {
                bytes.AddRange(System.Text.Encoding.UTF8.GetBytes(c.ToString()));
                continue;
            }

            if (++i >= body.Length)
            {
                return null;
            }

            byte? escaped = body[i] switch
            {
                'a' => 7, 'b' => 8, 'f' => 12, 'n' => 10, 'r' => 13, 't' => 9, 'v' => 11, '\\' => (byte)'\\', '"' => (byte)'"',
                >= '0' and <= '3' when i + 2 < body.Length && body[i + 1] is >= '0' and <= '7' && body[i + 2] is >= '0' and <= '7'
                    => (byte)(((body[i] - '0') << 6) | ((body[i + 1] - '0') << 3) | (body[i + 2] - '0')),
                _ => null,
            };
            if (escaped is not { } b)
            {
                return null;
            }

            if (body[i] is >= '0' and <= '3')
            {
                i += 2;
            }

            bytes.Add(b);
        }

        return System.Text.Encoding.UTF8.GetString([.. bytes]);
    }

    private const int MaxSubmoduleDepth = 4;

    /// <summary>
    /// What the submodules' git folders run: <c>git status</c> starts a git of its own in each checked-out submodule, with
    /// that submodule's settings (an fsmonitor there runs as well; second review pass R1, code review). A submodule's git
    /// folder lies in <c>&lt;git folder&gt;/modules/&lt;name&gt;</c> (names may contain slashes, a submodule's own
    /// submodules lie in its <c>modules</c>), an old one in the submodule's folder (<c>.gitmodules</c> names the path).
    /// A link on the way is followed like git does – unless it leads to another computer's share. git goes by the gitlinks
    /// in the index, not by <c>.gitmodules</c>: a nested repository at a gitlink without an entry there ran its fsmonitor
    /// on the first status (review 1.3.0, A2, reproduced) – both are read, the index by git (<see cref="ScanReader"/>).
    /// </summary>
    private static async Task<List<RepoRuns>> SubmoduleRunsAsync(string repo, string gitDir, string common, int depth, ScanReader reader,
        CancellationToken ct)
    {
        var found = new List<RepoRuns>();
        if (depth >= MaxSubmoduleDepth)
        {
            return found;
        }

        var budget = new WalkBudget();
        foreach (var module in GitFolders(System.IO.Path.Combine(common, "modules"), 0, budget))
        {
            found.AddRange(await FolderRunsAsync(module, module, reader, ct));
        }

        // More than a repository's submodules ever hold – links in a loop or to a disk: not judged, so not harmless.
        if (budget.Exhausted)
        {
            found.Add(RepoRuns.OtherSettings);
        }

        var gitmodules = System.IO.Path.Combine(repo, ".gitmodules");
        if (LinkedToShare(gitmodules))
        {
            found.Add(RepoRuns.GitDirOnShare);
            return found;
        }

        // .gitmodules read by git too: path = "s"ub is sub for git (review 1.3.0, A2).
        var paths = new List<string>();
        var settings = await reader.ConfigAsync(gitmodules, ct);
        // An index that is a link to a share is named, not copied – copying it signed in to that host (code review R3).
        var index = System.IO.Path.Combine(gitDir, "index");
        if (LinkedToShare(index))
        {
            found.Add(RepoRuns.GitDirOnShare);
        }

        var gitlinks = LinkedToShare(index) ? [] : await reader.GitlinksAsync(gitDir, ct);
        if (settings is null || gitlinks is null)
        {
            found.Add(RepoRuns.OtherSettings); // git could not read it: not judged, so not harmless
        }

        paths.AddRange(settings?.Where(s => Section(s.Key) == "submodule" && Name(s.Key) == "path" && !string.IsNullOrEmpty(s.Value))
            .Select(s => s.Value!) ?? []);
        paths.AddRange(gitlinks ?? []);

        foreach (var path in paths.Distinct())
        {
            var folder = IO.Paths.Full(System.IO.Path.Combine(repo, path));
            // A path from a file in the repository: only folders inside it.
            if (!IO.Paths.IsUnder(folder, IO.Paths.Full(repo)) || IO.Paths.Same(folder, repo))
            {
                continue;
            }

            if (LinkedToShareOnTheWay(IO.Paths.Full(repo), folder))
            {
                found.Add(RepoRuns.GitDirOnShare);
                continue;
            }

            var moduleGitDir = GitDirOf(folder);
            if (moduleGitDir is null)
            {
                continue;
            }

            if (IO.Paths.IsShare(moduleGitDir) && !IO.Paths.IsShare(repo))
            {
                found.Add(RepoRuns.GitDirOnShare);
                continue;
            }

            // A .git file naming a folder in modules: its settings were read above, its own gitlinks not yet. An old
            // submodule keeps its .git folder.
            if (!IO.Paths.IsUnder(IO.Paths.Full(moduleGitDir), IO.Paths.Full(System.IO.Path.Combine(common, "modules"))))
            {
                found.AddRange(await FolderRunsAsync(moduleGitDir, moduleGitDir, reader, ct));
            }

            found.AddRange(await SubmoduleRunsAsync(folder, moduleGitDir, moduleGitDir, depth + 1, reader, ct));
        }

        return found;
    }

    /// <summary>How many entries below <c>modules</c> a scan looks at: local links are followed, as git does.</summary>
    private sealed class WalkBudget
    {
        private int _left = 1000;

        public bool Exhausted { get; private set; }

        public bool Take()
        {
            Exhausted |= --_left < 0;
            return !Exhausted;
        }
    }

    /// <summary>
    /// The git folders below <paramref name="modules"/>: a folder with a <c>config</c>, then its own <c>modules</c>. A link to
    /// a share comes back unread – <see cref="FolderRuns"/> names it. Every entry, not only folders: under Linux a link
    /// whose target is not there (<c>//host/share</c> is a local path there) is no folder for <c>GetDirectories</c>.
    /// </summary>
    private static IEnumerable<string> GitFolders(string modules, int depth, WalkBudget budget)
    {
        if (depth >= 2 * MaxSubmoduleDepth)
        {
            yield break;
        }

        if (LinkedToShare(modules))
        {
            yield return modules;
            yield break;
        }

        string[] entries;
        try
        {
            entries = Directory.Exists(modules) ? Directory.GetFileSystemEntries(modules) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (var entry in entries)
        {
            if (!budget.Take())
            {
                yield break;
            }

            if (LinkedToShare(entry))
            {
                yield return entry;
            }
            else if (!Directory.Exists(entry))
            {
                continue;
            }
            else if (File.Exists(System.IO.Path.Combine(entry, "config")))
            {
                yield return entry;
                foreach (var nested in GitFolders(System.IO.Path.Combine(entry, "modules"), depth + 1, budget))
                {
                    yield return nested;
                }
            }
            else
            {
                // A name with a slash: modules/lib/foo.
                foreach (var nested in GitFolders(entry, depth + 1, budget))
                {
                    yield return nested;
                }
            }
        }
    }

    /// <summary>
    /// <paramref name="path"/> is a link (symbolic link, junction) that ends on another computer's share, while the path
    /// itself is not on one: reading through it would sign in to that host before the user ticked the repository.
    /// </summary>
    private static bool LinkedToShare(string path) =>
        !IO.Paths.IsShare(path) && LinkTargetOf(path) is { } target && IO.Paths.IsShare(target);

    /// <summary>
    /// A folder on the way to <paramref name="path"/> is a link to a share: from the repository down when the path lies in it,
    /// else from the drive (a worktree's git folder lies in its repository elsewhere).
    /// </summary>
    private static bool LinkedToShareOnTheWayFrom(string repo, string? path)
    {
        if (path is null)
        {
            return false;
        }

        var full = IO.Paths.Full(path);
        var start = IO.Paths.IsUnder(full, IO.Paths.Full(repo)) ? IO.Paths.Full(repo) : System.IO.Path.GetPathRoot(full) ?? full;
        return LinkedToShareOnTheWay(start, full);
    }

    /// <summary>A folder from <paramref name="root"/> down to <paramref name="path"/> (both full) is a link to a share.</summary>
    internal static bool LinkedToShareOnTheWay(string root, string path, Func<string, bool>? linkedToShare = null)
    {
        // From the top down, stopping at the first link to a share: reading the link of a path below a link resolves that link
        // first (Windows), so a check from the bottom sent the sign-in to the share before it saw the link (code review R2,
        // reproduced with junctions).
        var steps = new Stack<string>();
        for (var folder = path; folder is not null && !IO.Paths.Same(folder, root); folder = System.IO.Path.GetDirectoryName(folder))
        {
            steps.Push(folder);
        }

        var linked = linkedToShare ?? LinkedToShare;
        foreach (var step in steps) // the top first
        {
            if (linked(step))
            {
                return true;
            }
        }

        return false;
    }

    private static string? GitDirOf(string repo)
    {
        var dotGit = System.IO.Path.Combine(repo, ".git");
        // A .git that is a link (symbolic link, junction): its target, without following it – one on a share is named
        // without reading it, like a .git file naming one (code review R1; Directory.Exists followed it, and a link that
        // led nowhere left the repository without any hint).
        if (LinkTargetOf(dotGit) is { } target && IO.Paths.IsShare(target))
        {
            return target;
        }

        if (Directory.Exists(dotGit))
        {
            return dotGit;
        }

        try
        {
            var line = File.ReadLines(dotGit).FirstOrDefault()?.Trim();
            return line is not null && line.StartsWith("gitdir:", StringComparison.Ordinal)
                ? System.IO.Path.GetFullPath(System.IO.Path.Combine(repo, line["gitdir:".Length..].Trim()))
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Where the link at <paramref name="path"/> ends; null for no link. Link by link and only on this computer:
    /// <c>ResolveLinkTarget</c> would open the last target, and opening one on a share signs in to it.
    /// </summary>
    private static string? LinkTargetOf(string path)
    {
        try
        {
            string? target = null;
            for (var hop = 0; hop < 8 && (target is null || !IO.Paths.IsShare(target)); hop++)
            {
                var link = target ?? path;
                if (new FileInfo(link).LinkTarget is not { } next)
                {
                    break;
                }

                // As written when absolute: under Linux GetFullPath makes //host/share into /host/share.
                target = System.IO.Path.IsPathFullyQualified(next) ? next : System.IO.Path.GetFullPath(next, System.IO.Path.GetDirectoryName(link)!);
            }

            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? CommonDirOf(string gitDir)
    {
        try
        {
            var file = System.IO.Path.Combine(gitDir, "commondir");
            // A commondir that is a link to a share: its target, unread – Inspect names it (third review pass R1).
            if (LinkedToShare(file))
            {
                return LinkTargetOf(file);
            }

            return File.Exists(file)
                ? System.IO.Path.GetFullPath(System.IO.Path.Combine(gitDir, File.ReadAllText(file).Trim()))
                : gitDir;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return gitDir;
        }
    }

    /// <summary>
    /// What a file in git's config format makes git run. git reads the file (<see cref="ScanReader"/>): quotes, escapes,
    /// continuations and odd line ends as git has them – RepoBoard's own reader read them differently four times, last
    /// <c>excludesFile = "/"/host/share</c> for <c>//host/share</c> (review 1.3.0, A8, reproduced). A file git refuses counts
    /// as <see cref="RepoRuns.OtherSettings"/>. A positive list: a setting the list does not know counts as
    /// <see cref="RepoRuns.OtherSettings"/> – a filter, a diff driver or a credential helper starts a program too, and a list
    /// of the bad ones missed them (second review pass R1).
    /// </summary>
    internal static async Task<List<RepoRuns>> ConfigRunsAsync(string configFile, ScanReader reader, CancellationToken ct)
    {
        var settings = await reader.ConfigAsync(configFile, ct);
        if (settings is null)
        {
            return [RepoRuns.OtherSettings];
        }

        var found = new List<RepoRuns>();
        foreach (var (key, value) in settings)
        {
            if (Runs(Section(key), Name(key), value ?? "") is { } runs)
            {
                found.Add(runs);
            }
        }

        return found;
    }

    /// <summary>The section of a key as git lists it (<c>remote.my.origin.url</c> → <c>remote</c>), lower case.</summary>
    private static string Section(string key) => (key.IndexOf('.') is var at and >= 0 ? key[..at] : key).ToLowerInvariant();

    /// <summary>The name of a key as git lists it (<c>remote.my.origin.url</c> → <c>url</c>), lower case.</summary>
    private static string Name(string key) => key[(key.LastIndexOf('.') + 1)..].ToLowerInvariant();

    /// <summary>What one setting runs; null for one known to run nothing of the repository's.</summary>
    private static RepoRuns? Runs(string section, string name, string value) => section switch
    {
        "core" => name switch
        {
            "fsmonitor" => IsBoolean(value) ? null : RepoRuns.FsMonitor,
            "hookspath" => RepoRuns.HooksPath,
            "sshcommand" => RepoRuns.SshCommand,
            // git writes it for every submodule (../../../lib); one on a share would read each status there.
            "worktree" => IsShareUrl(value) ? RepoRuns.OtherSettings : null,
            // Off, a pull writes .git./hooks/post-merge from a foreign commit into .git/hooks and runs it (review 0.5.0, A2).
            "protectntfs" or "protecthfs" => IsTrue(value) ? null : RepoRuns.OtherSettings,
            // Read by every status: a file on a share signs in there (review 0.5.0, A13).
            "excludesfile" or "attributesfile" => IsShareUrl(value) ? RepoRuns.OtherSettings : null,
            _ => HarmlessCore.Contains(name) ? null : RepoRuns.OtherSettings,
        },
        "include" or "includeif" => RepoRuns.Includes,
        // Known keys only: a proxy with sslVerify off (or a CA of the repository's own) took the user's token from the
        // credential manager to whoever runs the proxy (review 1.3.0, A1, reproduced); [http "<url>"] keys alike.
        "http" => name == "sslverify" ? (IsTrue(value) ? null : RepoRuns.OtherSettings)
            : HarmlessHttp.Contains(name) ? null : RepoRuns.OtherSettings,
        // fetch.bundleURI fetches from wherever it names – a share signs in on every fetch (review 1.3.0, A1).
        "fetch" => HarmlessFetch.Contains(name) ? null : RepoRuns.OtherSettings,
        // A positive list too (code review R3): gc.recentObjectsHook runs a program on the gc --auto a fetch may start,
        // gc.repackFilterTo writes the repacked objects wherever it names.
        "gc" => HarmlessGc.Contains(name) ? null : RepoRuns.OtherSettings,
        "push" => HarmlessPush.Contains(name) ? null : RepoRuns.OtherSettings,
        "index" => HarmlessIndex.Contains(name) ? null : RepoRuns.OtherSettings,
        "checkout" => name is "defaultremote" or "guess" or "workers" or "thresholdforparallelism" ? null : RepoRuns.OtherSettings,
        "extensions" => HarmlessExtensions.Contains(name) ? null : RepoRuns.OtherSettings,
        // user.signingKey may be a key file: on a share, signing a commit with ssh signed in there (second pass, code review R3).
        "user" => name == "signingkey" ? (IsShareUrl(value) ? RepoRuns.OtherSettings : null)
            : name is "name" or "email" or "useconfigonly" ? null : RepoRuns.OtherSettings,
        "maintenance" => name is "auto" or "strategy" or "enabled" or "schedule" or "autodetach" ? null : RepoRuns.OtherSettings,
        "remote" => name switch
        {
            // upload-pack/receive-pack (not on the list) name the program on the other side.
            "url" or "pushurl" or "pushdefault" => RemoteRuns(value),
            _ => HarmlessRemote.Contains(name) ? null : RepoRuns.OtherSettings,
        },
        // branch.<name>.remote may be a URL instead of a remote's name: a pull goes there (third review pass R1).
        "branch" => name is "remote" or "pushremote" ? RemoteRuns(value) : null,
        "submodule" => name == "update" && value.StartsWith('!') ? RepoRuns.OtherSettings : null,
        // Git LFS runs on fetch and fast-forward: a custom transfer agent ([lfs "customtransfer.x"] path), an extension
        // ([lfs "extension.x"] clean/smudge) and lfs.standalonetransferagent start programs – only known keys are harmless.
        "lfs" => name switch
        {
            // lfs.storage on a share: every fetch and checkout reads the objects there (third review pass R1).
            "url" or "pushurl" or "storage" => IsShareUrl(value) ? RepoRuns.OtherSettings : null,
            _ => HarmlessLfs.Contains(name) ? null : RepoRuns.OtherSettings,
        },
        // Gone through key by key (review 1.3.0, decision 2; code review R3): no key of these runs a program, names a path or
        // a host for the commands RepoBoard runs – pull, gui, init and the tools are not run at all (RepoBoard fetches and
        // merges; git difftool/mergetool, git gui and git init it never calls), the rest only shapes output, packing or rerere.
        "gui" or "pull" or "color" or "advice" or "status" or "log" or "init" or "pack" or "rerere" or "receive"
            or "difftool" or "mergetool" => null,
        "merge" or "diff" => name is "ff" or "renames" or "renamelimit" or "conflictstyle" or "tool" or "algorithm" ? null : RepoRuns.OtherSettings,
        _ => RepoRuns.OtherSettings,
    };

    /// <summary>
    /// A remote's URL (or a branch's remote, which may be one): <c>ext::</c>/<c>fd::</c> run a command as the transport, and a
    /// remote on another computer's share signs in to that host on each fetch (second review pass R1, code review).
    /// </summary>
    private static RepoRuns? RemoteRuns(string value) =>
        value.Contains("::", StringComparison.Ordinal) || IsShareUrl(value) ? RepoRuns.OtherSettings : null;

    private static bool IsBoolean(string value) =>
        value.ToLowerInvariant() is "false" or "no" or "off" or "0" or "true" or "yes" or "on" or "1" or "";

    /// <summary>git's true; a key without value counts as true.</summary>
    private static bool IsTrue(string value) => value.ToLowerInvariant() is "true" or "yes" or "on" or "1" or "";

    private static readonly HashSet<string> HarmlessCore =
    [
        "repositoryformatversion", "filemode", "bare", "logallrefupdates", "symlinks", "ignorecase", "autocrlf", "eol", "safecrlf",
        "precomposeunicode", "longpaths", "quotepath", "sparsecheckout", "sparsecheckoutcone", "fscache", "untrackedcache",
        "splitindex", "commitgraph", "multipackindex", "compression", "loosecompression", "abbrev", "preloadindex", "checkstat",
        "trustctime", "deltabasecachelimit", "bigfilethreshold", "packedgitlimit", "packedgitwindowsize", "whitespace",
        "warnambiguousrefs", "filesreflocktimeout", "hidedotfiles",
    ];

    // Not: proxy, sslCAInfo/sslCAPath/sslCert/sslKey (a repository's own CA, decision of the user 2026-12-01), cookieFile,
    // extraHeader, emptyAuth, followRedirects, sslBackend … – the user ticks those knowingly.
    private static readonly HashSet<string> HarmlessHttp =
        ["postbuffer", "lowspeedlimit", "lowspeedtime", "version", "maxrequests", "minsessions"];

    private static readonly HashSet<string> HarmlessGc =
    [
        "auto", "autopacklimit", "autodetach", "prune", "pruneexpire", "worktreepruneexpire", "reflogexpire",
        "reflogexpireunreachable", "rerereresolved", "rerereunresolved", "packrefs", "aggressivedepth", "aggressivewindow",
        "bigpackthreshold", "writecommitgraph", "logexpiry", "cruftpacks", "maxcruftsize",
    ];

    private static readonly HashSet<string> HarmlessPush =
    [
        "default", "followtags", "autosetupremote", "recursesubmodules", "pushoption", "negotiate", "usebitmaps",
        "useforceifincludes", "gpgsign",
    ];

    private static readonly HashSet<string> HarmlessIndex =
        ["version", "threads", "sparse", "skiphash", "recordendofindexentries", "recordoffsettable"];

    private static readonly HashSet<string> HarmlessExtensions =
        // relativeWorktrees: what git ≥ 2.48 writes for worktree.useRelativePaths (second pass, code review R3).
        ["worktreeconfig", "objectformat", "compatobjectformat", "refstorage", "partialclone", "preciousobjects", "noop", "relativeworktrees"];

    private static readonly HashSet<string> HarmlessFetch =
    [
        "prune", "prunetags", "recursesubmodules", "parallel", "writecommitgraph", "negotiationalgorithm", "showforcedupdates",
        "output", "unpacklimit", "fsckobjects", "all", "bundlecreationtoken",
    ];

    /// <summary>
    /// A path or <c>file://</c> URL on another computer's share; <c>file:///</c>, <c>file://localhost/</c> and a drive
    /// (<c>file://C:/</c>) are this computer's.
    /// </summary>
    private static bool IsShareUrl(string value)
    {
        if (IO.Paths.IsShare(value))
        {
            return true;
        }

        if (!value.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rest = value["file://".Length..];
        // file:////host/share: git makes //host/share of it, a share (review 0.5.0, A12).
        return rest.StartsWith("//", StringComparison.Ordinal) || rest.StartsWith(@"\\", StringComparison.Ordinal)
            || (rest.Length > 0 && rest[0] != '/' && !rest.StartsWith("localhost/", StringComparison.OrdinalIgnoreCase)
                && !(rest.Length > 1 && char.IsAsciiLetter(rest[0]) && rest[1] == ':'));
    }

    // [lfs "<url>"] keys (access, locksverify) are read with the same names.
    private static readonly HashSet<string> HarmlessLfs =
    [
        "repositoryformatversion", "fetchinclude", "fetchexclude", "fetchrecentrefsdays", "fetchrecentremoterefs",
        "fetchrecentcommitsdays", "fetchrecentalways", "pruneoffsetdays", "pruneremotetocheck", "pruneverifyremotealways",
        "concurrenttransfers", "basictransfersonly", "tustransfers", "allowincompletepush", "locksverify", "setlockablereadonly",
        "lockignoredfiles", "skipdownloaderrors", "dialtimeout", "tlstimeout", "activitytimeout", "keepalive",
        "cachecredentials", "access", "contenttype", "batch", "sshtransfer",
    ];

    private static readonly HashSet<string> HarmlessRemote =
    [
        "fetch", "push", "tagopt", "prune", "prunetags", "skipdefaultupdate", "skipfetchall", "mirror", "promisor",
        "partialclonefilter", "followremotehead",
        "gh-resolved", // GitHub CLI (gh repo set-default, gh pr checkout)
    ];

    private static bool HasOwnHooks(string hooks)
    {
        try
        {
            return Directory.Exists(hooks)
                && Directory.EnumerateFiles(hooks).Any(f => !f.EndsWith(".sample", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "bin", "obj", "packages", ".vs", ".idea", "dist", "build", "target",
    };

    public static IReadOnlyList<string> Find(string root, int maxDepth = 3)
    {
        var found = new List<string>();
        Walk(new DirectoryInfo(root), 0);
        return found;

        void Walk(DirectoryInfo dir, int depth)
        {
            if (Path.Exists(Path.Combine(dir.FullName, ".git")))
            {
                found.Add(dir.FullName);
                return;
            }

            if (depth >= maxDepth)
            {
                return;
            }

            IEnumerable<DirectoryInfo> children;
            try
            {
                children = dir.EnumerateDirectories();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                return;
            }

            foreach (var child in children)
            {
                if (child.Name.StartsWith('.') || Skipped.Contains(child.Name)
                    || child.Attributes.HasFlag(FileAttributes.ReparsePoint) || child.Attributes.HasFlag(FileAttributes.System))
                {
                    continue;
                }

                Walk(child, depth + 1);
            }
        }
    }
}
