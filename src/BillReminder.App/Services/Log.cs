namespace BillReminder.App.Services;

/// <summary>A tiny append-only log (log.txt next to the data file) for diagnosing problems.</summary>
internal static class Log
{
    private const long MaxBytes = 512 * 1024;
    private static readonly object Gate = new();
    private static string? _path;

    public static void Initialize(string directory) => _path = Path.Combine(directory, "log.txt");

    public static void Info(string message) => Write("INFO ", message, null);

    public static void Error(string message, Exception? ex) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        if (_path is null) return;
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var info = new FileInfo(_path);
                if (info.Exists && info.Length > MaxBytes)
                {
                    File.Copy(_path, _path + ".old", overwrite: true);
                    File.Delete(_path);
                }

                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level} {message}";
                if (ex is not null) line += Environment.NewLine + ex;
                File.AppendAllText(_path, line + Environment.NewLine);
            }
        }
        catch
        {
            // Logging must never take the app down.
        }
    }
}
