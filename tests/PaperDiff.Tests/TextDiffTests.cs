using PaperDiff.Core.Diff;
using PaperDiff.Core.Models;

namespace PaperDiff.Tests;

public sealed class TextDiffTests
{
    private static ParagraphBlock Paragraph(string text, TextFormat? format = null)
    {
        format ??= TextFormat.Default;
        return new ParagraphBlock
        {
            Text = text,
            DisplayText = text,
            AlignmentText = TextNormalization.NormalizeForAlignment(text),
            Spans = text.Length == 0
                ? []
                : [new TextRunSpan { Start = 0, Text = text, Format = format }]
        };
    }

    [Fact]
    public void EnglishChangeIsWordLevel()
    {
        var engine = new TextDiffEngine();
        var diff = engine.BuildParagraphDiff(
            Paragraph("The quick brown fox jumps over the lazy dog."),
            Paragraph("The quick red fox jumps over the lazy dog."),
            new ComparisonOptions());

        Assert.NotNull(diff);
        Assert.Contains(diff.OldTokens, t => t.Kind == DiffTokenKind.Deleted && t.Text == "brown");
        Assert.Contains(diff.NewTokens, t => t.Kind == DiffTokenKind.Inserted && t.Text == "red");
        Assert.DoesNotContain(diff.OldTokens, t => t.Kind == DiffTokenKind.Deleted && t.Text.Contains("The quick"));
    }

    [Fact]
    public void ChineseChangeIsCharacterLevel()
    {
        var engine = new TextDiffEngine();
        var diff = engine.BuildParagraphDiff(
            Paragraph("本文提出新方法。"),
            Paragraph("本文提出改进方法。"),
            new ComparisonOptions());

        Assert.NotNull(diff);
        var inserted = string.Concat(diff.NewTokens.Where(t => t.Kind == DiffTokenKind.Inserted).Select(t => t.Text));
        Assert.Equal("改进", inserted);
        Assert.DoesNotContain(diff.OldTokens, t => t.Kind == DiffTokenKind.Deleted && t.Text == "本文");
    }

    [Fact]
    public void FormattingOnlyChangeIsDetected()
    {
        var engine = new TextDiffEngine();
        var bold = TextFormat.Default with { Bold = true };
        var diff = engine.BuildParagraphDiff(
            Paragraph("Same text"),
            Paragraph("Same text", bold),
            new ComparisonOptions());

        Assert.NotNull(diff);
        Assert.True(diff.FormattingChanged);
        Assert.All(diff.OldTokens, t => Assert.Equal(DiffTokenKind.Equal, t.Kind));
        Assert.All(diff.NewTokens, t => Assert.Equal(DiffTokenKind.Equal, t.Kind));
    }

    [Fact]
    public void IgnoreFormattingSuppressesFormattingOnlyDifference()
    {
        var engine = new TextDiffEngine();
        var bold = TextFormat.Default with { Bold = true };
        var diff = engine.BuildParagraphDiff(
            Paragraph("Same text"),
            Paragraph("Same text", bold),
            new ComparisonOptions { IgnoreFormatting = true });

        Assert.Null(diff);
    }

    [Fact]
    public void IgnoreWhitespaceSuppressesWhitespaceOnlyDifference()
    {
        var engine = new TextDiffEngine();
        var options = new ComparisonOptions { IgnoreWhitespace = true };
        var diff = engine.BuildParagraphDiff(Paragraph("A  B"), Paragraph("A B"), options);
        Assert.Null(diff);
    }

    [Fact]
    public void WhitespaceIsComparedWhenEnabled()
    {
        var engine = new TextDiffEngine();
        var diff = engine.BuildParagraphDiff(
            Paragraph("A  B"),
            Paragraph("A B"),
            new ComparisonOptions { IgnoreWhitespace = false });
        Assert.NotNull(diff);
    }

    [Fact]
    public void IgnoreLineBreaksTreatsNewlineAndSpaceAsEqual()
    {
        var engine = new TextDiffEngine();
        var diff = engine.BuildParagraphDiff(
            Paragraph("A\nB"),
            Paragraph("A B"),
            new ComparisonOptions { IgnoreWhitespace = false, IgnoreLineBreaks = true });
        Assert.Null(diff);
    }

    [Fact]
    public void VeryLongAllDifferentParagraphFallsBackSafely()
    {
        var oldText = string.Join(" ", Enumerable.Range(0, 3200).Select(i => $"old{i}"));
        var newText = string.Join(" ", Enumerable.Range(0, 3200).Select(i => $"new{i}"));
        var diff = new TextDiffEngine().BuildParagraphDiff(
            Paragraph(oldText), Paragraph(newText), new ComparisonOptions());
        Assert.NotNull(diff);
        Assert.True(diff.OldTokens.Count > 3000);
        Assert.True(diff.NewTokens.Count > 3000);
    }

    [Fact]
    public void InlineObjectChangeIsDetectedWhenTextIsEqual()
    {
        var oldParagraph = Paragraph("[图片]");
        oldParagraph.Text = "\uFFFC";
        oldParagraph.Objects =
        [
            new InlineObject { Kind = InlineObjectKind.Image, Hash = "old", DisplayLabel = "[图片]", TextOffset = 0 }
        ];
        oldParagraph.Spans = [new TextRunSpan { Start = 0, Text = "\uFFFC", Format = TextFormat.Default }];

        var newParagraph = Paragraph("[图片]");
        newParagraph.Text = "\uFFFC";
        newParagraph.Objects =
        [
            new InlineObject { Kind = InlineObjectKind.Image, Hash = "new", DisplayLabel = "[图片]", TextOffset = 0 }
        ];
        newParagraph.Spans = [new TextRunSpan { Start = 0, Text = "\uFFFC", Format = TextFormat.Default }];

        var diff = new TextDiffEngine().BuildParagraphDiff(oldParagraph, newParagraph, new ComparisonOptions());
        Assert.NotNull(diff);
        Assert.Contains(diff.OldTokens, t => t.Kind == DiffTokenKind.ObjectChanged);
        Assert.Contains(diff.NewTokens, t => t.Kind == DiffTokenKind.ObjectChanged);
    }

    [Fact]
    public void ImageResizeIsDetectedEvenWhenImageBytesAreEqual()
    {
        static ParagraphBlock ImageParagraph(double width, double height)
        {
            var paragraph = Paragraph("[图片]");
            paragraph.Text = "\uFFFC";
            paragraph.Objects =
            [
                new InlineObject
                {
                    Kind = InlineObjectKind.Image,
                    Hash = "same-image",
                    DisplayLabel = "[图片]",
                    TextOffset = 0,
                    Images =
                    [
                        new InlineImageData
                        {
                            Bytes = new byte[] { 1, 2, 3 },
                            ContentType = "image/png",
                            Hash = "same-image",
                            DisplayWidthPx = width,
                            DisplayHeightPx = height
                        }
                    ]
                }
            ];
            paragraph.Spans = [new TextRunSpan { Start = 0, Text = "\uFFFC", Format = TextFormat.Default }];
            return paragraph;
        }

        var diff = new TextDiffEngine().BuildParagraphDiff(
            ImageParagraph(320, 180),
            ImageParagraph(480, 270),
            new ComparisonOptions());

        Assert.NotNull(diff);
        Assert.Contains(diff.OldTokens, t => t.Kind == DiffTokenKind.ObjectChanged && t.ObjectSizeChanged);
        Assert.Contains(diff.NewTokens, t => t.Kind == DiffTokenKind.ObjectChanged && t.ObjectSizeChanged);
    }
}
