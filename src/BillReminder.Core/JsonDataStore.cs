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
/// <param name="Blocked">
/// Set when the bills can't be reached right now: the file is in use or access is denied, or the folder can't be
/// written. The app must not start with this result, because it would show no bills and could later save an empty
/// list over the real ones.
/// </param>
public sealed record LoadResult(AppData Data, string? Warning, bool Recovered, string? Blocked = null);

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

    /// <summary>
    /// The JSON in a file's bytes, without the UTF-8 byte-order mark some editors (and PowerShell 5.1) put first, which
    /// the JSON reader would otherwise refuse.
    /// </summary>
    internal static ReadOnlyMemory<byte> WithoutBom(byte[] bytes) =>
        bytes.AsMemory(bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0);

    private enum ReadOutcome
    {
        Ok,
        Missing,
        Corrupt,
        /// <summary>The file exists but couldn't be opened (in use, or access denied).</summary>
        Inaccessible,
    }

    private readonly int _accessAttempts;
    private readonly TimeSpan _retryDelay;

    /// <param name="accessAttempts">How many times to try a file that's in use before giving up (it's often briefly
    /// locked by antivirus, backup, or sync software, especially right after Windows starts).</param>
    public JsonDataStore(string directory, int accessAttempts = 8, TimeSpan? retryDelay = null)
    {
        DirectoryPath = directory;
        _accessAttempts = Math.Max(1, accessAttempts);
        _retryDelay = retryDelay ?? TimeSpan.FromMilliseconds(250);
    }

    public string DirectoryPath { get; }
    public string DataPath => Path.Combine(DirectoryPath, FileName);
    private string BackupPath => DataPath + ".bak";
    private string TempPath => DataPath + ".tmp";
    private string DailyBackupDirectory => Path.Combine(DirectoryPath, "backups");

    public LoadResult Load()
    {
        Directory.CreateDirectory(DirectoryPath);

        // Only trust what we read if we can also write here. A folder that can't be written (blocked by security
        // software, a sandbox, or permissions) can also hide the real bills, and starting "empty" there would be
        // wrong and risky.
        if (CheckWritable() is { } writeProblem)
            return new LoadResult(new AppData(), null, false, $"It can't save to its data folder ({writeProblem}).");

        var outcome = ReadWithRetry(DataPath, out var data, out var readProblem);
        if (outcome == ReadOutcome.Ok) return new LoadResult(data, null, false);
        if (outcome == ReadOutcome.Inaccessible)
            return new LoadResult(new AppData(), null, false, $"Your bills file is in use by another program or can't be opened ({readProblem}).");

        bool mainExists = outcome == ReadOutcome.Corrupt;
        string? corruptCopy = null;
        if (mainExists)
        {
            corruptCopy = Path.Combine(DirectoryPath, $"bills.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            try { File.Copy(DataPath, corruptCopy, overwrite: true); } catch (IOException) { corruptCopy = null; }
        }

        foreach (var candidate in BackupCandidates())
        {
            if (ReadWithRetry(candidate, out data, out _) != ReadOutcome.Ok) continue;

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

    /// <summary>Reads a data file, retrying while it's in use. Tells "can't open it" apart from "it's damaged".</summary>
    private ReadOutcome ReadWithRetry(string path, out AppData data, out string? problem)
    {
        data = null!;
        problem = null;
        for (int attempt = 1; ; attempt++)
        {
            if (!File.Exists(path)) return ReadOutcome.Missing;

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problem = ex.Message;
                if (attempt >= _accessAttempts) return ReadOutcome.Inaccessible;
                Thread.Sleep(_retryDelay);
                continue;
            }

            try
            {
                var parsed = JsonSerializer.Deserialize<AppData>(WithoutBom(bytes).Span, JsonOptions);
                if (parsed is null) return ReadOutcome.Corrupt;
                parsed.Normalize();
                data = parsed;
                return ReadOutcome.Ok;
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
            {
                problem = ex.Message;
                return ReadOutcome.Corrupt;
            }
        }
    }

    /// <summary>Writes and deletes a tiny file to prove the folder is writable. Returns the problem, or null if fine.</summary>
    private string? CheckWritable()
    {
        var probe = Path.Combine(DirectoryPath, $".write-check-{Environment.ProcessId}.tmp");
        string? problem = null;
        for (int attempt = 1; attempt <= _accessAttempts; attempt++)
        {
            try
            {
                File.WriteAllBytes(probe, [1]);
                File.Delete(probe);
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problem = ex.Message;
                if (attempt < _accessAttempts) Thread.Sleep(_retryDelay);
            }
        }
        return problem;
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
