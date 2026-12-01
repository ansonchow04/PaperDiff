using System.Security.Cryptography;
using PaperDiff.Core.Docx;
using PaperDiff.Core.Models;

namespace PaperDiff.Tests;

public sealed class ParserTests
{
    [Fact]
    public void PaperFixtureParsesAcademicElements()
    {
        var reader = new DocxDocumentReader();
        var document = reader.Read(TestPaths.PaperOld);

        Assert.True(document.Blocks.Count >= 25);
        Assert.Contains(document.Paragraphs, p => p.Category == ParagraphCategory.Title);
        Assert.Contains(document.Paragraphs, p => p.Category == ParagraphCategory.AbstractHeading);
        Assert.Contains(document.Paragraphs, p => p.Category == ParagraphCategory.Abstract);
        Assert.Contains(document.Paragraphs, p => p.Category == ParagraphCategory.Heading && p.OutlineLevel == 1);
        Assert.Contains(document.Paragraphs, p => p.Category == ParagraphCategory.Heading && p.OutlineLevel == 2);
        Assert.Contains(document.Paragraphs, p => p.Category == ParagraphCategory.Caption);
        Assert.Contains(document.Paragraphs, p => p.Category == ParagraphCategory.Reference);
        Assert.Single(document.Tables);
        Assert.Equal(1, document.Statistics.Images);
        var image = Assert.Single(document.Paragraphs.SelectMany(p => p.Objects),
            o => o.Kind == InlineObjectKind.Image);
        var imageData = Assert.Single(image.Images);
        Assert.True(imageData.Bytes.Length > 0);
        Assert.Equal("image/png", imageData.ContentType);
        Assert.True(imageData.DisplayWidthPx > 0);
        Assert.True(imageData.DisplayHeightPx > 0);
        var table = Assert.Single(document.Tables);
        Assert.Equal(3, table.Columns.Count);
        Assert.Equal(3, table.Rows.Count);
        Assert.All(table.Columns, column => Assert.True(column.WidthTwips > 0));
        Assert.Equal(1, document.Statistics.Equations);
        Assert.Equal(1, document.Statistics.Footnotes);
        Assert.Equal(2, document.Statistics.Fields);
        Assert.Equal(2, document.Statistics.Comments);
        Assert.Equal(2, document.Statistics.TrackedRevisions);
        Assert.Contains(document.Issues, i => i.Code == "tracked_changes");
        Assert.Contains(document.Issues, i => i.Code == "comments");
        Assert.Contains(document.Issues, i => i.Code == "headers_footers");
        Assert.Contains(document.Paragraphs, p => p.DisplayText.Contains("[公式", StringComparison.Ordinal));
    }

    [Fact]
    public void ReadingDoesNotModifySourceFile()
    {
        var path = TestPaths.PaperOld;
        var before = SHA256.HashData(File.ReadAllBytes(path));
        var beforeWrite = File.GetLastWriteTimeUtc(path);
        _ = new DocxDocumentReader().Read(path);
        var after = SHA256.HashData(File.ReadAllBytes(path));
        Assert.Equal(before, after);
        Assert.Equal(beforeWrite, File.GetLastWriteTimeUtc(path));
    }

    [Theory]
    [InlineData("corrupt.docx", "invalid_zip")]
    [InlineData("encrypted.docx", "encrypted_or_binary")]
    [InlineData("empty.docx", "empty_file")]
    [InlineData("legacy.doc", "legacy_doc")]
    public void InvalidFilesFailExplicitly(string fileName, string expectedCode)
    {
        var reader = new DocxDocumentReader();
        var error = Assert.Throws<DocumentReadException>(() => reader.Read(TestPaths.Data(fileName)));
        Assert.Equal(expectedCode, error.Code);
    }

    [Fact]
    public void XmlOnlyDifferentDocumentHasSameVisibleText()
    {
        var reader = new DocxDocumentReader();
        var a = reader.Read(TestPaths.Data("xml_only_a.docx"));
        var b = reader.Read(TestPaths.Data("xml_only_b.docx"));
        Assert.Equal(a.PlainText, b.PlainText);
        Assert.NotEqual(a.Sha256, b.Sha256);
    }
}
