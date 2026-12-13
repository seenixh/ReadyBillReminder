using BillReminder.Core;

namespace BillReminder.Core.Tests;

public class ReleasesTests
{
    private const string LatestJson = """
        {
          "tag_name": "v1.2.0",
          "name": "Ready Bill Reminder 1.2.0",
          "body": "What's new: things.",
          "html_url": "https://github.com/seenixh/ReadyBillReminder/releases/tag/v1.2.0",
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

    [Fact]
    public void Finds_the_program_and_GitHubs_digests()
    {
        var setupHash = new string('c', 64);
        var json = LatestJson
            .Replace("\"https://example.test/setup.exe\", \"size\": 40000000",
                     $"\"https://example.test/setup.exe\", \"size\": 40000000, \"digest\": \"sha256:{setupHash.ToUpperInvariant()}\"")
            .Replace("\"https://example.test/portable.exe\", \"size\": 70000000",
                     "\"https://example.test/portable.exe\", \"size\": 70000000, \"digest\": \"md5:abc\"");
        var info = Releases.Parse(json)!;
        Assert.Equal("ReadyBillReminder.exe", info.Program!.Name);
        Assert.Equal(70000000, info.Program.Size);
        Assert.Null(info.Program.Sha256); // not a SHA-256 digest
        Assert.Equal(setupHash, info.Installer!.Sha256);
        Assert.Equal("1.2.0", info.VersionText);
    }

    [Fact]
    public void Turns_release_notes_into_plain_text()
    {
        var notes = "## What's new\r\n\r\n- **Updates** install by themselves\r\n  * see [the README](https://x/readme)\r\n- `code` stays";
        Assert.Equal("What's new\n\n•  Updates install by themselves\n  •  see the README\n•  code stays", Releases.PlainNotes(notes));
        Assert.Equal("No notes came with this release.", Releases.PlainNotes("  "));
    }
}

public class UpdateRecordTests
{
    private static readonly DateTime Now = new(2026, 12, 13, 12, 0, 0);
    private static readonly Version V160 = new(1, 6, 0), V170 = new(1, 7, 0);

    private static bool NoInstaller(int pid) => false;

    [Fact]
    public void Nothing_to_do_without_an_installer_started()
    {
        var s = new AppSettings();
        Assert.Equal(UpdateRecord.Outcome.None, UpdateRecord.AfterStart(s, V160, restarted: false, NoInstaller, Now, out _, out _));
    }

    [Fact]
    public void The_new_version_went_in()
    {
        var s = new AppSettings();
        UpdateRecord.Starting(s, V170);
        s.UpdateInstallerPid = 1234;
        Assert.Equal(UpdateRecord.Outcome.Installed, UpdateRecord.AfterStart(s, V170, restarted: true, NoInstaller, Now, out var wanted, out _));
        Assert.Equal(V170, wanted);
        Assert.Null(s.UpdateInstalling);
        Assert.Equal(0, s.UpdateInstallerPid);
        Assert.Null(s.UpdateFailed);
    }

    [Fact]
    public void The_old_version_after_the_installer_means_it_failed_once_and_waits_a_day()
    {
        var s = new AppSettings();
        UpdateRecord.Starting(s, V170);
        Assert.Equal(UpdateRecord.Outcome.NotInstalled, UpdateRecord.AfterStart(s, V160, restarted: true, NoInstaller, Now, out _, out bool told));
        Assert.False(told);
        Assert.Equal("1.7.0", s.UpdateFailed);
        Assert.True(UpdateRecord.RecentlyFailed(s, V170, Now.AddHours(19)));
        Assert.False(UpdateRecord.RecentlyFailed(s, V170, Now.AddHours(21))); // tried again by itself a day later
        Assert.False(UpdateRecord.RecentlyFailed(s, new Version(1, 7, 1), Now)); // a newer one isn't held back

        // Failing again: not said twice.
        UpdateRecord.Starting(s, V170);
        Assert.Equal(UpdateRecord.Outcome.NotInstalled, UpdateRecord.AfterStart(s, V160, restarted: true, NoInstaller, Now.AddDays(1), out _, out told));
        Assert.True(told);
    }

    [Fact]
    public void Started_by_hand_while_the_installer_is_at_work_waits()
    {
        var s = new AppSettings();
        UpdateRecord.Starting(s, V170);
        s.UpdateInstallerPid = 42;
        Assert.Equal(UpdateRecord.Outcome.StillInstalling, UpdateRecord.AfterStart(s, V160, restarted: false, pid => pid == 42, Now, out _, out _));
        Assert.Equal("1.7.0", s.UpdateInstalling); // looked at again next time
        // The installer restarting it decides, running or not.
        Assert.Equal(UpdateRecord.Outcome.Installed, UpdateRecord.AfterStart(s, V170, restarted: true, pid => pid == 42, Now, out _, out _));
    }

    [Fact]
    public void A_failure_is_forgotten_once_that_version_is_in()
    {
        var s = new AppSettings();
        UpdateRecord.Failed(s, V170, Now);
        UpdateRecord.AfterStart(s, V170, restarted: false, NoInstaller, Now, out _, out _);
        Assert.Null(s.UpdateFailed);
        Assert.Null(s.UpdateFailedAt);
    }

    [Fact]
    public void A_clock_set_back_doesnt_hold_an_update_back_for_ever()
    {
        var s = new AppSettings();
        UpdateRecord.Failed(s, V170, Now);
        Assert.False(UpdateRecord.RecentlyFailed(s, V170, Now.AddDays(-3)));
    }

    [Fact]
    public void Skipping_is_per_version()
    {
        var s = new AppSettings { SkipVersion = "1.7.0" };
        Assert.True(UpdateRecord.Skipped(s, V170));
        Assert.False(UpdateRecord.Skipped(s, new Version(1, 7, 1)));
    }
}
