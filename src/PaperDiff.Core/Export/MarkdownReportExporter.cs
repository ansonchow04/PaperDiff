using System.Net;
using System.Text;
using PaperDiff.Core.Models;

namespace PaperDiff.Core.Export;

public sealed class MarkdownReportExporter
{
    public string Build(DiffResult result)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# PaperDiff 文档对比报告");
        sb.AppendLine();
        AppendFileTable(sb, result);
        sb.AppendLine();
        sb.AppendLine("## 差异摘要");
        sb.AppendLine();
        sb.AppendLine($"- {result.Statistics.SummaryText}");
        sb.AppendLine($"- 新增字符：{result.Statistics.AddedCharacters}；删除字符：{result.Statistics.RemovedCharacters}");
        sb.AppendLine($"- 旧版：{result.Statistics.OldParagraphs} 段 / {result.Statistics.OldWords} 词；" +
                      $"新版：{result.Statistics.NewParagraphs} 段 / {result.Statistics.NewWords} 词");
        sb.AppendLine($"- 已审查：{result.Rows.Count(r => r.IsReviewed && r.IsChanged)} / {result.Statistics.ChangedRows}");
        sb.AppendLine();
        sb.AppendLine($"**比较选项：** {result.Options.Describe()}");
        sb.AppendLine();
        sb.AppendLine($"**生成时间：** {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}  ");
        sb.AppendLine($"**引擎：** PaperDiff {result.EngineVersion}（确定性本地算法，不使用 LLM）");
        sb.AppendLine();

        AppendIssues(sb, result);
        AppendChanges(sb, result);

        sb.AppendLine("## 工具说明");
        sb.AppendLine();
        sb.AppendLine("本报告完全由 PaperDiff 在本地生成，未上传文档、未调用网络服务。");
        sb.AppendLine("报告中的段落位置以 Word 正文块序号为准；页码会随排版变化，因此不作为定位依据。");
        sb.AppendLine();
        return sb.ToString();
    }

    public void Export(DiffResult result, string outputPath)
    {
        EnsureSafeOutput(outputPath);
        File.WriteAllText(outputPath, Build(result), new UTF8Encoding(false));
    }

    private static void AppendFileTable(StringBuilder sb, DiffResult result)
    {
        sb.AppendLine("| | 旧版（Original） | 新版（Revised） |");
        sb.AppendLine("|---|---|---|");
        sb.AppendLine($"| 文件 | {EscapeCell(result.OldDocument.FileName)} | {EscapeCell(result.NewDocument.FileName)} |");
        sb.AppendLine($"| SHA-256 | `{result.OldDocument.Sha256}` | `{result.NewDocument.Sha256}` |");
        sb.AppendLine($"| 大小 | {result.OldDocument.FileSize:N0} 字节 | {result.NewDocument.FileSize:N0} 字节 |");
        sb.AppendLine($"| 作者 | {EscapeCell(result.OldDocument.Author ?? "—")} | {EscapeCell(result.NewDocument.Author ?? "—")} |");
        sb.AppendLine($"| 修改时间 | {FormatDate(result.OldDocument.Modified)} | {FormatDate(result.NewDocument.Modified)} |");
    }

    private static void AppendIssues(StringBuilder sb, DiffResult result)
    {
        sb.AppendLine("## 覆盖范围与提示");
        sb.AppendLine();
        if (result.Issues.Count == 0)
        {
            sb.AppendLine("未检测到需要特别提示的文档元素。");
        }
        else
        {
            foreach (var issue in result.Issues
                         .OrderBy(i => i.Level == IssueLevel.Unsupported ? 0 : i.Level == IssueLevel.Warning ? 1 : 2))
            {
                var badge = issue.Level switch
                {
                    IssueLevel.Unsupported => "不支持/有限支持",
                    IssueLevel.Warning => "注意",
                    _ => "信息"
                };
                sb.AppendLine($"- **[{badge}]** {EscapeMarkdown(issue.Message)}");
            }
        }
        sb.AppendLine();
    }

    private static void AppendChanges(StringBuilder sb, DiffResult result)
    {
        sb.AppendLine("## 修改明细");
        sb.AppendLine();
        var changes = result.ChangedRows.ToList();
        if (changes.Count == 0)
        {
            sb.AppendLine("在当前比较选项下未发现差异。");
            sb.AppendLine();
            return;
        }

        var index = 0;
        foreach (var row in changes)
        {
            index++;
            var title = string.IsNullOrWhiteSpace(row.SectionPath) ? "前置内容" : row.SectionPath;
            sb.AppendLine($"### {index}. {EscapeMarkdown(row.ChangeType.ToDisplayName())} · {EscapeMarkdown(title)}");
            sb.AppendLine();
            sb.AppendLine($"- 类型：{EscapeMarkdown(row.Categories.ToDisplayNames())}");
            sb.AppendLine($"- 位置：旧版块 #{row.OldBlock?.Index.ToString() ?? "—"} / 新版块 #{row.NewBlock?.Index.ToString() ?? "—"}");
            sb.AppendLine($"- 审查状态：{(row.IsReviewed ? "已审查" : "待审查")}");
            if (row.MoveGroupId is not null)
            {
                sb.AppendLine($"- 移动：{(row.IsMoveSource ? "移出" : "移入")}，关联行 #{row.MoveCounterpartRowIndex?.ToString() ?? "—"}");
            }
            sb.AppendLine();

            if (row.InlineDiff is not null)
            {
                AppendInlineDiff(sb, row.InlineDiff);
            }
            else
            {
                if (!string.IsNullOrEmpty(row.OldDisplayText))
                {
                    sb.AppendLine("**原文**");
                    sb.AppendLine();
                    AppendPre(sb, row.OldDisplayText);
                    sb.AppendLine();
                }
                if (!string.IsNullOrEmpty(row.NewDisplayText))
                {
                    sb.AppendLine("**修改后**");
                    sb.AppendLine();
                    AppendPre(sb, row.NewDisplayText);
                    sb.AppendLine();
                }
            }

            if (row.TableDiff is not null)
                AppendTableDiff(sb, row.TableDiff);

            if (row.Details.Count > 0)
            {
                sb.AppendLine("**元素级变化**");
                sb.AppendLine();
                foreach (var detail in row.Details)
                {
                    var oldValue = string.IsNullOrWhiteSpace(detail.OldValue) ? "—" : EscapeMarkdown(detail.OldValue);
                    var newValue = string.IsNullOrWhiteSpace(detail.NewValue) ? "—" : EscapeMarkdown(detail.NewValue);
                    sb.AppendLine($"- {EscapeMarkdown(detail.Label)}：{oldValue} → {newValue}");
                }
                sb.AppendLine();
            }
        }
    }

    private static void AppendInlineDiff(StringBuilder sb, InlineDiff diff)
    {
        var oldTokens = diff.OldTokens.Where(t => t.Kind != DiffTokenKind.Inserted).ToList();
        var newTokens = diff.NewTokens.Where(t => t.Kind != DiffTokenKind.Deleted).ToList();
        sb.AppendLine("**原文**");
        sb.AppendLine();
        AppendPre(sb, diff.OldText);
        sb.AppendLine();
        sb.AppendLine("**修改后**");
        sb.AppendLine();
        AppendPre(sb, diff.NewText);
        sb.AppendLine();
        if (oldTokens.Count > 0 || newTokens.Count > 0)
        {
            sb.AppendLine("**行内差异**");
            sb.AppendLine();
            sb.AppendLine("原文：");
            sb.AppendLine();
            sb.AppendLine(TokensToMarkdown(oldTokens, true));
            sb.AppendLine();
            sb.AppendLine("修改后：");
            sb.AppendLine();
            sb.AppendLine(TokensToMarkdown(newTokens, false));
            sb.AppendLine();
        }
    }

    private static string TokensToMarkdown(List<DiffToken> tokens, bool oldSide)
    {
        var sb = new StringBuilder();
        foreach (var token in tokens)
        {
            var text = EscapeMarkdown(token.Text);
            if (token.Kind == DiffTokenKind.Deleted)
                sb.Append("<del>").Append(text).Append("</del>");
            else if (token.Kind == DiffTokenKind.Inserted)
                sb.Append("<ins>").Append(text).Append("</ins>");
            else if (token.Kind == DiffTokenKind.ObjectChanged)
                sb.Append("<mark>").Append(text).Append("</mark>");
            else if (token.FormatChanged)
                sb.Append("<u>").Append(text).Append("</u>");
            else
                sb.Append(text);
        }
        return sb.ToString();
    }

    private static void AppendTableDiff(StringBuilder sb, TableDiff tableDiff)
    {
        sb.AppendLine("**表格差异**");
        sb.AppendLine();
        sb.AppendLine(tableDiff.Summary);
        sb.AppendLine();
        if (tableDiff.Rows.Count == 0)
            return;

        sb.AppendLine("| 行 | 旧版 | 新版 |");
        sb.AppendLine("|---|---|---|");
        foreach (var row in tableDiff.Rows)
        {
            var oldText = string.Join(" | ", row.Cells.Select(c => c.OldText ?? ""));
            var newText = string.Join(" | ", row.Cells.Select(c => c.NewText ?? ""));
            var marker = row.ChangeType == DiffChangeType.Unchanged ? "" : $" **{row.ChangeType.ToDisplayName()}**";
            sb.AppendLine($"| {row.RowIndex + 1}{marker} | {EscapeCell(oldText)} | {EscapeCell(newText)} |");
        }
        sb.AppendLine();
    }

    private static void AppendPre(StringBuilder sb, string text)
    {
        sb.AppendLine("<pre><code>");
        sb.AppendLine(WebUtility.HtmlEncode(text));
        sb.AppendLine("</code></pre>");
    }

    private static string EscapeMarkdown(string text)
        => text.Replace("\\", "\\\\").Replace("*", "\\*").Replace("_", "\\_").Replace("`", "\\`")
            .Replace("[", "\\[").Replace("]", "\\]").Replace("<", "&lt;").Replace(">", "&gt;");

    private static string EscapeCell(string text)
        => text.Replace("|", "\\|").Replace("\r", " ").Replace("\n", "<br>");

    private static string FormatDate(DateTimeOffset? value)
        => value?.ToString("yyyy-MM-dd HH:mm") ?? "—";

    private static void EnsureSafeOutput(string outputPath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            Directory.CreateDirectory(directory);
    }
}
