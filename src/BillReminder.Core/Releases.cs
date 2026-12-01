using System.Text.Json;
using System.Text.RegularExpressions;

namespace BillReminder.Core;

public sealed record ReleaseAsset(string Name, string DownloadUrl, long Size);

/// <summary>A published release, as read from the GitHub "latest release" API.</summary>
public sealed record ReleaseInfo(
    Version Version,
    string Tag,
    string Title,
    string Notes,
    string PageUrl,
    ReleaseAsset? Installer,
    ReleaseAsset? Checksum);

/// <summary>Reads GitHub release data and compares versions. Pure functions, so they can be tested.</summary>
public static partial class Releases
{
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
                assets.Add(new ReleaseAsset(name, url, size));
            }
        }

        var installer = assets.FirstOrDefault(a =>
            a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && a.Name.Contains("setup", StringComparison.OrdinalIgnoreCase));
        var checksum = installer is null ? null : assets.FirstOrDefault(a =>
            a.Name.Equals(installer.Name + ".sha256", StringComparison.OrdinalIgnoreCase));

        return new ReleaseInfo(version, tag, Str(root, "name"), Str(root, "body"), Str(root, "html_url"), installer, checksum);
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

    /// <summary>Finds the SHA-256 hash in a checksum file ("abc123…  file.exe" or just the hash).</summary>
    public static string? ParseSha256(string text)
    {
        var match = Sha256Pattern().Match(text ?? "");
        return match.Success ? match.Value.ToLowerInvariant() : null;
    }

    [GeneratedRegex(@"\b[0-9a-fA-F]{64}\b")]
    private static partial Regex Sha256Pattern();

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
