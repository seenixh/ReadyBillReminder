using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using BillReminder.Core;

namespace BillReminder.App.Services;

/// <summary>
/// Checking GitHub for a newer Ready Bill Reminder, downloading it, and putting it in, without an administrator.
/// A copy the installer put in its folder runs the release's installer (with nothing shown, or its progress after a
/// click), so Windows' list of apps shows the new version too; the installer starts the app again. A stand-alone copy
/// swaps the release's ReadyBillReminder.exe in for the running one (Windows allows renaming a running program, not
/// overwriting it). The check is a plain anonymous request: nothing about the user or their bills is sent.
/// </summary>
internal static class Updates
{
    public const string ProductName = AppInfo.Name;
    const string SetupPrefix = "ReadyBillReminder-Setup-";

    /// <summary>
    /// Test aids, only for a copy started with --data-dir (never the real one): READYBILL_TEST_VERSION pretends to be
    /// another version, READYBILL_TEST_API asks another address for the latest release, and READYBILL_TEST_QUICK=1
    /// makes checks and quiet moments take seconds instead of hours and minutes.
    /// </summary>
    public static bool TestMode { get; set; }

    static string? TestEnv(string name) => TestMode ? Environment.GetEnvironmentVariable(name) : null;

    public static bool Quick => TestEnv("READYBILL_TEST_QUICK") == "1";

    /// <summary>
    /// Test aid (test copies only): READYBILL_TEST_ACTION=exit exits as if chosen in the tray once an update has been
    /// downloaded; install installs a new version as Download and install does; after the first check, render:&lt;file.png&gt;
    /// draws the Updates page to a picture (off screen), reminders:&lt;file.png&gt; the Reminders page, logs:&lt;file.png&gt; saves
    /// the logs next to that file and draws the Logs page, and crash ends the app with an error.
    /// </summary>
    public static string? TestAction => TestEnv("READYBILL_TEST_ACTION");

    static readonly HttpClient Http = MakeClient();

    static HttpClient MakeClient()
    {
        var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"ReadyBillReminder/{AppInfo.VersionText}");
        return client;
    }

    /// <summary>This version (or the one a test copy pretends to be).</summary>
    public static Version Current =>
        Releases.ParseVersion(TestEnv("READYBILL_TEST_VERSION")) ?? AppInfo.Version;

    public static string CurrentText => Releases.Text(Current);

    /// <summary>Asks GitHub for the newest release. Throws with a readable message when it can't.</summary>
    public static async Task<ReleaseInfo> LatestAsync(CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, TestEnv("READYBILL_TEST_API") ?? AppInfo.LatestReleaseApi);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        HttpResponseMessage response;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            response = await Http.SendAsync(request, timeout.Token);
        }
        catch (HttpRequestException ex) { throw new UpdateException("GitHub couldn't be reached. Check your internet connection.", ex); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new UpdateException("GitHub didn't answer in time. Try again later."); }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotFound) throw new UpdateException("No releases have been published on GitHub yet.");
            if ((int)response.StatusCode is 403 or 429) throw new UpdateException("GitHub is limiting how often this network can check. Try again in an hour.");
            if (!response.IsSuccessStatusCode)
                throw new UpdateException($"GitHub answered with an error ({(int)response.StatusCode} {response.ReasonPhrase}).");
            string json = await response.Content.ReadAsStringAsync(ct);
            try
            {
                return Releases.Parse(json) ?? throw new UpdateException("The newest release's version couldn't be read.");
            }
            catch (System.Text.Json.JsonException ex) { throw new UpdateException("GitHub's answer couldn't be read.", ex); }
        }
    }

    /// <summary>
    /// True for a copy the installer put in its folder (its uninstaller is beside it): it updates with the release's
    /// installer. False for a stand-alone copy, which swaps in the release's program.
    /// </summary>
    public static bool Installed { get; } = IsInstalled();

    static bool IsInstalled()
    {
        try
        {
            string? dir = Path.GetDirectoryName(Environment.ProcessPath);
            return dir != null && Directory.EnumerateFiles(dir, "unins???.exe").Any() && Directory.EnumerateFiles(dir, "unins???.dat").Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>What this copy updates with: the installer for an installed copy (the program, if the release has no installer).</summary>
    public static ReleaseAsset? FileFor(ReleaseInfo u) => Installed && u.Installer != null ? u.Installer : u.Program;

    /// <summary>True when this copy updates by running the release's installer (rather than swapping in the program).</summary>
    public static bool UsesInstaller(ReleaseInfo u) => FileFor(u) is { } f && f == u.Installer;

    /// <summary>Where updates are downloaded to, and the installer writes its log.</summary>
    public static string Folder => Path.Combine(Path.GetTempPath(), TestMode ? "ReadyBillReminder-Update-Test" : "ReadyBillReminder-Update");

    /// <summary>True for a downloaded installer (rather than the program on its own).</summary>
    public static bool IsInstaller(string file) => Path.GetFileName(file).StartsWith(SetupPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>The log an installer writes when an update runs it.</summary>
    public static string LogFor(string setup) => Path.ChangeExtension(setup, ".log");

    /// <summary>Downloads what this copy updates with (see <see cref="FileFor"/>) and checks it. Returns the file's path.</summary>
    public static async Task<string> DownloadAsync(ReleaseInfo u, IProgress<double>? progress, CancellationToken ct)
    {
        var asset = FileFor(u) ?? throw new UpdateException("This release has nothing to update with. Use the release page instead.");
        // GitHub's own checksum of the file, or else the .sha256 file published next to the installer.
        string? expected = asset.Sha256;
        if (expected is null && asset == u.Installer && u.Checksum is { } sums)
        {
            try { expected = Releases.ParseSha256(await Http.GetStringAsync(sums.DownloadUrl, ct)); }
            catch (HttpRequestException ex) { throw new UpdateException("GitHub couldn't be reached. Check your internet connection.", ex); }
        }
        if (expected is null) throw new UpdateException("GitHub gave no checksum for this release's download, so it wasn't used.");

        Directory.CreateDirectory(Folder);
        string file = Path.Combine(Folder, asset == u.Installer ? $"{SetupPrefix}{u.VersionText}.exe" : $"ReadyBillReminder-{u.VersionText}.exe");
        try
        {
            using var response = await Http.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode) throw new UpdateException($"The download failed ({(int)response.StatusCode} {response.ReasonPhrase}).");
            long total = response.Content.Headers.ContentLength ?? asset.Size;
            await using (var input = await response.Content.ReadAsStreamAsync(ct))
            await using (var output = File.Create(file))
            {
                var buffer = new byte[1 << 16];
                long done = 0;
                int n;
                while ((n = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, n), ct);
                    done += n;
                    if (total > 0) progress?.Report((double)done / total);
                }
            }
            Verify(file, asset.Size, expected);
            return file;
        }
        catch (HttpRequestException ex)
        {
            TryDelete(file);
            throw new UpdateException("GitHub couldn't be reached. Check your internet connection.", ex);
        }
        catch
        {
            TryDelete(file);
            throw;
        }
    }

    /// <summary>Only a complete, untampered, newer Ready Bill Reminder (or its installer) gets put in.</summary>
    public static void Verify(string file, long size, string sha256)
    {
        if (size > 0 && new FileInfo(file).Length != size) throw new UpdateException("The download is incomplete. Try again.");
        using (var stream = File.OpenRead(file))
        {
            string hash = Convert.ToHexString(SHA256.HashData(stream));
            if (!hash.Equals(sha256, StringComparison.OrdinalIgnoreCase))
                throw new UpdateException("The download doesn't match GitHub's checksum, so it wasn't used.");
        }
        var info = FileVersionInfo.GetVersionInfo(file);
        // (An installer's version strings are padded with spaces.)
        if (!string.Equals(info.ProductName?.Trim(), ProductName, StringComparison.Ordinal))
            throw new UpdateException($"The downloaded file isn't {ProductName}.");
        var v = new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
        if (v <= Current) throw new UpdateException($"The downloaded file is version {Releases.Text(v)}, which isn't newer than this one ({CurrentText}).");
    }

    /// <summary>The version a downloaded file says it is.</summary>
    public static Version VersionOf(string file)
    {
        var info = FileVersionInfo.GetVersionInfo(file);
        return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
    }

    /// <summary>
    /// Starts a downloaded, checked installer for this copy's folder and returns its process ID. <paramref name="mode"/>
    /// says how it was asked for: "auto" (nothing shown; the app comes back in the tray), "click" (its progress shown;
    /// the app comes back) or "exit" (nothing shown, as the app closes; it isn't started again). The installer waits
    /// for this process to end before it puts anything in, so the caller exits right after. A copy with its own data
    /// folder (--data-dir) passes it on, so it comes back with the same one.
    /// </summary>
    public static int RunInstaller(string setup, string mode, string? dataDirectory)
    {
        string dir = Path.GetDirectoryName(Environment.ProcessPath) ?? throw new UpdateException("this copy's folder couldn't be found");
        string quiet = mode == "click" ? "/SILENT" : "/VERYSILENT";
        string args = $"{quiet} /SUPPRESSMSGBOXES /NORESTART /NOCANCEL /SP- /DIR=\"{dir}\" /LOG=\"{LogFor(setup)}\" " +
                      $"/UPDATE={mode} /UPDATEPID={Environment.ProcessId}";
        if (dataDirectory != null) args += $" /DATADIR=\"{dataDirectory.TrimEnd('\\')}\"";
        using var process = Process.Start(new ProcessStartInfo(setup, args) { UseShellExecute = false })
                            ?? throw new UpdateException("Windows didn't start it");
        return process.Id;
    }

    /// <summary>True while the installer an update started (by its process ID) is still at work.</summary>
    public static bool InstallerRunning(int pid)
    {
        if (pid <= 0) return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited && process.ProcessName.StartsWith(SetupPrefix, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Removes downloads that aren't needed any more (this version or older) and the logs of earlier installers; the log
    /// of the update that brought this version stays, and so does one for a newer version that didn't go in.
    /// </summary>
    public static void CleanUpDownloads()
    {
        try
        {
            if (!Directory.Exists(Folder)) return;
            foreach (var f in Directory.EnumerateFiles(Folder, "ReadyBillReminder-*.*"))
            {
                string name = Path.GetFileNameWithoutExtension(f);
                if (Releases.ParseVersion(name[(name.LastIndexOf('-') + 1)..]) is not { } v) continue;
                string ext = Path.GetExtension(f);
                if ((ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) && v <= Current) ||
                    (ext.Equals(".log", StringComparison.OrdinalIgnoreCase) && v < Current)) TryDelete(f);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Cleaning up update downloads failed", ex);
        }
    }

    /// <summary>The copy an update replaced (removed the next time the app starts).</summary>
    public static string OldCopyOf(string exe) => exe + ".old";

    /// <summary>Puts <paramref name="downloaded"/> in place of <paramref name="target"/>. Null on success, otherwise what went wrong (with everything put back).</summary>
    public static string? Install(string downloaded, string target)
    {
        string old = OldCopyOf(target);
        try
        {
            if (File.Exists(old)) { File.SetAttributes(old, FileAttributes.Normal); File.Delete(old); }
            File.Move(target, old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"The update couldn't be installed, because {Path.GetFileName(target)} can't be replaced in its folder ({ex.Message}). " +
                   "The release page has an installer instead.";
        }
        try
        {
            File.Copy(downloaded, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Move(old, target); } catch (Exception) { /* nothing more to do */ }
            return "The update couldn't be installed (" + ex.Message + ").";
        }
        try { File.SetAttributes(old, FileAttributes.Hidden); } catch (Exception) { /* only cosmetic */ }
        TryDelete(downloaded);
        return null;
    }

    /// <summary>Undoes <see cref="Install"/> (the new copy couldn't be started).</summary>
    public static void Restore(string target)
    {
        string old = OldCopyOf(target);
        try
        {
            if (!File.Exists(old)) return;
            if (File.Exists(target)) File.Delete(target);
            File.Move(old, target);
            File.SetAttributes(target, FileAttributes.Normal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Putting the old copy back failed", ex);
        }
    }

    /// <summary>Removes the copy an update replaced. False while it's still in use (the old copy is closing).</summary>
    public static bool CleanUp(string target)
    {
        string old = OldCopyOf(target);
        if (!File.Exists(old)) return true;
        try
        {
            File.SetAttributes(old, FileAttributes.Normal);
            File.Delete(old);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* left for the next clean-up */ }
    }
}

/// <summary>An update step that didn't work, with a message to show as it is.</summary>
internal sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);
