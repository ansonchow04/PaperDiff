using System.Text;

namespace PaperDiff.Core.Models;

public enum DiffChangeType
{
    Unchanged,
    Added,
    Deleted,
    Modified,
    Moved
}

[Flags]
public enum ChangeCategory
{
    None = 0,
    Text = 1 << 0,
    Formatting = 1 << 1,
    Heading = 1 << 2,
    Abstract = 1 << 3,
    Caption = 1 << 4,
    Reference = 1 << 5,
    Table = 1 << 6,
    Figure = 1 << 7,
    Equation = 1 << 8,
    Footnote = 1 << 9,
    Field = 1 << 10,
    Move = 1 << 11,
    Structure = 1 << 12,
    PageBreak = 1 << 13
}

public enum DiffTokenKind
{
    Equal,
    Inserted,
    Deleted,
    ObjectChanged
}

public sealed class ComparisonOptions
{
    public bool IgnoreWhitespace { get; set; }
    public bool IgnoreLineBreaks { get; set; } = true;
    public bool IgnorePageBreaks { get; set; } = true;
    public bool IgnoreFormatting { get; set; }
    public bool CompareFields { get; set; } = true;
    public bool CompareFootnotes { get; set; } = true;
    public bool CompareTables { get; set; } = true;
    public bool DetectMoves { get; set; } = true;

    public ComparisonOptions Clone() => (ComparisonOptions)MemberwiseClone();

    public string Describe()
    {
        var parts = new List<string>
        {
            IgnoreWhitespace ? "忽略空白字符" : "比较空白字符",
            IgnoreLineBreaks ? "忽略换行/分页" : "比较换行/分页",
            IgnoreFormatting ? "忽略格式" : "比较格式",
            CompareFields ? "比较域代码" : "仅比较域结果",
            CompareFootnotes ? "比较脚注/尾注" : "忽略脚注/尾注",
            CompareTables ? "比较表格" : "仅比较表格外文本",
            DetectMoves ? "检测段落移动" : "不检测段落移动"
        };
        return string.Join("；", parts);
    }
}

public sealed class DiffResult
{
    public DocumentModel OldDocument { get; set; } = new();
    public DocumentModel NewDocument { get; set; } = new();
    public ComparisonOptions Options { get; set; } = new();
    public List<DiffRow> Rows { get; set; } = [];
    public List<SectionInfo> Sections { get; set; } = [];
    public List<DocumentIssue> Issues { get; set; } = [];
    public DiffStatistics Statistics { get; set; } = new();
    public PerformanceTimings Timings { get; set; } = new();
    public string EngineVersion { get; set; } = "";
    public bool IsIdentical => Statistics.ChangedRows == 0;

    public IEnumerable<DiffRow> ChangedRows => Rows.Where(r => r.IsChanged);
}

public sealed class DiffRow
{
    public int RowIndex { get; set; }
    public DocumentBlock? OldBlock { get; set; }
    public DocumentBlock? NewBlock { get; set; }
    public DiffChangeType ChangeType { get; set; }
    public ChangeCategory Categories { get; set; }
    public bool IsChanged { get; set; }
    public bool IsReviewed { get; set; }
    public string ChangeId { get; set; } = "";
    public string SectionPath { get; set; } = "";
    public string ChangeSummary { get; set; } = "";
    public InlineDiff? InlineDiff { get; set; }
    public TableDiff? TableDiff { get; set; }
    public int? MoveGroupId { get; set; }
    public int? MoveCounterpartRowIndex { get; set; }
    public bool IsMoveSource { get; set; }
    public List<ChangeDetail> Details { get; set; } = [];

    public string OldDisplayText => OldBlock?.DisplayText ?? "";
    public string NewDisplayText => NewBlock?.DisplayText ?? "";
    public string DisplaySection => string.IsNullOrWhiteSpace(SectionPath) ? "前置内容" : SectionPath;
}

public sealed class ChangeDetail
{
    public ChangeCategory Category { get; set; }
    public string Label { get; set; } = "";
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
}

public sealed class InlineDiff
{
    public List<DiffToken> OldTokens { get; set; } = [];
    public List<DiffToken> NewTokens { get; set; } = [];
    public string OldText { get; set; } = "";
    public string NewText { get; set; } = "";
    public bool FormattingChanged { get; set; }
    public bool HasChanges { get; set; }
    public int AddedCharacters { get; set; }
    public int RemovedCharacters { get; set; }
}

public sealed class DiffToken
{
    public string Text { get; set; } = "";
    public DiffTokenKind Kind { get; set; }
    public bool FormatChanged { get; set; }
    public bool IsObject { get; set; }
    public InlineObjectKind? ObjectKind { get; set; }
    public string? ObjectLabel { get; set; }
    public string? ObjectDetail { get; set; }
    public List<InlineImageData> Images { get; set; } = [];
    public bool ObjectSizeChanged { get; set; }
    public TextFormat Format { get; set; } = TextFormat.Default;
    public bool Bold => Format.Bold;
    public bool Italic => Format.Italic;
    public bool Underline => Format.Underline;
    public bool Strike => Format.Strike;
    public bool IsSuperscript => Format.IsSuperscript;
    public bool IsSubscript => Format.IsSubscript;
    public string? Color => Format.Color;
    public bool IsWhitespace => string.IsNullOrWhiteSpace(Text);
    public bool HasImages => Images.Count > 0;
}

public sealed class TableDiff
{
    public TableBlock? OldTable { get; set; }
    public TableBlock? NewTable { get; set; }
    public List<TableRowDiff> Rows { get; set; } = [];
    public bool StructureChanged { get; set; }
    public string Summary { get; set; } = "";
    public int ColumnCount { get; set; }
}

public sealed class TableRowDiff
{
    public int RowIndex { get; set; }
    public int? OldRowIndex { get; set; }
    public int? NewRowIndex { get; set; }
    public DiffChangeType ChangeType { get; set; }
    public List<TableCellDiff> Cells { get; set; } = [];
    public bool IsStructureChanged { get; set; }
}

public sealed class TableCellDiff
{
    public string? OldText { get; set; }
    public string? NewText { get; set; }
    public DiffChangeType ChangeType { get; set; }
    public InlineDiff? InlineDiff { get; set; }
    public bool IsStructureChanged { get; set; }
    public string? Note { get; set; }
}

public sealed class DiffStatistics
{
    public int TotalRows { get; set; }
    public int UnchangedRows { get; set; }
    public int ChangedRows { get; set; }
    public int AddedRows { get; set; }
    public int DeletedRows { get; set; }
    public int ModifiedRows { get; set; }
    public int MovedRows { get; set; }
    public int FormattingOnlyRows { get; set; }
    public int ReviewedRows { get; set; }
    public int AddedCharacters { get; set; }
    public int RemovedCharacters { get; set; }
    public int TableChanges { get; set; }
    public int FigureChanges { get; set; }
    public int EquationChanges { get; set; }
    public int ReferenceChanges { get; set; }
    public int FieldChanges { get; set; }
    public int FootnoteChanges { get; set; }
    public int OldWords { get; set; }
    public int NewWords { get; set; }
    public int OldParagraphs { get; set; }
    public int NewParagraphs { get; set; }

    public string SummaryText =>
        $"{ChangedRows} 处变化：新增 {AddedRows}，删除 {DeletedRows}，修改 {ModifiedRows}，移动 {MovedRows}";
}

public sealed class PerformanceTimings
{
    public double ParseOldMs { get; set; }
    public double ParseNewMs { get; set; }
    public double AlignMs { get; set; }
    public double TextDiffMs { get; set; }
    public double TotalMs { get; set; }
    public long ManagedMemoryBytes { get; set; }
    public long PeakWorkingSetBytes { get; set; }
}

public static class ChangeCategoryExtensions
{
    public static string ToDisplayName(this ChangeCategory category)
    {
        return category switch
        {
            ChangeCategory.Text => "正文修改",
            ChangeCategory.Formatting => "格式修改",
            ChangeCategory.Heading => "标题修改",
            ChangeCategory.Abstract => "摘要修改",
            ChangeCategory.Caption => "图表标题",
            ChangeCategory.Reference => "参考文献",
            ChangeCategory.Table => "表格修改",
            ChangeCategory.Figure => "图片修改",
            ChangeCategory.Equation => "公式修改",
            ChangeCategory.Footnote => "脚注修改",
            ChangeCategory.Field => "域代码",
            ChangeCategory.Move => "段落移动",
            ChangeCategory.Structure => "结构变化",
            ChangeCategory.PageBreak => "分页变化",
            _ => "其他"
        };
    }

    public static string ToDisplayNames(this ChangeCategory categories)
    {
        if (categories == ChangeCategory.None)
            return "无";
        var names = new List<string>();
        foreach (ChangeCategory value in Enum.GetValues<ChangeCategory>())
        {
            if (value != ChangeCategory.None && categories.HasFlag(value))
                names.Add(value.ToDisplayName());
        }
        return string.Join(" / ", names);
    }

    public static string ToDisplayName(this DiffChangeType type) => type switch
    {
        DiffChangeType.Added => "新增",
        DiffChangeType.Deleted => "删除",
        DiffChangeType.Modified => "修改",
        DiffChangeType.Moved => "移动",
        _ => "未变"
    };

    public static string ToMarkdownBadge(this ChangeCategory categories)
    {
        var names = categories.ToDisplayNames();
        return names == "无" ? "" : $"`{names}`";
    }
}
