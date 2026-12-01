using System.Diagnostics;
using System.Text;
using PaperDiff.Core.Diff;
using PaperDiff.Core.Docx;
using PaperDiff.Core.Export;
using PaperDiff.Core.Models;

Console.OutputEncoding = Encoding.UTF8;
if (args.Length == 0)
{
    PrintUsage();
    return 1;
}

try
{
    return args[0].ToLowerInvariant() switch
    {
        "inspect" => RunInspect(args.Skip(1).ToArray()),
        "compare" => RunCompare(args.Skip(1).ToArray()),
        "benchmark" => RunBenchmark(args.Skip(1).ToArray()),
        "report" => RunReport(args.Skip(1).ToArray()),
        "redline" => RunRedline(args.Skip(1).ToArray()),
        "help" or "--help" or "-h" => PrintUsage(),
        _ => Unknown(args[0])
    };
}
catch (Exception ex)
{
    Console.Error.WriteLine("错误: " + ex.Message);
    if (ex is DocumentReadException readException)
        Console.Error.WriteLine("错误代码: " + readException.Code);
    return 1;
}

static int PrintUsage()
{
    Console.WriteLine("""
PaperDiff CLI 0.2.0 — 离线 DOCX 对比引擎

用法:
  PaperDiff.Cli inspect <file.docx>
  PaperDiff.Cli compare <old.docx> <new.docx> [--ignore-whitespace] [--ignore-formatting]
                                 [--compare-whitespace] [--compare-page-breaks]
                                 [--no-fields] [--no-footnotes] [--no-tables] [--no-moves]
  PaperDiff.Cli benchmark <old.docx> <new.docx> [--iterations N]
  PaperDiff.Cli report <old.docx> <new.docx> <report.md|report.html>
  PaperDiff.Cli redline <old.docx> <new.docx> <tracked-changes.docx>
""");
    return 0;
}

static int Unknown(string command)
{
    Console.Error.WriteLine($"未知命令: {command}");
    return PrintUsage();
}

static int RunInspect(string[] args)
{
    if (args.Length < 1)
    {
        Console.Error.WriteLine("需要 DOCX 路径。");
        return 1;
    }
    var reader = new DocxDocumentReader();
    var document = reader.Read(args[0]);
    Console.WriteLine($"文件: {document.FileName}");
    Console.WriteLine($"SHA-256: {document.Sha256}");
    Console.WriteLine($"大小: {document.FileSize:N0} 字节");
    Console.WriteLine($"标题: {document.Title ?? "(无)"}");
    Console.WriteLine($"统计: {document.Statistics.Blocks} 块, {document.Statistics.Paragraphs} 段, " +
                      $"{document.Statistics.Tables} 表, {document.Statistics.Words} 词, " +
                      $"{document.Statistics.Images} 图, {document.Statistics.Equations} 公式, " +
                      $"{document.Statistics.Footnotes} 脚注, {document.Statistics.Fields} 域, " +
                      $"{document.Statistics.TrackedRevisions} 处修订, {document.Statistics.Comments} 条批注");
    Console.WriteLine("--- 块 ---");
    foreach (var block in document.Blocks.Take(80))
    {
        var preview = block.DisplayText.Replace("\n", " ⏎ ");
        if (preview.Length > 110)
            preview = preview[..110] + "…";
        Console.WriteLine($"{block.Index,3} [{block.Category,-16}] L{block.OutlineLevel} {preview}");
    }
    if (document.Issues.Count > 0)
    {
        Console.WriteLine("--- 提示 ---");
        foreach (var issue in document.Issues)
            Console.WriteLine($"[{issue.Level}] {issue.Code}: {issue.Message}");
    }
    return 0;
}

static int RunCompare(string[] args)
{
    if (args.Length < 2)
    {
        Console.Error.WriteLine("需要两个 DOCX 路径。");
        return 1;
    }
    var options = ParseOptions(args.Skip(2).ToArray());
    var engine = new DiffEngine();
    var result = engine.CompareFiles(args[0], args[1], options);
    Console.WriteLine($"旧版: {result.OldDocument.FileName} ({result.OldDocument.Statistics.Words} 词)");
    Console.WriteLine($"新版: {result.NewDocument.FileName} ({result.NewDocument.Statistics.Words} 词)");
    Console.WriteLine(result.Statistics.SummaryText);
    Console.WriteLine($"分页/解析/对齐: {result.Timings.TotalMs:F0} ms " +
                      $"(旧 {result.Timings.ParseOldMs:F0}, 新 {result.Timings.ParseNewMs:F0}, " +
                      $"对齐 {result.Timings.AlignMs:F0})");
    foreach (var issue in result.Issues)
        Console.WriteLine($"[{issue.Level}] {issue.Message}");
    Console.WriteLine("--- 变化 ---");
    var showAll = args.Contains("--all", StringComparer.OrdinalIgnoreCase);
    foreach (var row in result.Rows.Where(r => showAll || r.IsChanged))
    {
        var oldText = Shorten(row.OldDisplayText);
        var newText = Shorten(row.NewDisplayText);
        Console.WriteLine($"#{row.RowIndex} {row.ChangeType.ToDisplayName()} [{row.Categories.ToDisplayNames()}] " +
                          $"old#{row.OldBlock?.Index.ToString() ?? "-"} new#{row.NewBlock?.Index.ToString() ?? "-"} " +
                          $"move={row.MoveGroupId?.ToString() ?? "-"} {row.DisplaySection}");
        if (oldText.Length > 0) Console.WriteLine($"  - {oldText}");
        if (newText.Length > 0) Console.WriteLine($"  + {newText}");
        foreach (var detail in row.Details)
            Console.WriteLine($"    · {detail.Label}: {Shorten(detail.OldValue)} → {Shorten(detail.NewValue)}");
    }
    return 0;
}

static int RunBenchmark(string[] args)
{
    if (args.Length < 2)
    {
        Console.Error.WriteLine("需要两个 DOCX 路径。");
        return 1;
    }
    var iterations = 3;
    for (var i = 2; i < args.Length - 1; i++)
    {
        if (args[i] == "--iterations" && int.TryParse(args[i + 1], out var parsed))
            iterations = Math.Clamp(parsed, 1, 50);
    }
    iterations = Math.Clamp(iterations, 1, 50);
    var engine = new DiffEngine();
    var timings = new List<double>();
    DiffResult? last = null;
    for (var i = 0; i < iterations; i++)
    {
        var watch = Stopwatch.StartNew();
        last = engine.CompareFiles(args[0], args[1]);
        watch.Stop();
        timings.Add(watch.Elapsed.TotalMilliseconds);
        Console.WriteLine($"第 {i + 1} 次: {watch.Elapsed.TotalMilliseconds:F1} ms, " +
                          $"托管内存 {GC.GetTotalMemory(false) / 1024 / 1024} MB, " +
                          $"工作集 {Process.GetCurrentProcess().WorkingSet64 / 1024 / 1024} MB");
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }
    if (last is not null)
    {
        Console.WriteLine($"变化: {last.Statistics.SummaryText}");
        Console.WriteLine($"耗时: 平均 {timings.Average():F1} ms, 最小 {timings.Min():F1} ms, 最大 {timings.Max():F1} ms");
    }
    return 0;
}

static int RunReport(string[] args)
{
    if (args.Length < 3)
    {
        Console.Error.WriteLine("用法: report <old.docx> <new.docx> <report.md|report.html>");
        return 1;
    }
    var engine = new DiffEngine();
    var result = engine.CompareFiles(args[0], args[1]);
    var extension = Path.GetExtension(args[2]).ToLowerInvariant();
    if (extension == ".md")
        new MarkdownReportExporter().Export(result, args[2]);
    else if (extension == ".html" || extension == ".htm")
        new HtmlReportExporter().Export(result, args[2]);
    else
    {
        Console.Error.WriteLine("报告格式仅支持 .md 或 .html。");
        return 1;
    }
    Console.WriteLine($"报告已导出: {Path.GetFullPath(args[2])}");
    Console.WriteLine(result.Statistics.SummaryText);
    return 0;
}

static int RunRedline(string[] args)
{
    if (args.Length < 3)
    {
        Console.Error.WriteLine("用法: redline <old.docx> <new.docx> <tracked-changes.docx>");
        return 1;
    }
    var exporter = new NativeRedlineExporter();
    var result = exporter.Export(args[0], args[1], args[2], new ComparisonOptions(), "PaperDiff CLI");
    if (!result.Success)
    {
        Console.Error.WriteLine(result.ErrorMessage);
        return 1;
    }
    Console.WriteLine($"修订文档已导出: {Path.GetFullPath(args[2])}");
    Console.WriteLine($"修订条目: {result.RevisionCount}; 文件大小: {result.FileSize:N0} 字节");
    Console.WriteLine($"接受全部修订 = 新版正文: {(result.Verification.AcceptMatchesRevised ? "通过" : "未通过")}");
    Console.WriteLine($"拒绝全部修订 = 旧版正文: {(result.Verification.RejectMatchesOriginal ? "通过" : "未通过")}");
    Console.WriteLine("校验覆盖: " + result.Verification.Coverage);
    if (!string.IsNullOrWhiteSpace(result.CompatibilitySummary))
        Console.WriteLine("兼容性: " + result.CompatibilitySummary);
    foreach (var warning in result.Warnings)
        Console.WriteLine("提示: " + warning);
    return result.Verification.FullyVerified ? 0 : 2;
}

static ComparisonOptions ParseOptions(string[] args)
{
    var options = new ComparisonOptions();
    foreach (var arg in args)
    {
        switch (arg)
        {
            case "--ignore-whitespace":
                options.IgnoreWhitespace = true;
                break;
            case "--ignore-formatting":
                options.IgnoreFormatting = true;
                break;
            case "--compare-whitespace":
                options.IgnoreWhitespace = false;
                break;
            case "--compare-page-breaks":
                options.IgnorePageBreaks = false;
                break;
            case "--no-fields":
                options.CompareFields = false;
                break;
            case "--no-footnotes":
                options.CompareFootnotes = false;
                break;
            case "--no-tables":
                options.CompareTables = false;
                break;
            case "--no-moves":
                options.DetectMoves = false;
                break;
        }
    }
    return options;
}

static string Shorten(string? text)
{
    if (string.IsNullOrEmpty(text))
        return "";
    var single = text.Replace('\n', ' ').Replace("\t", " ");
    return single.Length <= 140 ? single : single[..140] + "…";
}
