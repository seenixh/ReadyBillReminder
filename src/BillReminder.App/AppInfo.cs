using System.Reflection;
using BillReminder.Core;

namespace BillReminder.App;

/// <summary>The app's name, version, and GitHub home (where releases and updates come from).</summary>
internal static class AppInfo
{
    public const string Name = "Ready Bill Reminder";
    public const string RepoOwner = "seenixh";
    public const string RepoName = "ReadyBillReminder";

    public static string RepoUrl => $"https://github.com/{RepoOwner}/{RepoName}";
    public static string ReleasesUrl => RepoUrl + "/releases";
    public static string IssuesUrl => RepoUrl + "/issues";
    public static string LatestReleaseApi => $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

    public static Version Version { get; } =
        Releases.Normalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0));

    public static string VersionText => $"{Version.Major}.{Version.Minor}.{Version.Build}";
}
