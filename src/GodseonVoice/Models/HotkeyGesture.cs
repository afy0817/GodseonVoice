using System.Text;
using System.Windows.Input;

namespace GodseonVoice.Models;

/// <summary>
/// 전역 단축키 하나. "Ctrl+Alt+M" 같은 문자열과 Win32 RegisterHotKey 인자 사이를 변환한다.
/// </summary>
public sealed record HotkeyGesture(ModifierKeys Modifiers, Key Key)
{
    // RegisterHotKey MOD_* 상수
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    public uint Win32Modifiers
    {
        get
        {
            uint m = ModNoRepeat;
            if (Modifiers.HasFlag(ModifierKeys.Alt)) m |= ModAlt;
            if (Modifiers.HasFlag(ModifierKeys.Control)) m |= ModControl;
            if (Modifiers.HasFlag(ModifierKeys.Shift)) m |= ModShift;
            if (Modifiers.HasFlag(ModifierKeys.Windows)) m |= ModWin;
            return m;
        }
    }

    public uint Win32VirtualKey => (uint)KeyInterop.VirtualKeyFromKey(Key);

    /// <summary>"Ctrl + Alt + M" 형태(설정 화면 표기용, 목업과 동일하게 공백 포함).</summary>
    public string DisplaySpaced => Build(" + ");

    /// <summary>"Ctrl+Alt+M" 형태(저장·프리셋 chip 표기용).</summary>
    public override string ToString() => Build("+");

    private string Build(string sep)
    {
        var sb = new StringBuilder();
        if (Modifiers.HasFlag(ModifierKeys.Control)) sb.Append("Ctrl").Append(sep);
        if (Modifiers.HasFlag(ModifierKeys.Alt)) sb.Append("Alt").Append(sep);
        if (Modifiers.HasFlag(ModifierKeys.Shift)) sb.Append("Shift").Append(sep);
        if (Modifiers.HasFlag(ModifierKeys.Windows)) sb.Append("Win").Append(sep);
        sb.Append(KeyName(Key));
        return sb.ToString();
    }

    private static string KeyName(Key k) => k switch
    {
        >= Key.D0 and <= Key.D9 => ((int)(k - Key.D0)).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num" + (int)(k - Key.NumPad0),
        Key.Left => "Left",
        Key.Right => "Right",
        Key.Up => "Up",
        Key.Down => "Down",
        Key.Oem3 => "`",
        Key.OemMinus => "-",
        Key.OemPlus => "=",
        Key.OemOpenBrackets => "[",
        Key.Oem6 => "]",
        Key.Oem1 => ";",
        Key.OemQuotes => "'",
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.OemQuestion => "/",
        Key.OemBackslash or Key.Oem5 => "\\",
        _ => k.ToString(),
    };

    public static bool TryParse(string? text, out HotkeyGesture? gesture)
    {
        gesture = null;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;

        var mods = ModifierKeys.None;
        Key? key = null;
        foreach (var p in parts)
        {
            switch (p.ToLowerInvariant())
            {
                case "ctrl" or "control": mods |= ModifierKeys.Control; break;
                case "alt": mods |= ModifierKeys.Alt; break;
                case "shift": mods |= ModifierKeys.Shift; break;
                case "win" or "windows": mods |= ModifierKeys.Windows; break;
                default:
                    key = ParseKey(p);
                    if (key is null) return false;
                    break;
            }
        }
        if (key is null) return false;
        gesture = new HotkeyGesture(mods, key.Value);
        return true;
    }

    private static Key? ParseKey(string s)
    {
        if (s.Length == 1)
        {
            var ch = char.ToUpperInvariant(s[0]);
            if (ch is >= 'A' and <= 'Z') return Key.A + (ch - 'A');
            if (ch is >= '0' and <= '9') return Key.D0 + (ch - '0');
            return ch switch
            {
                '`' => Key.Oem3, '-' => Key.OemMinus, '=' => Key.OemPlus,
                '[' => Key.OemOpenBrackets, ']' => Key.Oem6, ';' => Key.Oem1,
                '\'' => Key.OemQuotes, ',' => Key.OemComma, '.' => Key.OemPeriod,
                '/' => Key.OemQuestion, '\\' => Key.Oem5,
                '→' => Key.Right, '←' => Key.Left, '↑' => Key.Up, '↓' => Key.Down,
                _ => null,
            };
        }
        if (s.StartsWith("Num", StringComparison.OrdinalIgnoreCase)
            && s.Length == 4 && char.IsDigit(s[3]))
            return Key.NumPad0 + (s[3] - '0');

        return Enum.TryParse<Key>(s, ignoreCase: true, out var k) ? k : null;
    }

    /// <summary>수정자 없는 단일 문자·숫자 키는 전역 단축키로 부적절하다.</summary>
    public bool IsValid()
        => Key is not (Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
                       or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System)
           && (Modifiers != ModifierKeys.None || Key is >= Key.F1 and <= Key.F24);
}
