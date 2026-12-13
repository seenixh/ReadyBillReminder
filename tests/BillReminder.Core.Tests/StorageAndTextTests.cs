using System.Globalization;
using BillReminder.Core;
using static BillReminder.Core.Tests.Make;

namespace BillReminder.Core.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BillReminderTests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static AppData Sample()
    {
        var data = new AppData();
        var service = new BillService(new MemoryStore(), new FakeClock(T(2026, 12, 1, 9)), data);
        var bill = service.AddBill(Input("Electric", D(2026, 12, 31), amount: 99.99m, remindTime: new TimeOnly(7, 45)));
        service.MarkPaid(bill.Id, D(2026, 12, 30), 101.25m);
        service.CheckReminders();
        return data;
    }

    [Fact]
    public void First_run_starts_empty_without_a_warning()
    {
        var result = new JsonDataStore(_dir).Load();
        Assert.Empty(result.Data.Bills);
        Assert.Null(result.Warning);
    }

    [Fact]
    public void Round_trip_preserves_everything()
    {
        var store = new JsonDataStore(_dir);
        store.Save(Sample());

        var loaded = store.Load();
        Assert.Null(loaded.Warning);
        var bill = Assert.Single(loaded.Data.Bills);
        Assert.Equal("Electric", bill.Name);
        Assert.Equal(99.99m, bill.Amount);
        Assert.Equal(D(2027, 1, 31), bill.DueDate);
        Assert.Equal(D(2026, 12, 31), bill.AnchorDate);
        Assert.Equal(new TimeOnly(7, 45), bill.RemindTime);
        Assert.Equal(RecurrenceKind.Monthly, bill.Recurrence.Kind);
        Assert.Equal(101.25m, bill.Payments.Single().AmountPaid);
        Assert.False(File.Exists(store.DataPath + ".tmp"));
    }

    [Fact]
    public void Each_save_keeps_the_previous_version_as_a_backup()
    {
        var store = new JsonDataStore(_dir);
        var data = Sample();
        store.Save(data);
        data.Bills[0].Name = "Changed";
        store.Save(data);

        Assert.True(File.Exists(store.DataPath + ".bak"));
        Assert.Contains("Electric", File.ReadAllText(store.DataPath + ".bak"));
        Assert.Contains("Changed", File.ReadAllText(store.DataPath));
        Assert.Single(Directory.GetFiles(Path.Combine(_dir, "backups")));
    }

    [Fact]
    public void A_damaged_file_is_recovered_from_the_backup_and_kept_aside()
    {
        var store = new JsonDataStore(_dir);
        var data = Sample();
        store.Save(data);
        store.Save(data);
        File.WriteAllText(store.DataPath, "{ this is not json");

        var result = store.Load();
        Assert.True(result.Recovered);
        Assert.NotNull(result.Warning);
        Assert.Equal("Electric", Assert.Single(result.Data.Bills).Name);
        Assert.Single(Directory.GetFiles(_dir, "bills.unreadable-*.json"));
    }

    [Fact]
    public void Falls_back_to_the_daily_backup_when_both_main_and_bak_are_damaged()
    {
        var store = new JsonDataStore(_dir);
        var data = Sample();
        store.Save(data);
        store.Save(data);
        File.WriteAllText(store.DataPath, "garbage");
        File.WriteAllText(store.DataPath + ".bak", "garbage");

        var result = store.Load();
        Assert.True(result.Recovered);
        Assert.Equal("Electric", Assert.Single(result.Data.Bills).Name);
    }

    [Fact]
    public void A_bills_file_that_stays_locked_blocks_start_up_instead_of_starting_empty()
    {
        new JsonDataStore(_dir).Save(Sample());
        var store = new JsonDataStore(_dir, accessAttempts: 2, retryDelay: TimeSpan.FromMilliseconds(10));

        using (new FileStream(store.DataPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var blocked = store.Load();
            Assert.NotNull(blocked.Blocked);
            Assert.Contains("in use", blocked.Blocked);
        }

        // Once the other program lets go, everything loads as normal.
        var result = store.Load();
        Assert.Null(result.Blocked);
        Assert.Equal("Electric", Assert.Single(result.Data.Bills).Name);
    }

    [Fact]
    public async Task A_bills_file_locked_only_briefly_is_read_after_a_retry()
    {
        new JsonDataStore(_dir).Save(Sample());
        var store = new JsonDataStore(_dir, accessAttempts: 20, retryDelay: TimeSpan.FromMilliseconds(50));

        var lockFile = new FileStream(store.DataPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var release = Task.Run(async () =>
        {
            await Task.Delay(200);
            lockFile.Dispose();
        });

        var result = store.Load();
        await release;
        Assert.Null(result.Blocked);
        Assert.Equal("Electric", Assert.Single(result.Data.Bills).Name);
    }

    [Fact]
    public void A_folder_that_cannot_be_written_blocks_start_up()
    {
        new JsonDataStore(_dir).Save(Sample());
        // Occupy the exact name of the write-check file with a folder, so the check can't write there.
        Directory.CreateDirectory(Path.Combine(_dir, $".write-check-{Environment.ProcessId}.tmp"));
        var store = new JsonDataStore(_dir, accessAttempts: 2, retryDelay: TimeSpan.FromMilliseconds(10));

        var result = store.Load();
        Assert.NotNull(result.Blocked);
        Assert.Contains("can't save", result.Blocked);
        Assert.Empty(result.Data.Bills);
    }

    [Fact]
    public void Odd_values_in_a_hand_edited_file_are_repaired()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, JsonDataStore.FileName), """
            {
              "Bills": [
                { "Name": "  Gym  ", "DueDate": "2026-12-10", "RemindDaysBefore": 9000, "Recurrence": null, "Payments": null, "Reminder": null },
                null
              ],
              "Settings": null
            }
            """);

        var result = new JsonDataStore(_dir).Load();
        var bill = Assert.Single(result.Data.Bills);
        Assert.Equal("Gym", bill.Name);
        Assert.Equal(365, bill.RemindDaysBefore);
        Assert.Equal(D(2026, 12, 10), bill.AnchorDate);
        Assert.Equal(RecurrenceKind.OneTime, bill.Recurrence.Kind);
        Assert.NotNull(bill.Reminder);
        Assert.NotNull(result.Data.Settings);
    }

    [Fact]
    public void A_file_saved_with_a_byte_order_mark_still_loads()
    {
        // Some editors (and PowerShell 5.1) start a UTF-8 file with a byte-order mark.
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, JsonDataStore.FileName),
            """{ "Bills": [ { "Name": "Gym", "DueDate": "2026-12-10" } ], "Settings": { "Theme": "DarkGrey" } }""",
            new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var result = new JsonDataStore(_dir).Load();
        Assert.Null(result.Warning);
        Assert.False(result.Recovered);
        Assert.Equal("Gym", Assert.Single(result.Data.Bills).Name);
        Assert.Equal(AppTheme.DarkGrey, result.Data.Settings.Theme);
        Assert.Empty(Directory.GetFiles(_dir, "bills.unreadable-*"));
    }
}

public class TextTests
{
    public TextTests() => CultureInfo.CurrentCulture = new CultureInfo("en-US");

    [Theory]
    [InlineData("", true, null)]
    [InlineData("45", true, 45.0)]
    [InlineData("$1,234.56", true, 1234.56)]
    [InlineData(" 9.999 ", true, 10.0)]
    [InlineData("abc", false, null)]
    [InlineData("-3", false, null)]
    public void Parse_amount(string text, bool ok, double? expected)
    {
        Assert.Equal(ok, BillText.TryParseAmount(text, out var amount));
        Assert.Equal(expected is null ? null : (decimal)expected.Value, amount);
    }

    [Theory]
    [InlineData("9", 9, 0)]
    [InlineData("9am", 9, 0)]
    [InlineData("9:30 PM", 21, 30)]
    [InlineData("12 am", 0, 0)]
    [InlineData("12:15pm", 12, 15)]
    [InlineData("21:05", 21, 5)]
    [InlineData("7.45 a.m.", 7, 45)]
    public void Parse_time(string text, int hour, int minute)
    {
        Assert.True(BillText.TryParseTime(text, out var time));
        Assert.Equal(new TimeOnly(hour, minute), time);
    }

    [Theory]
    [InlineData("")]
    [InlineData("25:00")]
    [InlineData("13 pm")]
    [InlineData("soon")]
    public void Reject_bad_times(string text) => Assert.False(BillText.TryParseTime(text, out _));

    [Fact]
    public void Notify_setting_in_words()
    {
        var nine = new TimeOnly(9, 0);
        Assert.Equal("Notify me 3 days before at 9:00 AM (default time)", BillText.NotifySetting(3, null, nine));
        Assert.Equal("Notify me 1 day before at 7:15 AM", BillText.NotifySetting(1, new TimeOnly(7, 15), nine));
        Assert.Equal("Notify me on the due date at 6:30 PM", BillText.NotifySetting(0, new TimeOnly(18, 30), nine));
    }

    [Theory]
    [InlineData(-3, "Overdue by 3 days")]
    [InlineData(-1, "Overdue by 1 day")]
    [InlineData(0, "Due today")]
    [InlineData(1, "Due tomorrow")]
    [InlineData(5, "Due in 5 days")]
    public void Due_text(int days, string expected)
    {
        var today = D(2026, 12, 1);
        Assert.Equal(expected, BillText.DueText(today.AddDays(days), today));
    }
}
