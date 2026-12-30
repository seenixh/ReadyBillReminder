using BillReminder.Core;
using static BillReminder.Core.Tests.Make;

namespace BillReminder.Core.Tests;

public class BackupScheduleTests
{
    private static AppSettings On(DateTime? lastBackup = null) => new()
    {
        ScheduledBackupEnabled = true,
        BackupFolder = @"D:\Backups",
        BackupTime = new TimeOnly(20, 0),
        LastBackupAt = lastBackup,
    };

    [Fact]
    public void Nothing_is_due_when_backups_are_off_or_have_no_folder()
    {
        Assert.False(BackupSchedule.IsDue(new AppSettings(), T(2026, 12, 2, 21)));
        var noFolder = On();
        noFolder.BackupFolder = null;
        Assert.False(BackupSchedule.IsDue(noFolder, T(2026, 12, 2, 21)));
    }

    [Fact]
    public void The_first_backup_is_made_straight_away() =>
        Assert.True(BackupSchedule.IsDue(On(), T(2026, 12, 2, 9)));

    [Fact]
    public void Runs_once_the_time_passes_and_not_again_until_the_next_day()
    {
        var s = On(lastBackup: T(2026, 12, 1, 20, 0, 5));
        Assert.False(BackupSchedule.IsDue(s, T(2026, 12, 2, 19, 59)));
        Assert.True(BackupSchedule.IsDue(s, T(2026, 12, 2, 20, 0)));

        s.LastBackupAt = T(2026, 12, 2, 20, 0, 3);
        Assert.False(BackupSchedule.IsDue(s, T(2026, 12, 2, 23, 0)));
        Assert.False(BackupSchedule.IsDue(s, T(2026, 12, 3, 19, 0)));
        Assert.True(BackupSchedule.IsDue(s, T(2026, 12, 3, 20, 1)));
    }

    [Fact]
    public void A_backup_missed_while_the_PC_was_off_runs_as_soon_as_it_is_back()
    {
        // Last backup Monday evening; the PC was off until Thursday morning.
        var s = On(lastBackup: T(2026, 11, 30, 20, 0));
        Assert.True(BackupSchedule.IsDue(s, T(2026, 12, 3, 8, 15)));
    }

    [Fact]
    public void After_a_failure_it_waits_an_hour_before_trying_again()
    {
        var s = On(lastBackup: T(2026, 12, 1, 20, 0));
        s.LastBackupError = "The backup folder can't be found";
        s.LastBackupAttemptAt = T(2026, 12, 2, 20, 0);
        Assert.False(BackupSchedule.IsDue(s, T(2026, 12, 2, 20, 30)));
        Assert.True(BackupSchedule.IsDue(s, T(2026, 12, 2, 21, 1)));
    }

    [Fact]
    public void A_clock_set_back_does_not_stop_backups()
    {
        // The last backup appears to be in the future after the clock was corrected.
        var s = On(lastBackup: T(2026, 12, 10, 20, 0));
        Assert.True(BackupSchedule.IsDue(s, T(2026, 12, 2, 21, 0)));
    }

    [Fact]
    public void Next_scheduled_moment()
    {
        Assert.Equal(T(2026, 12, 2, 20, 0), BackupSchedule.NextScheduledMoment(new TimeOnly(20, 0), T(2026, 12, 2, 9, 0)));
        Assert.Equal(T(2026, 12, 3, 20, 0), BackupSchedule.NextScheduledMoment(new TimeOnly(20, 0), T(2026, 12, 2, 20, 0)));
    }
}

public sealed class DataFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BillReminderBackupTests-" + Guid.NewGuid().ToString("N"));

    public DataFileTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static AppData Sample()
    {
        var (service, _, _) = Service(T(2026, 12, 1, 9));
        var bill = service.AddBill(Input("Electric", D(2026, 12, 31), amount: 99.99m));
        service.MarkPaid(bill.Id, D(2026, 12, 30), 101.25m);
        service.AddBill(Input("Rent", D(2026, 12, 1), amount: 1450m));
        service.UpdateSettings(s =>
        {
            s.Theme = AppTheme.BlackGold;
            s.PlayPaidAnimation = true;
            s.PaidAnimation = PaidAnimation.Fireworks;
            s.WidgetSize = WidgetSize.Large;
            s.WidgetNextRows = 5;
            s.FlashTrayIcon = false;
        });
        return service.Data;
    }

    [Fact]
    public void An_export_reads_back_with_everything_in_it()
    {
        var path = Path.Combine(_dir, DataFiles.ExportFileName(D(2026, 12, 2)));
        DataFiles.Write(Sample(), path);

        var data = DataFiles.Read(path);
        Assert.Equal(["Electric", "Rent"], data.Bills.Select(b => b.Name));
        var electric = data.Bills[0];
        Assert.Equal(101.25m, Assert.Single(electric.Payments).AmountPaid);
        Assert.Equal(D(2027, 1, 31), electric.DueDate);
        Assert.Equal(AppTheme.BlackGold, data.Settings.Theme);
        Assert.Equal(PaidAnimation.Fireworks, data.Settings.PaidAnimation);
        Assert.True(data.Settings.PlayPaidAnimation);
        Assert.Equal(WidgetSize.Large, data.Settings.WidgetSize);
        Assert.Equal(5, data.Settings.WidgetNextRows);
        Assert.False(data.Settings.FlashTrayIcon);
        Assert.True(new AppSettings().FlashTrayIcon); // on unless it's turned off
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void A_file_saved_with_a_byte_order_mark_can_be_restored()
    {
        var path = Path.Combine(_dir, "edited.json");
        DataFiles.Write(Sample(), path);
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. File.ReadAllBytes(path)]);

        var data = DataFiles.Read(path);
        Assert.Equal(["Electric", "Rent"], data.Bills.Select(b => b.Name));
    }

    [Fact]
    public void The_apps_own_bills_file_can_be_restored_too()
    {
        new JsonDataStore(_dir).Save(Sample());
        var data = DataFiles.Read(Path.Combine(_dir, JsonDataStore.FileName));
        Assert.Equal(2, data.Bills.Count);
    }

    [Theory]
    [InlineData("{ \"Name\": \"something else\" }")]
    [InlineData("[1, 2, 3]")]
    [InlineData("not json at all")]
    [InlineData("{ \"Bills\": \"nope\" }")]
    public void Files_that_are_not_bill_data_are_refused(string content)
    {
        var path = Path.Combine(_dir, "other.json");
        File.WriteAllText(path, content);
        Assert.Throws<InvalidDataException>(() => DataFiles.Read(path));
    }

    [Fact]
    public void A_file_from_a_newer_version_is_refused()
    {
        var path = Path.Combine(_dir, "newer.json");
        File.WriteAllText(path, "{ \"Version\": 99, \"Bills\": [] }");
        var error = Assert.Throws<InvalidDataException>(() => DataFiles.Read(path));
        Assert.Contains("newer version", error.Message);
    }

    [Fact]
    public void Backups_are_dated_and_only_the_newest_are_kept()
    {
        var bytes = DataFiles.Serialize(Sample());
        File.WriteAllText(Path.Combine(_dir, "my notes.txt"), "keep me");
        File.WriteAllText(Path.Combine(_dir, "photo.json"), "{}");

        for (int day = 1; day <= 5; day++)
            DataFiles.WriteBackup(bytes, _dir, T(2026, 12, day, 20, 0), keep: 3);

        Assert.Equal(
            ["ReadyBillReminder-backup-2026-12-05-2000.json", "ReadyBillReminder-backup-2026-12-04-2000.json", "ReadyBillReminder-backup-2026-12-03-2000.json"],
            DataFiles.BackupsIn(_dir).Select(Path.GetFileName));
        Assert.True(File.Exists(Path.Combine(_dir, "my notes.txt")));
        Assert.True(File.Exists(Path.Combine(_dir, "photo.json")));
        Assert.Equal(2, DataFiles.Read(DataFiles.BackupsIn(_dir)[0]).Bills.Count);
    }

    [Fact]
    public void A_missing_backup_folder_fails_without_creating_it()
    {
        var missing = Path.Combine(_dir, "unplugged drive");
        Assert.Throws<DirectoryNotFoundException>(() => DataFiles.WriteBackup([1], missing, T(2026, 12, 2, 20), keep: 30));
        Assert.False(Directory.Exists(missing));
    }

    [Fact]
    public void Folder_check()
    {
        Assert.Null(DataFiles.CheckFolderWritable(_dir));
        Assert.NotNull(DataFiles.CheckFolderWritable(Path.Combine(_dir, "nope")));
        Assert.Empty(Directory.GetFiles(_dir));
    }
}

public class RestoreTests
{
    [Fact]
    public void Restoring_replaces_bills_and_preferences_but_keeps_this_PCs_own_settings()
    {
        var (service, _, _) = Service(T(2026, 12, 2, 9));
        service.AddBill(Input("Old bill", D(2026, 12, 20)));
        service.UpdateSettings(s =>
        {
            s.Theme = AppTheme.Dark;
            s.Window = new WindowBounds { Left = 10, Top = 20, Width = 900, Height = 700 };
            s.WidgetLeft = 1500;
            s.ScheduledBackupEnabled = true;
            s.BackupFolder = @"E:\Bill backups";
            s.LastBackupAt = T(2026, 12, 1, 20);
        });

        var (other, _, _) = Service(T(2026, 11, 1, 9));
        var bill = other.AddBill(Input("Water", D(2026, 11, 15), amount: 40m));
        other.MarkPaid(bill.Id, D(2026, 11, 14), 40m);
        other.UpdateSettings(s =>
        {
            s.Theme = AppTheme.LightGrey;
            s.DefaultRemindDaysBefore = 7;
            s.Window = new WindowBounds { Left = 0, Top = 0, Width = 1200, Height = 800 };
            s.BackupFolder = @"C:\Somewhere else";
        });
        var restored = System.Text.Json.JsonSerializer.Deserialize<AppData>(
            DataFiles.Serialize(other.Data), JsonDataStore.JsonOptions)!;

        int changes = 0;
        service.Changed += (_, _) => changes++;
        service.ReplaceData(restored);

        var water = Assert.Single(service.Bills);
        Assert.Equal("Water", water.Name);
        Assert.Single(water.Payments);
        Assert.Equal(AppTheme.LightGrey, service.Settings.Theme);
        Assert.Equal(7, service.Settings.DefaultRemindDaysBefore);

        // This PC's own things stay.
        Assert.Equal(900, service.Settings.Window!.Width);
        Assert.Equal(1500, service.Settings.WidgetLeft);
        Assert.True(service.Settings.ScheduledBackupEnabled);
        Assert.Equal(@"E:\Bill backups", service.Settings.BackupFolder);
        Assert.Equal(T(2026, 12, 1, 20), service.Settings.LastBackupAt);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Odd_new_settings_are_repaired()
    {
        var data = new AppData
        {
            Settings = new AppSettings
            {
                BackupsToKeep = 0,
                WidgetNextRows = 99,
                PaidAnimation = (PaidAnimation)99,
                BackupFolder = "   ",
            },
        };
        data.Normalize();
        Assert.Equal(1, data.Settings.BackupsToKeep);
        Assert.Equal(AppSettings.MaxWidgetNextRows, data.Settings.WidgetNextRows);
        Assert.Equal(PaidAnimation.Confetti, data.Settings.PaidAnimation);
        Assert.Null(data.Settings.BackupFolder);
    }
}
