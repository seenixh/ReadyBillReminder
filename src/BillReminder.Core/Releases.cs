using System.Text.Json;
using System.Text.RegularExpressions;

namespace BillReminder.Core;

/// <summary>A file attached to a release: its name, where it is, its size and GitHub's SHA-256 of it (when GitHub gives one).</summary>
public sealed record ReleaseAsset(string Name, string DownloadUrl, long Size, string? Sha256 = null);

/// <summary>A published release, as read from the GitHub "latest release" API.</summary>
public sealed record ReleaseInfo(
    Version Version,
    string Tag,
    string Title,
    string Notes,
    string PageUrl,
    ReleaseAsset? Installer,
    ReleaseAsset? Checksum,
    ReleaseAsset? Program = null)
{
    /// <summary>"1.7.0".</summary>
    public string VersionText => Releases.Text(Version);
}

/// <summary>Reads GitHub release data and compares versions. Pure functions, so they can be tested.</summary>
public static partial class Releases
{
    /// <summary>The program on its own in a release: what a stand-alone copy updates with.</summary>
    public const string ProgramName = "ReadyBillReminder.exe";

    /// <summary>
    /// Parses the JSON from GET /repos/{owner}/{repo}/releases/latest. Returns null for drafts, pre-releases,
    /// or a tag that isn't a version number.
    /// </summary>
    public static ReleaseInfo? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (Bool(root, "draft") || Bool(root, "prerelease")) return null;

        var tag = Str(root, "tag_name");
        var version = ParseVersion(tag);
        if (version is null) return null;

        var assets = new List<ReleaseAsset>();
        if (root.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in list.EnumerateArray())
            {
                var name = Str(a, "name");
                var url = Str(a, "browser_download_url");
                if (name.Length == 0 || url.Length == 0) continue;
                long size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
                assets.Add(new ReleaseAsset(name, url, size, ParseDigest(Str(a, "digest"))));
            }
        }

        // The installer's name has stayed "ReadyBillReminder-Setup-<version>.exe", with a .sha256 file next to it, so
        // that earlier versions (which look for an .exe with "setup" in its name) can still update.
        var installer = assets.FirstOrDefault(a =>
            a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && a.Name.Contains("setup", StringComparison.OrdinalIgnoreCase));
        var checksum = installer is null ? null : assets.FirstOrDefault(a =>
            a.Name.Equals(installer.Name + ".sha256", StringComparison.OrdinalIgnoreCase));
        var program = assets.FirstOrDefault(a => a.Name.Equals(ProgramName, StringComparison.OrdinalIgnoreCase));

        return new ReleaseInfo(version, tag, Str(root, "name"), Str(root, "body"), Str(root, "html_url"), installer, checksum, program);
    }

    /// <summary>"v1.2.3" or "1.2" → 1.2.3 / 1.2.0. Null if it isn't a version.</summary>
    public static Version? ParseVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var text = tag.Trim().TrimStart('v', 'V');
        int dash = text.IndexOfAny(['-', '+']);
        if (dash >= 0) text = text[..dash];
        return Version.TryParse(text, out var v) ? Normalize(v) : null;
    }

    /// <summary>True if <paramref name="candidate"/> is a later release than <paramref name="current"/>.</summary>
    public static bool IsNewer(Version candidate, Version current) => Normalize(candidate) > Normalize(current);

    /// <summary>Major.Minor.Build with missing parts as 0 (ignores the 4th "revision" part).</summary>
    public static Version Normalize(Version v) => new(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));

    /// <summary>1.7.0.0 → "1.7.0".</summary>
    public static string Text(Version v) => Normalize(v).ToString(3);

    /// <summary>Finds the SHA-256 hash in a checksum file ("abc123…  file.exe" or just the hash).</summary>
    public static string? ParseSha256(string text)
    {
        var match = Sha256Pattern().Match(text ?? "");
        return match.Success ? match.Value.ToLowerInvariant() : null;
    }

    /// <summary>GitHub's "digest" of an asset ("sha256:abc123…") → the hash, or null when there's none.</summary>
    public static string? ParseDigest(string? digest) =>
        digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && digest.Length == 7 + 64
            ? ParseSha256(digest[7..])
            : null;

    /// <summary>
    /// Release notes (GitHub's Markdown) as plain text for a text box: headings without their #, list items with a
    /// bullet, links as their text, and no ** or ` marks.
    /// </summary>
    public static string PlainNotes(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "No notes came with this release.";
        var lines = markdown.Replace("\r\n", "\n").Split('\n').Select(line =>
        {
            string s = line.TrimEnd();
            string t = s.TrimStart();
            if (t.StartsWith('#')) s = t.TrimStart('#').Trim();
            else if (t.StartsWith("- ") || t.StartsWith("* ")) s = new string(' ', s.Length - t.Length) + "•  " + t[2..];
            s = s.Replace("**", "").Replace("__", "").Replace("`", "");
            return MarkdownLink().Replace(s, "$1");
        });
        return string.Join("\n", lines).Trim();
    }

    [GeneratedRegex(@"\b[0-9a-fA-F]{64}\b")]
    private static partial Regex Sha256Pattern();

    [GeneratedRegex(@"\[([^\]]+)\]\(([^)]+)\)")]
    private static partial Regex MarkdownLink();

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}

/// <summary>
/// What the app remembers about the updates it starts, so that the next start can tell whether one went in: the
/// installer starts the app again whether or not it did, and the version the app finds itself at says which.
/// A version that didn't go in is said once, and isn't tried again by itself for a day.
/// </summary>
public static class UpdateRecord
{
    /// <summary>How long a version that didn't go in waits before it's tried again by itself.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(20);

    public enum Outcome
    {
        /// <summary>No installer was started (or it was dealt with already).</summary>
        None,
        /// <summary>The installer is still at work; the next start looks again.</summary>
        StillInstalling,
        /// <summary>The version the installer was started for is in.</summary>
        Installed,
        /// <summary>It didn't go in: this version is still here.</summary>
        NotInstalled,
    }

    /// <summary>Notes the version an installer is being started for (its process ID follows, once it has started).</summary>
    public static void Starting(AppSettings s, Version wanted)
    {
        s.UpdateInstalling = Releases.Text(wanted);
        s.UpdateInstallerPid = 0;
    }

    /// <summary>
    /// At start: did the update an installer was started for go in? <paramref name="restarted"/> is true when the
    /// installer (or a swapped-in program) started this copy. <paramref name="toldBefore"/> says whether that version
    /// failed before (so it isn't said twice). Clears what's dealt with.
    /// </summary>
    public static Outcome AfterStart(AppSettings s, Version current, bool restarted, Func<int, bool> installerRunning,
                                     DateTime now, out Version? wanted, out bool toldBefore)
    {
        toldBefore = false;
        wanted = null;
        if (Releases.ParseVersion(s.UpdateFailed) is { } failed && failed <= current)
        {
            s.UpdateFailed = null; // it went in since
            s.UpdateFailedAt = null;
        }

        if (Releases.ParseVersion(s.UpdateInstalling) is not { } v) return Outcome.None;
        wanted = v;
        // Started some other way while the installer is still at work: the installer starts it again, or the next start looks.
        if (!restarted && installerRunning(s.UpdateInstallerPid)) return Outcome.StillInstalling;
        s.UpdateInstalling = null;
        s.UpdateInstallerPid = 0;
        if (current >= v) return Outcome.Installed;

        toldBefore = s.UpdateFailed == Releases.Text(v);
        Failed(s, v, now);
        return Outcome.NotInstalled;
    }

    /// <summary>Notes that <paramref name="v"/> didn't go in (so it waits a day before it's tried again by itself).</summary>
    public static void Failed(AppSettings s, Version v, DateTime now)
    {
        s.UpdateFailed = Releases.Text(v);
        s.UpdateFailedAt = now;
    }

    /// <summary>True for the version that didn't go in by itself less than a day ago: it isn't tried again by itself yet.</summary>
    public static bool RecentlyFailed(AppSettings s, Version v, DateTime now) =>
        s.UpdateFailed == Releases.Text(v) && s.UpdateFailedAt is { } t && now >= t && now - t < RetryAfter;

    /// <summary>True for the version the user chose to skip: no reminders about it, and it's never installed by itself.</summary>
    public static bool Skipped(AppSettings s, Version v) => s.SkipVersion == Releases.Text(v);
}
