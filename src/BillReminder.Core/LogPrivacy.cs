using System.Text.RegularExpressions;

namespace BillReminder.Core;

/// <summary>
/// Keeps personal details out of the log. Every line is masked as it's written, and again when the logs are saved.
/// Masked: the user's, this PC's and account names, email and IP addresses, account IDs and coordinates. A path keeps
/// only its drive and file type (C:\Users\Anna\Taxes\2025.pdf → C:\…\*), except the app's own files in its own folders
/// (&lt;data folder&gt;\bills.json), which a problem report needs. Bill names and amounts are never logged at all.
/// </summary>
public sealed partial class LogPrivacy
{
    public const string UserMark = "<user>", PcMark = "<pc>", NameMark = "<name>", AccountMark = "<account>", EmailMark = "<email>",
        IpMark = "<ip>", LocationMark = "<location>", ShareMark = "<share>", BillMark = "<bill>";

    /// <summary>What a line becomes when it can't be checked: never the line as it is.</summary>
    public const string LeftOut = "(a line that couldn't be checked for personal details was left out)";

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const int TimeoutMs = 1000;
    private const int MaxLineLength = 8000;

    /// <summary>Words too common to mask as a name: a user called "Bill" mustn't turn the app into "Ready &lt;user&gt; Reminder".</summary>
    private static readonly HashSet<string> CommonWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "user", "users", "admin", "administrator", "owner", "guest", "default", "public", "home", "pc", "desktop", "laptop", "system",
        "windows", "microsoft", "app", "the", "and", "info", "warn", "error", "file", "files", "ready", "bill", "bills", "reminder",
        "billreminder", "readybillreminder", "backup", "update", "data", "log", "logs", "folder", "workgroup", "local", "none", "in", "at", "on", "to", "of",
    };

    /// <summary>File types that say nothing about the user, so a masked path keeps them.</summary>
    private static readonly HashSet<string> KnownTypes = new(StringComparer.OrdinalIgnoreCase)
        { "json", "bak", "tmp", "txt", "old", "log", "exe", "dll", "dat", "lnk", "cs", "xaml", "wav", "png", "ico", "zip" };

    /// <summary>The app's own files, as it names them.</summary>
    private const string OwnFiles =
        @"(?:(?:backups\\)?bills(?:-\d{4}-\d\d-\d\d|\.(?:unreadable|before-restore)-[\d-]+)?\.json(?:\.bak|\.tmp)?|backups|log\.txt(?:\.old|\.tmp)?" +
        @"|\.write-check-\d+\.tmp|ReadyBillReminder(?:-Setup)?(?:-\d[\d.]*)?\.(?:exe|log|dll)(?:\.old)?|unins\d+\.(?:exe|dat))";

    private readonly List<(Regex Pattern, string Mark)> _folders = [];
    private readonly List<(Regex Pattern, string Mark)> _names = [];

    /// <param name="names">Names to mask as whole words, each with its mark.</param>
    /// <param name="folders">The app's own folders, each with the mark to show for it, such as "&lt;data folder&gt;".</param>
    public LogPrivacy(IEnumerable<(string? Name, string Mark)> names, IEnumerable<(string? Path, string Mark)> folders)
    {
        foreach (var (path, mark) in folders.OrderByDescending(f => f.Path?.Length ?? 0))
        {
            var folder = path?.Trim().TrimEnd('\\', '/');
            if (folder is null || folder.Length < 4) continue; // not the whole of a drive
            _folders.Add((new Regex($@"(?<![\w\\/:]){Regex.Escape(folder)}(?:\\(?<file>{OwnFiles})(?![\w\\/.-]*[\w\\/-])|\\?(?=['"",;)]|\.?$))",
                                    Options, TimeSpan.FromMilliseconds(TimeoutMs)), mark));
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, mark) in names.OrderByDescending(n => n.Name?.Length ?? 0))
        {
            var word = name?.Trim();
            if (word is null || word.Length < 2 || CommonWords.Contains(word) || !seen.Add(word)) continue;
            _names.Add((new Regex($@"(?<!\w){Regex.Escape(word)}(?!\w)", Options, TimeSpan.FromMilliseconds(TimeoutMs)), mark));
        }
    }

    /// <summary>The text with the personal details in it masked, line by line. Masking it again changes nothing.</summary>
    public string Mask(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (!text.AsSpan().ContainsAny('\r', '\n')) return MaskLine(text);
        return string.Join(Environment.NewLine, text.ReplaceLineEndings("\n").Split('\n').Select(MaskLine));
    }

    private string MaskLine(string line)
    {
        if (line.Length == 0) return line;
        if (line.Length > MaxLineLength) line = line[..MaxLineLength] + " (cut)";
        try
        {
            // Versions before 1.8.0 logged which bills a reminder was for.
            if (OldReminderLine().Match(line) is { Success: true } old)
                line = old.Groups["start"].Value + OldReminderBill().Replace(old.Groups["bills"].Value, $"{BillMark} (${{due}})${{next}}");

            foreach (var (pattern, mark) in _folders)
                line = pattern.Replace(line, m => mark + (m.Groups["file"] is { Success: true } file ? @"\" + file.Value : ""));
            line = QuotedPath().Replace(line, m => m.Groups["q"].Value + HidePath(m.Groups["p"].Value) + m.Groups["q"].Value);
            line = BarePath().Replace(line, m => HidePath(m.Value) + (m.Value.EndsWith(' ') ? " " : ""));
            line = QuotedFileName().Replace(line, m => $"{m.Groups["q"].Value}*{KeptType(m.Groups["n"].Value)}{m.Groups["q"].Value}");
            line = AccountId().Replace(line, AccountMark);
            line = Email().Replace(line, EmailMark);
            line = Coordinates().Replace(line, LocationMark);
            line = Ipv4().Replace(line, IpMark);
            line = Ipv6().Replace(line, IpMark);
            foreach (var (pattern, mark) in _names) line = pattern.Replace(line, mark);
            return line;
        }
        catch (Exception)
        {
            return LeftOut;
        }
    }

    /// <summary>C:\Users\Anna\Taxes\2025.txt → C:\…\*.txt</summary>
    private static string HidePath(string path)
    {
        var clean = path.Trim();
        if (MaskedPath().IsMatch(clean)) return clean;
        if (clean.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) clean = clean[5..].TrimStart('/');
        if (clean.StartsWith(@"\\?\", StringComparison.Ordinal)) clean = clean[4..];
        bool drive = clean.Length >= 2 && clean[1] == ':';
        if (drive && clean.Length <= 3) return char.ToUpperInvariant(clean[0]) + @":\";
        var root = drive ? char.ToUpperInvariant(clean[0]) + ":" : @"\\" + ShareMark;
        return root + @"\…" + (KeptType(clean) is { Length: > 0 } type ? @"\*" + type : "");
    }

    private static string KeptType(string file)
    {
        var type = FileType().Match(file);
        return type.Success && KnownTypes.Contains(type.Groups[1].Value) ? "." + type.Groups[1].Value.ToLowerInvariant() : "";
    }

    [GeneratedRegex(@"^(?<start>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d INFO  Reminder shown: )(?<bills>.*)$", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex OldReminderLine();

    [GeneratedRegex(@"(?<name>.+?) \((?<due>due \d{4}-\d\d-\d\d, \w+)\)(?<next>, |$)", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex OldReminderBill();

    // A path in quotes, up to the last quote on the line: names may hold apostrophes themselves ('C:\Bob's files\a.txt').
    [GeneratedRegex("""(?<q>['"])(?<p>(?:file:/+)?(?:\\\\\?\\)?(?:[A-Z]:[\\/]|\\\\)[^\r\n]*)\k<q>""", Options, TimeoutMs)]
    private static partial Regex QuotedPath();

    // A path without quotes, up to a character no path can hold, or the next path.
    [GeneratedRegex("""(?<![A-Z])(?:file:/+)?(?:\\\\\?\\)?(?:[A-Z]:[\\/]|\\\\(?=[^\\\s<]))(?:(?!(?<![A-Z])[A-Z]:[\\/])[^\r\n"<>|*?:])*""", Options, TimeoutMs)]
    private static partial Regex BarePath();

    // What HidePath makes, or its start (up to the *).
    [GeneratedRegex(@"^(?:[A-Z]:|\\\\<share>)\\…(?:\\(?:\*(?:\.[a-z0-9]{1,5})?)?)?$", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex MaskedPath();

    // A file name alone in quotes ('Holiday.mp4'), but not a type name ('System.String') or one of the app's own files.
    [GeneratedRegex("""(?<!\w)(?<q>['"])(?!(?:System|Microsoft|Windows|MS|BillReminder|ReadyBillReminder|PresentationFramework|PresentationCore|WindowsBase|bills)[.-])(?<n>[^"\r\n…<>:/\\|?*]*\.[A-Z0-9]{1,5})\k<q>""", Options, TimeoutMs)]
    private static partial Regex QuotedFileName();

    [GeneratedRegex(@"[^\\/]\.([A-Za-z0-9]{1,5})\W*$", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex FileType();

    [GeneratedRegex(@"[A-Z0-9._%+-]+@[A-Z0-9-]+(?:\.[A-Z0-9-]+)*\.[A-Z]{2,}", Options, TimeoutMs)]
    private static partial Regex Email();

    [GeneratedRegex(@"\bS-1-(?:5-21|12-1)-[\d-]+", Options, TimeoutMs)]
    private static partial Regex AccountId();

    [GeneratedRegex(@"(?<![\w.])-?\d{1,3}\.\d{3,}\s*,\s*-?\d{1,3}\.\d{3,}(?![\w.])", Options, TimeoutMs)]
    private static partial Regex Coordinates();

    // Not a version number (version 1.8.0.0, Version=10.0.0.0) and not this PC itself (127.x.x.x).
    [GeneratedRegex(@"(?<![\w.=-])(?<!version\s*)(?!127\.)(?:(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)\.){3}(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(?!\w|\.\d)", Options, TimeoutMs)]
    private static partial Regex Ipv4();

    // Eight groups, or "::" somewhere, so a time (10:53:00) isn't one; not this PC itself (::1).
    [GeneratedRegex(@"(?<![\w:.])(?!::1(?![\w:]))(?:(?:[0-9A-F]{1,4}:){7}[0-9A-F]{1,4}|(?:[0-9A-F]{1,4}:){0,6}[0-9A-F]{0,4}::(?:[0-9A-F]{1,4}:){0,6}[0-9A-F]{1,4})(?:%\w+)?(?![\w:]|\.\d)", Options, TimeoutMs)]
    private static partial Regex Ipv6();
}
