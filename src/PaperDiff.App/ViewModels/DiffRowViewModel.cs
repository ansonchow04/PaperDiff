using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PaperDiff.Core.Models;

namespace PaperDiff.App.ViewModels;

public sealed class DiffSideViewModel
{
    public string SideLabel { get; init; } = "";
    public string LineNumber { get; init; } = "";
    public string PlainText { get; init; } = "";
    public IReadOnlyList<DiffToken>? Tokens { get; init; }
    public TablePaneViewModel? Table { get; init; }
    public bool IsMissing { get; init; }
    public bool IsAddedContent { get; init; }
    public bool IsDeletedContent { get; init; }
    public bool IsFormattingContent { get; init; }
    public bool IsHeading { get; init; }
    public bool HasTable => Table is not null;
    public bool HasTokens => Tokens is { Count: > 0 };
    public bool IsEmpty => !HasTable && !HasTokens && string.IsNullOrEmpty(PlainText);
}

public sealed class TablePaneViewModel
{
    public string Title { get; init; } = "";
    public int ColumnCount { get; init; }
    public bool IsOldSide { get; init; }
    public List<TablePaneRowViewModel> Rows { get; init; } = [];
    public bool IsEmpty => Rows.Count == 0;
}

public sealed class TablePaneRowViewModel
{
    public string RowNumber { get; init; } = "";
    public List<TablePaneCellViewModel> Cells { get; init; } = [];
    public bool IsChanged { get; init; }
}

public sealed class TablePaneCellViewModel
{
    public string Text { get; init; } = "";
    public IReadOnlyList<DiffToken>? Tokens { get; init; }
    public bool IsChanged { get; init; }
    public bool IsMissing { get; init; }
    public bool IsStructureChanged { get; init; }
    public string? Note { get; init; }
    public bool HasTokens => Tokens is { Count: > 0 };
}

public sealed class DiffRowViewModel : ObservableObject
{
    private readonly MainViewModel _owner;
    private bool _isReviewed;

    public DiffRowViewModel(DiffRow row, MainViewModel owner)
    {
        _owner = owner;
        Row = row;
        _isReviewed = row.IsReviewed;
        OldSide = BuildSide(row, isOld: true);
        NewSide = BuildSide(row, isOld: false);
        ToggleReviewCommand = new RelayCommand(ToggleReview);
        CopyOldCommand = new RelayCommand(() => _owner.CopyOld(this));
        CopyNewCommand = new RelayCommand(() => _owner.CopyNew(this));
        NavigateCommand = new RelayCommand(() => _owner.NavigateToRow(this));
    }

    public DiffRow Row { get; }
    public DiffSideViewModel OldSide { get; }
    public DiffSideViewModel NewSide { get; }
    public ICommand ToggleReviewCommand { get; }
    public ICommand CopyOldCommand { get; }
    public ICommand CopyNewCommand { get; }
    public ICommand NavigateCommand { get; }

    public int RowIndex => Row.RowIndex;
    public bool IsChanged => Row.IsChanged;
    public bool IsAdded => Row.ChangeType == DiffChangeType.Added;
    public bool IsDeleted => Row.ChangeType == DiffChangeType.Deleted;
    public bool IsModified => Row.ChangeType == DiffChangeType.Modified;
    public bool IsMoved => Row.ChangeType == DiffChangeType.Moved;
    public bool IsUnchanged => !IsChanged;
    public bool IsHeading => Row.NewBlock?.Category is ParagraphCategory.Title or ParagraphCategory.Heading or ParagraphCategory.AbstractHeading
                              || Row.OldBlock?.Category is ParagraphCategory.Title or ParagraphCategory.Heading or ParagraphCategory.AbstractHeading;
    public bool IsFormattingOnly => IsChanged
        && (Row.Categories & ~(ChangeCategory.Formatting | ChangeCategory.Structure)) == 0;
    public bool HasTable => OldSide.HasTable || NewSide.HasTable;
    public bool HasDetails => Row.Details.Count > 0;
    public bool ShowRail => IsChanged;

    public string ChangeGlyph => Row.ChangeType switch
    {
        DiffChangeType.Added => "+",
        DiffChangeType.Deleted => "−",
        DiffChangeType.Moved => "↕",
        DiffChangeType.Modified => "~",
        _ => ""
    };

    public string ChangeTypeLabel => Row.ChangeType.ToDisplayName();
    public string CategoryText => Row.Categories.ToDisplayNames();
    public string Summary => Row.ChangeSummary;
    public string SectionText => Row.DisplaySection;
    public string OldLineNumber => Row.OldBlock is null ? "" : (Row.OldBlock.Index + 1).ToString();
    public string NewLineNumber => Row.NewBlock is null ? "" : (Row.NewBlock.Index + 1).ToString();
    public string MoveText => Row.MoveGroupId is null
        ? ""
        : Row.IsMoveSource
            ? "移出至其他位置"
            : "从其他位置移入";
    public string ToolTipText
    {
        get
        {
            var text = $"{ChangeTypeLabel} · {CategoryText}\n{SectionText}";
            if (!string.IsNullOrEmpty(MoveText))
                text += "\n" + MoveText;
            foreach (var detail in Row.Details)
                text += $"\n{detail.Label}: {detail.OldValue ?? "—"} → {detail.NewValue ?? "—"}";
            return text;
        }
    }

    public Brush RailBrush
    {
        get
        {
            var key = Row.ChangeType switch
            {
                DiffChangeType.Added => "RailAdded",
                DiffChangeType.Deleted => "RailDeleted",
                DiffChangeType.Moved => "RailMoved",
                DiffChangeType.Modified => IsFormattingOnly ? "RailFormatting" : "RailModified",
                _ => "Border"
            };
            return (Brush)(Application.Current.TryFindResource(key) ?? Brushes.Transparent);
        }
    }

    public bool HasOldText => !string.IsNullOrWhiteSpace(Row.OldDisplayText);
    public bool HasNewText => !string.IsNullOrWhiteSpace(Row.NewDisplayText);

    public bool IsReviewed
    {
        get => _isReviewed;
        set
        {
            if (!SetProperty(ref _isReviewed, value))
                return;
            Row.IsReviewed = value;
            _owner.OnReviewChanged(this);
        }
    }

    private void ToggleReview() => IsReviewed = !IsReviewed;

    private static DiffSideViewModel BuildSide(DiffRow row, bool isOld)
    {
        var block = isOld ? row.OldBlock : row.NewBlock;
        var otherBlock = isOld ? row.NewBlock : row.OldBlock;
        var tablePane = BuildTablePane(row, isOld);
        var line = block is null ? "" : (block.Index + 1).ToString();
        var isMissing = block is null && row.IsChanged;
        var oldOrNewType = row.ChangeType;
        var isDeletedContent = isOld && (oldOrNewType is DiffChangeType.Deleted
            || (oldOrNewType == DiffChangeType.Moved && row.IsMoveSource));
        var isAddedContent = !isOld && (oldOrNewType is DiffChangeType.Added
            || (oldOrNewType == DiffChangeType.Moved && !row.IsMoveSource));
        var hasDeletedToken = row.InlineDiff?.OldTokens.Any(t => t.Kind == DiffTokenKind.Deleted) == true;
        var hasInsertedToken = row.InlineDiff?.NewTokens.Any(t => t.Kind == DiffTokenKind.Inserted) == true;
        var formattingOnly = row.InlineDiff?.FormattingChanged == true
                             && !hasDeletedToken && !hasInsertedToken
                             && !(row.InlineDiff?.OldTokens.Any(t => t.Kind == DiffTokenKind.ObjectChanged) ?? false)
                             && !(row.InlineDiff?.NewTokens.Any(t => t.Kind == DiffTokenKind.ObjectChanged) ?? false);

        return new DiffSideViewModel
        {
            SideLabel = isOld ? "原文" : "修改后",
            LineNumber = line,
            PlainText = block?.DisplayText ?? "",
            Tokens = tablePane is null
                ? (isOld ? row.InlineDiff?.OldTokens : row.InlineDiff?.NewTokens)
                : null,
            Table = tablePane,
            IsMissing = isMissing,
            IsDeletedContent = isDeletedContent || (isOld && hasDeletedToken && row.InlineDiff is not null && row.InlineDiff.OldTokens.All(t => t.Kind != DiffTokenKind.Equal)),
            IsAddedContent = isAddedContent || (!isOld && hasInsertedToken && row.InlineDiff is not null && row.InlineDiff.NewTokens.All(t => t.Kind != DiffTokenKind.Equal)),
            IsFormattingContent = formattingOnly,
            IsHeading = (isOld ? row.OldBlock : row.NewBlock)?.Category
                        is ParagraphCategory.Title or ParagraphCategory.Heading or ParagraphCategory.AbstractHeading
        };
    }

    private static TablePaneViewModel? BuildTablePane(DiffRow row, bool isOld)
    {
        var diff = row.TableDiff;
        if (diff is null)
            return null;
        var sourceTable = isOld ? diff.OldTable : diff.NewTable;
        if (sourceTable is null)
            return null;

        var columnCount = Math.Max(diff.ColumnCount, sourceTable.ColumnCount);
        columnCount = Math.Max(columnCount, sourceTable.Rows.Count == 0 ? 0 : sourceTable.Rows.Max(r => r.Cells.Count));
        if (columnCount <= 0)
            columnCount = 1;
        var rows = new List<TablePaneRowViewModel>();
        var changedCells = 0;

        if (diff.Rows.Count == 0)
        {
            foreach (var sourceRow in sourceTable.Rows)
            {
                var cells = new List<TablePaneCellViewModel>();
                for (var i = 0; i < columnCount; i++)
                {
                    var sourceCell = i < sourceRow.Cells.Count ? sourceRow.Cells[i] : null;
                    cells.Add(new TablePaneCellViewModel
                    {
                        Text = sourceCell?.Text ?? "",
                        IsMissing = sourceCell is null
                    });
                }
                rows.Add(new TablePaneRowViewModel
                {
                    RowNumber = (sourceRow.Index + 1).ToString(),
                    Cells = cells
                });
            }
        }
        else
        {
            foreach (var rowDiff in diff.Rows)
            {
                var rowNumber = isOld ? rowDiff.OldRowIndex : rowDiff.NewRowIndex;
                var cells = new List<TablePaneCellViewModel>();
                for (var i = 0; i < columnCount; i++)
                {
                    var cell = i < rowDiff.Cells.Count ? rowDiff.Cells[i] : null;
                    if (cell is null)
                    {
                        cells.Add(new TablePaneCellViewModel { IsMissing = true });
                        continue;
                    }
                    var text = isOld ? cell.OldText : cell.NewText;
                    var tokens = isOld ? cell.InlineDiff?.OldTokens : cell.InlineDiff?.NewTokens;
                    var isChanged = cell.ChangeType != DiffChangeType.Unchanged;
                    if (isChanged)
                        changedCells++;
                    cells.Add(new TablePaneCellViewModel
                    {
                        Text = text ?? "",
                        Tokens = tokens,
                        IsChanged = isChanged,
                        IsMissing = text is null,
                        IsStructureChanged = cell.IsStructureChanged,
                        Note = cell.Note
                    });
                }
                rows.Add(new TablePaneRowViewModel
                {
                    RowNumber = rowNumber is null ? "" : (rowNumber.Value + 1).ToString(),
                    Cells = cells,
                    IsChanged = rowDiff.ChangeType != DiffChangeType.Unchanged
                });
            }
        }

        var title = $"表格 · {sourceTable.Rows.Count} 行 × {sourceTable.ColumnCount} 列";
        if (changedCells > 0)
            title += $" · {changedCells} 个单元格变化";
        return new TablePaneViewModel
        {
            Title = title,
            ColumnCount = Math.Max(1, columnCount),
            IsOldSide = isOld,
            Rows = rows
        };
    }
}

public sealed class OutlineItemViewModel
{
    public string Title { get; init; } = "";
    public string Prefix { get; init; } = "";
    public int Level { get; init; }
    public Thickness Indent { get; init; }
    public DiffRowViewModel Row { get; init; } = null!;
    public ICommand NavigateCommand { get; init; } = null!;
}

public sealed class CategoryFilterOption
{
    public string Name { get; init; } = "";
    public ChangeCategory Category { get; init; }
    public override string ToString() => Name;
}

public sealed class SectionFilterOption
{
    public string Name { get; init; } = "";
    public string? Path { get; init; }
    public int Level { get; init; }
    public Thickness Indent { get; init; }
    public override string ToString() => Name;
}

public sealed class ContextOption
{
    public int Value { get; init; }
    public string Name { get; init; } = "";
    public override string ToString() => Name;
}
