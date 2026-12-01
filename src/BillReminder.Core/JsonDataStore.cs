using System.Text.Json;
using System.Text.Json.Serialization;

namespace BillReminder.Core;

public interface IDataStore
{
    LoadResult Load();
    void Save(AppData data);
}

/// <param name="Data">The loaded data (empty on first run).</param>
/// <param name="Warning">Set when the main file was unreadable and data was recovered (or couldn't be).</param>
/// <param name="Recovered">True when the data came from a backup and should be re-saved.</param>
public sealed record LoadResult(AppData Data, string? Warning, bool Recovered);

/// <summary>
/// Stores everything in one JSON file, written so a crash or power cut can never leave it half-written:
/// the new file is written and flushed to disk first, then swapped in atomically, keeping the previous
/// version as a .bak. A dated copy is also kept for each of the last 30 days the data changed.
/// </summary>
public sealed class JsonDataStore : IDataStore
{
    public const string FileName = "bills.json";
    private const int DailyBackupsToKeep = 30;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public JsonDataStore(string directory)
    {
        DirectoryPath = directory;
    }

    public string DirectoryPath { get; }
    public string DataPath => Path.Combine(DirectoryPath, FileName);
    private string BackupPath => DataPath + ".bak";
    private string TempPath => DataPath + ".tmp";
    private string DailyBackupDirectory => Path.Combine(DirectoryPath, "backups");

    public LoadResult Load()
    {
        Directory.CreateDirectory(DirectoryPath);

        if (TryRead(DataPath, out var data)) return new LoadResult(data, null, false);

        bool mainExists = File.Exists(DataPath);
        string? corruptCopy = null;
        if (mainExists)
        {
            corruptCopy = Path.Combine(DirectoryPath, $"bills.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            try { File.Copy(DataPath, corruptCopy, overwrite: true); } catch (IOException) { corruptCopy = null; }
        }

        foreach (var candidate in BackupCandidates())
        {
            if (!TryRead(candidate, out data)) continue;

            var why = mainExists ? "couldn't be read" : "was missing";
            return new LoadResult(
                data,
                $"Your bill file {why}, so it was restored from the backup \"{Path.GetFileName(candidate)}\". " +
                "Please check that your bills look right." +
                (corruptCopy is null ? "" : $"\n\nThe unreadable file was kept as \"{Path.GetFileName(corruptCopy)}\"."),
                true);
        }

        if (mainExists)
        {
            return new LoadResult(
                new AppData(),
                "Your bill file couldn't be read and no backup was available, so the app is starting empty." +
                (corruptCopy is null ? "" : $"\n\nThe unreadable file was kept as \"{Path.GetFileName(corruptCopy)}\"."),
                false);
        }

        return new LoadResult(new AppData(), null, false); // first run
    }

    public void Save(AppData data)
    {
        Directory.CreateDirectory(DirectoryPath);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, JsonOptions);

        Retry(() =>
        {
            using (var stream = new FileStream(TempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(DataPath))
            {
                try
                {
                    // Atomic swap on NTFS; the old file becomes the .bak.
                    File.Replace(TempPath, DataPath, BackupPath, ignoreMetadataErrors: true);
                }
                catch (PlatformNotSupportedException)
                {
                    File.Copy(DataPath, BackupPath, overwrite: true);
                    File.Move(TempPath, DataPath, overwrite: true);
                }
            }
            else
            {
                File.Move(TempPath, DataPath);
            }
        });

        try
        {
            WriteDailyBackup(bytes);
        }
        catch (IOException)
        {
            // A missed daily backup must never block saving the real data.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private IEnumerable<string> BackupCandidates()
    {
        if (File.Exists(BackupPath)) yield return BackupPath;
        if (!Directory.Exists(DailyBackupDirectory)) yield break;
        foreach (var file in Directory.GetFiles(DailyBackupDirectory, "bills-*.json").OrderByDescending(f => f, StringComparer.Ordinal))
            yield return file;
    }

    private void WriteDailyBackup(byte[] bytes)
    {
        Directory.CreateDirectory(DailyBackupDirectory);
        var path = Path.Combine(DailyBackupDirectory, $"bills-{DateTime.Now:yyyy-MM-dd}.json");
        File.WriteAllBytes(path, bytes);

        var old = Directory.GetFiles(DailyBackupDirectory, "bills-*.json")
            .OrderByDescending(f => f, StringComparer.Ordinal)
            .Skip(DailyBackupsToKeep);
        foreach (var file in old) File.Delete(file);
    }

    private static bool TryRead(string path, out AppData data)
    {
        data = null!;
        try
        {
            if (!File.Exists(path)) return false;
            var bytes = File.ReadAllBytes(path);
            var parsed = JsonSerializer.Deserialize<AppData>(bytes, JsonOptions);
            if (parsed is null) return false;
            parsed.Normalize();
            data = parsed;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Antivirus and indexers can briefly lock files; try a few times before giving up.</summary>
    private static void Retry(Action action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(60 * attempt);
            }
            catch (UnauthorizedAccessException) when (attempt < 5)
            {
                Thread.Sleep(60 * attempt);
            }
        }
    }
}
