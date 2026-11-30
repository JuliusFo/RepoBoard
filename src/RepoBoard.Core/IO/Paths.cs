namespace RepoBoard.Core.IO;

/// <summary>
/// One answer to "the same path?" and "below that folder?" (review 0.4.0, B3): six copies with different rules had drifted
/// apart – under Linux the board took <c>/r/App</c> and <c>/r/app</c> as two repositories and the config dropped one.
/// Case-insensitive on Windows, case-sensitive elsewhere.
/// </summary>
public static class Paths
{
    public static StringComparison Comparison { get; } =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static StringComparer Comparer { get; } = StringComparer.FromComparison(Comparison);

    /// <summary>The full path without a separator at the end (a drive root keeps its own).</summary>
    public static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>The same folder or file, however written (<c>C:/x</c>, <c>C:\a\..\x\</c>).</summary>
    public static bool Same(string a, string b) => string.Equals(Full(a), Full(b), Comparison);

    /// <summary>
    /// A path on another computer's share (<c>\\host\share</c>, also written with forward slashes) – or a device path
    /// (<c>\\?\</c>, <c>\\.\</c>, <c>\??\</c>), which can name one too: <c>\??\UNC\host\share</c> reaches the share through
    /// .NET (review 0.5.0, A12). Such a path never comes from the user, so taking every one for a share is safe.
    /// </summary>
    public static bool IsShare(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)
        || path.StartsWith(@"\??\", StringComparison.Ordinal) || path.StartsWith("/??/", StringComparison.Ordinal);

    /// <summary>
    /// The full path of <paramref name="relative"/> (as git writes it, with <c>/</c>) inside <paramref name="root"/>; null if it
    /// lies outside (<c>..</c>, a rooted path), is the folder itself, or would name another file: Windows drops a dot or space
    /// at the end of a name, so <c>foo.</c> opened <c>foo</c> beside it (code review WP-06). Every file RepoBoard or the host
    /// touches by a path from the status – the recycle bin, the editor – goes through this one check (review 0.5.0, A31).
    /// A drive's root as <paramref name="root"/> works too.
    /// </summary>
    public static string? FileIn(string root, string relative)
    {
        var folder = Full(root);
        var file = Full(Path.Combine(folder, relative));
        if (!IsUnder(file, folder) || Same(file, folder))
        {
            return null;
        }

        return string.Equals(file, Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar)), StringComparison.Ordinal)
            ? file
            : null;
    }

    /// <summary>
    /// <paramref name="path"/> is <paramref name="folder"/> or lies below it. Both already full and normalized – this only
    /// compares (the file watcher asks it for every event).
    /// </summary>
    public static bool IsUnder(string path, string folder) =>
        path.StartsWith(folder, Comparison)
        && (path.Length == folder.Length || path[folder.Length] == Path.DirectorySeparatorChar || Path.EndsInDirectorySeparator(folder));
}
