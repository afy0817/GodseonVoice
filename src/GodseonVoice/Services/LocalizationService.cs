using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Windows;

namespace GodseonVoice.Services;

/// <summary>사용할 수 있는 UI 언어 하나.</summary>
public sealed record CultureOption(string Culture, string DisplayName);

/// <summary>
/// UI 문구를 언어별 JSON 에서 읽어 애플리케이션 리소스에 심는다.
///
/// · XAML 에서는 <c>{DynamicResource Str.Xxx}</c> 로 쓴다 — 언어를 바꾸면 화면이 즉시 갱신된다.
/// · 코드에서는 <see cref="Infrastructure.Loc"/> 의 T(...) 를 쓴다.
/// · 키가 없으면 기본 언어(ko)로, 그것도 없으면 키 문자열 자체를 돌려준다(빠진 문구가 눈에 보이도록).
///
/// 새 언어 추가: Assets/Strings/ko.json 을 복사해 값만 번역하고 <c>&lt;culture&gt;.json</c> 으로 저장한 뒤
/// csproj 의 EmbeddedResource 목록에 넣으면 자동으로 선택 목록에 나타난다.
/// </summary>
public sealed class LocalizationService
{
    public const string FallbackCulture = "ko";
    private const string ResourcePrefix = "GodseonVoice.Strings.";
    private const string ResourceSuffix = ".json";

    /// <summary>문구 키의 공통 접두사. 이걸로 시작하는 리소스만 XAML 에 노출한다.</summary>
    private const string KeyPrefix = "Str.";

    private static readonly Lazy<LocalizationService> Lazy = new(() => new LocalizationService());

    private readonly Dictionary<string, Dictionary<string, string>> _tables = new(StringComparer.OrdinalIgnoreCase);
    private ResourceDictionary? _applied;

    public static LocalizationService Instance => Lazy.Value;

    private LocalizationService() => LoadAllTables();

    public IReadOnlyList<CultureOption> Available { get; private set; } = [];

    public string CurrentCulture { get; private set; } = FallbackCulture;

    public event EventHandler? CultureChanged;

    /// <summary>앱 시작 시 한 번 호출한다. 지원하지 않는 언어면 기본 언어로 떨어진다.</summary>
    public void Initialize(string? culture)
    {
        SetCulture(string.IsNullOrWhiteSpace(culture) ? FallbackCulture : culture!);
    }

    public void SetCulture(string culture)
    {
        if (!_tables.ContainsKey(culture)) culture = FallbackCulture;
        CurrentCulture = culture;

        var app = Application.Current;
        if (app is not null)
        {
            var dict = new ResourceDictionary();
            foreach (var (key, value) in _tables[culture])
                if (key.StartsWith(KeyPrefix, StringComparison.Ordinal)) dict[key] = value;

            var dicts = app.Resources.MergedDictionaries;
            if (_applied is not null) dicts.Remove(_applied);
            dicts.Add(dict);
            _applied = dict;
        }

        CultureChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>문구 하나. 키가 없으면 기본 언어 → 키 문자열 순으로 떨어진다.</summary>
    public string Get(string key)
    {
        if (_tables.TryGetValue(CurrentCulture, out var table) && table.TryGetValue(key, out var value))
            return value;
        if (_tables.TryGetValue(FallbackCulture, out var fallback) && fallback.TryGetValue(key, out var alt))
            return alt;
        return key;
    }

    /// <summary>키가 있으면 그 값, 없으면 null. 스펙 파일의 문구를 덮어쓸 때 쓴다.</summary>
    public string? TryGet(string key)
    {
        if (_tables.TryGetValue(CurrentCulture, out var table) && table.TryGetValue(key, out var value))
            return value;
        if (_tables.TryGetValue(FallbackCulture, out var fallback) && fallback.TryGetValue(key, out var alt))
            return alt;
        return null;
    }

    public string Format(string key, params object?[] args)
    {
        var template = Get(key);
        try { return string.Format(CultureInfo.CurrentCulture, template, args); }
        catch (FormatException) { return template; }
    }

    private void LoadAllTables()
    {
        var asm = Assembly.GetExecutingAssembly();
        var options = new List<CultureOption>();

        foreach (var name in asm.GetManifestResourceNames())
        {
            if (!name.StartsWith(ResourcePrefix, StringComparison.Ordinal)) continue;
            if (!name.EndsWith(ResourceSuffix, StringComparison.Ordinal)) continue;

            var culture = name[ResourcePrefix.Length..^ResourceSuffix.Length];
            try
            {
                using var stream = asm.GetManifestResourceStream(name)!;
                var table = JsonSerializer.Deserialize<Dictionary<string, string>>(stream);
                if (table is null) continue;

                _tables[culture] = table;
                options.Add(new CultureOption(
                    culture,
                    table.TryGetValue("_meta.displayName", out var display) ? display : culture));
            }
            catch (Exception ex)
            {
                App.LogError($"문구 파일을 읽지 못했습니다: {name}", ex);
            }
        }

        if (!_tables.ContainsKey(FallbackCulture)) _tables[FallbackCulture] = [];
        Available = options.OrderBy(o => o.Culture, StringComparer.Ordinal).ToList();
    }
}
