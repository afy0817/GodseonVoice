using System.Globalization;
using System.Windows;
using System.Windows.Media;
using GodseonVoice.Models;
using Microsoft.Win32;

namespace GodseonVoice.Services;

/// <summary>
/// 테마(라이트/다크/시스템)와 강조색을 관리한다.
/// 색은 전부 Theme.Light.xaml / Theme.Dark.xaml 의 브러시 키로만 존재하고,
/// 사용자 강조색은 같은 키를 덮어쓰는 오버라이드 딕셔너리로 주입한다.
/// </summary>
public sealed class ThemeService
{
    // App.xaml MergedDictionaries 안의 고정 인덱스
    private const int ThemeIndex = 0;
    private const int AccentIndex = 1;

    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AccentPaletteKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";
    private const string DwmKey = @"Software\Microsoft\Windows\DWM";

    /// <summary>강조색 미지정 시의 라이트 테마 기본 Primary (목업 accentValue 기본값).</summary>
    public const string DefaultAccentHex = "#6750A4";

    private readonly Uri _lightUri = new("/Themes/Theme.Light.xaml", UriKind.Relative);
    private readonly Uri _darkUri = new("/Themes/Theme.Dark.xaml", UriKind.Relative);

    private ThemeMode _mode = ThemeMode.System;
    private string? _accentHex;
    private bool _followWindowsAccent;

    public event EventHandler? Changed;

    public ThemeMode Mode => _mode;
    public string? AccentHex => _accentHex;
    public bool FollowWindowsAccent => _followWindowsAccent;

    /// <summary>실제 적용된 테마(시스템 모드일 때 Windows 설정을 반영한 결과).</summary>
    public bool IsDark => _mode switch
    {
        ThemeMode.Light => false,
        ThemeMode.Dark => true,
        _ => IsSystemDark(),
    };

    public void Initialize(AppSettings settings)
    {
        _mode = settings.Theme;
        _accentHex = settings.AccentHex;
        _followWindowsAccent = settings.FollowWindowsAccent;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        Apply();
    }

    public void Shutdown() => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;

    public void SetMode(ThemeMode mode)
    {
        if (_mode == mode) return;
        _mode = mode;
        Apply();
    }

    public void SetAccent(string? hex)
    {
        var normalized = NormalizeHex(hex);
        if (string.Equals(_accentHex, normalized, StringComparison.OrdinalIgnoreCase)) return;
        _accentHex = normalized;
        Apply();
    }

    public void SetFollowWindowsAccent(bool follow)
    {
        if (_followWindowsAccent == follow) return;
        _followWindowsAccent = follow;
        if (follow)
        {
            var win = ReadWindowsAccent();
            if (win is not null) _accentHex = win;
        }
        Apply();
    }

    /// <summary>테마 순환(시스템 → 라이트 → 다크). 앱 바 테마 버튼용.</summary>
    public void CycleMode() => SetMode(_mode switch
    {
        ThemeMode.System => ThemeMode.Light,
        ThemeMode.Light => ThemeMode.Dark,
        _ => ThemeMode.System,
    });

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color
            or UserPreferenceCategory.VisualStyle)) return;

        // 레지스트리 반영이 약간 늦을 수 있어 디스패처로 미룬다.
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_followWindowsAccent)
            {
                var win = ReadWindowsAccent();
                if (win is not null) _accentHex = win;
            }
            Apply();
        });
    }

    public void Apply()
    {
        var app = Application.Current;
        if (app is null) return;

        var dicts = app.Resources.MergedDictionaries;
        while (dicts.Count <= AccentIndex) dicts.Add(new ResourceDictionary());

        var wanted = IsDark ? _darkUri : _lightUri;
        if (dicts[ThemeIndex]?.Source != wanted)
            dicts[ThemeIndex] = new ResourceDictionary { Source = wanted };

        dicts[AccentIndex] = BuildAccentOverride();

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 사용자 강조색 → 6개 토큰 생성. 명도 값은 README §6 수치를 그대로 쓴다.
    /// 다크 L = 80 / 22 / 91 / 38 / 93 / 46, 라이트 L = 42 / (흰색) / 52 / 90 / 16 / 84, 채도 clamp(30,S,88).
    /// </summary>
    private ResourceDictionary BuildAccentOverride()
    {
        var dict = new ResourceDictionary();
        if (string.IsNullOrEmpty(_accentHex)) return dict;
        if (!TryParseHex(_accentHex!, out var rgb)) return dict;

        var (h, s, _) = RgbToHsl(rgb);
        var sat = Math.Clamp(s, 30, 88);

        Color C(double l) => HslToColor(h, sat, l);

        var values = IsDark
            ? new[] { C(80), C(22), C(91), C(38), C(93), C(46) }
            : new[] { C(42), Color.FromRgb(0xFF, 0xFF, 0xFF), C(52), C(90), C(16), C(84) };

        string[] keys =
        [
            "MdAccent", "MdOnAccent", "MdAccentHover",
            "MdAccentCont", "MdOnAccentCont", "MdAccentContH",
        ];

        for (var i = 0; i < keys.Length; i++)
        {
            dict[keys[i] + "Color"] = values[i];
            dict[keys[i] + "Brush"] = new SolidColorBrush(values[i]);
        }
        return dict;
    }

    // ── Windows 연동 ─────────────────────────────────────────────────────

    public static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    /// <summary>
    /// Windows 강조색을 #RRGGBB 로 읽는다.
    /// AccentPalette 의 4번째 색(offset 12)이 SystemAccentColor 이고,
    /// 없으면 DWM\AccentColor(0xAABBGGRR)로 폴백한다.
    /// </summary>
    public static string? ReadWindowsAccent()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AccentPaletteKey);
            if (key?.GetValue("AccentPalette") is byte[] { Length: >= 16 } pal)
                return $"#{pal[12]:X2}{pal[13]:X2}{pal[14]:X2}";
        }
        catch { /* 폴백 */ }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(DwmKey);
            if (key?.GetValue("AccentColor") is int abgr)
            {
                var r = (byte)(abgr & 0xFF);
                var g = (byte)((abgr >> 8) & 0xFF);
                var b = (byte)((abgr >> 16) & 0xFF);
                return $"#{r:X2}{g:X2}{b:X2}";
            }
        }
        catch { /* 무시 */ }

        return null;
    }

    // ── 색 변환 ──────────────────────────────────────────────────────────

    public static string? NormalizeHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        return TryParseHex(hex, out var c) ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : null;
    }

    public static bool TryParseHex(string hex, out Color color)
    {
        color = Colors.Transparent;
        var s = hex.Trim().TrimStart('#');
        if (s.Length == 3)
            s = string.Concat(s[0], s[0], s[1], s[1], s[2], s[2]);
        if (s.Length != 6) return false;
        if (!int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        color = Color.FromRgb((byte)(v >> 16), (byte)((v >> 8) & 0xFF), (byte)(v & 0xFF));
        return true;
    }

    /// <summary>목업 hexToHsl 과 동일(h 0~360, s·l 0~100, 정수 반올림).</summary>
    public static (double H, double S, double L) RgbToHsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var d = max - min;

        double h = 0;
        if (d > 0)
        {
            if (max == r) h = ((g - b) / d) % 6;
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h *= 60;
            if (h < 0) h += 360;
        }
        var l = (max + min) / 2;
        var s = d > 0 ? d / (1 - Math.Abs(2 * l - 1)) : 0;
        return (Math.Round(h), Math.Round(s * 100), Math.Round(l * 100));
    }

    /// <summary>CSS hsl(h s% l%) 과 동일한 결과.</summary>
    public static Color HslToColor(double h, double s, double l)
    {
        h = ((h % 360) + 360) % 360;
        s = Math.Clamp(s, 0, 100) / 100.0;
        l = Math.Clamp(l, 0, 100) / 100.0;

        var c = (1 - Math.Abs(2 * l - 1)) * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = l - c / 2;

        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };

        return Color.FromRgb(
            (byte)Math.Round((r + m) * 255),
            (byte)Math.Round((g + m) * 255),
            (byte)Math.Round((b + m) * 255));
    }
}
