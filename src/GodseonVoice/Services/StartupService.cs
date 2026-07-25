using Microsoft.Win32;

namespace GodseonVoice.Services;

/// <summary>HKCU\...\Run 레지스트리 키로 윈도우 시작 시 자동 실행을 켜고 끈다.</summary>
public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "GodseonVoice";

    /// <summary>최소화 상태로 시작할 때 붙이는 인자.</summary>
    public const string MinimizedArgument = "--minimized";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string s && s.Length > 0;
        }
        catch { return false; }
    }

    public static void Apply(bool enabled, bool startMinimized)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (key is null) return;

            if (!enabled)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                return;
            }

            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;

            var command = startMinimized ? $"\"{exe}\" {MinimizedArgument}" : $"\"{exe}\"";
            key.SetValue(ValueName, command, RegistryValueKind.String);
        }
        catch (Exception ex)
        {
            App.LogError("자동 실행 설정을 변경하지 못했습니다.", ex);
        }
    }
}
