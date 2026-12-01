using BillReminder.Core;

namespace BillReminder.Core.Tests;

internal sealed class FakeClock(DateTime now) : IClock
{
    public DateTime Now { get; set; } = now;
}

internal sealed class MemoryStore : IDataStore
{
    public int SaveCount { get; private set; }
    public string? LastJson { get; private set; }

    public LoadResult Load() => new(new AppData(), null, false);

    public void Save(AppData data)
    {
        SaveCount++;
        LastJson = System.Text.Json.JsonSerializer.Serialize(data, JsonDataStore.JsonOptions);
    }
}

internal static class Make
{
    public static DateOnly D(int y, int m, int d) => new(y, m, d);

    public static DateTime T(int y, int m, int d, int h = 0, int min = 0, int s = 0) => new(y, m, d, h, min, s);

    public static (BillService Service, FakeClock Clock, MemoryStore Store) Service(DateTime now, AppSettings? settings = null)
    {
        var clock = new FakeClock(now);
        var store = new MemoryStore();
        var data = new AppData { Settings = settings ?? new AppSettings() };
        return (new BillService(store, clock, data), clock, store);
    }

    public static BillInput Input(string name, DateOnly due, RecurrenceKind kind = RecurrenceKind.Monthly,
        int remindDays = 3, TimeOnly? remindTime = null, decimal? amount = null) => new()
    {
        Name = name,
        DueDate = due,
        Recurrence = Recurrence.Of(kind),
        RemindDaysBefore = remindDays,
        RemindTime = remindTime,
        Amount = amount,
    };
}
