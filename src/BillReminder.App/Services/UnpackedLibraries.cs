using System.Runtime.InteropServices;

namespace BillReminder.App.Services;

/// <summary>
/// The single-file program unpacks the libraries WPF draws with into a temp folder as it starts. Windows' clean-up of
/// temp files deletes the ones no program has open after about a week, and this app runs for weeks. Some are first
/// needed much later: as the app closes (which then ended in a crash, after its data was saved), or, in a copy that
/// has only been in the tray, when it first shows a window. Loading all of them at the start keeps them in place.
/// </summary>
internal static class UnpackedLibraries
{
    private static readonly string[] Names =
    [
        "vcruntime140_cor3.dll", // first needed as the app closes
        "wpfgfx_cor3.dll",
        "PresentationNative_cor3.dll",
        "D3DCompiler_47_cor3.dll",
        "PenImc_cor3.dll",       // touch and pen
    ];

    public static void Hold()
    {
        foreach (var name in Names)
        {
            if (!NativeLibrary.TryLoad(name, typeof(UnpackedLibraries).Assembly, null, out _))
                Log.Warn($"{name} couldn't be loaded at the start");
        }
    }
}
