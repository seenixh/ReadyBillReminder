using BillReminder.Core;

namespace BillReminder.Core.Tests;

public sealed class LogPrivacyTests
{
    private const string DataFolder = @"C:\Users\anna.smith\AppData\Roaming\BillReminder";
    private const string AppFolder = @"C:\Users\anna.smith\AppData\Local\Programs\Ready Bill Reminder";

    internal static LogPrivacy Privacy(string user = "anna.smith") => new(
        [(user, LogPrivacy.UserMark), ("ANNAS-LAPTOP", LogPrivacy.PcMark), ("Anna Smith", LogPrivacy.NameMark), ("Anna", LogPrivacy.NameMark), ("Smith", LogPrivacy.NameMark), (null, "<x>"), ("", "<x>")],
        [(DataFolder, "<data folder>"), (AppFolder, "<app folder>"), (null, "<x>"), (@"C:\", "<x>")]);

    [Theory]
    // Paths keep only their drive and a type that says nothing.
    [InlineData(@"Access to the path 'C:\Users\anna.smith\Taxes 2025\list.txt' is denied.", @"Access to the path 'C:\…\*.txt' is denied.")]
    [InlineData(@"Could not find a part of the path 'E:\Bob's files\Chase card.json'.", @"Could not find a part of the path 'E:\…\*.json'.")]
    [InlineData(@"There is not enough space on the disk. : 'D:\Backups\x.json'", @"There is not enough space on the disk. : 'D:\…\*.json'")]
    [InlineData(@"The network path was not found. : '\\NAS\anna\backup'", @"The network path was not found. : '\\<share>\…'")]
    [InlineData(@"Backup saved: d:\Private stuff\ReadyBillReminder-backup-20261226.json", @"Backup saved: D:\…\*.json")]
    [InlineData(@"at App.Main() in C:\Users\anna.smith\src\App.xaml.cs:line 12", @"at App.Main() in C:\…\*.cs:line 12")]
    [InlineData(@"Opened C:\Secret\notes.annasown", @"Opened C:\…")]
    [InlineData(@"Folder C:\Photos…\Anna and Bob\x.json", @"Folder C:\…\*.json")]
    [InlineData(@"file:///C:/Users/anna.smith/x.png", @"C:\…\*.png")]
    [InlineData(@"\\?\C:\Users\anna.smith\x.png", @"C:\…\*.png")]
    [InlineData(@"Drive D:\ is full", @"Drive D:\…")]
    [InlineData(@"Copied C:\One\a.json to E:\Two\b.json", @"Copied C:\… E:\…\*.json")]
    [InlineData(@"Couldn't read 'Anna's cards.json'", @"Couldn't read '*.json'")]
    // The app's own files in its own folders stay readable.
    [InlineData(DataFolder + @"\bills.json is in use", @"<data folder>\bills.json is in use")]
    [InlineData("The process cannot access the file '" + DataFolder + @"\bills.json.tmp' because", @"The process cannot access the file '<data folder>\bills.json.tmp' because")]
    [InlineData("'" + DataFolder + @"\backups\bills-2026-12-26.json'", @"'<data folder>\backups\bills-2026-12-26.json'")]
    [InlineData("Access to the path '" + DataFolder + "' is denied.", "Access to the path '<data folder>' is denied.")]
    [InlineData("'" + DataFolder + @"\Anna's list.json'", @"'C:\…\*.json'")]
    [InlineData("'" + DataFolder + @"\backups\Chase.json'", @"'C:\…\*.json'")]
    [InlineData(AppFolder + @"\ReadyBillReminder.exe", @"<app folder>\ReadyBillReminder.exe")]
    [InlineData("restored from the backup \"bills.json.bak\"", "restored from the backup \"bills.json.bak\"")]
    // Names, whole words only.
    [InlineData(@"ANNAS-LAPTOP\anna.smith signed in", "<pc>\\<user> signed in")]
    [InlineData("Hello Anna Smith, or ANNA", "Hello <name>, or <name>")]
    [InlineData("Annapolis blacksmith", "Annapolis blacksmith")]
    // Addresses, accounts and places.
    [InlineData("Mail to anna.smith+bills@mail.example.co.uk failed", "Mail to <email> failed")]
    [InlineData("Connecting to 192.168.1.20:8080 and 8.8.8.8 failed", "Connecting to <ip>:8080 and <ip> failed")]
    [InlineData("From fe80::1c2b:3aff:fe4d:5e6f%12 or 2001:db8:0:1:1:1:1:1", "From <ip> or <ip>")]
    [InlineData("Account S-1-5-21-1111111111-222222222-333333333-1001", "Account <account>")]
    [InlineData("At 40.71280, -74.00600 now", "At <location> now")]
    // Things that only look personal.
    [InlineData("Version 1.8.0.0, Version=10.0.0.0, 127.0.0.1, ::1 at 10:53:00", "Version 1.8.0.0, Version=10.0.0.0, 127.0.0.1, ::1 at 10:53:00")]
    [InlineData("Windows 11 Pro 25H2 (build 26300.1234), 64-bit, .NET 10.0.1", "Windows 11 Pro 25H2 (build 26300.1234), 64-bit, .NET 10.0.1")]
    [InlineData("Provide value on 'System.Windows.Data' threw", "Provide value on 'System.Windows.Data' threw")]
    [InlineData("Opening https://github.com/someone/App/issues failed", "Opening https://github.com/someone/App/issues failed")]
    [InlineData("No such host is known. (api.github.com:443)", "No such host is known. (api.github.com:443)")]
    [InlineData("pack://application:,,,/Assets/app.ico", "pack://application:,,,/Assets/app.ico")]
    public void Personal_details_are_masked_and_nothing_else(string text, string expected)
    {
        var privacy = Privacy();
        var masked = privacy.Mask(text);
        Assert.Equal(expected, masked);
        Assert.Equal(expected, privacy.Mask(masked)); // masking again changes nothing
    }

    [Fact]
    public void Bill_names_in_lines_from_older_versions_are_masked()
    {
        const string line = "2026-12-20 09:00:00 INFO  Reminder shown: Chase (Visa, 1234) (due 2026-12-28, DueSoon), Dr. Lee, dentist (due 2026-12-20, DueToday)";
        Assert.Equal("2026-12-20 09:00:00 INFO  Reminder shown: <bill> (due 2026-12-28, DueSoon), <bill> (due 2026-12-20, DueToday)", Privacy().Mask(line));
    }

    [Fact]
    public void The_log_line_older_versions_wrote_for_a_restore_is_masked()
    {
        const string line = @"Restored 5 bill(s) from D:\Anna\old cards.json. The previous data was saved as " + DataFolder + @"\bills.before-restore-20261226-093000.json";
        var masked = Privacy().Mask(line);
        Assert.EndsWith(@"<data folder>\bills.before-restore-20261226-093000.json", masked);
        Assert.StartsWith(@"Restored 5 bill(s) from D:\…", masked);
        Assert.DoesNotContain("cards", masked);
        Assert.DoesNotContain("Anna", masked);
    }

    [Fact]
    public void A_user_called_Bill_does_not_change_the_apps_name() =>
        Assert.Equal("Ready Bill Reminder", Privacy(user: "Bill").Mask("Ready Bill Reminder"));

    [Fact]
    public void Lines_are_masked_one_by_one()
    {
        var masked = Privacy().Mask("one\nC:\\Users\\anna.smith\\a.txt\r\nthree");
        Assert.Equal(string.Join(Environment.NewLine, "one", @"C:\…\*.txt", "three"), masked);
        Assert.Equal("", Privacy().Mask(null));
    }
}

public sealed class LogFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BillReminderTests-" + Guid.NewGuid().ToString("N"));
    private DateTime _now = new(2026, 12, 26, 9, 0, 0);

    private string LogPath => Path.Combine(_dir, "log.txt");

    private LogFile Log(long maxBytes = 512 * 1024) => new(LogPath, LogPrivacyTests.Privacy(), maxBytes, () => _now);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static Exception Thrown()
    {
        try
        {
            try { throw new UnauthorizedAccessException(@"Access to the path 'C:\Users\anna.smith\Cards\a.json' is denied."); }
            catch (Exception inner) { throw new InvalidOperationException("Saving for Anna failed", inner); }
        }
        catch (Exception ex) { return ex; }
    }

    [Fact]
    public void An_error_is_written_with_its_details_and_without_personal_ones()
    {
        var log = Log();
        log.Write(LogLevel.Info, "Started: test");
        log.Write(LogLevel.Warn, "Something odd");
        log.Write(LogLevel.Error, "Saving failed", Thrown());

        var text = File.ReadAllText(LogPath);
        Assert.StartsWith(LogFile.Header + Environment.NewLine + "2026-12-26 09:00:00 INFO  Started: test", text);
        Assert.Contains("2026-12-26 09:00:00 WARN  Something odd", text);
        Assert.Contains("2026-12-26 09:00:00 ERROR Saving failed" + Environment.NewLine + "[0x", text);
        Assert.Contains("System.InvalidOperationException: Saving for <name> failed", text);
        Assert.Contains(@"System.UnauthorizedAccessException: Access to the path 'C:\…\*.json' is denied.", text);
        Assert.Contains(nameof(Thrown), text); // the stack trace
        Assert.DoesNotContain("anna", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Cards", text);
    }

    [Fact]
    public void A_big_log_starts_over_and_keeps_the_previous_one()
    {
        var log = Log(maxBytes: 200);
        for (int i = 0; i < 12; i++) log.Write(LogLevel.Info, $"Line {i}");
        Assert.StartsWith(LogFile.Header, File.ReadAllText(LogPath));
        Assert.StartsWith(LogFile.Header, File.ReadAllText(LogPath + ".old"));
        Assert.EndsWith("Line 11" + Environment.NewLine, File.ReadAllText(LogPath));
        Assert.True(new FileInfo(LogPath).Length < 400);
    }

    [Fact]
    public void The_same_problem_over_and_over_is_counted()
    {
        var log = Log();
        for (int i = 0; i < 50; i++) log.Write(LogLevel.Error, "Drawing failed");
        log.Write(LogLevel.Info, "Exiting");
        var text = File.ReadAllText(LogPath);
        Assert.Equal(2, text.Split("Drawing failed").Length);
        Assert.Contains("The problem above happened 49 more times within a minute", text);

        _now = _now.AddMinutes(5);
        log.Write(LogLevel.Error, "Drawing failed");
        _now = _now.AddMinutes(5);
        log.Write(LogLevel.Error, "Drawing failed"); // a while later: written again, with its time
        Assert.Equal(4, File.ReadAllText(LogPath).Split("Drawing failed").Length);
    }

    [Fact]
    public void A_run_that_did_not_close_is_noticed()
    {
        var log = Log();
        Assert.Null(log.LastRunClosedNormally());

        log.Write(LogLevel.Info, LogFile.StartedText + "Ready Bill Reminder 1.8.0");
        log.Write(LogLevel.Info, "Backup saved");
        Assert.False(log.LastRunClosedNormally());

        log.Write(LogLevel.Info, LogFile.ExitingText);
        Assert.True(log.LastRunClosedNormally());

        log.Write(LogLevel.Info, LogFile.StartedText + "Ready Bill Reminder 1.8.0");
        log.Write(LogLevel.Info, LogFile.ClosedByWindowsText + ": signing out");
        Assert.True(log.LastRunClosedNormally());
    }

    [Fact]
    public void How_versions_before_1_9_0_were_closed_by_Windows_is_still_understood()
    {
        var log = Log();
        log.Write(LogLevel.Info, "Started with 14 bill(s)");
        Assert.False(log.LastRunClosedNormally());
        log.Write(LogLevel.Info, "Windows session ending (Shutdown)");
        Assert.True(log.LastRunClosedNormally());
    }

    [Fact]
    public void The_time_of_the_newest_line_is_known()
    {
        var log = Log();
        Assert.Null(log.NewestLineAt());
        log.Write(LogLevel.Info, "First");
        _now = _now.AddHours(3);
        log.Write(LogLevel.Error, "Saving failed", Thrown()); // the details under it have no time of their own
        Assert.Equal(_now, log.NewestLineAt());
    }

    [Fact]
    public void The_newest_lines_can_be_shown_all_or_only_the_problems()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllLines(LogPath + ".old", [LogFile.Header, "2026-12-01 09:00:00 WARN  Oldest, by Anna"]);
        var log = Log();
        for (int i = 0; i < 5; i++) log.Write(LogLevel.Info, $"Line {i}");
        log.Write(LogLevel.Warn, "Something odd");
        log.Write(LogLevel.Error, "Saving failed", Thrown());
        log.Write(LogLevel.Info, "Last line");

        var all = log.Recent(1000);
        Assert.Equal("2026-12-01 09:00:00 WARN  Oldest, by <name>", all[0]);
        Assert.EndsWith("Last line", all[^1]);
        Assert.DoesNotContain(LogFile.Header, all);
        Assert.EndsWith("Last line", Assert.Single(log.Recent(1)));

        var problems = log.Recent(1000, problemsOnly: true);
        Assert.Equal(4, problems.Count);
        Assert.EndsWith("Something odd", problems[1]);
        Assert.EndsWith("ERROR Saving failed", problems[2]);
        Assert.StartsWith("    [0x80131509] System.InvalidOperationException", problems[3]);
        Assert.Equal(problems.Skip(2), log.Recent(1, problemsOnly: true));
    }

    [Fact]
    public void An_empty_log_has_nothing_to_show()
    {
        Assert.Empty(Log().Recent(100));
        Assert.Empty(Log().Recent(100, problemsOnly: true));
    }

    [Fact]
    public void A_log_from_an_older_version_is_masked_once()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllLines(LogPath,
        [
            @"2026-12-13 09:00:00 INFO  Started with 14 bill(s). Data: C:\Users\anna.smith\AppData\Roaming\BillReminder\bills.json",
            "2026-12-13 09:00:01 INFO  Reminder shown: Chase Visa (due 2026-12-15, DueSoon)",
            "2026-12-13 10:00:00 INFO  Exiting",
        ]);
        File.WriteAllText(LogPath + ".old", "2026-12-01 09:00:00 INFO  Backup saved: D:\\Anna\\x.json\r\n");

        var log = Log();
        Assert.True(log.LastRunClosedNormally());
        log.CleanOld();

        Assert.Equal(
        [
            LogFile.Header,
            @"2026-12-13 09:00:00 INFO  Started with 14 bill(s). Data: <data folder>\bills.json",
            "2026-12-13 09:00:01 INFO  Reminder shown: <bill> (due 2026-12-15, DueSoon)",
            "2026-12-13 10:00:00 INFO  Exiting",
        ], File.ReadAllLines(LogPath));
        Assert.Equal([LogFile.Header, @"2026-12-01 09:00:00 INFO  Backup saved: D:\…\*.json"], File.ReadAllLines(LogPath + ".old"));
        Assert.False(File.Exists(LogPath + ".tmp"));

        var written = File.GetLastWriteTimeUtc(LogPath);
        log.CleanOld(); // nothing left to do
        Assert.Equal(written, File.GetLastWriteTimeUtc(LogPath));
    }

    [Fact]
    public void Saving_puts_everything_in_one_masked_file()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(LogPath + ".old", "2026-12-01 09:00:00 INFO  Oldest line of Anna\r\n");
        var log = Log();
        log.Write(LogLevel.Info, "Newer line");
        log.Write(LogLevel.Error, "Saving failed", Thrown());

        var saved = Path.Combine(_dir, "saved.txt");
        log.Save(saved, ["Ready Bill Reminder 1.8.0", @"Backups: on, to D:\Anna\Backups"]);

        var text = File.ReadAllText(saved);
        Assert.StartsWith("Ready Bill Reminder logs, saved 2026-12-26 09:00", text);
        Assert.Contains("Ready Bill Reminder 1.8.0", text);
        Assert.Contains(@"Backups: on, to D:\…", text);
        Assert.True(text.IndexOf("Oldest line of <name>") < text.IndexOf("Newer line"));
        Assert.Equal(3, text.Split("ERROR Saving failed").Length); // among the newest problems, and in the log
        Assert.Contains("    [0x80131509] System.InvalidOperationException: Saving for <name> failed", text);
        Assert.DoesNotContain("anna", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(LogFile.Header, text);
    }

    [Fact]
    public void Saving_where_it_cannot_be_written_says_so()
    {
        var log = Log();
        log.Write(LogLevel.Info, "A line");
        Assert.ThrowsAny<IOException>(() => log.Save(Path.Combine(_dir, "missing", "saved.txt"), []));
    }

    [Fact]
    public void A_log_that_cannot_be_written_never_throws()
    {
        Directory.CreateDirectory(LogPath); // a folder where the log should be
        var log = Log();
        log.Write(LogLevel.Error, "Saving failed", Thrown());
        log.CleanOld();
        Assert.Null(log.LastRunClosedNormally());
    }
}
