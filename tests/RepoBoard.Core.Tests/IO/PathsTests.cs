using RepoBoard.Core.IO;

namespace RepoBoard.Core.Tests.IO;

/// <summary>One answer to "the same path?" and "below that folder?" (review 0.4.0, B3).</summary>
public sealed class PathsTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "repoboard-paths");

    [Fact]
    public void A_path_is_the_same_however_it_is_written()
    {
        var repo = Path.Combine(Root, "repo");

        Assert.True(Paths.Same(repo, repo + Path.DirectorySeparatorChar));
        Assert.True(Paths.Same(repo, Path.Combine(Root, "x", "..", "repo")));
        Assert.True(Paths.Same(repo, repo.Replace(Path.DirectorySeparatorChar, '/')));
        Assert.False(Paths.Same(repo, Path.Combine(Root, "repo2")));
        Assert.Equal(OperatingSystem.IsWindows(), Paths.Same(repo, Path.Combine(Root, "REPO")));
    }

    [Fact]
    public void Below_means_the_folder_itself_or_inside_it_not_a_name_that_starts_alike()
    {
        var repo = Path.Combine(Root, "repo");

        Assert.True(Paths.IsUnder(repo, repo));
        Assert.True(Paths.IsUnder(Path.Combine(repo, "src", "a.cs"), repo));
        Assert.False(Paths.IsUnder(Path.Combine(Root, "repo2"), repo));
        Assert.False(Paths.IsUnder(Root, repo));
    }

    /// <summary>
    /// The file a path from the status names, for the recycle bin and the editor alike (review 0.5.0, A31; from the editor's
    /// own check of review WP-07): inside the repository, also at a drive's root – and on Windows not "foo.", which opened the
    /// "foo" beside it in VS Code while discarding refused it.
    /// </summary>
    [Fact]
    public void A_file_in_the_repository_is_one_inside_it_that_keeps_its_name()
    {
        var root = Path.GetPathRoot(Path.GetTempPath())!;
        var repo = Path.Combine(Path.GetTempPath(), "repo");

        Assert.Equal(Path.Combine(root, "a.txt"), Paths.FileIn(root, "a.txt"));
        Assert.Equal(Path.Combine(repo, "src", "a.txt"), Paths.FileIn(repo, "src/a.txt"));
        Assert.Equal(Path.Combine(repo, "..x"), Paths.FileIn(repo, "..x"));
        Assert.Null(Paths.FileIn(repo, "../other/a.txt"));
        Assert.Null(Paths.FileIn(repo, "."));
        Assert.Null(Paths.FileIn(repo, Path.Combine(Path.GetTempPath(), "elsewhere.txt")));
        if (OperatingSystem.IsWindows())
        {
            Assert.Null(Paths.FileIn(repo, "foo."));
            Assert.Null(Paths.FileIn(repo, "src/foo "));
        }
    }

    /// <summary>A share in every way .NET reaches one: device paths too (review 0.5.0, A12 – \??\UNC\host\share read the share).</summary>
    [Theory]
    [InlineData(@"\\host\share\x", true)]
    [InlineData("//host/share/x", true)]
    [InlineData(@"\??\UNC\host\share\x", true)]
    [InlineData(@"\\?\UNC\host\share\x", true)]
    [InlineData(@"\\.\UNC\host\share\x", true)]
    [InlineData("C:/repos/x", false)]
    [InlineData("/home/me/x", false)]
    public void A_share_is_any_path_that_can_reach_another_computer(string path, bool share) =>
        Assert.Equal(share, Paths.IsShare(path));
}
