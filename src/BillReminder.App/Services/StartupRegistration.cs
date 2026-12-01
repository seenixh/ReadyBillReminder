using Microsoft.Win32;

namespace BillReminder.App.Services;

/// <summary>Starts the app (hidden in the tray) when the user signs in to Windows.</summary>
internal static class StartupRegistration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "Ready Bill Reminder";

    /// <summary>Entries written by earlier versions (before the rename); removed so the old copy never starts too.</summary>
    private static readonly string[] LegacyValueNames = ["Bill Reminder"];

    /// <summary>The path of the running .exe, or null when it isn't a normal app launch.</summary>
    public static string? ExecutablePath
    {
        get
        {
            var path = Environment.ProcessPath;
            if (string.IsNullOrEmpty(path)) return null;
            return Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? null : path;
        }
    }

    /// <summary>
    /// Adds or removes the sign-in entry. Called on every launch, so the entry always points at
    /// wherever the app currently lives, even if it was moved.
    /// </summary>
    public static void Apply(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        foreach (var legacy in LegacyValueNames) key.DeleteValue(legacy, throwOnMissingValue: false);
        if (enabled)
        {
            if (ExecutablePath is not { } exe) return;
            var command = $"\"{exe}\" --tray";
            if (!string.Equals(key.GetValue(ValueName) as string, command, StringComparison.OrdinalIgnoreCase))
                key.SetValue(ValueName, command);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    /// <summary>True if the user turned the app off in Task Manager › Startup apps.</summary>
    public static bool IsDisabledInTaskManager()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(ApprovedKeyPath);
            // First byte: even = enabled (02), odd = disabled (03).
            return key?.GetValue(ValueName) is byte[] { Length: > 0 } data && (data[0] & 1) == 1;
        }
        catch
        {
            return false;
        }
    }
}
