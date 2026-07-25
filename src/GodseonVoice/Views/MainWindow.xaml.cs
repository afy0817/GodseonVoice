using System.Windows;
using System.Windows.Input;
using GodseonVoice.Models;
using GodseonVoice.ViewModels;

namespace GodseonVoice.Views;

public partial class MainWindow : Window
{
    private MainViewModel? _vm;

    public MainWindow() => InitializeComponent();

    public void Bind(MainViewModel viewModel)
    {
        _vm = viewModel;
        DataContext = viewModel;
        viewModel.MinimizeToTrayRequested += (_, _) => HideToTray();

        // 창이 안 보이면 미터를 굳이 돌릴 필요가 없다(트레이로 숨김 · 최소화).
        IsVisibleChanged += (_, _) => SyncMeters();
        StateChanged += (_, _) => SyncMeters();
    }

    private void SyncMeters()
        => _vm?.SetMetersActive(IsVisible && WindowState != WindowState.Minimized);

    /// <summary>X 버튼 대신 앱 바 닫기 버튼을 쓰므로, OS 경로로 닫힐 때도 같은 흐름을 태운다.</summary>
    public bool AllowClose { get; set; }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!AllowClose && _vm is not null)
        {
            e.Cancel = true;
            _vm.RequestCloseCommand.Execute(null);
            return;
        }
        base.OnClosing(e);
    }

    public void HideToTray()
    {
        Hide();
        ShowInTaskbar = false;
    }

    public void RestoreFromTray()
    {
        ShowInTaskbar = true;
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
    }

    /// <summary>단축키 캡처 중이면 눌린 조합을 가로챈다.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (_vm is null) return;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;

        var gesture = key == Key.Escape ? null : new HotkeyGesture(Keyboard.Modifiers, key);
        if (_vm.HandleKeyCapture(gesture, key == Key.Escape)) e.Handled = true;
    }
}
