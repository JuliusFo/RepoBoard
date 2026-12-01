using System.Collections.Concurrent;
using System.IO;
using System.Runtime.CompilerServices;
using RepoBoard.Core;
using RepoBoard.UI.State;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace RepoBoard.App.Services;

/// <summary>
/// Updates with Velopack (WP-10, ADR 0007; as FerretSharp's) from the releases of the public GitHub repository, without a
/// token (60 requests per hour and address). <c>--update-source=&lt;folder&gt;</c> reads a local folder instead, for testing
/// an update without GitHub. The release notes of the versions between the installed one and the newest come from the
/// release feed the check reads anyway (<see cref="FeedRecorder"/>), not from the delta packages as in FerretSharp.
/// </summary>
internal sealed class VelopackUpdater : IAppUpdater
{
    private readonly UpdateManager _manager;
    private readonly string[] _restartArguments;

    /// <summary>
    /// What the checks found, by version: the download asks for the version the UI shows, and a check given up after its
    /// time limit may still end later and must not swap it.
    /// </summary>
    private readonly ConcurrentDictionary<string, UpdateInfo> _found = new();

    public VelopackUpdater(string[] args)
    {
        var folder = CommandLine.ValueOf(args, CommandLine.UpdateSource);
        IUpdateSource source = string.IsNullOrWhiteSpace(folder)
            ? new GithubSource(ProjectSite.Url, accessToken: null, prerelease: false)
            : new SimpleFileSource(new DirectoryInfo(Path.GetFullPath(folder)));
        _manager = new UpdateManager(new FeedRecorder(source));
        _restartArguments = [.. CommandLine.Restart(args)];
    }

    public bool IsInstalled => _manager.IsInstalled;

    /// <summary>Only the target's notes: what lay between is not known any more once the download waits for the restart.</summary>
    public AppUpdate? Downloaded => IsInstalled && _manager.UpdatePendingRestart is { } pending ? AppUpdate.From(Notes(pending)) : null;

    public async Task<AppUpdate?> CheckAsync(CancellationToken cancellationToken)
    {
        var feed = FeedRecorder.Record();
        if (await _manager.CheckForUpdatesAsync() is not { } found)
        {
            return null;
        }

        var target = Notes(found.TargetFullRelease);
        _found[target.Version] = found;
        // Every package of the feed carries its version's notes, so the versions after the installed one show also without
        // a local full package (portable) or deltas, which were the only source before (they need both). Without a feed (a
        // source that reads it elsewhere) or an installed version the deltas as before.
        return feed.Value is { } assets && _manager.CurrentVersion is { } installed
            ? AppUpdate.FromFeed(installed.ToString(), target, assets.Select(Notes))
            : AppUpdate.From(target, found.DeltasToTarget.Select(Notes));
    }

    public Task DownloadAsync(AppUpdate update, Action<int> progress, CancellationToken cancellationToken)
    {
        if (!_found.TryGetValue(update.Version, out var found))
        {
            throw new InvalidOperationException($"Update {update.Version} was not found by a check.");
        }

        return _manager.DownloadUpdatesAsync(found, progress, cancellationToken);
    }

    /// <summary>The updater waits up to 60 s for this process to end, installs and starts the new version with the window.</summary>
    public void ApplyAfterExit(AppUpdate update)
    {
        var asset = _manager.UpdatePendingRestart ?? throw new InvalidOperationException($"Update {update.Version} is not downloaded.");
        _manager.WaitExitThenApplyUpdates(asset, silent: false, restart: true, _restartArguments);
    }

    private static VersionNotes Notes(VelopackAsset asset) => new(asset.Version.ToString(), asset.NotesMarkdown);

    /// <summary>
    /// Hands the release feed of a check to the caller as well: <see cref="UpdateManager.CheckForUpdatesAsync"/> reads it,
    /// but returns only the target and the deltas from the local full package. No second request (GitHub's limit without a
    /// token); the feed covers what the source lists, for GitHub the last 10 releases.
    /// </summary>
    private sealed class FeedRecorder(IUpdateSource inner) : IUpdateSource
    {
        /// <summary>The box of the check in this async flow: a check abandoned after its time limit fills only its own.</summary>
        private static readonly AsyncLocal<StrongBox<VelopackAsset[]?>?> Current = new();

        /// <summary>A box the next feed read in this async flow is put into.</summary>
        public static StrongBox<VelopackAsset[]?> Record() => Current.Value = new StrongBox<VelopackAsset[]?>();

        public async Task<VelopackAssetFeed> GetReleaseFeed(
            IVelopackLogger logger, string? appId, string channel, Guid? stagingId = null, VelopackAsset? latestLocalRelease = null)
        {
            var feed = await inner.GetReleaseFeed(logger, appId, channel, stagingId, latestLocalRelease);
            if (Current.Value is { } box)
            {
                box.Value = feed.Assets;
            }

            return feed;
        }

        public Task DownloadReleaseEntry(
            IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken = default) =>
            inner.DownloadReleaseEntry(logger, releaseEntry, localFile, progress, cancelToken);
    }
}
