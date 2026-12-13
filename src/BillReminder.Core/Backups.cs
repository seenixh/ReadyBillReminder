using System.Text.Json;

namespace BillReminder.Core;

/// <summary>Decides when the automatic daily backup should run.</summary>
public static class BackupSchedule
{
    /// <summary>After a failed attempt, wait this long before trying again (the folder may be on a drive that's unplugged).</summary>
    public static readonly TimeSpan RetryAfterFailure = TimeSpan.FromHours(1);

    /// <summary>The most recent scheduled backup time at or before <paramref name="now"/>.</summary>
    public static DateTime LastScheduledMoment(TimeOnly time, DateTime now)
    {
        var today = DateOnly.FromDateTime(now).ToDateTime(time);
        return today <= now ? today : today.AddDays(-1);
    }

    /// <summary>The next scheduled backup time after <paramref name="now"/>.</summary>
    public static DateTime NextScheduledMoment(TimeOnly time, DateTime now) => LastScheduledMoment(time, now).AddDays(1);

    /// <summary>
    /// True when a backup should be made now: backups are on, a folder is chosen, and no backup has been saved since
    /// the latest scheduled time. A backup missed while the PC was off or asleep therefore runs as soon as it's back.
    /// After a failure it waits <see cref="RetryAfterFailure"/> before trying again.
    /// </summary>
    public static bool IsDue(AppSettings settings, DateTime now)
    {
        if (!settings.ScheduledBackupEnabled || string.IsNullOrWhiteSpace(settings.BackupFolder)) return false;
        if (settings.LastBackupAt is { } last && last <= now && last >= LastScheduledMoment(settings.BackupTime, now)) return false;
        if (settings.LastBackupError is not null && settings.LastBackupAttemptAt is { } attempt
            && attempt <= now && now - attempt < RetryAfterFailure)
        {
            return false;
        }
        return true;
    }
}

/// <summary>
/// Export, backup and restore files. They use the same JSON as bills.json, so an export, an automatic backup,
/// the app's own daily copies and bills.json itself can all be restored.
/// </summary>
public static class DataFiles
{
    public const string BackupPrefix = "ReadyBillReminder-backup-";

    public static string BackupFileName(DateTime at) => $"{BackupPrefix}{at:yyyy-MM-dd-HHmm}.json";

    public static string ExportFileName(DateOnly date) => $"Ready Bill Reminder export {date:yyyy-MM-dd}.json";

    public static byte[] Serialize(AppData data) => JsonSerializer.SerializeToUtf8Bytes(data, JsonDataStore.JsonOptions);

    /// <summary>Writes everything to a file.</summary>
    public static void Write(AppData data, string path) => WriteBytes(Serialize(data), path);

    /// <summary>
    /// Writes to a temporary file in the same folder first and then moves it into place, so a failure (a full or
    /// unplugged drive) never leaves a half-written file behind, or damages an older copy with the same name.
    /// </summary>
    public static void WriteBytes(byte[] bytes, string path)
    {
        path = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(path) ?? throw new ArgumentException("That isn't a valid file location.");
        var temp = Path.Combine(folder, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// Reads an export, a backup or a bills.json file. Throws <see cref="InvalidDataException"/> (with a message meant
    /// for the user) if it isn't one; file-system problems throw the usual <see cref="IOException"/>s.
    /// </summary>
    public static AppData Read(string path)
    {
        var bytes = JsonDataStore.WithoutBom(File.ReadAllBytes(path));
        AppData? data;
        try
        {
            using (var document = JsonDocument.Parse(bytes, new JsonDocumentOptions
                   {
                       CommentHandling = JsonCommentHandling.Skip,
                       AllowTrailingCommas = true,
                   }))
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty(nameof(AppData.Bills), out var bills) || bills.ValueKind != JsonValueKind.Array)
                {
                    throw new InvalidDataException("This file isn't a Ready Bill Reminder export or backup.");
                }
            }

            data = JsonSerializer.Deserialize<AppData>(bytes.Span, JsonDataStore.JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException or FormatException)
        {
            throw new InvalidDataException("This file isn't a Ready Bill Reminder export or backup, or it's damaged.", ex);
        }

        if (data is null) throw new InvalidDataException("This file isn't a Ready Bill Reminder export or backup.");
        if (data.Version > AppData.CurrentVersion)
            throw new InvalidDataException("This file was saved by a newer version of Ready Bill Reminder. Update the app, then restore it.");

        data.Normalize();
        return data;
    }

    /// <summary>
    /// Saves a dated backup into <paramref name="folder"/> and then removes the oldest of the app's own backup files
    /// beyond <paramref name="keep"/>. Other files in the folder are never touched. Returns the new file's path.
    /// </summary>
    public static string WriteBackup(byte[] bytes, string folder, DateTime now, int keep)
    {
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException($"The backup folder can't be found: {folder}. If it's on a drive that's unplugged, plug it back in.");

        var path = Path.Combine(folder, BackupFileName(now));
        WriteBytes(bytes, path);
        RemoveOldBackups(folder, keep);
        return path;
    }

    /// <summary>The app's own backup files in a folder, newest first.</summary>
    public static List<string> BackupsIn(string folder) =>
        Directory.GetFiles(folder, BackupPrefix + "*.json")
            .Where(f => Path.GetFileName(f).StartsWith(BackupPrefix, StringComparison.OrdinalIgnoreCase)
                        && Path.GetExtension(f).Equals(".json", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static void RemoveOldBackups(string folder, int keep)
    {
        foreach (var file in BackupsIn(folder).Skip(Math.Max(1, keep)))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // An old backup that can't be removed right now is harmless.
            }
        }
    }

    /// <summary>Checks that a file can be created in the folder. Returns the problem, or null if it's fine.</summary>
    public static string? CheckFolderWritable(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return "the folder can't be found";
            var probe = Path.Combine(folder, $".ready-bill-reminder-check-{Guid.NewGuid():N}.tmp");
            File.WriteAllBytes(probe, [1]);
            File.Delete(probe);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return ex.Message;
        }
    }
}
