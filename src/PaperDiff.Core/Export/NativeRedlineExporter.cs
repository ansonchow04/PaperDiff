using System.Globalization;
using System.Text;
using Docxodus;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;
using PaperDiff.Core.Models;

namespace PaperDiff.Core.Export;

public sealed class RedlineExportResult
{
    public bool Success { get; set; }
    public string OutputPath { get; set; } = "";
    public long FileSize { get; set; }
    public int RevisionCount { get; set; }
    public bool HasTrackedChanges { get; set; }
    public string CompatibilitySummary { get; set; } = "";
    public RedlineVerification Verification { get; set; } = new();
    public List<string> Warnings { get; set; } = [];
    public string? ErrorMessage { get; set; }
}

public sealed class RedlineVerification
{
    public bool AcceptMatchesRevised { get; set; }
    public bool RejectMatchesOriginal { get; set; }
    public string Coverage { get; set; } = "";
    public string? Detail { get; set; }
    public bool FullyVerified => AcceptMatchesRevised && RejectMatchesOriginal;
}

public sealed class NativeRedlineExporter
{
    public RedlineExportResult Export(
        string originalPath,
        string revisedPath,
        string outputPath,
        ComparisonOptions options,
        string author = "PaperDiff",
        CancellationToken cancellationToken = default)
    {
        var result = new RedlineExportResult { OutputPath = Path.GetFullPath(outputPath) };
        try
        {
            if (!File.Exists(originalPath))
                throw new FileNotFoundException("找不到旧版文件。", originalPath);
            if (!File.Exists(revisedPath))
                throw new FileNotFoundException("找不到新版文件。", revisedPath);
            if (string.Equals(Path.GetFullPath(originalPath), Path.GetFullPath(revisedPath), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("新旧版本是同一个文件，无法导出修订。");
            if (string.Equals(Path.GetFullPath(outputPath), Path.GetFullPath(originalPath), StringComparison.OrdinalIgnoreCase)
                || string.Equals(Path.GetFullPath(outputPath), Path.GetFullPath(revisedPath), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("输出路径不能覆盖源文件。请选择另一个文件名。");
            if (!string.Equals(Path.GetExtension(outputPath), ".docx", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("原生修订文件必须使用 .docx 扩展名。");

            cancellationToken.ThrowIfCancellationRequested();
            var directory = Path.GetDirectoryName(result.OutputPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            var settings = new DocxDiffSettings
            {
                AuthorForRevisions = string.IsNullOrWhiteSpace(author) ? "PaperDiff" : author.Trim(),
                DateTimeForRevisions = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                Deterministic = true,
                DetectMoves = options.DetectMoves,
                CompareHeadersFooters = true,
                PreAcceptInputRevisions = true,
                PreserveInputRevisions = false,
                ConflateBreakingAndNonbreakingSpaces = options.IgnoreWhitespace,
                TrackBlockFormatChanges = !options.IgnoreFormatting,
                TrackNumberingChanges = true,
                TrackCellInsertionsAndDeletions = true,
                ThrowOnCompatibilityWarning = false
            };

            var warnings = new List<string>();
            settings.OnCompatibilityWarning = report =>
            {
                if (!string.IsNullOrWhiteSpace(report.Summarize()))
                    warnings.Add(report.Summarize());
            };

            cancellationToken.ThrowIfCancellationRequested();
            var original = new WmlDocument(Path.GetFullPath(originalPath));
            var revised = new WmlDocument(Path.GetFullPath(revisedPath));

            var compatibility = SafeCompatibility(original, revised);
            result.CompatibilitySummary = compatibility;

            var redline = DocxCompare.Compare(original, revised, settings);
            cancellationToken.ThrowIfCancellationRequested();
            result.HasTrackedChanges = RevisionProcessor.HasTrackedRevisions(redline);

            var tempPath = result.OutputPath + ".paperdiff-" + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            try
            {
                File.WriteAllBytes(tempPath, redline.DocumentByteArray);
                File.Move(tempPath, result.OutputPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }

            result.FileSize = new FileInfo(result.OutputPath).Length;
            result.RevisionCount = SafeRevisionCount(original, revised, settings);
            result.Warnings = warnings.Distinct(StringComparer.Ordinal).ToList();
            result.Verification = Verify(redline, new WmlDocument(Path.GetFullPath(originalPath)), new WmlDocument(Path.GetFullPath(revisedPath)));
            result.Success = true;
            return result;
        }
        catch (OperationCanceledException)
        {
            result.ErrorMessage = "导出已取消。";
            return result;
        }
        catch (Exception ex)
        {
            result.ErrorMessage = ex is DocxDiffCompatibilityException compatibilityException
                ? "文档包含比较引擎不完全支持的 OOXML 特性：" + compatibilityException.Message
                : "导出原生修订文档失败：" + ex.Message;
            return result;
        }
    }

    public RedlineVerification Verify(WmlDocument redline, WmlDocument original, WmlDocument revised)
    {
        var verification = new RedlineVerification
        {
            Coverage = "主体段落与表格文本（接受/拒绝全部修订后的文本内容）；不覆盖页眉页脚、批注内容、排版渲染和二进制结构。"
        };
        try
        {
            var expectedOriginal = RevisionProcessor.HasTrackedRevisions(original)
                ? RevisionProcessor.AcceptRevisions(original)
                : original;
            var expectedRevised = RevisionProcessor.HasTrackedRevisions(revised)
                ? RevisionProcessor.AcceptRevisions(revised)
                : revised;
            var accepted = RevisionProcessor.AcceptRevisions(redline);
            var rejected = RevisionProcessor.RejectRevisions(redline);

            var expectedOldText = CanonicalBodyText(expectedOriginal);
            var expectedNewText = CanonicalBodyText(expectedRevised);
            var acceptedText = CanonicalBodyText(accepted);
            var rejectedText = CanonicalBodyText(rejected);

            verification.AcceptMatchesRevised = string.Equals(acceptedText, expectedNewText, StringComparison.Ordinal);
            verification.RejectMatchesOriginal = string.Equals(rejectedText, expectedOldText, StringComparison.Ordinal);
            if (!verification.FullyVerified)
            {
                var detail = new StringBuilder();
                if (!verification.AcceptMatchesRevised)
                    detail.AppendLine("接受全部修订后与新版规范化正文不一致。");
                if (!verification.RejectMatchesOriginal)
                    detail.AppendLine("拒绝全部修订后与旧版规范化正文不一致。");
                verification.Detail = detail.ToString().Trim();
            }
            return verification;
        }
        catch (Exception ex)
        {
            verification.Detail = "自动校验失败：" + ex.Message;
            return verification;
        }
    }

    private static string SafeCompatibility(WmlDocument original, WmlDocument revised)
    {
        try
        {
            var reports = new List<string>();
            var originalReport = DocxDiff.InspectCompatibility(original);
            if (!string.IsNullOrWhiteSpace(originalReport.Summarize()))
                reports.Add("旧版：" + originalReport.Summarize());
            var revisedReport = DocxDiff.InspectCompatibility(revised);
            if (!string.IsNullOrWhiteSpace(revisedReport.Summarize()))
                reports.Add("新版：" + revisedReport.Summarize());
            return string.Join("；", reports);
        }
        catch
        {
            return "";
        }
    }

    private static int SafeRevisionCount(WmlDocument original, WmlDocument revised, DocxDiffSettings settings)
    {
        try
        {
            return DocxDiff.GetRevisions(original, revised, settings).Count;
        }
        catch
        {
            return 0;
        }
    }

    private static string CanonicalBodyText(WmlDocument document)
    {
        using var stream = new MemoryStream(document.DocumentByteArray);
        using var package = WordprocessingDocument.Open(stream, false);
        var body = package.MainDocumentPart?.Document?.Body;
        if (body is null)
            return "";
        var text = string.Join("\n", body.Descendants<W.Paragraph>().Select(p => p.InnerText));
        return TextNormalization.CanonicalText(text);
    }
}
