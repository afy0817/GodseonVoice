using GodseonVoice.Services;

namespace GodseonVoice.Infrastructure;

/// <summary>
/// 코드에서 UI 문구를 꺼내는 짧은 창구. XAML 은 <c>{DynamicResource Str.Xxx}</c> 를 쓴다.
/// </summary>
public static class Loc
{
    /// <summary>문구 하나.</summary>
    public static string T(string key) => LocalizationService.Instance.Get(key);

    /// <summary>{0} 자리표시자가 있는 문구.</summary>
    public static string T(string key, params object?[] args) => LocalizationService.Instance.Format(key, args);

    /// <summary>
    /// 번역 파일에 키가 있으면 그 값, 없으면 <paramref name="fallback"/>.
    /// 카드 제목·파라미터 라벨처럼 원본이 <c>Assets/Spec/effect-params.json</c> 에 있는 문구를
    /// 번역 파일에서 선택적으로 덮어쓸 때 쓴다(키를 안 넣으면 스펙 값이 그대로 쓰인다).
    /// </summary>
    public static string Or(string key, string fallback)
        => LocalizationService.Instance.TryGet(key) ?? fallback;

    /// <summary>키가 없으면 빈 문자열. 도움말의 선택 항목(팁)처럼 없어도 되는 문구에 쓴다.</summary>
    public static string Optional(string key) => LocalizationService.Instance.TryGet(key) ?? string.Empty;
}
