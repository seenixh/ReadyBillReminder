using System.Runtime.InteropServices;
using BillReminder.Core;
using Microsoft.Win32;

namespace BillReminder.App.Services;

/// <summary>
/// The app's log (log.txt next to the data file): errors and crashes with their details, warnings, and what the app was
/// doing. Lines are masked for personal details as they're written (see <see cref="LogPrivacy"/>); bill names and amounts
/// must not be logged at all.
/// </summary>
internal static class Log
{
    private static LogFile? _file;

    public static void Initialize(string dataDirectory)
    {
        var privacy = new LogPrivacy(
            [
                (Environment.UserName, LogPrivacy.UserMark),
                (Path.GetFileName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), LogPrivacy.UserMark),
                (Environment.MachineName, LogPrivacy.PcMark),
                (Environment.UserDomainName, LogPrivacy.PcMark),
                (AppInfo.RepoOwner, LogPrivacy.AccountMark),
                .. FullNames().Select(name => ((string?)name, LogPrivacy.NameMark)),
            ],
            [
                (dataDirectory, "<data folder>"),
                (Path.GetDirectoryName(Environment.ProcessPath), "<app folder>"),
                (Updates.Folder, "<update folder>"),
            ]);
        _file = new LogFile(Path.Combine(dataDirectory, "log.txt"), privacy);
    }

    /// <summary>The first lines of a run: whether the last one ended well, and the app's and Windows' versions.</summary>
    public static void Started(string how)
    {
        if (_file is null) return;
        bool? closedNormally = _file.LastRunClosedNormally();
        var newest = _file.NewestLineAt();
        _file.CleanOld();
        if (closedNormally == false)
        {
            var windowsStarted = SystemInfo.WindowsStartedAt;
            Warn("The last run didn't close normally: it crashed or was ended (say, in Task Manager)" +
                 (newest < windowsStarted ? $", or the PC lost power or was restarted without telling it (Windows started at {windowsStarted:yyyy-MM-dd HH:mm})" : ""));
        }
        Info($"{LogFile.StartedText}{AppInfo.Name} {AppInfo.VersionText} ({how}) on {SystemInfo.Windows}, {SystemInfo.DotNet}");
    }

    public static void Info(string message) => _file?.Write(LogLevel.Info, message);

    /// <summary>Something that went wrong without being the app's fault (no internet, a drive that's unplugged).</summary>
    public static void Warn(string message, Exception? ex = null) =>
        _file?.Write(LogLevel.Warn, ex is null ? message : $"{message}: {Describe(ex)}");

    public static void Error(string message, Exception? ex) => _file?.Write(LogLevel.Error, message, ex);

    /// <summary>The newest lines (or only errors and warnings), oldest first, to show in Settings.</summary>
    public static IReadOnlyList<string> Recent(int count, bool problemsOnly) => _file?.Recent(count, problemsOnly) ?? [];

    public static string? FilePath => _file?.FilePath;

    /// <summary>Saves the logs, and what a problem report needs, as one text file. Throws when it can't be written.</summary>
    public static void Save(string path, IEnumerable<string> about) => _file?.Save(path, about);

    /// <summary>What went wrong, in one line, down to its first cause.</summary>
    private static string Describe(Exception ex)
    {
        var causes = new List<string>();
        for (Exception? e = ex; e is not null && causes.Count < 5; e = e.InnerException)
            causes.Add($"{e.GetType().Name} 0x{e.HResult:X8}: {e.Message.ReplaceLineEndings(" ")}");
        return string.Join(" <- ", causes);
    }

    /// <summary>The user's full name, as Windows knows it, and each part of it ("Anna Smith", "Anna", "Smith").</summary>
    private static IEnumerable<string> FullNames()
    {
        var names = new List<string>();
        foreach (var (key, value) in new[]
                 {
                     (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI", "LastLoggedOnDisplayName"),
                     (@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "RegisteredOwner"),
                     (@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "RegisteredOrganization"),
                 })
        {
            try
            {
                using var opened = Registry.LocalMachine.OpenSubKey(key);
                if (opened?.GetValue(value) is string name && !string.IsNullOrWhiteSpace(name)) names.Add(name.Trim());
            }
            catch (Exception)
            {
                // Not readable: the other masks still apply.
            }
        }
        return names.Concat(names.SelectMany(n => n.Split([' ', '@'], StringSplitOptions.RemoveEmptyEntries)).Where(part => part.Length > 2));
    }
}

/// <summary>What a problem report needs to know about Windows.</summary>
internal static class SystemInfo
{
    public static string DotNet => ".NET " + Environment.Version;

    public static DateTime WindowsStartedAt => DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);

    /// <summary>For example "Windows 11 Pro 25H2 (build 26200.7171), 64-bit".</summary>
    public static string Windows { get; } = ReadWindows();

    private static string ReadWindows()
    {
        string bits = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "64-bit",
            Architecture.Arm64 => "ARM64",
            var other => other.ToString(),
        };
        int build = Environment.OSVersion.Version.Build;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            string product = key?.GetValue("ProductName") as string ?? "Windows";
            if (build >= 22000) product = product.Replace("Windows 10", "Windows 11", StringComparison.Ordinal); // it still says 10 there
            string release = key?.GetValue("DisplayVersion") is string { Length: > 0 } display ? " " + display : "";
            string revision = key?.GetValue("UBR") is int ubr ? "." + ubr : "";
            return $"{product}{release} (build {build}{revision}), {bits}";
        }
        catch (Exception)
        {
            return $"Windows (build {build}), {bits}";
        }
    }
}
