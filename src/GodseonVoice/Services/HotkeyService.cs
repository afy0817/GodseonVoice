using System.Runtime.InteropServices;
using System.Windows.Interop;
using GodseonVoice.Models;

namespace GodseonVoice.Services;

/// <summary>
/// Win32 RegisterHotKey 기반 전역 단축키. 등록 실패는 「다른 앱과 충돌」로 취급한다.
/// 창이 트레이에 숨어 있어도 동작해야 하므로 메시지 전용 창을 따로 만들어 WM_HOTKEY 를 받는다.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _actions = [];
    private int _nextId = 0x9100;

    public HotkeyService()
    {
        _source = new HwndSource(new HwndSourceParameters("GodseonVoiceHotkeyWindow")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0,
            ExtendedWindowStyle = 0,
            ParentWindow = IntPtr.Zero,
        });
        _source.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmHotkey) return IntPtr.Zero;

        if (_actions.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            try { action(); }
            catch (Exception ex) { App.LogError("단축키 처리 중 예외", ex); }
        }
        return IntPtr.Zero;
    }

    /// <summary>단축키를 등록한다. 이미 다른 앱이 쓰고 있으면 false.</summary>
    public bool TryRegister(HotkeyGesture gesture, Action action)
    {
        var id = _nextId++;
        if (!RegisterHotKey(_source.Handle, id, gesture.Win32Modifiers, gesture.Win32VirtualKey))
            return false;

        _actions[id] = action;
        return true;
    }

    public bool TryRegister(string? hotkeyText, Action action)
        => HotkeyGesture.TryParse(hotkeyText, out var g) && g!.IsValid() && TryRegister(g, action);

    public void UnregisterAll()
    {
        foreach (var id in _actions.Keys.ToArray())
            UnregisterHotKey(_source.Handle, id);
        _actions.Clear();
    }

    public void Dispose()
    {
        UnregisterAll();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
