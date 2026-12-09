using Microsoft.Win32;
using Windows.ApplicationModel;

namespace GodseonVoice.Services;

/// <summary>윈도우 시작 시 자동 실행을 켜고 끈다(MSIX 는 StartupTask, 비패키지 실행은 HKCU\...\Run).</summary>
public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "GodseonVoice";
    private const string MsixTaskId = "GodseonVoiceStartup";

    /// <summary>최소화 상태로 시작할 때 붙이는 인자.</summary>
    public const string MinimizedArgument = "--minimized";

    public static bool IsEnabled()
    {
        if (PackageIdentity.IsPackaged)
        {
            try
            {
                var state = Task.Run(async () =>
                {
                    var task = await StartupTask.GetAsync(MsixTaskId).AsTask().ConfigureAwait(false);
                    return task.State;
                }).GetAwaiter().GetResult();
                return state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
            }
            catch (Exception ex)
            {
                App.LogError("MSIX 자동 실행 상태를 확인하지 못했습니다.", ex);
                return false;
            }
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string s && s.Length > 0;
        }
        catch { return false; }
    }

    public static void Apply(bool enabled, bool startMinimized)
    {
        if (PackageIdentity.IsPackaged)
        {
            try
            {
                Task.Run(async () =>
                {
                    var task = await StartupTask.GetAsync(MsixTaskId).AsTask().ConfigureAwait(false);
                    if (enabled)
                    {
                        if (task.State is not (StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy))
                            await task.RequestEnableAsync().AsTask().ConfigureAwait(false);
                    }
                    else if (task.State == StartupTaskState.Enabled)
                    {
                        task.Disable();
                    }
                }).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                App.LogError("MSIX 자동 실행 설정을 변경하지 못했습니다.", ex);
            }
            return;
        }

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
