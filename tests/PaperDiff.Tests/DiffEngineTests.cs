using PaperDiff.Core.Diff;
using PaperDiff.Core.Models;

namespace PaperDiff.Tests;

public sealed class DiffEngineTests
{
    private static DiffResult Compare(string oldName, string newName, ComparisonOptions? options = null)
        => new DiffEngine().CompareFiles(TestPaths.Data(oldName), TestPaths.Data(newName), options ?? new ComparisonOptions());

    [Fact]
    public void ParagraphInsertionDoesNotCascade()
    {
        var result = Compare("alignment_old.docx", "alignment_new.docx");
        Assert.Equal(2, result.Statistics.AddedRows);
        Assert.Equal(1, result.Statistics.DeletedRows);
        Assert.Equal(1, result.Statistics.MovedRows);
        Assert.Equal(5, result.Statistics.ChangedRows);

        var unchanged = result.Rows.Where(r => !r.IsChanged).ToList();
        Assert.Contains(unchanged, r => r.OldBlock?.DisplayText.StartsWith("Paragraph C", StringComparison.Ordinal) == true
                                        && r.NewBlock?.DisplayText.StartsWith("Paragraph C", StringComparison.Ordinal) == true);
        Assert.Contains(unchanged, r => r.OldBlock?.DisplayText.StartsWith("Paragraph F", StringComparison.Ordinal) == true
                                        && r.NewBlock?.DisplayText.StartsWith("Paragraph F", StringComparison.Ordinal) == true);

        var moveRows = result.Rows.Where(r => r.MoveGroupId is not null).ToList();
        Assert.Equal(2, moveRows.Count);
        Assert.All(moveRows, r => Assert.Equal(DiffChangeType.Moved, r.ChangeType));
        Assert.Contains(moveRows, r => r.IsMoveSource);
    }

    [Fact]
    public void AcademicChangesAreCategorized()
    {
        var result = Compare("paper_old.docx", "paper_new.docx");
        Assert.True(result.Statistics.ChangedRows > 5);
        Assert.Contains(result.ChangedRows, r => r.Categories.HasFlag(ChangeCategory.Table));
        Assert.Contains(result.ChangedRows, r => r.Categories.HasFlag(ChangeCategory.Figure));
        Assert.Contains(result.ChangedRows, r => r.Categories.HasFlag(ChangeCategory.Equation));
        Assert.Contains(result.ChangedRows, r => r.Categories.HasFlag(ChangeCategory.Footnote));
        Assert.Contains(result.ChangedRows, r => r.Categories.HasFlag(ChangeCategory.Reference));
        Assert.Contains(result.ChangedRows, r => r.Categories.HasFlag(ChangeCategory.Abstract));
        Assert.Contains(result.ChangedRows, r => r.Categories.HasFlag(ChangeCategory.Heading));
        Assert.DoesNotContain(result.ChangedRows, r => r.Categories == ChangeCategory.PageBreak);
        Assert.True(result.Statistics.FigureChanges >= 1);
        Assert.Equal(1, result.Statistics.MovedRows);
        Assert.Contains(result.Rows, r => r.MoveGroupId is not null && r.IsMoveSource
                                          && r.OldBlock?.DisplayText.StartsWith("Ablation", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void XmlOnlyDifferenceProducesNoChanges()
    {
        var result = Compare("xml_only_a.docx", "xml_only_b.docx");
        Assert.Equal(0, result.Statistics.ChangedRows);
        Assert.True(result.IsIdentical);
        Assert.Contains(result.Issues, i => i.Code == "xml_only_difference");
    }

    [Fact]
    public void TableDifferencesAreDetectedAtCellLevel()
    {
        var result = Compare("table_old.docx", "table_new.docx");
        var tableRow = Assert.Single(result.ChangedRows);
        Assert.True(tableRow.Categories.HasFlag(ChangeCategory.Table));
        Assert.NotNull(tableRow.TableDiff);
        Assert.True(tableRow.TableDiff!.StructureChanged);
        Assert.Contains(tableRow.TableDiff.Rows, r => r.ChangeType == DiffChangeType.Added);
        Assert.Contains(tableRow.TableDiff.Rows.SelectMany(r => r.Cells),
            c => c.ChangeType == DiffChangeType.Modified && c.OldText == "91.2" && c.NewText == "91.8");
    }

    [Fact]
    public void ChineseEnglishChangesAreCharacterOrWordLevel()
    {
        var result = Compare("zh_en_old.docx", "zh_en_new.docx");
        Assert.True(result.Statistics.ChangedRows >= 2);
        var changedTextSnapshot = string.Join(" || ",
            result.ChangedRows.Select(r => $"old=[{r.OldBlock?.DisplayText}] new=[{r.NewBlock?.DisplayText}]"));
        Assert.True(changedTextSnapshot.Contains("中英文", StringComparison.Ordinal), changedTextSnapshot);
        var chineseRow = result.ChangedRows.First(r => r.NewBlock?.DisplayText.Contains("中英文", StringComparison.Ordinal) == true);
        Assert.NotNull(chineseRow.InlineDiff);
        Assert.Contains(chineseRow.InlineDiff!.NewTokens, t => t.Kind == DiffTokenKind.Inserted && t.Text.Contains('改'));
        var englishRow = result.ChangedRows.First(r => r.NewBlock?.DisplayText.Contains("English sentence", StringComparison.Ordinal) == true);
        Assert.NotNull(englishRow.InlineDiff);
        Assert.Contains(englishRow.InlineDiff!.NewTokens, t => t.Kind == DiffTokenKind.Inserted && t.Text.Contains('⁻'));
        Assert.Contains(englishRow.InlineDiff!.OldTokens, t => t.Kind == DiffTokenKind.Deleted && t.Text == "/");
    }

    [Fact]
    public void FormattingCanBeIgnoredAtEngineLevel()
    {
        var withFormatting = Compare("format_old.docx", "format_new.docx");
        Assert.True(withFormatting.Statistics.ChangedRows >= 1);
        Assert.Contains(withFormatting.ChangedRows, r => r.Categories.HasFlag(ChangeCategory.Formatting));

        var ignored = Compare("format_old.docx", "format_new.docx", new ComparisonOptions
        {
            IgnoreFormatting = true,
            IgnoreWhitespace = true,
            IgnoreLineBreaks = true
        });
        Assert.Equal(0, ignored.Statistics.ChangedRows);
    }

    [Fact]
    public void CitationAndCrossReferenceFieldsAreCompared()
    {
        var result = Compare("field_old.docx", "field_new.docx");
        Assert.Equal(2, result.Statistics.ChangedRows);
        Assert.All(result.ChangedRows, row => Assert.True(row.Categories.HasFlag(ChangeCategory.Field)));
        Assert.Contains(result.ChangedRows.SelectMany(r => r.Details), d => d.Label.Contains("文献引用", StringComparison.Ordinal));
        Assert.Contains(result.ChangedRows.SelectMany(r => r.Details), d => d.Label.Contains("交叉引用", StringComparison.Ordinal));
    }

    [Fact]
    public void SuperscriptAndSubscriptFormattingIsParsed()
    {
        var result = new DiffEngine().CompareFiles(TestPaths.PaperOld, TestPaths.PaperOld);
        var paragraph = result.OldDocument.Paragraphs.First(p => p.DisplayText.Contains("threshold of 10", StringComparison.Ordinal));
        Assert.Contains(paragraph.Spans, s => s.Format.IsSuperscript);
        Assert.Contains(paragraph.Spans, s => s.Format.IsSubscript);
    }

    [Fact]
    public void SameFileIsIdenticalAndIssueIsExplicit()
    {
        var result = Compare("paper_old.docx", "paper_old.docx");
        Assert.Equal(0, result.Statistics.ChangedRows);
        Assert.Contains(result.Issues, i => i.Code == "identical_bytes");
    }

    [Fact]
    public void SourceFilesRemainUnchangedAfterComparison()
    {
        var oldBefore = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(TestPaths.PaperOld));
        var newBefore = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(TestPaths.PaperNew));
        _ = Compare("paper_old.docx", "paper_new.docx");
        Assert.Equal(oldBefore, System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(TestPaths.PaperOld)));
        Assert.Equal(newBefore, System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(TestPaths.PaperNew)));
    }

    [Fact]
    public void PerformanceFixtureComparesWithinReasonableTime()
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var result = Compare("perf_old.docx", "perf_new.docx");
        stopwatch.Stop();
        Assert.True(result.Statistics.ChangedRows > 0);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"Comparison took {stopwatch.Elapsed.TotalSeconds:F1}s");
    }
}
