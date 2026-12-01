using System.Xml.Linq;

namespace RepoBoard.Core.Tests;

/// <summary>
/// THIRD-PARTY-NOTICES.txt ships with the app (Apache-2.0 asks for the license with every copy, WP-26): every package the
/// app is built from stands in it with its version, so a new or raised package cannot slip in without its notice.
/// </summary>
public sealed class ThirdPartyNoticesTests
{
    [Fact]
    public void Every_shipped_package_is_listed_with_its_version()
    {
        var notices = File.ReadAllText(Path.Combine(Repository.Root, "THIRD-PARTY-NOTICES.txt"));
        var packages = XDocument.Load(Path.Combine(Repository.Root, "Directory.Packages.props"))
            .Descendants("PackageVersion")
            .Where(p => (string?)p.Parent?.Attribute("Label") != "Tests")
            .Select(p => $"{p.Attribute("Include")?.Value} {p.Attribute("Version")?.Value}")
            .ToList();

        Assert.NotEmpty(packages);
        Assert.All(packages, package => Assert.Contains(package, notices, StringComparison.Ordinal));
    }
}
