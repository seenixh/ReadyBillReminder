using System.Globalization;
using System.Text;

namespace BillReminder.Core;

public enum LogLevel
{
    Info,
    Warn,
    Error,
}

/// <summary>
/// The app's log: a text file that starts over (keeping the previous one as .old) when it gets big. Every line is
/// masked for personal details before it's written. Nothing here ever throws because of the log file itself, so
/// logging can't take the app down; only <see cref="Save"/> does, when the chosen file can't be written.
/// </summary>
public sealed class LogFile
{
    /// <summary>The first line of a log whose lines were all masked as they were written.</summary>
    public const string Header = "Ready Bill Reminder log. Personal details are masked.";

    /// <summary>Starts the line written at each start, and the ones written when the app closes normally.</summary>
    public const string StartedText = "Started: ", ExitingText = "Exiting", ClosedByWindowsText = "Closed by Windows";

    /// <summary>What versions before 1.9.0 wrote for <see cref="StartedText"/> and <see cref="ClosedByWindowsText"/>.</summary>
    private const string OldStartedText = "Started with ", OldClosedByWindowsText = "Windows session ending";

    private static readonly string[] ClosedTexts = [ExitingText, ClosedByWindowsText, OldClosedByWindowsText];
    private static readonly string[] StartTexts = [StartedText, OldStartedText];

    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly TimeSpan RepeatWindow = TimeSpan.FromMinutes(1);

    private readonly object _gate = new();
    private readonly LogPrivacy _privacy;
    private readonly long _maxBytes;
    private readonly Func<DateTime> _now;

    private string? _lastText;
    private DateTime _lastAt;
    private int _repeats;

    public LogFile(string path, LogPrivacy privacy, long maxBytes = 512 * 1024, Func<DateTime>? now = null)
    {
        FilePath = path;
        _privacy = privacy;
        _maxBytes = maxBytes;
        _now = now ?? (() => DateTime.Now);
    }

    public string FilePath { get; }
    public string OldPath => FilePath + ".old";

    /// <summary>Adds a line, with an exception's details under it. An exception's own text is masked too.</summary>
    public void Write(LogLevel level, string message, Exception? ex = null)
    {
        try
        {
            var text = _privacy.Mask(ex is null ? message : $"{message}{Environment.NewLine}[0x{ex.HResult:X8}] {ex}");
            lock (_gate)
            {
                var now = _now();
                // The same problem over and over (say, on every tick of a timer) is counted instead of filling the log.
                if (level != LogLevel.Info && text == _lastText && now - _lastAt < RepeatWindow && now >= _lastAt)
                {
                    _repeats++;
                    return;
                }
                WriteRepeats();
                _lastText = level == LogLevel.Info ? null : text;
                _lastAt = now;
                Append(Line(now, level, text));
            }
        }
        catch (Exception)
        {
            // Logging must never take the app down.
        }
    }

    /// <summary>
    /// Whether the last run was closed normally: true, false (it crashed, was ended, or the PC lost power), or null when
    /// the log doesn't say. Ask before writing this run's start line.
    /// </summary>
    public bool? LastRunClosedNormally()
    {
        foreach (var path in new[] { FilePath, OldPath })
        {
            foreach (var line in Lines(Read(path)).Reverse())
            {
                if (Message(line) is not { } message) continue;
                if (ClosedTexts.Any(t => message.StartsWith(t, StringComparison.Ordinal))) return true;
                if (StartTexts.Any(t => message.StartsWith(t, StringComparison.Ordinal))) return false;
            }
        }
        return null;
    }

    /// <summary>When the newest line was written, or null when there's none.</summary>
    public DateTime? NewestLineAt()
    {
        foreach (var path in new[] { FilePath, OldPath })
        {
            foreach (var line in Lines(Read(path)).Reverse())
            {
                if (Message(line) is not null && DateTime.TryParseExact(line.AsSpan(0, 19), "yyyy-MM-dd HH:mm:ss",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) return at;
            }
        }
        return null;
    }

    /// <summary>
    /// The newest lines of the log, oldest first, to show in the app: the last <paramref name="count"/> lines, or only
    /// that many errors and warnings, each with the line under it that says which error it was.
    /// </summary>
    public IReadOnlyList<string> Recent(int count, bool problemsOnly = false)
    {
        var lines = Lines(ReadAllLogs());
        return Lines(_privacy.Mask(string.Join('\n', problemsOnly ? Problems(lines, count) : lines.TakeLast(count))));
    }

    /// <summary>Masks what versions before 1.8.0 left in the log, once: they wrote folders and bill names as they are.</summary>
    public void CleanOld()
    {
        lock (_gate)
        {
            foreach (var path in new[] { FilePath, OldPath })
            {
                try
                {
                    if (!File.Exists(path)) continue;
                    var text = ReadAll(path);
                    if (text.StartsWith(Header, StringComparison.Ordinal)) continue;
                    var temp = FilePath + ".tmp";
                    File.WriteAllText(temp, Header + Environment.NewLine + _privacy.Mask(text), Utf8);
                    File.Move(temp, path, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // In use: tried again at the next start (and it's masked when it's saved anyway).
                }
            }
        }
    }

    /// <summary>
    /// Saves everything a problem report needs as one text file: what this copy is, the newest problems, and the log,
    /// oldest first. All of it is masked again as a whole. Throws when the file can't be written.
    /// </summary>
    public void Save(string path, IEnumerable<string> about)
    {
        string log = ReadAllLogs();
        var problems = Problems(Lines(log), 30).ToList();
        var text = new StringBuilder();
        text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Ready Bill Reminder logs, saved {_now():yyyy-MM-dd HH:mm}"));
        text.AppendLine();
        text.AppendLine("Personal details are masked: marks such as <user>, <pc>, <email>, <ip> and <bill> stand in for them, and other");
        text.AppendLine(@"files and folders show only their drive and type, like C:\…\*.json. Bill names and amounts are never in here.");
        text.AppendLine();
        text.AppendLine("== This copy ==");
        foreach (var line in about) text.AppendLine(line);
        text.AppendLine();
        text.AppendLine("== Newest problems (details are in the log below) ==");
        if (problems.Count == 0) text.AppendLine("(none)");
        foreach (var line in problems) text.AppendLine(line);
        text.AppendLine();
        text.AppendLine("== Log, oldest first ==");
        text.AppendLine(log.Length == 0 ? "(empty)" : log.TrimEnd());

        File.WriteAllText(path, _privacy.Mask(text.ToString()), Utf8);
    }

    /// <summary>The previous log and this one, oldest line first, without their headers.</summary>
    private string ReadAllLogs()
    {
        lock (_gate)
        {
            try { WriteRepeats(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return string.Join(Environment.NewLine, new[] { Read(OldPath), Read(FilePath) }.SelectMany(Lines).Where(l => l != Header));
        }
    }

    /// <summary>The newest errors and warnings, oldest first, each with the line under it when that says which error it was.</summary>
    private static IEnumerable<string> Problems(string[] lines, int count) =>
        Enumerable.Range(0, lines.Length).Where(i => IsProblem(lines[i])).TakeLast(count)
            .SelectMany(i => i + 1 < lines.Length && lines[i + 1].StartsWith("[0x", StringComparison.Ordinal) ? new[] { lines[i], "    " + lines[i + 1] } : [lines[i]]);

    private void WriteRepeats()
    {
        if (_repeats == 0) return;
        int times = _repeats;
        _repeats = 0;
        Append(Line(_lastAt, LogLevel.Info, $"The problem above happened {times.ToString(CultureInfo.InvariantCulture)} more time{(times == 1 ? "" : "s")} within a minute"));
    }

    private void Append(string line)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var info = new FileInfo(FilePath);
        if (info.Exists && info.Length > _maxBytes)
        {
            File.Move(FilePath, OldPath, overwrite: true);
            info.Refresh();
        }
        var text = (info.Exists && info.Length > 0 ? "" : Header + Environment.NewLine) + line + Environment.NewLine;

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.AppendAllText(FilePath, text, Utf8);
                return;
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(20); // briefly in use: an antivirus scan, or another copy that's closing
            }
        }
    }

    private static string Line(DateTime at, LogLevel level, string text) =>
        string.Create(CultureInfo.InvariantCulture, $"{at:yyyy-MM-dd HH:mm:ss} {level.ToString().ToUpperInvariant(),-5} {text}");

    /// <summary>The message of a line that starts with a time and a level ("2026-12-26 09:00:00 INFO  Exiting"), or null.</summary>
    private static string? Message(string line) =>
        line.Length > 26 && line[4] == '-' && line[13] == ':' && line[19] == ' ' && line[25] == ' ' ? line[26..] : null;

    private static bool IsProblem(string line) =>
        Message(line) is not null && line.AsSpan(20, 5) is var level && (level.SequenceEqual("WARN ") || level.SequenceEqual("ERROR"));

    private static string[] Lines(string text) =>
        text.Length == 0 ? [] : text.TrimEnd('\r', '\n').ReplaceLineEndings("\n").Split('\n');

    private static string Read(string path)
    {
        try
        {
            return File.Exists(path) ? ReadAll(path) : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private static string ReadAll(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Utf8);
        return reader.ReadToEnd();
    }
}
