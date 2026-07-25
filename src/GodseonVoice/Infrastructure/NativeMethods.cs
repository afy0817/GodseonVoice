using System.Runtime.InteropServices;

namespace GodseonVoice.Services;

/// <summary>얇은 Win32 래퍼.</summary>
internal static class NativeMethods
{
    [DllImport("user32.dll")]
    internal static extern bool SetForegroundWindow(IntPtr hWnd);
}
