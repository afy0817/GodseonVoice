using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace GodseonVoice.Infrastructure;

/// <summary>
/// 라이선스 · 서드파티 고지를 앱 안에서 읽기 좋게 보여 주기 위한 최소 Markdown 렌더러.
///
/// 서드파티 라이브러리를 새로 들이지 않으려고 직접 만들었고, 이 프로젝트의 문서가 실제로 쓰는
/// 문법만 처리한다: 제목(#~####) · 굵게 · 인라인 코드 · 링크 · 목록 · 인용 · 코드 블록 · 표 · 구분선.
/// 처리하지 못하는 표기는 원문 그대로 보여 준다(고지 문서라 내용이 사라지면 안 된다).
///
/// 색은 전부 <c>DynamicResource</c> 로 잡아 테마를 따라간다.
/// </summary>
public static class MarkdownRenderer
{
    private static readonly Regex InlineCode = new(@"`([^`]+)`", RegexOptions.Compiled);
    private static readonly Regex Bold = new(@"\*\*([^*]+)\*\*", RegexOptions.Compiled);
    private static readonly Regex Link = new(@"\[([^\]]+)\]\(([^)]+)\)", RegexOptions.Compiled);
    private static readonly Regex AutoLink = new(@"<((?:https?|mailto):[^>]+)>", RegexOptions.Compiled);
    private static readonly Regex Heading = new(@"^(#{1,4})\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex Bullet = new(@"^[-*]\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex Numbered = new(@"^(\d+)\.\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex TableDivider = new(@"^\|[\s:|-]+\|$", RegexOptions.Compiled);

    /// <summary>Markdown 텍스트를 FlowDocument 로 바꾼다. 링크는 기본 브라우저로 연다.</summary>
    public static FlowDocument Render(string markdown)
    {
        var doc = new FlowDocument
        {
            PagePadding = new Thickness(0),
            LineHeight = 20,
            IsOptimalParagraphEnabled = false,
        };
        doc.SetResourceReference(FlowDocument.FontFamilyProperty, "AppFont");
        doc.SetResourceReference(TextElement.ForegroundProperty, "MdOnSurfaceBrush");
        doc.FontSize = 13;

        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var i = 0;

        while (i < lines.Length)
        {
            var line = lines[i];

            // ── 코드 블록 ``` ~ ``` ─────────────────────────────────────
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                var code = new StringBuilder();
                i++;
                while (i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    code.AppendLine(lines[i]);
                    i++;
                }
                i++; // 닫는 ```
                doc.Blocks.Add(CodeBlock(code.ToString().TrimEnd()));
                continue;
            }

            // ── 표 ─────────────────────────────────────────────────────
            if (line.StartsWith('|') && i + 1 < lines.Length && TableDivider.IsMatch(lines[i + 1].Trim()))
            {
                var rows = new List<string[]>();
                var header = SplitRow(line);
                i += 2; // 헤더 + 구분선
                while (i < lines.Length && lines[i].StartsWith('|'))
                {
                    rows.Add(SplitRow(lines[i]));
                    i++;
                }
                doc.Blocks.Add(BuildTable(header, rows));
                continue;
            }

            // ── 구분선 ─────────────────────────────────────────────────
            if (line.Trim() is "---" or "***" or "___")
            {
                doc.Blocks.Add(Divider());
                i++;
                continue;
            }

            // ── 빈 줄 ──────────────────────────────────────────────────
            if (line.Trim().Length == 0) { i++; continue; }

            // ── 제목 ───────────────────────────────────────────────────
            var h = Heading.Match(line);
            if (h.Success)
            {
                doc.Blocks.Add(HeadingBlock(h.Groups[1].Value.Length, h.Groups[2].Value));
                i++;
                continue;
            }

            // ── 인용(>) — 연속된 줄을 하나로 묶는다 ─────────────────────
            if (line.StartsWith('>'))
            {
                var quote = new StringBuilder();
                while (i < lines.Length && lines[i].StartsWith('>'))
                {
                    quote.Append(lines[i].TrimStart('>').Trim()).Append(' ');
                    i++;
                }
                doc.Blocks.Add(QuoteBlock(quote.ToString().Trim()));
                continue;
            }

            // ── 목록 ───────────────────────────────────────────────────
            var bullet = Bullet.Match(line);
            var numbered = Numbered.Match(line);
            if (bullet.Success || numbered.Success)
            {
                var marker = bullet.Success ? "•" : numbered.Groups[1].Value + ".";
                var content = bullet.Success ? bullet.Groups[1].Value : numbered.Groups[2].Value;
                doc.Blocks.Add(ListItemBlock(marker, content));
                i++;
                continue;
            }

            // ── 일반 문단 — 이어지는 줄을 하나로 합친다 ─────────────────
            var para = new StringBuilder(line.Trim());
            i++;
            while (i < lines.Length && lines[i].Trim().Length > 0
                   && !lines[i].StartsWith('|') && !lines[i].StartsWith('>')
                   && !Heading.IsMatch(lines[i]) && !Bullet.IsMatch(lines[i])
                   && !Numbered.IsMatch(lines[i])
                   && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal)
                   && lines[i].Trim() is not ("---" or "***" or "___"))
            {
                para.Append(' ').Append(lines[i].Trim());
                i++;
            }
            var p = new Paragraph { Margin = new Thickness(0, 0, 0, 10) };
            AddInlines(p.Inlines, para.ToString());
            doc.Blocks.Add(p);
        }

        return doc;
    }

    // ── 블록 만들기 ─────────────────────────────────────────────────────

    private static Block HeadingBlock(int level, string text)
    {
        var p = new Paragraph
        {
            FontSize = level switch { 1 => 20, 2 => 17, 3 => 15, _ => 13.5 },
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, level <= 2 ? 18 : 14, 0, 8),
        };
        if (level <= 2) p.SetResourceReference(TextElement.ForegroundProperty, "MdAccentBrush");
        AddInlines(p.Inlines, text);
        return p;
    }

    private static Block CodeBlock(string code)
    {
        var p = new Paragraph(new Run(code))
        {
            Margin = new Thickness(0, 0, 0, 12),
            Padding = new Thickness(12, 10, 12, 10),
            FontSize = 12,
        };
        p.SetResourceReference(TextElement.FontFamilyProperty, "MonoFont");
        p.SetResourceReference(TextElement.BackgroundProperty, "MdSurfaceHighBrush");
        return p;
    }

    private static Block QuoteBlock(string text)
    {
        var p = new Paragraph
        {
            Margin = new Thickness(0, 0, 0, 12),
            Padding = new Thickness(12, 8, 12, 8),
            BorderThickness = new Thickness(3, 0, 0, 0),
            FontSize = 12.5,
        };
        p.SetResourceReference(Block.BorderBrushProperty, "MdAccentBrush");
        p.SetResourceReference(TextElement.BackgroundProperty, "MdSurfaceHighBrush");
        AddInlines(p.Inlines, text);
        return p;
    }

    private static Block ListItemBlock(string marker, string content)
    {
        var p = new Paragraph
        {
            Margin = new Thickness(14, 0, 0, 5),
            TextIndent = -14,
        };
        p.Inlines.Add(new Run(marker + "  "));
        AddInlines(p.Inlines, content);
        return p;
    }

    private static Block Divider()
    {
        var p = new Paragraph
        {
            Margin = new Thickness(0, 10, 0, 16),
            BorderThickness = new Thickness(0, 0, 0, 1),
        };
        p.SetResourceReference(Block.BorderBrushProperty, "MdDividerBrush");
        return p;
    }

    private static string[] SplitRow(string line)
        => line.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();

    private static Block BuildTable(string[] header, List<string[]> rows)
    {
        var columns = Math.Max(header.Length, rows.Count > 0 ? rows.Max(r => r.Length) : 0);
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 14) };
        for (var c = 0; c < columns; c++) table.Columns.Add(new TableColumn());

        var group = new TableRowGroup();
        table.RowGroups.Add(group);

        group.Rows.Add(BuildRow(header, columns, isHeader: true));
        foreach (var r in rows) group.Rows.Add(BuildRow(r, columns, isHeader: false));
        return table;
    }

    private static TableRow BuildRow(string[] cells, int columns, bool isHeader)
    {
        var row = new TableRow();
        for (var c = 0; c < columns; c++)
        {
            var para = new Paragraph { Margin = new Thickness(0), FontSize = 12.5 };
            AddInlines(para.Inlines, c < cells.Length ? cells[c] : string.Empty);

            var cell = new TableCell(para)
            {
                Padding = new Thickness(10, 7, 10, 7),
                BorderThickness = new Thickness(0, 0, 0, 1),
            };
            cell.SetResourceReference(TableCell.BorderBrushProperty, "MdDividerBrush");
            if (isHeader)
            {
                para.FontWeight = FontWeights.SemiBold;
                cell.SetResourceReference(TextElement.BackgroundProperty, "MdSurfaceHighBrush");
            }
            row.Cells.Add(cell);
        }
        return row;
    }

    // ── 인라인 서식 ─────────────────────────────────────────────────────

    /// <summary>굵게 · 인라인 코드 · 링크를 순서대로 처리한다. 못 알아본 문법은 글자 그대로 남는다.</summary>
    private static void AddInlines(InlineCollection target, string text)
    {
        // &lt; 같은 HTML 엔티티는 원문 그대로 두면 읽기 어려워 되돌린다.
        text = text.Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&");

        foreach (var (kind, value, extra) in Tokenize(text))
        {
            switch (kind)
            {
                case TokenKind.Code:
                    var code = new Run(value) { FontSize = 12 };
                    code.SetResourceReference(TextElement.FontFamilyProperty, "MonoFont");
                    code.SetResourceReference(TextElement.BackgroundProperty, "MdSurfaceHighBrush");
                    target.Add(code);
                    break;

                case TokenKind.Bold:
                    target.Add(new Run(value) { FontWeight = FontWeights.SemiBold });
                    break;

                case TokenKind.Link:
                    var link = new Hyperlink(new Run(value)) { NavigateUri = SafeUri(extra) };
                    link.SetResourceReference(TextElement.ForegroundProperty, "MdAccentBrush");
                    link.RequestNavigate += OnNavigate;
                    target.Add(link);
                    break;

                default:
                    target.Add(new Run(value));
                    break;
            }
        }
    }

    private enum TokenKind { Text, Bold, Code, Link }

    /// <summary>인라인 문법을 앞에서부터 훑어 토큰으로 쪼갠다.</summary>
    private static List<(TokenKind Kind, string Value, string Extra)> Tokenize(string text)
    {
        var result = new List<(TokenKind, string, string)>();
        var pos = 0;

        while (pos < text.Length)
        {
            var code = InlineCode.Match(text, pos);
            var bold = Bold.Match(text, pos);
            var link = Link.Match(text, pos);
            var auto = AutoLink.Match(text, pos);

            var next = new[] { code, bold, link, auto }.Where(m => m.Success)
                .OrderBy(m => m.Index).FirstOrDefault();

            if (next is null)
            {
                result.Add((TokenKind.Text, text[pos..], string.Empty));
                break;
            }

            if (next.Index > pos) result.Add((TokenKind.Text, text[pos..next.Index], string.Empty));

            if (next == code) result.Add((TokenKind.Code, next.Groups[1].Value, string.Empty));
            else if (next == bold) result.Add((TokenKind.Bold, next.Groups[1].Value, string.Empty));
            else if (next == link) result.Add((TokenKind.Link, next.Groups[1].Value, next.Groups[2].Value));
            else result.Add((TokenKind.Link, next.Groups[1].Value, next.Groups[1].Value));

            pos = next.Index + next.Length;
        }

        return result;
    }

    /// <summary>파일 경로 같은 상대 링크는 열지 않는다(http/https/mailto 만 허용).</summary>
    private static Uri? SafeUri(string target)
        => Uri.TryCreate(target, UriKind.Absolute, out var uri)
           && uri.Scheme is "http" or "https" or "mailto"
            ? uri
            : null;

    private static void OnNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        e.Handled = true;
        if (e.Uri is null) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            App.LogError($"링크를 열지 못했습니다: {e.Uri}", ex);
        }
    }
}
