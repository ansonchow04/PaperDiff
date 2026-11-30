using System.Security.Cryptography;
using PaperDiff.Core.Diff;
using PaperDiff.Core.Export;
using PaperDiff.Core.Models;

namespace PaperDiff.Tests;

public sealed class ExportTests
{
    [Fact]
    public void ReportsContainDiffAndSourceHashes()
    {
        var result = new DiffEngine().CompareFiles(TestPaths.PaperOld, TestPaths.PaperNew);
        result.Rows.First(r => r.IsChanged).IsReviewed = true;

        var markdown = new MarkdownReportExporter().Build(result);
        Assert.Contains("PaperDiff 文档对比报告", markdown);
        Assert.Contains(result.OldDocument.Sha256, markdown);
        Assert.Contains("修改明细", markdown);
        Assert.Contains("已审查", markdown);
        Assert.Contains("<del>", markdown);

        var html = new HtmlReportExporter().Build(result);
        Assert.Contains("<!doctype html>", html);
        Assert.Contains(result.OldDocument.Sha256, html);
        Assert.Contains("class=\"del\"", html);
        Assert.Contains("class=\"ins\"", html);
        Assert.Contains("表格差异", html);
    }

    [Fact]
    public void MarkdownAndHtmlExportToFiles()
    {
        var result = new DiffEngine().CompareFiles(TestPaths.Data("zh_en_old.docx"), TestPaths.Data("zh_en_new.docx"));
        var dir = Path.Combine(Path.GetTempPath(), "PaperDiffTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var md = Path.Combine(dir, "report.md");
            var html = Path.Combine(dir, "report.html");
            new MarkdownReportExporter().Export(result, md);
            new HtmlReportExporter().Export(result, html);
            Assert.True(new FileInfo(md).Length > 100);
            Assert.True(new FileInfo(html).Length > 100);
            var markdownText = File.ReadAllText(md);
            Assert.True(markdownText.Contains("中英文", StringComparison.Ordinal),
                "Changed texts: " + string.Join(" || ", result.ChangedRows.Select(r => r.NewBlock?.DisplayText)) +
                "\nReport head: " + markdownText[..Math.Min(1200, markdownText.Length)]);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void NativeRedlineCanBeAcceptedAndRejectedBackToInputs()
    {
        var oldPath = TestPaths.PaperOld;
        var newPath = TestPaths.PaperNew;
        var oldHash = SHA256.HashData(File.ReadAllBytes(oldPath));
        var newHash = SHA256.HashData(File.ReadAllBytes(newPath));
        var dir = Path.Combine(Path.GetTempPath(), "PaperDiffTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var output = Path.Combine(dir, "redline.docx");
        try
        {
            var result = new NativeRedlineExporter().Export(
                oldPath, newPath, output, new ComparisonOptions(), "PaperDiff Test");
            Assert.True(result.Success, result.ErrorMessage);
            Assert.True(result.HasTrackedChanges);
            Assert.True(result.FileSize > 0);
            Assert.True(result.Verification.AcceptMatchesRevised, result.Verification.Detail);
            Assert.True(result.Verification.RejectMatchesOriginal, result.Verification.Detail);
            Assert.True(result.Verification.FullyVerified);
            Assert.Equal(oldHash, SHA256.HashData(File.ReadAllBytes(oldPath)));
            Assert.Equal(newHash, SHA256.HashData(File.ReadAllBytes(newPath)));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void IdenticalInputsProduceNoTrackedRevisions()
    {
        var dir = Path.Combine(Path.GetTempPath(), "PaperDiffTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var output = Path.Combine(dir, "identical.docx");
        try
        {
            var copy = Path.Combine(dir, "paper_copy.docx");
            File.Copy(TestPaths.Data("xml_only_a.docx"), copy);
            var result = new NativeRedlineExporter().Export(
                TestPaths.Data("xml_only_a.docx"), copy, output, new ComparisonOptions(), "PaperDiff Test");
            Assert.True(result.Success, result.ErrorMessage);
            Assert.False(result.HasTrackedChanges);
            Assert.True(result.Verification.FullyVerified);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
