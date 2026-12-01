namespace RepoBoard.UI.State;

/// <summary>
/// Updates of an installed RepoBoard from the GitHub releases (WP-10, ADR 0007). Implemented by the host with Velopack;
/// the UI only reports and acts on a click (<see cref="UpdateState"/>).
/// </summary>
public interface IAppUpdater
{
    /// <summary>
    /// False for a RepoBoard that was not installed (a build, <c>dotnet run</c>, a published folder): there is nothing to check
    /// and nothing to apply.
    /// </summary>
    bool IsInstalled { get; }

    /// <summary>A version downloaded before and not installed yet (the app ended before the restart); null if none.</summary>
    AppUpdate? Downloaded { get; }

    /// <summary>The newest version if it is newer than this one; null if this is the newest.</summary>
    /// <exception cref="Exception">The releases could not be read (offline, VPN, rate limit) – any exception, the UI shows its message.</exception>
    Task<AppUpdate?> CheckAsync(CancellationToken cancellationToken);

    /// <summary>Downloads the update (delta packages where possible); <paramref name="progress"/> gets 0–100.</summary>
    Task DownloadAsync(AppUpdate update, Action<int> progress, CancellationToken cancellationToken);

    /// <summary>
    /// Starts the updater, which waits for this process to end, installs the downloaded update and starts the new version.
    /// The caller calls it once the app ends (<see cref="AppExit"/>).
    /// </summary>
    void ApplyAfterExit(AppUpdate update);
}

/// <param name="Version">The version as released, e.g. <c>0.2.0</c>.</param>
/// <param name="Notes">
/// The release notes per version, newest first: this version's and, where known, those of the versions between the
/// installed one and it (an update from 0.2.0 to 0.5.0 brings the changes of 0.3.0 to 0.5.0).
/// </param>
/// <param name="NotesComplete">
/// False if versions between the installed one and this may be missing (<see cref="From"/> without the versions between,
/// or a release feed that does not reach back to the installed version); the dialog points to all releases.
/// </param>
public sealed record AppUpdate(string Version, IReadOnlyList<VersionNotes> Notes, bool NotesComplete)
{
    /// <summary>
    /// The update from <paramref name="installed"/> to <paramref name="target"/> with the notes of every version the release
    /// feed holds after the installed one up to the target – each package of the feed carries its version's notes, full or
    /// delta, so this needs neither a local package nor deltas (portable). Complete only if the feed reaches back to the
    /// installed version (it holds that or an older one): GitHub's feed covers the last 10 releases only. Complete means
    /// complete as far as the feed goes: Velopack leaves out a release without <c>releases.win.json</c> without a word.
    /// </summary>
    /// <param name="installed">The installed version, e.g. <c>1.0.1</c>.</param>
    /// <param name="feed">The versions of the release feed, in any order, a version more than once (full and delta).</param>
    public static AppUpdate FromFeed(string installed, VersionNotes target, IEnumerable<VersionNotes> feed)
    {
        var versions = feed.ToList();
        var update = From(target, versions.Where(v => ReleaseVersion.Compare(v.Version, installed) > 0));
        return update with { NotesComplete = versions.Exists(v => ReleaseVersion.Compare(v.Version, installed) <= 0) };
    }

    /// <summary>
    /// The update to <paramref name="target"/> with the notes of <paramref name="between"/> – the versions after the
    /// installed one up to the target, in any order (from the release feed through <see cref="FromFeed"/>, or the delta
    /// packages where the host has no feed). Without them only the
    /// target's notes are known (<see cref="NotesComplete"/> false). The list is newest first, one entry per version, never
    /// newer than the target; blank notes are none.
    /// </summary>
    public static AppUpdate From(VersionNotes target, IEnumerable<VersionNotes>? between = null)
    {
        var versions = new List<VersionNotes> { Clean(target) };
        var complete = false;
        foreach (var notes in between ?? [])
        {
            complete = true;
            var index = versions.FindIndex(v => ReleaseVersion.Compare(v.Version, notes.Version) == 0);
            if (index < 0)
            {
                if (ReleaseVersion.Compare(notes.Version, target.Version) < 0)
                {
                    versions.Add(Clean(notes));
                }
            }
            else if (versions[index].Markdown is null)
            {
                versions[index] = Clean(notes) with { Version = versions[index].Version };
            }
        }

        versions.Sort((a, b) => ReleaseVersion.Compare(b.Version, a.Version));
        return new AppUpdate(target.Version, versions, complete);
    }

    private static VersionNotes Clean(VersionNotes notes) =>
        string.IsNullOrWhiteSpace(notes.Markdown) ? notes with { Markdown = null } : notes;
}

/// <param name="Version">The version as released, e.g. <c>0.2.0</c>.</param>
/// <param name="Markdown">Its release notes (Markdown, the version's section of the changelog); null if the release has none.</param>
public sealed record VersionNotes(string Version, string? Markdown);
