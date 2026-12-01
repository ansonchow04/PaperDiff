using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PaperDiff.Core.Models;

public enum BlockKind
{
    Paragraph,
    Table
}

public enum ParagraphCategory
{
    Title,
    Heading,
    AbstractHeading,
    Abstract,
    Body,
    Caption,
    Reference,
    Other
}

public enum InlineObjectKind
{
    Image,
    Equation,
    Chart,
    TextBox,
    EmbeddedObject,
    Shape,
    Footnote,
    Endnote,
    Comment,
    Other
}

public enum FieldKind
{
    Citation,
    CrossReference,
    PageReference,
    TableOfContents,
    Equation,
    Date,
    Other
}

public enum TableVerticalMerge
{
    None,
    Restart,
    Continue
}

public enum IssueLevel
{
    Info,
    Warning,
    Unsupported
}

public sealed class DocumentIssue
{
    public IssueLevel Level { get; set; }
    public string Code { get; set; } = "";
    public string Message { get; set; } = "";
    public string? Location { get; set; }

    public DocumentIssue() { }

    public DocumentIssue(IssueLevel level, string code, string message, string? location = null)
    {
        Level = level;
        Code = code;
        Message = message;
        Location = location;
    }
}

public sealed class DocumentStatistics
{
    public int Blocks { get; set; }
    public int Paragraphs { get; set; }
    public int Tables { get; set; }
    public int Words { get; set; }
    public int Characters { get; set; }
    public int Images { get; set; }
    public int Equations { get; set; }
    public int Footnotes { get; set; }
    public int Fields { get; set; }
    public int TrackedRevisions { get; set; }
    public int Comments { get; set; }
}

public sealed class DocumentModel
{
    public string FilePath { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long FileSize { get; set; }
    public string? Title { get; set; }
    public string? Author { get; set; }
    public DateTimeOffset? Created { get; set; }
    public DateTimeOffset? Modified { get; set; }
    public DateTimeOffset ParsedAt { get; set; } = DateTimeOffset.Now;
    public List<DocumentBlock> Blocks { get; set; } = [];
    public List<DocumentIssue> Issues { get; set; } = [];
    public List<SectionInfo> Sections { get; set; } = [];
    public DocumentStatistics Statistics { get; set; } = new();

    public IEnumerable<ParagraphBlock> Paragraphs => Blocks.OfType<ParagraphBlock>();
    public IEnumerable<TableBlock> Tables => Blocks.OfType<TableBlock>();

    public string PlainText => string.Join("\n", Blocks.Select(b => b.DisplayText));
}

public abstract class DocumentBlock
{
    public int Index { get; set; }
    public abstract BlockKind Kind { get; }
    public ParagraphCategory Category { get; set; } = ParagraphCategory.Body;
    public int OutlineLevel { get; set; }
    public string? StyleId { get; set; }
    public string? StyleName { get; set; }
    public string? SectionPath { get; set; }
    public string Text { get; set; } = "";
    public string DisplayText { get; set; } = "";
    public string AlignmentText { get; set; } = "";
    public string ParagraphFormatSignature { get; set; } = "";
    public int PageBreakCount { get; set; }
    public bool HasSectionBreak { get; set; }
    public bool HasComment { get; set; }
    public bool HasUnsupportedContent { get; set; }

    public virtual bool IsEmpty => string.IsNullOrWhiteSpace(Text);
}

public sealed class ParagraphBlock : DocumentBlock
{
    public override BlockKind Kind => BlockKind.Paragraph;
    public List<TextRunSpan> Spans { get; set; } = [];
    public List<InlineObject> Objects { get; set; } = [];
    public List<FieldInfo> Fields { get; set; } = [];
    public List<FootnoteInfo> Footnotes { get; set; } = [];
    public bool IsListItem { get; set; }
    public string? NumberingSignature { get; set; }
    public bool IsBoldLikely { get; set; }
    public string? CaptionLabel { get; set; }
    public string TextAlignment { get; set; } = "Left";

    public TextFormat FormatAt(int offset)
    {
        if (Spans.Count == 0)
            return TextFormat.Default;
        foreach (var span in Spans)
        {
            if (offset >= span.Start && offset < span.Start + span.Text.Length)
                return span.Format;
        }
        return Spans[^1].Format;
    }
}

public sealed class TableBlock : DocumentBlock
{
    public override BlockKind Kind => BlockKind.Table;
    public List<TableRowModel> Rows { get; set; } = [];
    public List<TableColumnModel> Columns { get; set; } = [];
    public int ColumnCount { get; set; }
    public bool HasMergedCells { get; set; }
    public bool HasNestedTable { get; set; }
    public bool HasBorders { get; set; }
    public string? TableAlignment { get; set; }
    public double? TableWidthTwips { get; set; }
    public int MergedCellCount { get; set; }
}

public sealed class TableColumnModel
{
    public int Index { get; set; }
    public double WidthTwips { get; set; }
    public double WidthPx => WidthTwips <= 0 ? 0 : WidthTwips / 15.0;
}

public sealed class TableRowModel
{
    public int Index { get; set; }
    public List<TableCellModel> Cells { get; set; } = [];
    public string Text { get; set; } = "";
    public bool IsHeader { get; set; }
    public double? HeightTwips { get; set; }
}

public sealed class TableCellModel
{
    public int Row { get; set; }
    public int Column { get; set; }
    public int GridColumn { get; set; }
    public int RowSpan { get; set; } = 1;
    public int GridSpan { get; set; } = 1;
    public bool IsVerticallyMerged { get; set; }
    public TableVerticalMerge VerticalMerge { get; set; }
    public double? WidthTwips { get; set; }
    public string? Shading { get; set; }
    public string HorizontalAlignment { get; set; } = "Left";
    public string VerticalAlignment { get; set; } = "Top";
    public TableCellBordersModel? Borders { get; set; }
    public string Text { get; set; } = "";
    public string ParagraphFormatSignature { get; set; } = "";
    public List<InlineObject> Objects { get; set; } = [];
    public List<FieldInfo> Fields { get; set; } = [];
}

public sealed class TableCellBordersModel
{
    public TableBorderEdge? Top { get; set; }
    public TableBorderEdge? Bottom { get; set; }
    public TableBorderEdge? Left { get; set; }
    public TableBorderEdge? Right { get; set; }

    public bool HasAny => new[] { Top, Bottom, Left, Right }.Any(edge => edge is { Visible: true });
}

public sealed class TableBorderEdge
{
    public bool Visible { get; set; }
    public string? Style { get; set; }
    public string? Color { get; set; }
    public double SizeEighths { get; set; }
}

public sealed class SectionInfo
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string FullPath { get; set; } = "";
    public int Level { get; set; }
    public int StartBlockIndex { get; set; }
    public int EndBlockIndex { get; set; }
}

public sealed class TextRunSpan
{
    public int Start { get; set; }
    public string Text { get; set; } = "";
    public TextFormat Format { get; set; } = TextFormat.Default;
}

public sealed record TextFormat(
    bool Bold,
    bool Italic,
    bool Underline,
    bool Strike,
    string? VerticalAlign,
    string? FontName,
    double? FontSize,
    string? Color,
    string? Highlight)
{
    public static readonly TextFormat Default =
        new(false, false, false, false, null, null, null, null, null);

    public bool IsSuperscript => string.Equals(VerticalAlign, "superscript", StringComparison.OrdinalIgnoreCase);
    public bool IsSubscript => string.Equals(VerticalAlign, "subscript", StringComparison.OrdinalIgnoreCase);

    public string Signature =>
        $"b{(Bold ? 1 : 0)}i{(Italic ? 1 : 0)}u{(Underline ? 1 : 0)}s{(Strike ? 1 : 0)}v{VerticalAlign}|f{FontName}|z{FontSize?.ToString("0.##")}|c{Color}|h{Highlight}";

    public bool SameAs(TextFormat other) => Signature == other.Signature;
}

public sealed class InlineObject
{
    public InlineObjectKind Kind { get; set; }
    public string Hash { get; set; } = "";
    public string DisplayLabel { get; set; } = "";
    public int TextOffset { get; set; }
    public string? RelationshipId { get; set; }
    public string? Detail { get; set; }
    public string? FootnoteId { get; set; }
    public string? Name { get; set; }
    public bool IsFloating { get; set; }
    public string? AltText { get; set; }
    public List<InlineImageData> Images { get; set; } = [];

    public string SizeSignature => string.Join(";",
        Images.Select(image => $"{image.DisplayWidthPx:0.#}x{image.DisplayHeightPx:0.#}"));

    public string ComparisonSignature => $"{Kind}|{Hash}|{SizeSignature}";

    public bool HasPreviewableImage => Images.Count > 0;
}

public sealed class InlineImageData
{
    public byte[] Bytes { get; set; } = [];
    public string ContentType { get; set; } = "";
    public string Hash { get; set; } = "";
    public double DisplayWidthPx { get; set; }
    public double DisplayHeightPx { get; set; }
    public bool IsFloating { get; set; }
    public string? AltText { get; set; }

    public bool HasBytes => Bytes.Length > 0;

    public string SizeSignature => $"{DisplayWidthPx:0.#}x{DisplayHeightPx:0.#}";
}

public sealed class FieldInfo
{
    public FieldKind Kind { get; set; }
    public string Instruction { get; set; } = "";
    public string Result { get; set; } = "";
    public string Hash { get; set; } = "";
    public int StartOffset { get; set; }
    public int ResultOffset { get; set; }
    public bool IsComplex { get; set; }
    public string? NormalizedCitation { get; set; }
}

public sealed class FootnoteInfo
{
    public string Id { get; set; } = "";
    public bool IsEndnote { get; set; }
    public string Text { get; set; } = "";
    public string Hash { get; set; } = "";
    public int Number { get; set; }
}

public static class TextNormalization
{
    private static readonly Regex LatinWordRegex = new(@"[A-Za-z0-9]+(?:['’\-][A-Za-z0-9]+)*", RegexOptions.Compiled);
    private static readonly Regex CjkRegex = new(@"[\u3400-\u9FFF\uF900-\uFAFF]", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);

    public static string NormalizeForAlignment(string text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var normalized = text.Normalize(NormalizationForm.FormKC).Trim();
        normalized = WhitespaceRegex.Replace(normalized, " ");
        return normalized.ToUpperInvariant();
    }

    public static string NormalizeWhitespace(string text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        return WhitespaceRegex.Replace(text.Replace('\u00A0', ' '), " ").Trim();
    }

    public static string CanonicalText(string text)
    {
        var normalized = text.Normalize(NormalizationForm.FormKC);
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (char.IsWhiteSpace(ch))
                continue;
            sb.Append(char.ToUpperInvariant(ch));
        }
        return sb.ToString();
    }

    public static int CountWords(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0;
        return LatinWordRegex.Matches(text).Count + CjkRegex.Matches(text).Count;
    }

    public static string Sha256Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static string Sha256Hex(string text) => Sha256Hex(Encoding.UTF8.GetBytes(text));

    public static string StableHash(params string?[] parts)
    {
        var joined = string.Join("\u241F", parts ?? []);
        return Sha256Hex(joined);
    }
}
