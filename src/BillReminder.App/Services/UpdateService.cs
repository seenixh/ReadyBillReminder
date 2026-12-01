using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using BillReminder.Core;

namespace BillReminder.App.Services;

internal enum UpdateCheckOutcome
{
    UpToDate,
    UpdateAvailable,
    NoReleases,
    Failed,
}

internal sealed record UpdateCheckResult(UpdateCheckOutcome Outcome, ReleaseInfo? Release = null, string? Error = null);

/// <summary>
/// Checks GitHub Releases for a newer version, downloads its installer, verifies the SHA-256 checksum published
/// next to it, and runs it. The check is a plain anonymous request to the public GitHub API; nothing about the
/// user or their bills is sent.
/// </summary>
internal sealed class UpdateService
{
    private static readonly HttpClient Http = CreateClient();

    public ReleaseInfo? Available { get; private set; }

    /// <summary>Raised (on the calling thread) when a check finds a newer release.</summary>
    public event Action<ReleaseInfo>? UpdateAvailable;

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"ReadyBillReminder-Updater/{AppInfo.VersionText}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public async Task<UpdateCheckResult> CheckAsync()
    {
        try
        {
            using var response = await Http.GetAsync(AppInfo.LatestReleaseApi);
            if (response.StatusCode == HttpStatusCode.NotFound) return new(UpdateCheckOutcome.NoReleases);
            if (!response.IsSuccessStatusCode)
                return new(UpdateCheckOutcome.Failed, Error: $"GitHub answered {(int)response.StatusCode} {response.ReasonPhrase}.");

            var release = Releases.Parse(await response.Content.ReadAsStringAsync());
            if (release is null || !Releases.IsNewer(release.Version, AppInfo.Version))
                return new(UpdateCheckOutcome.UpToDate, release);

            Available = release;
            UpdateAvailable?.Invoke(release);
            return new(UpdateCheckOutcome.UpdateAvailable, release);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            Log.Error("Update check failed", ex);
            return new(UpdateCheckOutcome.Failed, Error: "Couldn't reach GitHub. Check your internet connection and try again.");
        }
    }

    /// <summary>Downloads the release's installer and verifies it. Returns the path of the verified file.</summary>
    public async Task<string> DownloadInstallerAsync(ReleaseInfo release, IProgress<double>? progress, CancellationToken cancel)
    {
        var asset = release.Installer ?? throw new InvalidOperationException("This release has no installer to download.");
        var folder = Path.Combine(Path.GetTempPath(), "ReadyBillReminder-Update");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Path.GetFileName(asset.Name));

        using (var response = await Http.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancel))
        {
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? asset.Size;
            await using var source = await response.Content.ReadAsStreamAsync(cancel);
            await using var target = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancel)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), cancel);
                done += read;
                if (total > 0) progress?.Report((double)done / total);
            }
        }

        if (asset.Size > 0 && new FileInfo(path).Length != asset.Size)
        {
            File.Delete(path);
            throw new InvalidOperationException("The download was incomplete. Please try again.");
        }

        if (release.Checksum is { } checksumAsset)
        {
            var expected = Releases.ParseSha256(await Http.GetStringAsync(checksumAsset.DownloadUrl, cancel));
            string actual;
            await using (var file = File.OpenRead(path)) actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancel));
            if (expected is null || !string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(path);
                throw new InvalidOperationException("The downloaded installer didn't match its published checksum, so it wasn't run.");
            }
        }

        return path;
    }

    /// <summary>Starts the installer (it shows its own progress, replaces the app, and starts it again).</summary>
    public static void LaunchInstaller(string path)
    {
        Process.Start(new ProcessStartInfo(path, "/SILENT /SP- /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS")
        {
            UseShellExecute = true,
        });
    }
}
