using System.Windows;
using System.Windows.Controls;
using GodseonVoice.Infrastructure;

namespace GodseonVoice.Services;

/// <summary>
/// 트레이 아이콘 + 우클릭 메뉴(열기 / 뮤트 / 프리셋 빠른 전환 ▸ / 종료).
/// 아이콘은 System.Windows.Forms.NotifyIcon 을 쓰고, 메뉴는 목업 룩을 그대로 살리려고
/// WPF ContextMenu 를 직접 띄운다. 아이콘 모양은 뮤트 상태에 따라 바뀐다.
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _icon;
    private readonly ContextMenu _menu;
    private System.Drawing.Icon? _activeIcon;
    private System.Drawing.Icon? _mutedIcon;
    private bool _muted;
    private bool _statusIconEnabled = true;

    public TrayService()
    {
        _menu = new ContextMenu();
        _menu.SetResourceReference(FrameworkElement.StyleProperty, "TrayContextMenu");

        _icon = new System.Windows.Forms.NotifyIcon
        {
            Text = Loc.T("Str.App.Title"),
            Visible = false,
        };
        _icon.MouseClick += OnMouseClick;
        _icon.DoubleClick += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? OpenRequested;
    public event EventHandler? MuteToggleRequested;
    public event EventHandler? ExitRequested;

    /// <summary>프리셋 빠른 전환 서브메뉴에서 항목을 골랐을 때(프리셋 Id).</summary>
    public event EventHandler<string>? PresetRequested;

    public void Initialize()
    {
        // 트레이는 DPI 에 따라 16 / 20 / 24 / 32 px 아이콘을 요구한다.
        // .ico 안에 그 크기들이 다 들어 있으므로 시스템이 알려 주는 크기로 골라 준다.
        var size = System.Windows.Forms.SystemInformation.SmallIconSize;
        _activeIcon = LoadIcon("Assets/app.ico", size);
        _mutedIcon = LoadIcon("Assets/app-muted.ico", size);

        _icon.Icon = _activeIcon;
        _icon.Visible = true;
    }

    /// <summary>앱 리소스로 임베드된 .ico 에서 요청 크기에 가장 맞는 프레임을 꺼낸다.</summary>
    private static System.Drawing.Icon? LoadIcon(string relativePath, System.Drawing.Size size)
    {
        try
        {
            var uri = new Uri($"pack://application:,,,/{relativePath}", UriKind.Absolute);
            var info = Application.GetResourceStream(uri);
            if (info is null) return null;

            using var stream = info.Stream;
            return new System.Drawing.Icon(stream, size);
        }
        catch (Exception ex)
        {
            App.LogError($"트레이 아이콘을 불러오지 못했습니다: {relativePath}", ex);
            return null;
        }
    }

    /// <summary>「트레이 아이콘 상태 표시」 옵션. 끄면 뮤트해도 아이콘이 그대로 유지된다.</summary>
    public void SetStatusIconEnabled(bool enabled)
    {
        _statusIconEnabled = enabled;
        UpdateIcon();
    }

    public void SetMuted(bool muted)
    {
        _muted = muted;
        UpdateIcon();
    }

    private void UpdateIcon()
    {
        if (_activeIcon is null || _mutedIcon is null) return;
        _icon.Icon = _statusIconEnabled && _muted ? _mutedIcon : _activeIcon;
        _icon.Text = Loc.T(_muted ? "Str.Tray.TooltipMuted" : "Str.App.Title");
    }

    /// <summary>프리셋 목록을 메뉴에 반영한다.</summary>
    public void SetPresets(IEnumerable<(string Id, string Name, string Hotkey)> presets)
    {
        _presets = presets.ToList();
    }

    private List<(string Id, string Name, string Hotkey)> _presets = [];

    private void OnMouseClick(object? sender, System.Windows.Forms.MouseEventArgs e)
    {
        if (e.Button == System.Windows.Forms.MouseButtons.Left)
        {
            OpenRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (e.Button != System.Windows.Forms.MouseButtons.Right) return;

        BuildMenu();
        _menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        _menu.StaysOpen = false;
        _menu.IsOpen = true;

        // 트레이에서 띄운 WPF 메뉴는 포커스를 직접 가져가야 다른 곳을 클릭했을 때 닫힌다.
        if (PresentationSource.FromVisual(_menu) is System.Windows.Interop.HwndSource source)
            NativeMethods.SetForegroundWindow(source.Handle);
    }

    private void BuildMenu()
    {
        _menu.Items.Clear();
        _menu.Items.Add(CreateItem(Loc.T("Str.Tray.Open"), "open_in_new", false,
            () => OpenRequested?.Invoke(this, EventArgs.Empty)));
        _menu.Items.Add(CreateItem(Loc.T(_muted ? "Str.Tray.Unmute" : "Str.Tray.Mute"), _muted ? "volume_off" : "volume_up", _muted,
            () => MuteToggleRequested?.Invoke(this, EventArgs.Empty)));

        var submenu = CreateItem(Loc.T("Str.Tray.PresetSwitch"), "bookmarks", false, null);
        foreach (var (id, name, hotkey) in _presets)
        {
            var label = string.IsNullOrEmpty(hotkey) ? name : $"{name}   {hotkey}";
            submenu.Items.Add(CreateItem(label, "bookmark_add", false,
                () => PresetRequested?.Invoke(this, id)));
        }
        if (submenu.Items.Count == 0)
        {
            var empty = CreateItem(Loc.T("Str.Tray.NoPresets"), "info", false, null);
            empty.IsEnabled = false;
            submenu.Items.Add(empty);
        }
        _menu.Items.Add(submenu);

        _menu.Items.Add(CreateItem(Loc.T("Str.Tray.Exit"), "power_settings_new", true,
            () => ExitRequested?.Invoke(this, EventArgs.Empty)));
    }

    private static MenuItem CreateItem(string label, string glyph, bool danger, Action? action)
    {
        var item = new MenuItem
        {
            Header = label,
            Icon = new GodseonVoice.Controls.Icon
            {
                Glyph = glyph,
                FontSize = 18,
            },
        };
        item.SetResourceReference(FrameworkElement.StyleProperty, "TrayMenuItem");
        item.SetResourceReference(Control.ForegroundProperty, danger ? "MdErrorBrush" : "MdOnSurfaceBrush");
        if (action is not null) item.Click += (_, _) => action();
        return item;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _activeIcon?.Dispose();
        _mutedIcon?.Dispose();
    }
}
