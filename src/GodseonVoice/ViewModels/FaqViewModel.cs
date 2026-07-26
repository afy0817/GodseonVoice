using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GodseonVoice.Infrastructure;

namespace GodseonVoice.ViewModels;

/// <summary>
/// 답변 한 줄. 「1.」 · 「·」 같은 머리표는 본문과 따로 떼어 두어야
/// 줄이 접힐 때 들여쓰기가 유지된다(머리표 열 + 본문 열 2단 그리드).
/// <paramref name="TopMargin"/> 은 빈 줄로 나뉜 문단 사이를 벌리는 값이다.
/// </summary>
public sealed record FaqLine(string Marker, string Text, double TopMargin)
{
    public Thickness Margin => new(0, TopMargin, 0, 0);
}

/// <summary>질문 하나. 눌러서 답변을 펼치고 접는다.</summary>
public sealed class FaqItemViewModel : ObservableObject
{
    private bool _isOpen;

    public FaqItemViewModel(string id)
    {
        Question = Loc.T($"Str.Faq.{id}.q");
        Lines = ParseAnswer(Loc.T($"Str.Faq.{id}.a"));
        ToggleCommand = new RelayCommand(() => IsOpen = !IsOpen);
    }

    public string Question { get; }
    public IReadOnlyList<FaqLine> Lines { get; }
    public RelayCommand ToggleCommand { get; }

    public bool IsOpen
    {
        get => _isOpen;
        private set
        {
            if (!SetProperty(ref _isOpen, value)) return;
            OnPropertyChanged(nameof(ToggleGlyph));
        }
    }

    public string ToggleGlyph => _isOpen ? "expand_less" : "expand_more";

    /// <summary>「1. 」 「· 」 「- 」 로 시작하는 줄의 머리표.</summary>
    private static readonly Regex MarkerPattern = new(@"^(\d+\.|·|-)\s+", RegexOptions.Compiled);

    /// <summary>
    /// 문구 파일의 답변(줄바꿈이 섞인 한 덩어리)을 화면에 그릴 줄 목록으로 바꾼다.
    /// 빈 줄은 그 자체로 그리지 않고 다음 줄의 위 여백으로 바뀐다.
    /// </summary>
    private static List<FaqLine> ParseAnswer(string answer)
    {
        var lines = new List<FaqLine>();
        var gap = false;

        foreach (var raw in answer.Replace("\r\n", "\n").Split('\n'))
        {
            var text = raw.Trim();
            if (text.Length == 0)
            {
                gap = lines.Count > 0;
                continue;
            }

            var marker = string.Empty;
            var m = MarkerPattern.Match(text);
            if (m.Success)
            {
                marker = m.Groups[1].Value;
                text = text[m.Length..];
            }

            var top = lines.Count == 0 ? 0 : gap ? 10 : marker.Length > 0 ? 5 : 8;
            lines.Add(new FaqLine(marker, text, top));
            gap = false;
        }

        return lines;
    }
}

/// <summary>같은 주제의 질문 묶음.</summary>
public sealed class FaqGroupViewModel(string titleKey, params string[] ids)
{
    public string Title { get; } = Loc.T(titleKey);

    public IReadOnlyList<FaqItemViewModel> Items { get; } =
        ids.Select(id => new FaqItemViewModel(id)).ToList();
}

/// <summary>
/// 설정 화면의 「자주 묻는 질문」 탭.
///
/// 질문·답변 문구는 전부 <c>Assets/Strings/ko.json</c> 의
/// <c>Str.Faq.&lt;id&gt;.q</c> / <c>.a</c> 에 있고, 여기에는 순서만 적는다.
/// 질문을 추가하려면 문구 파일에 두 키를 넣고 아래 목록에 id 를 끼워 넣으면 된다.
/// </summary>
public sealed class FaqViewModel
{
    public FaqViewModel()
    {
        Groups =
        [
            new FaqGroupViewModel("Str.Faq.GroupSound",
                "speakerSilent", "micDead", "noVoiceToOthers", "cableNotListed", "cable16ch",
                "monitorSilent", "appSoundMissing", "effectsNotApplied", "howling"),
            new FaqGroupViewModel("Str.Faq.GroupQuality",
                "crackle", "latency", "volume", "cpu"),
            new FaqGroupViewModel("Str.Faq.GroupUsage",
                "whyCable", "setupCallApp", "obs", "presetDevice",
                "whereSaved", "closeBehavior", "hotkey", "privacy"),
        ];

        // 기본 장치를 되돌리는 곳으로 바로 보낸다. 설정 앱은 Windows 11 기준 「시스템 > 소리」,
        // 사운드 제어판(mmsys.cpl)은 장치별 속성·고급 탭이 있어 Sample Rate 를 맞출 때 필요하다.
        OpenSoundSettingsCommand = new RelayCommand(() => Open("ms-settings:sound"));
        OpenSoundPanelCommand = new RelayCommand(() => Open("control.exe", "mmsys.cpl,,0"));
    }

    public IReadOnlyList<FaqGroupViewModel> Groups { get; }

    public RelayCommand OpenSoundSettingsCommand { get; }
    public RelayCommand OpenSoundPanelCommand { get; }

    private static void Open(string target, string? arguments = null)
    {
        try
        {
            var info = new ProcessStartInfo(target) { UseShellExecute = true };
            if (arguments is not null) info.Arguments = arguments;
            Process.Start(info);
        }
        catch (Exception ex)
        {
            App.LogError($"Windows 소리 설정을 열지 못했습니다: {target}", ex);
        }
    }
}
