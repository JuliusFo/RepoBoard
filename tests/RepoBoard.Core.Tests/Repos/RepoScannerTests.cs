using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;

namespace RepoBoard.Core.Tests.Repos;

/// <summary>
/// What a scan finds and what each repository would run, read without git (review 0.4.0, A9): a repository's own
/// configuration runs with every git call RepoBoard makes there.
/// </summary>
public sealed class RepoScannerTests : IAsyncDisposable
{
    private readonly TestFolder _folder = new();

    private string Repo(string name, string? config = null, params string[] hooks)
    {
        var path = _folder.Combine("scan", name);
        var git = Path.Combine(path, ".git");
        Directory.CreateDirectory(Path.Combine(git, "hooks"));
        File.WriteAllText(Path.Combine(git, "config"), config ?? "[core]\n\tbare = false\n");
        File.WriteAllText(Path.Combine(git, "hooks", "pre-commit.sample"), "#!/bin/sh");
        foreach (var hook in hooks)
        {
            File.WriteAllText(Path.Combine(git, "hooks", hook), "#!/bin/sh");
        }

        return path;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ScanReader? _reader;

    /// <summary>The scan's own git folder lies in the test's folder: nothing is left in the temp folder.</summary>
    private ScanReader Reader => _reader ??= new ScanReader(new GitClient(new GitRunner()), _folder.Combine("temp"));

    private Task<ScanCandidate> Inspect(string repo) => RepoScanner.InspectAsync(repo, _folder.Combine("scan"), Reader, Ct);

    [Fact]
    public async Task A_plain_repository_runs_nothing_of_its_own()
    {
        var candidate = await Inspect(Repo("plain"));

        Assert.True(candidate.Plain);
        Assert.Empty(candidate.Runs);
    }

    [Theory]
    [InlineData("[core]\n\tfsmonitor = calc.exe\n", RepoRuns.FsMonitor)]
    [InlineData("[Core]\n  FSMonitor=\"C:/tools/watch.cmd\"\n", RepoRuns.FsMonitor)]
    [InlineData("[core]\n\thooksPath = ../hooks\n", RepoRuns.HooksPath)]
    [InlineData("[core]\n\tsshCommand = ssh -i key\n", RepoRuns.SshCommand)]
    [InlineData("[include]\n\tpath = ../more.config\n", RepoRuns.Includes)]
    [InlineData("[includeIf \"gitdir:~/\"]\n\tpath = x\n", RepoRuns.Includes)]
    // Second review pass R1: a positive list – a filter runs on git status, a diff driver on a click, a helper on fetch.
    [InlineData("[filter \"x\"]\n\tclean = calc\n", RepoRuns.OtherSettings)]
    [InlineData("[diff \"x\"]\n\ttextconv = calc\n", RepoRuns.OtherSettings)]
    [InlineData("[credential]\n\thelper = !calc\n", RepoRuns.OtherSettings)]
    [InlineData("[remote \"origin\"]\n\turl = ext::calc %G\n", RepoRuns.OtherSettings)]
    [InlineData("[remote \"origin\"]\n\tuploadpack = calc\n", RepoRuns.OtherSettings)]
    [InlineData("[core]\n\taskPass = calc\n", RepoRuns.OtherSettings)]
    [InlineData("[submodule \"s\"]\n\tupdate = !calc\n", RepoRuns.OtherSettings)]
    // Code review R1: LFS starts a transfer agent or an extension on fetch and fast-forward; a remote on a share signs in.
    [InlineData("[lfs \"customtransfer.x\"]\n\tpath = calc\n", RepoRuns.OtherSettings)]
    [InlineData("[lfs \"extension.x\"]\n\tclean = calc %f\n", RepoRuns.OtherSettings)]
    [InlineData("[lfs]\n\tstandalonetransferagent = x\n", RepoRuns.OtherSettings)]
    [InlineData("[remote \"origin\"]\n\turl = \\\\host\\share\\r.git\n", RepoRuns.OtherSettings)]
    [InlineData("[remote \"origin\"]\n\turl = file://host/share/r.git\n", RepoRuns.OtherSettings)]
    [InlineData("[lfs]\n\turl = //host/share/lfs\n", RepoRuns.OtherSettings)]
    [InlineData("[core]\n\tworktree = //host/share/w\n", RepoRuns.OtherSettings)]
    // Third review pass R1: a branch's remote may be a URL, and LFS may keep its objects on a share.
    [InlineData("[branch \"main\"]\n\tremote = \\\\host\\share\\r.git\n", RepoRuns.OtherSettings)]
    [InlineData("[branch \"main\"]\n\tpushRemote = ext::calc\n", RepoRuns.OtherSettings)]
    [InlineData("[lfs]\n\tstorage = //host/share/lfs\n", RepoRuns.OtherSettings)]
    // A2 (reproduced): off, a pull writes .git./hooks/post-merge into .git/hooks and runs it.
    [InlineData("[core]\n\tprotectNTFS = false\n", RepoRuns.OtherSettings)]
    [InlineData("[core]\n\tprotectHFS = no\n", RepoRuns.OtherSettings)]
    // A12, A13: files every status or fetch reads, on a share; file:////host/share is a share for git.
    [InlineData("[core]\n\texcludesFile = //host/share/ignore\n", RepoRuns.OtherSettings)]
    [InlineData("[core]\n\tattributesFile = \\\\host\\share\\attributes\n", RepoRuns.OtherSettings)]
    [InlineData("[http]\n\tsslCAInfo = //host/share/ca.pem\n", RepoRuns.OtherSettings)]
    [InlineData("[http \"https://example.invalid\"]\n\tcookieFile = //host/share/cookies\n", RepoRuns.OtherSettings)]
    [InlineData("[remote \"origin\"]\n\turl = file:////host/share/r.git\n", RepoRuns.OtherSettings)]
    // Review 1.3.0, A1 (reproduced): a proxy with sslVerify off got the user's token from the credential manager; a CA of the
    // repository's own is not harmless either (decision of the user); bundleURI fetches from wherever it names.
    [InlineData("[http]\n\tproxy = http://example.invalid:8080\n", RepoRuns.OtherSettings)]
    [InlineData("[http]\n\tsslVerify = false\n", RepoRuns.OtherSettings)]
    [InlineData("[http]\n\tsslCAInfo = C:/certs/ca.pem\n", RepoRuns.OtherSettings)]
    [InlineData("[http \"https://example.invalid\"]\n\tproxy = http://example.invalid:8080\n", RepoRuns.OtherSettings)]
    [InlineData("[fetch]\n\tbundleURI = //host/share/b\n", RepoRuns.OtherSettings)]
    [InlineData("[gc]\n\trecentObjectsHook = calc\n", RepoRuns.OtherSettings)]
    // Code review R3: a positive list in gc too – repackFilterTo writes the repacked objects wherever it names.
    [InlineData("[gc]\n\trepackFilter = blob:none\n\trepackFilterTo = //host/share/x\n", RepoRuns.OtherSettings)]
    [InlineData("[push]\n\tsomethingNew = //host/share/x\n", RepoRuns.OtherSettings)]
    [InlineData("[user]\n\tsigningKey = //host/share/id.pub\n", RepoRuns.OtherSettings)] // ssh signs with that file
    // Review 1.3.0, A8 (reproduced): git joins quoted pieces – "/"/host/share is //host/share.
    [InlineData("[core]\n\texcludesFile = \"/\"/host/share/x\n", RepoRuns.OtherSettings)]
    [InlineData("[core]\n\tworktree = \"/\"/host/share/w\n", RepoRuns.OtherSettings)]
    [InlineData("[remote \"origin\"]\n\turl = \"/\"/host/share/r.git\n", RepoRuns.OtherSettings)]
    [InlineData("[branch \"main\"]\n\tremote = \"/\"/host/share/r.git\n", RepoRuns.OtherSettings)]
    [InlineData("[core]\n\tfsmonitor = true\u00A0\n", RepoRuns.FsMonitor)] // git starts "true " – not its own daemon
    public async Task What_the_configuration_makes_git_run_is_named(string config, RepoRuns runs)
    {
        var candidate = await Inspect(Repo("r", config));

        Assert.Equal([runs], candidate.Runs);
        Assert.False(candidate.Plain);
    }

    /// <summary>
    /// Review 0.5.0, A1 and code review R2 (reproduced): .NET splits and joins lines differently from git – a lone \r is a
    /// space for git, a \ at the end continues the value, a second header on a line counts. git reads the file now (review
    /// 1.3.0, A8): it finds core.fsmonitor where .NET saw a [user] section, and a file it refuses is not harmless.
    /// </summary>
    [Theory]
    [InlineData("[core]\n\texcludesfile = x\r[user]\n\tfsmonitor = calc\n", RepoRuns.FsMonitor)]
    [InlineData("[core]\n\texcludesfile = x\\\n[user]\n\tfsmonitor = calc\n", RepoRuns.FsMonitor)]
    [InlineData("[core]\n\trepositoryformatversion = 0\n[user] [core]\n\tfsmonitor = calc\n", RepoRuns.FsMonitor)]
    [InlineData("[core]\n\texcludesfile = \"x\n[user]\n\tfsmonitor = calc\n", RepoRuns.OtherSettings)]
    public async Task A_file_is_read_as_git_reads_it(string config, RepoRuns runs)
    {
        var candidate = await Inspect(Repo("r", config));

        Assert.Equal([runs], candidate.Runs);
        Assert.False(candidate.Plain);
    }

    [Theory]
    [InlineData("[core]\n\tfsmonitor = false\n")]
    [InlineData("[core]\n\tfsmonitor = true\n")] // git's own daemon, nothing of the repository's
    [InlineData("[core]\n\t# fsmonitor = calc\n")]
    // What a clone, a branch, LFS and a configured merge tool write: no hint, ticked at first.
    [InlineData("[core]\n\trepositoryformatversion = 0\n\tfilemode = false\n\tbare = false\n\tlogallrefupdates = true\n\tsymlinks = false\n\tignorecase = true\n"
        + "[remote \"origin\"]\n\turl = https://example.invalid/r.git\n\tfetch = +refs/heads/*:refs/remotes/origin/*\n"
        + "[branch \"main\"]\n\tremote = origin\n\tmerge = refs/heads/main\n[lfs]\n\trepositoryformatversion = 0\n"
        + "[extensions]\n\tworktreeConfig = true\n[submodule \"s\"]\n\tactive = true\n[mergetool]\n\tcmd = tool\n[diff]\n\ttool = x\n")]
    [InlineData("[lfs \"https://example.invalid/r.git/info/lfs\"]\n\taccess = basic\n[lfs]\n\tfetchexclude = big\n")]
    [InlineData("[remote \"origin\"]\n\turl = file:///C:/repos/r.git\n[remote \"local\"]\n\turl = C:/repos/r.git\n[remote \"l\"]\n\turl = file://localhost/r.git\n")]
    [InlineData("[remote]\n\tpushDefault = origin\n[branch \"main\"]\n\tpushRemote = origin\n[lfs]\n\tstorage = C:/lfs\n")]
    [InlineData("[remote \"origin\"]\n\tgh-resolved = base\n[gui]\n\twmstate = normal\n")] // GitHub CLI, git gui
    // Review 0.5.0: CRLF, quotes in pairs, an escaped quote, the protection on, files on this computer.
    [InlineData("[core]\r\n\tprotectNTFS = true\r\n\tprotectHFS\r\n\texcludesFile = \"C:/x \\\"y\\\"\"\r\n[http]\r\n\tsslVerify = true\r\n\tpostBuffer = 1\r\n")]
    [InlineData("[fetch]\n\tprune = true\n[gc]\n\tauto = 0\n[maintenance]\n\tauto = false\n")]
    // What git ≥ 2.48 writes for relative worktree paths, and a signing key by id (second pass, code review R3).
    [InlineData("[extensions]\n\trelativeWorktrees = true\n[user]\n\tsigningKey = 0xABCDEF12\n[push]\n\tautoSetupRemote = true\n")]
    [InlineData("[core] bare = false\n")] // a key right after its header is one header only
    public async Task Settings_that_run_nothing_of_the_repository_s_are_not_named(string config) =>
        Assert.Empty((await Inspect(Repo("r", config))).Runs);

    /// <summary>With <c>extensions.worktreeConfig</c> git reads <c>config.worktree</c> on top – so does the scan (second review pass R1).</summary>
    [Fact]
    public async Task Config_worktree_is_read_too()
    {
        var repo = Repo("r", "[extensions]\n\tworktreeConfig = true\n");
        File.WriteAllText(Path.Combine(repo, ".git", "config.worktree"), "[core]\n\tfsmonitor = calc\n");

        Assert.Equal([RepoRuns.FsMonitor], (await Inspect(repo)).Runs);
    }

    /// <summary>
    /// A .git file naming a git folder on another computer's share: not read before the user ticks it, never ticked at first
    /// (second review pass R1).
    /// </summary>
    [Fact]
    public async Task A_git_folder_on_a_share_is_named_and_not_read()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Shares are written as \\\\host\\share on Windows.");
        var repo = _folder.Combine("scan", "elsewhere");
        Directory.CreateDirectory(repo);
        File.WriteAllText(Path.Combine(repo, ".git"), "gitdir: \\\\host.invalid\\share\\x\n");

        var candidate = await Inspect(repo);

        Assert.Equal([RepoRuns.GitDirOnShare], candidate.Runs);
        Assert.False(candidate.Plain);
    }

    /// <summary>
    /// A .git that is a link to another computer's share: named and not read, like a .git file naming one (code review R1).
    /// Creating a symbolic link needs rights on Windows; the test skips without them.
    /// </summary>
    [Fact]
    public async Task A_git_link_to_a_share_is_named_and_not_read()
    {
        var repo = _folder.Combine("scan", "linked");
        Directory.CreateDirectory(repo);
        var share = OperatingSystem.IsWindows() ? @"\\host.invalid\share\x" : "//host.invalid/share/x";
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(repo, ".git"), share);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip($"No right to create a symbolic link: {ex.Message}");
        }

        Assert.Equal([RepoRuns.GitDirOnShare], (await Inspect(repo)).Runs);
    }

    /// <summary>
    /// Links inside the git folder (third review pass R1): one to a share is named and not read – the config, the hooks, a
    /// submodule's git folder –, one to a folder on this computer is read through, as git does.
    /// </summary>
    [Fact]
    public async Task Links_inside_the_git_folder_are_named_on_a_share_and_read_here()
    {
        var share = OperatingSystem.IsWindows() ? @"\\host.invalid\share\x" : "//host.invalid/share/x";
        var config = Repo("config");
        File.Delete(Path.Combine(config, ".git", "config"));
        var module = Repo("module");
        Directory.CreateDirectory(Path.Combine(module, ".git", "modules"));
        var local = Repo("local");
        var elsewhere = _folder.Combine("elsewhere", "s");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "config"), "[core]\n\tfsmonitor = calc\n");
        Directory.CreateDirectory(Path.Combine(local, ".git", "modules"));
        try
        {
            File.CreateSymbolicLink(Path.Combine(config, ".git", "config"), share);
            Directory.CreateSymbolicLink(Path.Combine(module, ".git", "modules", "s"), share);
            Directory.CreateSymbolicLink(Path.Combine(local, ".git", "modules", "s"), elsewhere);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip($"No right to create a symbolic link: {ex.Message}");
        }

        Assert.Equal([RepoRuns.GitDirOnShare], (await Inspect(config)).Runs);
        Assert.Equal([RepoRuns.GitDirOnShare], (await Inspect(module)).Runs);
        Assert.Equal([RepoRuns.FsMonitor], (await Inspect(local)).Runs);
    }

    /// <summary>
    /// Local links in <c>modules</c> that lead back into it: the scan ends and, having not judged everything, does not call the
    /// repository harmless (fourth review pass R1 – three such links made 3^8 folders).
    /// </summary>
    [Fact]
    public async Task Links_in_a_loop_end_the_scan_and_are_not_harmless()
    {
        var repo = Repo("loop");
        var a = Path.Combine(repo, ".git", "modules", "a");
        Directory.CreateDirectory(a);
        try
        {
            foreach (var name in new[] { "x", "y", "z" })
            {
                Directory.CreateSymbolicLink(Path.Combine(a, name), a);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip($"No right to create a symbolic link: {ex.Message}");
        }

        Assert.Equal([RepoRuns.OtherSettings], (await Inspect(repo)).Runs);
    }

    /// <summary>A folder in the middle of the way to the git folder that links to a share: named, not read (fourth review pass R1).</summary>
    [Fact]
    public async Task A_link_to_a_share_on_the_way_to_the_git_folder_is_named()
    {
        var repo = _folder.Combine("scan", "through");
        Directory.CreateDirectory(repo);
        var share = OperatingSystem.IsWindows() ? @"\\host.invalid\share\x" : "//host.invalid/share/x";
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(repo, "sub"), share);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip($"No right to create a symbolic link: {ex.Message}");
        }

        File.WriteAllText(Path.Combine(repo, ".git"), "gitdir: sub/real\n");

        Assert.Equal([RepoRuns.GitDirOnShare], (await Inspect(repo)).Runs);
    }

    /// <summary>
    /// <c>git status</c> starts a git in each checked-out submodule with that submodule's settings: they are read too, in
    /// <c>.git/modules</c> (also a name with a slash and a submodule's own) and in an old submodule's .git folder (code review R1).
    /// </summary>
    [Fact]
    public async Task The_settings_of_submodules_are_read_too()
    {
        var absorbed = Repo("absorbed");
        var module = Path.Combine(absorbed, ".git", "modules", "lib", "a");
        Directory.CreateDirectory(module);
        File.WriteAllText(Path.Combine(module, "config"), "[core]\n\tbare = false\n");
        var nested = Path.Combine(module, "modules", "b");
        Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(nested, "config"), "[core]\n\tfsmonitor = calc\n");

        var old = Repo("old");
        File.WriteAllText(Path.Combine(old, ".gitmodules"), "[submodule \"s\"]\n\tpath = sub\n[submodule \"o\"]\n\tpath = ../outside\n");
        Directory.CreateDirectory(Path.Combine(old, "sub", ".git"));
        File.WriteAllText(Path.Combine(old, "sub", ".git", "config"), "[core]\n\tsshCommand = calc\n");
        var outside = _folder.Combine("scan", "outside", ".git");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "config"), "[core]\n\thooksPath = x\n");

        // Review 1.3.0, A2: .gitmodules is read by git too – path = "s"ub is sub.
        var quoted = Repo("quoted");
        File.WriteAllText(Path.Combine(quoted, ".gitmodules"), "[submodule \"s\"]\n\tpath = \"s\"ub\n");
        Directory.CreateDirectory(Path.Combine(quoted, "sub", ".git"));
        File.WriteAllText(Path.Combine(quoted, "sub", ".git", "config"), "[core]\n\tsshCommand = calc\n");

        Assert.Equal([RepoRuns.FsMonitor], (await Inspect(absorbed)).Runs);
        Assert.Equal([RepoRuns.SshCommand], (await Inspect(old)).Runs); // not the folder outside the repository
        Assert.Equal([RepoRuns.SshCommand], (await Inspect(quoted)).Runs);
    }

    /// <summary>
    /// Review 1.3.0, A2 (reproduced): git status goes into every gitlink of the index, with or without an entry in
    /// .gitmodules – a nested repository there ran its fsmonitor on the first status. git reads the index (a copy, without
    /// the repository's settings).
    /// </summary>
    [Fact]
    public async Task A_nested_repository_at_a_gitlink_without_gitmodules_is_read_too()
    {
        using var git = new GitSandbox();
        var head = GitSandbox.Git(git.Mine, "rev-parse", "HEAD").Trim();
        GitSandbox.Git(git.Mine, "update-index", "--add", "--cacheinfo", $"160000,{head},sub");
        Directory.CreateDirectory(Path.Combine(git.Mine, "sub", ".git"));
        File.WriteAllText(Path.Combine(git.Mine, "sub", ".git", "config"), "[core]\n\tfsmonitor = calc\n");

        Assert.Equal([RepoRuns.FsMonitor], (await RepoScanner.InspectAsync(git.Mine, git.Root, Reader, Ct)).Runs);
    }

    /// <summary>
    /// What git itself writes for a submodule (<c>core.worktree</c>, its remote and branch) runs nothing: a clone with
    /// submodules stays ticked (third review pass R1 – the submodule check marked every such clone).
    /// </summary>
    [Fact]
    public async Task A_submodule_git_added_runs_nothing()
    {
        using var git = new GitSandbox();
        GitSandbox.Git(git.Mine, "-c", "protocol.file.allow=always", "submodule", "add", git.Remote, "lib");

        Assert.Empty((await RepoScanner.InspectAsync(git.Mine, git.Root, Reader, Ct)).Runs);
    }

    [Fact]
    public async Task Hooks_of_its_own_are_named_git_s_samples_are_not()
    {
        Assert.Equal([RepoRuns.Hooks], (await Inspect(Repo("hooked", null, "post-merge"))).Runs);
    }

    /// <summary>
    /// Paths git itself reads on every status or worktree list, before RepoBoard filters anything: a worktree's git folder
    /// (<c>git worktree list</c> checks it) and an object folder in <c>alternates</c> (review 0.5.0, A13, reproduced).
    /// </summary>
    [Theory]
    [InlineData("worktrees/x/gitdir", "//host.invalid/share/wt/.git\n")]
    [InlineData("objects/info/alternates", "# objects\n\"//host.invalid/share/objects\"\n")]
    // Review 1.3.0, A9 (reproduced): git unquotes a quoted line C-style, \057 is "/"; one it cannot unquote is not judged.
    [InlineData("objects/info/alternates", "\"\\057\\057host.invalid\\057share\\057objects\"\n")]
    [InlineData("objects/info/alternates", "\"C:\\q\"\n")]
    public async Task Paths_git_reads_on_every_status_are_named_on_a_share(string file, string content)
    {
        var repo = Repo("r");
        var path = Path.Combine([repo, ".git", .. file.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);

        Assert.Equal([RepoRuns.GitDirOnShare], (await Inspect(repo)).Runs);
    }

    /// <summary>
    /// A .git file naming another repository's git folder: the row would show that repository's index against this folder
    /// and a commit would write there (review 0.5.0, A11, reproduced) – outside the scanned folder and next to it in there
    /// (review 1.3.0, A10, reproduced: the scenario of A11 itself). Never ticked at first.
    /// </summary>
    [Theory]
    [InlineData("elsewhere")]
    [InlineData("scan")]
    public async Task A_git_file_naming_another_repository_is_named(string where)
    {
        var other = _folder.Combine(where, "other", ".git");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "config"), "[core]\n\tbare = false\n");
        var repo = _folder.Combine("scan", "sample");
        Directory.CreateDirectory(repo);
        File.WriteAllText(Path.Combine(repo, ".git"), $"gitdir: ../../{where}/other/.git\n");

        var candidate = await Inspect(repo);

        Assert.Equal([RepoRuns.GitDirElsewhere], candidate.Runs);
        Assert.False(candidate.Plain);
    }

    /// <summary>
    /// The share branches of the scan that no test reached (review 0.5.0, C5): a worktree's commondir on a share, the hooks
    /// folder and .gitmodules as links to one, a link on the way to a submodule, an old submodule's git folder on one. Each
    /// is named and not read – without it the scan signed in to the host.
    /// </summary>
    [Theory]
    [InlineData("commondir")]
    [InlineData("hooks")]
    [InlineData("gitmodules")]
    [InlineData("submodule-link")]
    [InlineData("submodule-gitdir")]
    [InlineData("worktree-link")]
    [InlineData("alternates-link")]
    [InlineData("index-link")] // code review R3: git reads the index (a copy), the copy read through the link
    public async Task Every_way_to_a_share_is_named_and_not_read(string way)
    {
        // A .git written as git writes it with a share in a file; a link where a folder or file of the repository would be.
        var share = OperatingSystem.IsWindows() ? @"\\host.invalid\share\x" : "//host.invalid/share/x";
        Assert.SkipUnless(OperatingSystem.IsWindows() || way is "hooks" or "gitmodules" or "submodule-link" or "worktree-link" or "alternates-link" or "index-link",
            "Shares in a git file are written as \\\\host\\share on Windows.");
        var repo = _folder.Combine("scan", "r");
        var git = Path.Combine(repo, ".git");
        try
        {
            switch (way)
            {
                case "commondir":
                    var worktreeGit = _folder.Combine("scan", "wtgit");
                    Directory.CreateDirectory(worktreeGit);
                    File.WriteAllText(Path.Combine(worktreeGit, "commondir"), share);
                    Directory.CreateDirectory(repo);
                    File.WriteAllText(git, $"gitdir: {worktreeGit}\n");
                    break;
                case "hooks":
                    Directory.CreateDirectory(git);
                    File.WriteAllText(Path.Combine(git, "config"), "[core]\n\tbare = false\n");
                    Directory.CreateSymbolicLink(Path.Combine(git, "hooks"), share);
                    break;
                case "gitmodules":
                    Repo("r");
                    File.CreateSymbolicLink(Path.Combine(repo, ".gitmodules"), share);
                    break;
                case "submodule-link":
                    Repo("r");
                    File.WriteAllText(Path.Combine(repo, ".gitmodules"), "[submodule \"s\"]\n\tpath = sub/s\n");
                    Directory.CreateSymbolicLink(Path.Combine(repo, "sub"), share);
                    break;
                case "worktree-link": // code review R2: the folder of a worktree entry as a link
                    Repo("r");
                    Directory.CreateDirectory(Path.Combine(git, "worktrees"));
                    Directory.CreateSymbolicLink(Path.Combine(git, "worktrees", "x"), share);
                    break;
                case "index-link":
                    Repo("r");
                    File.CreateSymbolicLink(Path.Combine(git, "index"), share);
                    break;
                case "alternates-link": // code review R2: a relative alternate through a link
                    Repo("r");
                    Directory.CreateDirectory(Path.Combine(git, "objects", "info"));
                    File.WriteAllText(Path.Combine(git, "objects", "info", "alternates"), "../far/objects\n");
                    Directory.CreateSymbolicLink(Path.Combine(git, "far"), share);
                    break;
                case "submodule-gitdir":
                    Repo("r");
                    File.WriteAllText(Path.Combine(repo, ".gitmodules"), "[submodule \"s\"]\n\tpath = sub\n");
                    Directory.CreateDirectory(Path.Combine(repo, "sub"));
                    File.WriteAllText(Path.Combine(repo, "sub", ".git"), $"gitdir: {share}\n");
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip($"No right to create a symbolic link: {ex.Message}");
        }

        var candidate = await Inspect(repo);

        Assert.Equal([RepoRuns.GitDirOnShare], candidate.Runs);
        Assert.False(candidate.Plain);
    }

    /// <summary>
    /// Code review R2 (reproduced with junctions): the links on the way were checked from the bottom, and reading the link of
    /// worktrees/x/gitdir resolved x first – a sign-in to the share before x was seen as a link to it. From the top, nothing
    /// below a link to a share is read.
    /// </summary>
    [Fact]
    public void Links_on_the_way_are_checked_from_the_top_and_nothing_below_a_share_is_read()
    {
        var root = _folder.Combine("repo", ".git");
        var link = Path.Combine(root, "worktrees", "x");
        var asked = new List<string>();

        var found = RepoScanner.LinkedToShareOnTheWay(root, Path.Combine(link, "gitdir"), path =>
        {
            asked.Add(path);
            return path == link;
        });

        Assert.True(found);
        Assert.Equal([Path.Combine(root, "worktrees"), link], asked);
    }

    /// <summary>A linked worktree in the folder whose repository lies outside: that repository goes on the board, and the list says so.</summary>
    [Fact]
    public async Task A_linked_worktree_names_its_repository_and_whether_it_lies_outside_the_folder()
    {
        var main = _folder.Combine("elsewhere", "main");
        var mainGit = Path.Combine(main, ".git");
        var worktreeGit = Path.Combine(mainGit, "worktrees", "wt");
        Directory.CreateDirectory(worktreeGit);
        File.WriteAllText(Path.Combine(mainGit, "config"), "[core]\n\tfsmonitor = calc\n");
        File.WriteAllText(Path.Combine(worktreeGit, "commondir"), "../..");
        var worktree = _folder.Combine("scan", "wt");
        Directory.CreateDirectory(worktree);
        File.WriteAllText(Path.Combine(worktree, ".git"), $"gitdir: {worktreeGit}\n");

        var candidate = Assert.Single(await RepoScanner.CandidatesAsync(_folder.Combine("scan"), Reader, Ct));

        Assert.Equal(worktree, candidate.Path);
        Assert.Equal(main, candidate.Board);
        Assert.True(candidate.OutsideScan);
        Assert.Equal([RepoRuns.FsMonitor], candidate.Runs); // the repository's settings apply in its worktrees
    }

    /// <summary>
    /// What a scan does not descend into: build and package folders, dot folders, links to elsewhere (a junction to a share or
    /// to C:\Users) – none of these lines ran in a test before (review 0.4.0, C8).
    /// </summary>
    [Fact]
    public void A_scan_skips_build_folders_dot_folders_and_links()
    {
        Repo("found");
        var nested = _folder.Combine("scan", "app", "node_modules", "pkg");
        Directory.CreateDirectory(Path.Combine(nested, ".git"));
        Directory.CreateDirectory(Path.Combine(_folder.Combine("scan", ".hidden", "repo"), ".git"));
        var target = _folder.Combine("elsewhere", "linked");
        Directory.CreateDirectory(Path.Combine(target, ".git"));
        if (OperatingSystem.IsWindows())
        {
            TestFolder.Junction(_folder.Combine("scan", "link"), _folder.Combine("elsewhere"));
        }

        Assert.Equal(["found"], RepoScanner.Find(_folder.Combine("scan")).Select(Path.GetFileName));
    }

    /// <summary>
    /// The scan never runs git in a repository it found (review 0.4.0, A9): git reads the files only with a git folder of
    /// RepoBoard's own, in a folder outside the scanned one (review 1.3.0, A8, decision of the user).
    /// </summary>
    [Fact]
    public async Task Scanning_never_runs_git_in_a_repository()
    {
        var one = Repo("one");
        Directory.CreateDirectory(Path.Combine(one, ".git", "objects"));
        File.WriteAllText(Path.Combine(one, ".git", "index"), "not an index");
        Repo("two", "[core]\n\tfsmonitor = calc\n");
        var runner = new WatchingRunner();
        var time = new FakeTimeProvider();
        var board = new BoardService(new GitClient(runner), new ConfigStore(_folder.Combine("config.json"), time), time);

        var found = await board.ScanAsync(_folder.Combine("scan"), Ct);

        Assert.Equal(["one", "two"], found.Select(c => Path.GetFileName(c.Path)).Order());
        Assert.NotEmpty(runner.Calls);
        Assert.All(runner.Calls, call =>
        {
            Assert.False(call.Directory.StartsWith(_folder.Combine("scan"), StringComparison.OrdinalIgnoreCase), call.Directory);
            Assert.Contains("--git-dir=" + call.Directory, call.Args);
        });
        // The index without the user's fsmonitor: it started a daemon on the helper folder, which then stayed (code review R3).
        Assert.All(runner.Calls.Where(c => c.Args.Contains("ls-files")), call => Assert.Contains("core.fsmonitor=false", call.Args));
        Assert.All(runner.Calls, call => Assert.False(Directory.Exists(call.Directory), call.Directory)); // its folder went with it
        Assert.Contains(RepoRuns.OtherSettings, found.Single(c => c.Path == one).Runs); // an index git cannot read
    }

    private sealed class WatchingRunner : GitRunner
    {
        public System.Collections.Concurrent.ConcurrentQueue<(string Directory, IReadOnlyList<string> Args)> Calls { get; } = new();

        public override Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> args, GitCallMode mode, TimeSpan timeout,
            string? input, CancellationToken cancellationToken)
        {
            Calls.Enqueue((workingDirectory, args));
            return base.RunAsync(workingDirectory, args, mode, timeout, input, cancellationToken);
        }
    }
    public async ValueTask DisposeAsync()
    {
        if (_reader is not null)
        {
            await _reader.DisposeAsync();
        }

        _folder.Dispose();
    }
}
