using System.Net;
using System.Text;
using PaperDiff.Core.Models;

namespace PaperDiff.Core.Export;

public sealed class HtmlReportExporter
{
    public string Build(DiffResult result)
    {
        var sb = new StringBuilder(64 * 1024);
        sb.AppendLine("<!doctype html>");
        sb.AppendLine("<html lang=\"zh-CN\"><head><meta charset=\"utf-8\">");
        sb.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.AppendLine("<title>PaperDiff 文档对比报告</title>");
        sb.AppendLine("<style>");
        sb.AppendLine(Css);
        sb.AppendLine("</style></head><body>");
        sb.AppendLine("<main class=\"report\">");
        sb.AppendLine("<header class=\"hero\">");
        sb.AppendLine("<div class=\"eyebrow\">PaperDiff · 本地文档对比</div>");
        sb.AppendLine("<h1>文档对比报告</h1>");
        var changeCount = result.Statistics.ChangedRows;
        sb.AppendLine($"<p class=\"subtitle\">{changeCount} 处变化 · 已审查 {result.Rows.Count(r => r.IsReviewed && r.IsChanged)} / {changeCount}</p>");
        sb.AppendLine("</header>");

        AppendFileCards(sb, result);
        AppendSummary(sb, result);
        AppendIssues(sb, result);
        AppendChanges(sb, result);

        sb.AppendLine("<footer>本报告由 PaperDiff 在本地生成。未上传文档、未调用网络服务。引擎版本 " +
                      WebUtility.HtmlEncode(result.EngineVersion) + " · " +
                      DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz") + "</footer>");
        sb.AppendLine("</main></body></html>");
        return sb.ToString();
    }

    public void Export(DiffResult result, string outputPath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(outputPath, Build(result), new UTF8Encoding(false));
    }

    private static void AppendFileCards(StringBuilder sb, DiffResult result)
    {
        sb.AppendLine("<section class=\"file-grid\">");
        AppendFileCard(sb, "旧版 Original", result.OldDocument);
        AppendFileCard(sb, "新版 Revised", result.NewDocument);
        sb.AppendLine("</section>");
    }

    private static void AppendFileCard(StringBuilder sb, string heading, DocumentModel document)
    {
        sb.AppendLine("<article class=\"card file-card\">");
        sb.AppendLine($"<div class=\"card-kicker\">{WebUtility.HtmlEncode(heading)}</div>");
        sb.AppendLine($"<h2>{WebUtility.HtmlEncode(document.FileName)}</h2>");
        sb.AppendLine("<dl>");
        sb.AppendLine($"<dt>SHA-256</dt><dd><code>{WebUtility.HtmlEncode(document.Sha256)}</code></dd>");
        sb.AppendLine($"<dt>大小</dt><dd>{document.FileSize:N0} 字节</dd>");
        sb.AppendLine($"<dt>作者</dt><dd>{WebUtility.HtmlEncode(document.Author ?? "—")}</dd>");
        sb.AppendLine($"<dt>段落 / 词</dt><dd>{document.Statistics.Paragraphs} / {document.Statistics.Words}</dd>");
        sb.AppendLine("</dl></article>");
    }

    private static void AppendSummary(StringBuilder sb, DiffResult result)
    {
        sb.AppendLine("<section class=\"stats\">");
        AppendStat(sb, result.Statistics.ChangedRows.ToString(), "发生变化");
        AppendStat(sb, result.Statistics.AddedRows.ToString(), "新增段落");
        AppendStat(sb, result.Statistics.DeletedRows.ToString(), "删除段落");
        AppendStat(sb, result.Statistics.ModifiedRows.ToString(), "修改段落");
        AppendStat(sb, result.Statistics.MovedRows.ToString(), "移动段落");
        AppendStat(sb, result.Statistics.FormattingOnlyRows.ToString(), "纯格式变化");
        sb.AppendLine("</section>");

        sb.AppendLine("<section class=\"card options\">");
        sb.AppendLine("<div class=\"card-kicker\">比较选项</div>");
        sb.AppendLine($"<p>{WebUtility.HtmlEncode(result.Options.Describe())}</p>");
        sb.AppendLine($"<p class=\"muted\">新增 {result.Statistics.AddedCharacters} 字符 · 删除 {result.Statistics.RemovedCharacters} 字符 · " +
                      $"比较耗时 {result.Timings.TotalMs:F0} ms</p>");
        sb.AppendLine("</section>");
    }

    private static void AppendStat(StringBuilder sb, string value, string label)
    {
        sb.AppendLine($"<div class=\"stat\"><strong>{WebUtility.HtmlEncode(value)}</strong><span>{WebUtility.HtmlEncode(label)}</span></div>");
    }

    private static void AppendIssues(StringBuilder sb, DiffResult result)
    {
        sb.AppendLine("<section class=\"card issues\">");
        sb.AppendLine("<div class=\"card-kicker\">覆盖范围与提示</div>");
        if (result.Issues.Count == 0)
        {
            sb.AppendLine("<p class=\"muted\">未检测到需要特别提示的文档元素。</p>");
        }
        else
        {
            sb.AppendLine("<ul>");
            foreach (var issue in result.Issues
                         .OrderBy(i => i.Level == IssueLevel.Unsupported ? 0 : i.Level == IssueLevel.Warning ? 1 : 2))
            {
                var level = issue.Level switch
                {
                    IssueLevel.Unsupported => "limited",
                    IssueLevel.Warning => "warning",
                    _ => "info"
                };
                sb.AppendLine($"<li class=\"issue {level}\"><span>{WebUtility.HtmlEncode(issue.Level switch { IssueLevel.Unsupported => "有限支持", IssueLevel.Warning => "注意", _ => "信息" })}</span>{WebUtility.HtmlEncode(issue.Message)}</li>");
            }
            sb.AppendLine("</ul>");
        }
        sb.AppendLine("</section>");
    }

    private static void AppendChanges(StringBuilder sb, DiffResult result)
    {
        sb.AppendLine("<section class=\"changes\">");
        sb.AppendLine("<div class=\"section-heading\"><h2>修改明细</h2><span class=\"muted\">按正文顺序</span></div>");
        var changes = result.ChangedRows.ToList();
        if (changes.Count == 0)
        {
            sb.AppendLine("<div class=\"card empty\">在当前比较选项下未发现差异。</div>");
            sb.AppendLine("</section>");
            return;
        }

        var number = 0;
        foreach (var row in changes)
        {
            number++;
            sb.AppendLine("<article class=\"change\">");
            sb.AppendLine("<header class=\"change-head\">");
            sb.AppendLine($"<div><span class=\"badge {BadgeClass(row.ChangeType)}\">{row.ChangeType.ToDisplayName()}</span> " +
                          $"<span class=\"type\">{WebUtility.HtmlEncode(row.Categories.ToDisplayNames())}</span></div>");
            sb.AppendLine($"<span class=\"review {(row.IsReviewed ? "done" : "pending")}\">{(row.IsReviewed ? "已审查" : "待审查")}</span>");
            sb.AppendLine("</header>");
            sb.AppendLine($"<div class=\"section-path\">#{number} · {WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(row.SectionPath) ? "前置内容" : row.SectionPath)}</div>");
            sb.AppendLine($"<div class=\"location\">旧版块 #{row.OldBlock?.Index.ToString() ?? "—"} · 新版块 #{row.NewBlock?.Index.ToString() ?? "—"}" +
                          (row.MoveGroupId is null ? "" : $" · 移动关联 #{row.MoveCounterpartRowIndex?.ToString() ?? "—"}") + "</div>");

            if (row.InlineDiff is not null)
            {
                AppendInline(sb, row.InlineDiff);
            }
            else
            {
                sb.AppendLine("<div class=\"side-by-side\">");
                AppendSide(sb, "原文", row.OldDisplayText, "old");
                AppendSide(sb, "修改后", row.NewDisplayText, "new");
                sb.AppendLine("</div>");
            }

            if (row.TableDiff is not null)
                AppendTable(sb, row.TableDiff);

            if (row.Details.Count > 0)
            {
                sb.AppendLine("<details class=\"details\" open><summary>元素级变化</summary><ul>");
                foreach (var detail in row.Details)
                {
                    sb.AppendLine($"<li><strong>{WebUtility.HtmlEncode(detail.Label)}</strong>：" +
                                  $"{WebUtility.HtmlEncode(detail.OldValue ?? "—")} <span class=\"arrow\">→</span> " +
                                  $"{WebUtility.HtmlEncode(detail.NewValue ?? "—")}</li>");
                }
                sb.AppendLine("</ul></details>");
            }
            sb.AppendLine("</article>");
        }
        sb.AppendLine("</section>");
    }

    private static void AppendInline(StringBuilder sb, InlineDiff diff)
    {
        sb.AppendLine("<div class=\"side-by-side\">");
        sb.AppendLine("<div class=\"side old\"><div class=\"side-label\">原文</div><div class=\"prose\">" +
                      RenderTokens(diff.OldTokens.Where(t => t.Kind != DiffTokenKind.Inserted), true) + "</div></div>");
        sb.AppendLine("<div class=\"side new\"><div class=\"side-label\">修改后</div><div class=\"prose\">" +
                      RenderTokens(diff.NewTokens.Where(t => t.Kind != DiffTokenKind.Deleted), false) + "</div></div>");
        sb.AppendLine("</div>");
    }

    private static string RenderTokens(IEnumerable<DiffToken> tokens, bool oldSide)
    {
        var sb = new StringBuilder();
        foreach (var token in tokens)
        {
            var text = WebUtility.HtmlEncode(token.Text).Replace("\n", "<br>");
            var classes = new List<string>();
            if (token.Kind == DiffTokenKind.Deleted) classes.Add("del");
            if (token.Kind == DiffTokenKind.Inserted) classes.Add("ins");
            if (token.Kind == DiffTokenKind.ObjectChanged) classes.Add("object-changed");
            if (token.IsObject) classes.Add("object");
            if (token.FormatChanged) classes.Add("fmt");
            if (token.IsSuperscript) classes.Add("sup");
            if (token.IsSubscript) classes.Add("sub");
            var classAttribute = classes.Count > 0 ? $" class=\"{string.Join(' ', classes)}\"" : "";
            var title = token.FormatChanged ? " title=\"字符格式发生变化\"" : "";
            sb.Append($"<span{classAttribute}{title}>{text}</span>");
        }
        return sb.ToString();
    }

    private static void AppendSide(StringBuilder sb, string label, string text, string kind)
    {
        sb.AppendLine($"<div class=\"side {kind}\"><div class=\"side-label\">{label}</div><div class=\"prose\">" +
                      (string.IsNullOrEmpty(text) ? "<span class=\"empty-text\">（空）</span>" : WebUtility.HtmlEncode(text).Replace("\n", "<br>")) +
                      "</div></div>");
    }

    private static void AppendTable(StringBuilder sb, TableDiff table)
    {
        sb.AppendLine("<details class=\"details\" open><summary>表格差异</summary>");
        sb.AppendLine($"<p class=\"muted\">{WebUtility.HtmlEncode(table.Summary)}</p>");
        if (table.Rows.Count == 0)
        {
            sb.AppendLine("</details>");
            return;
        }
        sb.AppendLine("<div class=\"table-wrap\"><table class=\"table-diff\"><thead><tr><th>行</th><th>原文</th><th>修改后</th></tr></thead><tbody>");
        foreach (var row in table.Rows)
        {
            var oldCells = string.Join(" | ", row.Cells.Select(c => c.OldText ?? ""));
            var newCells = string.Join(" | ", row.Cells.Select(c => c.NewText ?? ""));
            var rowClass = row.ChangeType == DiffChangeType.Unchanged ? "" : "changed";
            sb.AppendLine($"<tr class=\"{rowClass}\"><td>{row.RowIndex + 1}</td>" +
                          $"<td class=\"old\">{WebUtility.HtmlEncode(oldCells).Replace("\n", "<br>")}</td>" +
                          $"<td class=\"new\">{WebUtility.HtmlEncode(newCells).Replace("\n", "<br>")}</td></tr>");
        }
        sb.AppendLine("</tbody></table></div></details>");
    }

    private static string BadgeClass(DiffChangeType type) => type switch
    {
        DiffChangeType.Added => "added",
        DiffChangeType.Deleted => "deleted",
        DiffChangeType.Moved => "moved",
        DiffChangeType.Modified => "modified",
        _ => "unchanged"
    };

    private const string Css = """
:root { --bg:#f6f7f9; --panel:#ffffff; --ink:#202124; --muted:#6b7280; --line:#e5e7eb;
        --green:#0f7b3f; --green-bg:#dcfce7; --red:#b42318; --red-bg:#fee4e2;
        --amber:#92400e; --amber-bg:#fef3c7; --blue:#1d4ed8; --blue-bg:#dbeafe; }
* { box-sizing: border-box; }
body { margin:0; background:var(--bg); color:var(--ink); font-family:"Segoe UI","Microsoft YaHei",sans-serif;
       font-size:15px; line-height:1.65; }
.report { max-width:1120px; margin:0 auto; padding:40px 28px 64px; }
.hero { padding:18px 0 28px; border-bottom:1px solid var(--line); margin-bottom:26px; }
.eyebrow { color:var(--blue); font-weight:650; font-size:13px; letter-spacing:.04em; }
h1 { font-size:38px; line-height:1.2; margin:10px 0 8px; letter-spacing:-.02em; }
.subtitle { margin:0; color:var(--muted); }
h2 { font-size:22px; margin:0 0 12px; }
.card { background:var(--panel); border:1px solid var(--line); border-radius:12px; padding:18px 20px; }
.file-grid { display:grid; grid-template-columns:1fr 1fr; gap:14px; }
.file-card h2 { font-size:18px; overflow-wrap:anywhere; margin-bottom:10px; }
.card-kicker { color:var(--muted); font-size:12px; text-transform:uppercase; letter-spacing:.08em; margin-bottom:6px; }
dl { display:grid; grid-template-columns:72px 1fr; gap:4px 10px; margin:0; font-size:13px; }
dt { color:var(--muted); } dd { margin:0; overflow-wrap:anywhere; }
code { font-family:Consolas,monospace; font-size:12px; }
.stats { display:grid; grid-template-columns:repeat(6,1fr); gap:10px; margin:18px 0; }
.stat { background:var(--panel); border:1px solid var(--line); border-radius:10px; padding:12px 14px; }
.stat strong { display:block; font-size:24px; line-height:1.2; }
.stat span { color:var(--muted); font-size:12px; }
.options { margin-bottom:18px; }
.muted { color:var(--muted); }
.issues { margin-bottom:26px; }
.issues ul { margin:8px 0 0; padding-left:0; list-style:none; }
.issue { padding:9px 11px; border-radius:8px; margin:7px 0; background:#f8fafc; border-left:3px solid var(--line); }
.issue span { display:inline-block; min-width:64px; font-weight:650; margin-right:9px; font-size:12px; }
.issue.warning { border-left-color:#d97706; background:#fffbeb; }
.issue.limited { border-left-color:#dc2626; background:#fef2f2; }
.issue.info { border-left-color:#2563eb; background:#eff6ff; }
.section-heading { display:flex; align-items:baseline; justify-content:space-between; margin:26px 0 12px; }
.change { background:var(--panel); border:1px solid var(--line); border-radius:12px; margin:12px 0; overflow:hidden; }
.change-head { display:flex; align-items:center; justify-content:space-between; padding:12px 18px 0; }
.badge { display:inline-block; border-radius:999px; padding:2px 9px; font-size:12px; font-weight:650; }
.badge.added { background:var(--green-bg); color:var(--green); }
.badge.deleted { background:var(--red-bg); color:var(--red); }
.badge.modified { background:var(--blue-bg); color:var(--blue); }
.badge.moved { background:#ede9fe; color:#6d28d9; }
.type { color:var(--muted); font-size:12px; }
.review { font-size:12px; color:var(--amber); }
.review.done { color:var(--green); }
.section-path { padding:4px 18px 0; font-weight:650; }
.location { padding:0 18px 10px; color:var(--muted); font-size:12px; }
.side-by-side { display:grid; grid-template-columns:1fr 1fr; border-top:1px solid var(--line); }
.side { min-width:0; padding:14px 18px 18px; }
.side + .side { border-left:1px solid var(--line); }
.side-label { font-size:12px; color:var(--muted); margin-bottom:7px; }
.prose { white-space:pre-wrap; overflow-wrap:anywhere; font-size:14px; }
.side.old .prose { background:linear-gradient(90deg,transparent,transparent); }
.del { background:var(--red-bg); color:var(--red); text-decoration:line-through; border-radius:2px; }
.ins { background:var(--green-bg); color:var(--green); border-radius:2px; }
.object { border:1px dashed #9ca3af; border-radius:4px; padding:0 2px; background:#f8fafc; font-size:12px; }
.object-changed { background:var(--amber-bg); border-color:#d97706; }
.fmt { text-decoration:underline; text-decoration-style:dotted; text-decoration-color:#d97706; }
.sup { vertical-align:super; font-size:85%; } .sub { vertical-align:sub; font-size:85%; }
.empty-text { color:#9ca3af; font-style:italic; }
.details { border-top:1px solid var(--line); padding:10px 18px 14px; }
.details summary { cursor:pointer; font-weight:650; font-size:13px; }
.details ul { margin:8px 0 0; padding-left:20px; font-size:13px; }
.arrow { color:var(--muted); margin:0 3px; }
.table-wrap { overflow-x:auto; }
.table-diff { border-collapse:collapse; width:100%; font-size:12px; }
.table-diff th, .table-diff td { border:1px solid var(--line); padding:5px 7px; text-align:left; vertical-align:top; }
.table-diff th { background:#f8fafc; }
.table-diff tr.changed td:first-child { color:var(--blue); font-weight:650; }
.table-diff td.old { background:#fff7f6; } .table-diff td.new { background:#f5fdf8; }
.empty { color:var(--muted); }
footer { color:var(--muted); font-size:12px; border-top:1px solid var(--line); margin-top:28px; padding-top:16px; }
@media (max-width:760px) {
  .file-grid,.side-by-side,.stats { grid-template-columns:1fr; }
  .side + .side { border-left:0; border-top:1px solid var(--line); }
  .stats { grid-template-columns:repeat(2,1fr); }
  h1 { font-size:30px; }
  .report { padding:24px 16px 48px; }
}
@media print {
  body { background:#fff; } .report { max-width:none; padding:0; }
  .change,.card,.stat { break-inside:avoid; box-shadow:none; }
}
""";
}
