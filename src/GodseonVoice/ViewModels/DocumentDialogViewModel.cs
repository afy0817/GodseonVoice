using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Documents;
using CommunityToolkit.Mvvm.ComponentModel;
using GodseonVoice.Infrastructure;

namespace GodseonVoice.ViewModels;

/// <summary>
/// 라이선스 전문 · 서드파티 고지처럼 긴 문서를 앱 안에서 보여 주는 다이얼로그.
///
/// 원본이 Markdown 이라 그대로 띄우면 `###` · `**` · 표 기호가 노출된다.
/// <see cref="MarkdownRenderer"/> 로 서식을 살려 렌더링하고, 임베드된 원본을 읽으므로
/// 저장소의 문서와 화면이 어긋나지 않는다.
/// </summary>
public sealed class DocumentDialogViewModel : ObservableObject
{
    private string _title = string.Empty;
    private FlowDocument? _document;

    public string Title
    {
        get => _title;
        private set => SetProperty(ref _title, value);
    }

    /// <summary>렌더링된 문서. <c>FlowDocumentScrollViewer</c> 가 그대로 표시한다.</summary>
    public FlowDocument? Document
    {
        get => _document;
        private set => SetProperty(ref _document, value);
    }

    /// <summary>임베드 리소스를 읽어 채운다. 실패해도 예외를 던지지 않고 안내 문구를 보여 준다.</summary>
    public void Load(string resourceName, string title)
    {
        Title = title;
        Document = MarkdownRenderer.Render(ReadEmbedded(resourceName));
    }

    /// <summary>
    /// 서드파티 고지 + <c>licenses/</c> 의 라이선스 전문을 이어 붙여 보여 준다.
    ///
    /// 배포물이 실행 파일 하나뿐이라 원문이 파일로 따라가지 않는다. 그래서 원문을 전부 앱 안에 넣고
    /// 여기서 읽을 수 있게 한다 — Apache-2.0 §4(a)(사본 제공) · MIT(모든 복제본에 허가 문구) ·
    /// SIL OFL 1.1 §2(바이너리에 넣되 사용자가 쉽게 볼 수 있을 것)를 이 화면으로 충족한다.
    /// </summary>
    public void LoadNotices(string resourceName, string title)
    {
        Title = title;

        var text = new StringBuilder(ReadEmbedded(resourceName));
        var asm = Assembly.GetExecutingAssembly();

        // 리소스 이름 순서가 곧 표시 순서다. 파일을 추가하면 자동으로 따라온다.
        var names = asm.GetManifestResourceNames()
            .Where(n => n.StartsWith(LicensePrefix, StringComparison.Ordinal))
            .OrderBy(n => n, StringComparer.Ordinal);

        text.AppendLine().AppendLine("---").AppendLine();
        text.AppendLine("# 라이선스 전문");
        text.AppendLine();
        text.AppendLine("위 항목들이 따르는 라이선스의 원문입니다. 저장소의 `licenses/` 폴더와 같은 내용입니다.");

        foreach (var name in names)
        {
            var title2 = name[LicensePrefix.Length..];
            if (title2.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                title2 = title2[..^4];

            text.AppendLine().AppendLine("---").AppendLine();
            text.AppendLine($"## {title2}");
            text.AppendLine();

            // 전문은 원문 그대로 보여야 하므로 코드 블록에 넣어 Markdown 해석을 막는다.
            text.AppendLine("```");
            text.AppendLine(ReadEmbedded(name).TrimEnd());
            text.AppendLine("```");
        }

        Document = MarkdownRenderer.Render(text.ToString());
    }

    private const string LicensePrefix = "GodseonVoice.licenses.";

    private static string ReadEmbedded(string resourceName)
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream(resourceName);
            if (stream is null) return Loc.T("Str.About.ResourceMissing");

            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex)
        {
            App.LogError($"문서를 읽지 못했습니다: {resourceName}", ex);
            return Loc.T("Str.About.ResourceMissing");
        }
    }
}
