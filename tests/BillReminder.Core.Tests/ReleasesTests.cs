using BillReminder.Core;

namespace BillReminder.Core.Tests;

public class ReleasesTests
{
    private const string LatestJson = """
        {
          "tag_name": "v1.2.0",
          "name": "Ready Bill Reminder 1.2.0",
          "body": "What's new: things.",
          "html_url": "https://github.com/seenixh/ready-bill-reminder/releases/tag/v1.2.0",
          "draft": false,
          "prerelease": false,
          "assets": [
            { "name": "ReadyBillReminder.exe", "browser_download_url": "https://example.test/portable.exe", "size": 70000000 },
            { "name": "ReadyBillReminder-Setup-1.2.0.exe", "browser_download_url": "https://example.test/setup.exe", "size": 40000000 },
            { "name": "ReadyBillReminder-Setup-1.2.0.exe.sha256", "browser_download_url": "https://example.test/setup.sha256", "size": 100 }
          ]
        }
        """;

    [Fact]
    public void Parses_the_latest_release_and_finds_the_installer_and_checksum()
    {
        var info = Releases.Parse(LatestJson)!;
        Assert.Equal(new Version(1, 2, 0), info.Version);
        Assert.Equal("Ready Bill Reminder 1.2.0", info.Title);
        Assert.Equal("ReadyBillReminder-Setup-1.2.0.exe", info.Installer!.Name);
        Assert.Equal(40000000, info.Installer.Size);
        Assert.Equal("https://example.test/setup.sha256", info.Checksum!.DownloadUrl);
    }

    [Fact]
    public void Ignores_prereleases_and_drafts()
    {
        Assert.Null(Releases.Parse(LatestJson.Replace("\"prerelease\": false", "\"prerelease\": true")));
        Assert.Null(Releases.Parse(LatestJson.Replace("\"draft\": false", "\"draft\": true")));
    }

    [Fact]
    public void A_release_without_an_installer_still_parses()
    {
        var json = """{ "tag_name": "v2.0.0", "html_url": "https://x", "assets": [] }""";
        var info = Releases.Parse(json)!;
        Assert.Equal(new Version(2, 0, 0), info.Version);
        Assert.Null(info.Installer);
        Assert.Null(info.Checksum);
    }

    [Theory]
    [InlineData("v1.2.3", 1, 2, 3)]
    [InlineData("1.2", 1, 2, 0)]
    [InlineData("V3.0.1-beta", 3, 0, 1)]
    public void Parses_version_tags(string tag, int major, int minor, int build) =>
        Assert.Equal(new Version(major, minor, build), Releases.ParseVersion(tag));

    [Theory]
    [InlineData("")]
    [InlineData("latest")]
    public void Rejects_tags_that_are_not_versions(string tag) => Assert.Null(Releases.ParseVersion(tag));

    [Theory]
    [InlineData("1.0.1", "1.0.0", true)]
    [InlineData("1.1.0", "1.0.9", true)]
    [InlineData("2.0.0", "1.9.9", true)]
    [InlineData("1.0.0", "1.0.0", false)]
    [InlineData("1.0.0", "1.0.0.5", false)]
    [InlineData("0.9.0", "1.0.0", false)]
    public void Compares_versions(string candidate, string current, bool newer) =>
        Assert.Equal(newer, Releases.IsNewer(Version.Parse(candidate), Version.Parse(current)));

    [Fact]
    public void Reads_the_hash_from_a_checksum_file()
    {
        var hash = new string('a', 32) + new string('B', 32);
        Assert.Equal(hash.ToLowerInvariant(), Releases.ParseSha256($"{hash}  ReadyBillReminder-Setup-1.2.0.exe\n"));
        Assert.Null(Releases.ParseSha256("not a hash"));
    }
}
