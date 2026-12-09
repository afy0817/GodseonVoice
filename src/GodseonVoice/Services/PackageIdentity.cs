using System.Runtime.InteropServices;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;

namespace GodseonVoice.Services;

public static class PackageIdentity
{
    private const int ErrorSuccess = 0;
    private const int ErrorInsufficientBuffer = 122;

    private static readonly Lazy<bool> Packaged = new(DetectPackaged);

    public static bool IsPackaged => Packaged.Value;

    public static bool WasLaunchedByStartupTask
    {
        get
        {
            if (!IsPackaged) return false;
            try
            {
                return AppInstance.GetActivatedEventArgs()?.Kind == ActivationKind.StartupTask;
            }
            catch
            {
                return false;
            }
        }
    }

    private static bool DetectPackaged()
    {
        try
        {
            uint length = 0;
            var rc = GetCurrentPackageFullName(ref length, IntPtr.Zero);
            return rc == ErrorInsufficientBuffer || rc == ErrorSuccess;
        }
        catch
        {
            return false;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, IntPtr packageFullName);
}
