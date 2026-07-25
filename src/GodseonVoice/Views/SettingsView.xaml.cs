using System.Windows.Controls;
using GodseonVoice.Services;
using GodseonVoice.ViewModels;

namespace GodseonVoice.Views;

public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    /// <summary>네이티브 컬러 피커로 사용자 강조색을 고른다.</summary>
    private void OnPickCustomColor(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is not SettingsPageViewModel vm) return;

        using var dialog = new System.Windows.Forms.ColorDialog { FullOpen = true };
        if (ThemeService.TryParseHex(vm.AccentHex, out var current))
            dialog.Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B);

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

        var c = dialog.Color;
        vm.PickAccent($"#{c.R:X2}{c.G:X2}{c.B:X2}");
    }
}
