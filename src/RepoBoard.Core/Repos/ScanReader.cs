using RepoBoard.Core.Git;
using RepoBoard.Core.IO;

namespace RepoBoard.Core.Repos;

/// <summary>
/// How a scan reads git's own formats of a repository it found: git reads them, never in that repository (review 1.3.0,
/// A2, A8, decision of the user 2026-12-01). The calls run with a git folder of RepoBoard's own in the temp folder – empty,
/// no settings, no hooks –, so nothing of the scanned repository runs and git looks for no repository around the folder.
/// One per scan; the folder goes with <see cref="DisposeAsync"/>.
/// </summary>
public sealed class ScanReader(GitClient git, string? tempRoot = null) : IAsyncDisposable
{
    private readonly string _tempRoot = tempRoot ?? Path.GetTempPath();
    private readonly SemaphoreSlim _index = new(1, 1);
    private string? _folder;

    /// <summary>The settings of <paramref name="file"/> as git reads them; empty without the file, null if git refuses it.</summary>
    public async Task<IReadOnlyList<(string Key, string? Value)>?> ConfigAsync(string file, CancellationToken ct) =>
        File.Exists(file) ? await git.ConfigFileAsync(Folder(), file, ct) : [];

    /// <summary>
    /// The gitlinks of the index in <paramref name="gitDir"/>: git reads a copy of it, the repository's own settings stay
    /// out. Empty without an index, null if git cannot read it (a split index, a sparse one).
    /// </summary>
    public async Task<IReadOnlyList<string>?> GitlinksAsync(string gitDir, CancellationToken ct)
    {
        var index = Path.Combine(gitDir, "index");
        if (!File.Exists(index))
        {
            return [];
        }

        await _index.WaitAsync(ct);
        try
        {
            var helper = Folder();
            try
            {
                File.Copy(index, Path.Combine(helper, "index"), overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }

            return await git.GitlinksAsync(helper, ct);
        }
        finally
        {
            _index.Release();
        }
    }

    /// <summary>The git folder of RepoBoard's own: <c>HEAD</c>, <c>objects</c>, <c>refs</c> – what git needs to accept one.</summary>
    private string Folder()
    {
        if (_folder is { } folder)
        {
            return folder;
        }

        RemoveOld();
        folder = Path.Combine(_tempRoot, Prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "objects"));
        Directory.CreateDirectory(Path.Combine(folder, "refs"));
        File.WriteAllText(Path.Combine(folder, "HEAD"), "ref: refs/heads/main\n");
        return _folder = folder;
    }

    private const string Prefix = "RepoBoard-scan-";

    /// <summary>
    /// Folders of earlier scans an hour old: a scan cut off (git killed, still holding a file) or a crash left them, with a
    /// copy of a repository's index – every path in it (code review R3).
    /// </summary>
    private void RemoveOld()
    {
        try
        {
            foreach (var old in Directory.EnumerateDirectories(_tempRoot, Prefix + "*"))
            {
                if (Directory.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddHours(-1))
                {
                    Delete(old, attempts: 1);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the temp folder cannot be listed: nothing to clean up here
        }
    }

    /// <summary>Deletes <paramref name="folder"/>, a few times: git ended a moment ago and may still hold a file.</summary>
    private void Delete(string folder, int attempts)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                SafeDelete.DirectoryBelow(_tempRoot, folder);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= attempts)
                {
                    return; // left for the next scan's clean-up
                }

                Thread.Sleep(100);
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        if (_folder is { } folder)
        {
            Delete(folder, attempts: 5);
        }

        _index.Dispose();
        return ValueTask.CompletedTask;
    }
}
