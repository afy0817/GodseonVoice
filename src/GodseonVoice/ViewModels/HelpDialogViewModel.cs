using CommunityToolkit.Mvvm.ComponentModel;
using GodseonVoice.Controls;
using GodseonVoice.Infrastructure;

namespace GodseonVoice.ViewModels;

/// <summary>
/// 물음표를 눌러 여는 상세 도움말 다이얼로그의 내용.
///
/// 한 줄 요약은 <c>effect-params.json</c> / <c>tooltips.json</c> 에서 오고,
/// 「이 값을 바꾸면」 · 「이럴 때 씁니다」 · 「팁」은 번역 파일의
/// <c>Str.Help.&lt;key&gt;.effect / .usage / .tip</c> 에서 온다.
/// 키가 없는 항목은 그 섹션만 숨는다.
/// </summary>
public sealed class HelpDialogViewModel : ObservableObject
{
    private string _title = string.Empty;
    private string _description = string.Empty;
    private string _range = string.Empty;
    private string _effect = string.Empty;
    private string _usage = string.Empty;
    private string _tip = string.Empty;

    public string Title
    {
        get => _title;
        private set => SetProperty(ref _title, value);
    }

    public string Description
    {
        get => _description;
        private set => SetProperty(ref _description, value);
    }

    public string Range
    {
        get => _range;
        private set => SetProperty(ref _range, value);
    }

    public string Effect
    {
        get => _effect;
        private set => SetProperty(ref _effect, value);
    }

    public string Usage
    {
        get => _usage;
        private set => SetProperty(ref _usage, value);
    }

    public string Tip
    {
        get => _tip;
        private set => SetProperty(ref _tip, value);
    }

    public bool HasRange => _range.Length > 0;
    public bool HasEffect => _effect.Length > 0;
    public bool HasUsage => _usage.Length > 0;
    public bool HasTip => _tip.Length > 0;

    /// <summary>요약 외에 아무 상세 문구도 없을 때(번역이 아직 없는 항목) 안내를 띄운다.</summary>
    public void Load(HelpRequest request)
    {
        Title = request.Title;
        Description = request.Description;
        Range = request.Range;

        var prefix = request.Key.Length > 0 ? "Str.Help." + request.Key + "." : null;
        Effect = prefix is null ? string.Empty : Loc.Optional(prefix + "effect");
        Usage = prefix is null ? string.Empty : Loc.Optional(prefix + "usage");
        Tip = prefix is null ? string.Empty : Loc.Optional(prefix + "tip");

        OnPropertyChanged(nameof(HasRange));
        OnPropertyChanged(nameof(HasEffect));
        OnPropertyChanged(nameof(HasUsage));
        OnPropertyChanged(nameof(HasTip));
    }
}
