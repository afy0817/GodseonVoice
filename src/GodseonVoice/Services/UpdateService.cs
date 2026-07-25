using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GodseonVoice.Services;

public enum UpdateCheckStatus
{
    /// <summary>최신 버전을 쓰고 있다.</summary>
    UpToDate,

    /// <summary>새 버전이 있다.</summary>
    UpdateAvailable,

    /// <summary>저장소에 아직 릴리스가 하나도 없다(API 가 404 를 준다). 오류가 아니다.</summary>
    NoRelease,

    /// <summary>확인에 실패했다(네트워크 · 요청 제한 등).</summary>
    Failed,
}

public sealed record UpdateCheckResult(UpdateCheckStatus Status, string? LatestVersion, string? ReleaseUrl);

/// <summary>
/// 최신 릴리스 확인. <b>사용자가 「업데이트 확인」을 누를 때만</b> 네트워크에 접속한다
/// — 시작 시 자동 확인이나 백그라운드 폴링은 하지 않는다.
///
/// 버전 파일을 따로 두는 대신 GitHub Releases API 를 쓴다.
/// 릴리스를 올리면 API 응답이 자동으로 갱신되므로 별도 파일을 관리할 필요가 없고,
/// 파일을 갱신하는 걸 잊어서 생기는 불일치도 없다.
/// </summary>
public sealed class UpdateService
{
    /// <summary>저장소. 포크했다면 이 값만 바꾸면 된다.</summary>
    public const string Owner = "afy0817";
    public const string Repository = "GodseonVoice";

    public static string ReleasesUrl => $"https://github.com/{Owner}/{Repository}/releases";
    private static string LatestApiUrl => $"https://api.github.com/repos/{Owner}/{Repository}/releases/latest";

    private static readonly Regex VersionPart = new(@"\d+", RegexOptions.Compiled);

    /// <summary>실행 중인 버전(csproj 의 &lt;Version&gt;).</summary>
    public static string CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>GitHub 릴리스 페이지를 기본 브라우저로 연다.</summary>
    public static void OpenReleasesPage()
    {
        try
        {
            Process.Start(new ProcessStartInfo(ReleasesUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            App.LogError("릴리스 페이지를 열지 못했습니다.", ex);
        }
    }

    /// <summary>
    /// 최신 릴리스 태그를 조회해 현재 버전과 비교한다.
    /// 실패는 예외 대신 <see cref="UpdateCheckStatus.Failed"/> 로 돌려준다 — 업데이트 확인이
    /// 안 된다고 앱이 멈출 이유는 없다.
    /// </summary>
    public async Task<UpdateCheckResult> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

            // GitHub API 는 User-Agent 가 없으면 403 을 준다.
            http.DefaultRequestHeaders.UserAgent.Add(
                new ProductInfoHeaderValue(Repository, CurrentVersion));
            http.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using var response = await http.GetAsync(LatestApiUrl, ct).ConfigureAwait(false);

            // 아직 릴리스를 한 번도 안 올렸으면 404 가 온다 — 오류가 아니라 정상 상태다.
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return new UpdateCheckResult(UpdateCheckStatus.NoRelease, null, ReleasesUrl);

            if (!response.IsSuccessStatusCode)
            {
                App.LogError($"업데이트 확인 실패: HTTP {(int)response.StatusCode}");
                return new UpdateCheckResult(UpdateCheckStatus.Failed, null, ReleasesUrl);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

            if (!json.RootElement.TryGetProperty("tag_name", out var tagElement))
                return new UpdateCheckResult(UpdateCheckStatus.Failed, null, ReleasesUrl);

            var tag = tagElement.GetString() ?? string.Empty;
            var latest = tag.TrimStart('v', 'V');
            var url = json.RootElement.TryGetProperty("html_url", out var urlElement)
                ? urlElement.GetString() ?? ReleasesUrl
                : ReleasesUrl;

            var newer = Compare(latest, CurrentVersion) > 0;
            return new UpdateCheckResult(
                newer ? UpdateCheckStatus.UpdateAvailable : UpdateCheckStatus.UpToDate,
                latest, url);
        }
        catch (Exception ex)
        {
            App.LogError("업데이트 확인 실패", ex);
            return new UpdateCheckResult(UpdateCheckStatus.Failed, null, ReleasesUrl);
        }
    }

    /// <summary>
    /// "1.2.10" 처럼 점으로 나뉜 버전을 숫자 단위로 비교한다.
    /// 문자열 비교를 쓰면 "1.2.10" &lt; "1.2.9" 가 되어 버린다.
    /// </summary>
    internal static int Compare(string a, string b)
    {
        var left = Parts(a);
        var right = Parts(b);
        var count = Math.Max(left.Length, right.Length);

        for (var i = 0; i < count; i++)
        {
            var l = i < left.Length ? left[i] : 0;
            var r = i < right.Length ? right[i] : 0;
            if (l != r) return l.CompareTo(r);
        }
        return 0;

        static int[] Parts(string v) => VersionPart.Matches(v)
            .Select(m => int.TryParse(m.Value, out var n) ? n : 0)
            .ToArray();
    }
}
