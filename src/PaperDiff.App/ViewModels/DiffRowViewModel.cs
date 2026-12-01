using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PaperDiff.Core.Diff;
using PaperDiff.Core.Models;

namespace PaperDiff.App.ViewModels;

public sealed class DiffSideViewModel
{
    public string SideLabel { get; init; } = "";
    public string LineNumber { get; init; } = "";
    public ParagraphContentViewModel? Paragraph { get; init; }
    public TablePaneViewModel? Table { get; init; }
    public bool IsMissing { get; init; }
    public bool IsAddedContent { get; init; }
    public bool IsDeletedContent { get; init; }
    public bool IsFormattingContent { get; init; }
    public bool IsHeading { get; init; }
    public bool HasTable => Table is not null;
    public bool HasParagraph => Paragraph is not null;
    public bool IsEmpty => !HasTable && !HasParagraph;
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
        var tablePane = BuildTablePane(row, isOld);
        var isMissing = block is null && row.IsChanged;
        var isDeletedContent = isOld && (row.ChangeType is DiffChangeType.Deleted
            || (row.ChangeType == DiffChangeType.Moved && row.IsMoveSource));
        var isAddedContent = !isOld && (row.ChangeType is DiffChangeType.Added
            || (row.ChangeType == DiffChangeType.Moved && !row.IsMoveSource));
        var hasDeletedToken = row.InlineDiff?.OldTokens.Any(t => t.Kind == DiffTokenKind.Deleted) == true;
        var hasInsertedToken = row.InlineDiff?.NewTokens.Any(t => t.Kind == DiffTokenKind.Inserted) == true;
        var formattingOnly = row.InlineDiff?.FormattingChanged == true
                             && !hasDeletedToken && !hasInsertedToken
                             && !(row.InlineDiff?.OldTokens.Any(t => t.Kind == DiffTokenKind.ObjectChanged) ?? false)
                             && !(row.InlineDiff?.NewTokens.Any(t => t.Kind == DiffTokenKind.ObjectChanged) ?? false);

        var paragraph = tablePane is null && block is ParagraphBlock paragraphBlock
            ? BuildParagraphContent(row, paragraphBlock, isOld)
            : null;

        return new DiffSideViewModel
        {
            SideLabel = isOld ? "原文" : "修改后",
            LineNumber = block is null ? "" : (block.Index + 1).ToString(),
            Paragraph = paragraph,
            Table = tablePane,
            IsMissing = isMissing,
            IsDeletedContent = isDeletedContent || (isOld && hasDeletedToken && row.InlineDiff is not null && row.InlineDiff.OldTokens.All(t => t.Kind != DiffTokenKind.Equal)),
            IsAddedContent = isAddedContent || (!isOld && hasInsertedToken && row.InlineDiff is not null && row.InlineDiff.NewTokens.All(t => t.Kind != DiffTokenKind.Equal)),
            IsFormattingContent = formattingOnly,
            IsHeading = block?.Category is ParagraphCategory.Title or ParagraphCategory.Heading or ParagraphCategory.AbstractHeading
        };
    }

    private static ParagraphContentViewModel BuildParagraphContent(DiffRow row, ParagraphBlock block, bool isOld)
    {
        var tokens = isOld ? row.InlineDiff?.OldTokens : row.InlineDiff?.NewTokens;
        if (tokens is null || tokens.Count == 0)
            tokens = TextDiffEngine.BuildNeutralTokens(block).ToList();

        var parts = BuildParagraphParts(tokens.ToList(), row, isOld);
        var isHeading = block.Category is ParagraphCategory.Title or ParagraphCategory.Heading or ParagraphCategory.AbstractHeading;
        var margin = block.Category switch
        {
            ParagraphCategory.Title => new Thickness(0, 10, 0, 10),
            ParagraphCategory.Heading or ParagraphCategory.AbstractHeading => new Thickness(0, 14, 0, 5),
            ParagraphCategory.Caption => new Thickness(0, 6, 0, 4),
            _ => new Thickness(0, 2, 0, 4)
        };

        return new ParagraphContentViewModel
        {
            Parts = parts,
            TextAlignment = ParseTextAlignment(block.TextAlignment),
            EmptyText = parts.Count == 0 ? (block.IsEmpty ? "（空段落）" : "") : "",
            IsHeading = isHeading,
            IsChanged = row.IsChanged,
            Margin = margin
        };
    }

    private static List<ParagraphPartViewModel> BuildParagraphParts(List<DiffToken> tokens, DiffRow row, bool isOld)
    {
        var parts = new List<ParagraphPartViewModel>();
        var textBuffer = new List<DiffToken>();

        void FlushText()
        {
            if (textBuffer.Count == 0)
                return;
            parts.Add(new ParagraphPartViewModel
            {
                Kind = ParagraphPartKind.Text,
                Tokens = textBuffer.ToList(),
                IsChanged = textBuffer.Any(token =>
                    token.Kind is DiffTokenKind.Inserted or DiffTokenKind.Deleted or DiffTokenKind.ObjectChanged
                    || token.FormatChanged)
            });
            textBuffer.Clear();
        }

        foreach (var token in tokens)
        {
            if (!token.IsObject)
            {
                if (!string.IsNullOrEmpty(token.Text))
                    textBuffer.Add(token);
                continue;
            }

            FlushText();
            if (token.Images.Count > 0)
            {
                var badge = ImageBadge(token, row, isOld);
                foreach (var image in token.Images)
                {
                    parts.Add(new ParagraphPartViewModel
                    {
                        Kind = ParagraphPartKind.Image,
                        Image = new InlineImageViewModel(image, badge, badge.Length > 0),
                        Label = token.ObjectLabel ?? "图片",
                        IsChanged = badge.Length > 0
                    });
                }
                continue;
            }

            var label = string.IsNullOrWhiteSpace(token.ObjectLabel)
                ? ObjectKindFallback(token.ObjectKind)
                : token.ObjectLabel!;
            parts.Add(BuildObjectPart(token.ObjectKind, label, token.ObjectDetail,
                ImageBadge(token, row, isOld), token.Kind != DiffTokenKind.Equal));
        }

        FlushText();
        return parts;
    }

    private static ParagraphPartViewModel BuildObjectPart(
        InlineObjectKind? kind,
        string label,
        string? detail,
        string? badge,
        bool changed)
    {
        var limited = kind is not (InlineObjectKind.Footnote or InlineObjectKind.Endnote);
        return new ParagraphPartViewModel
        {
            Kind = ParagraphPartKind.Object,
            Label = (limited ? "⚠ " : "") + label,
            Detail = detail,
            ObjectKind = kind,
            IsUnsupported = limited,
            IsChanged = changed || !string.IsNullOrEmpty(badge),
            Badge = badge
        };
    }

    private static string ImageBadge(DiffToken token, DiffRow row, bool isOld)
    {
        if (token.Kind == DiffTokenKind.Deleted)
            return "删除";
        if (token.Kind == DiffTokenKind.Inserted)
            return "新增";
        if (token.Kind == DiffTokenKind.ObjectChanged)
            return token.ObjectSizeChanged ? "尺寸变化" : "替换";
        if (row.ChangeType == DiffChangeType.Deleted && isOld)
            return "删除";
        if (row.ChangeType == DiffChangeType.Added && !isOld)
            return "新增";
        if (row.ChangeType == DiffChangeType.Moved)
            return "移动";
        return "";
    }

    private static string ObjectKindFallback(InlineObjectKind? kind) => kind switch
    {
        InlineObjectKind.Image => "[图片]",
        InlineObjectKind.Equation => "[公式]",
        InlineObjectKind.Chart => "[图表，不预览]",
        InlineObjectKind.TextBox => "[文本框，不预览]",
        InlineObjectKind.EmbeddedObject => "[嵌入对象，不预览]",
        InlineObjectKind.Shape => "[图形，不预览]",
        InlineObjectKind.Footnote => "[脚注]",
        InlineObjectKind.Endnote => "[尾注]",
        _ => "[对象]"
    };

    private static TextAlignment ParseTextAlignment(string value)
        => Enum.TryParse<TextAlignment>(value, ignoreCase: true, out var alignment)
            ? alignment
            : TextAlignment.Left;

    private static VerticalAlignment ParseVerticalAlignment(string value)
        => Enum.TryParse<VerticalAlignment>(value, ignoreCase: true, out var alignment)
            ? alignment
            : VerticalAlignment.Top;

    private static TablePaneViewModel? BuildTablePane(DiffRow row, bool isOld)
    {
        var diff = row.TableDiff;
        if (diff is null)
            return null;
        var sourceTable = isOld ? diff.OldTable : diff.NewTable;
        if (sourceTable is null)
            return null;

        var rowDiffs = new Dictionary<int, TableRowDiff>();
        foreach (var rowDiff in diff.Rows)
        {
            var index = isOld ? rowDiff.OldRowIndex : rowDiff.NewRowIndex;
            if (index.HasValue && !rowDiffs.ContainsKey(index.Value))
                rowDiffs[index.Value] = rowDiff;
        }

        var neededColumns = sourceTable.ColumnCount;
        foreach (var rowModel in sourceTable.Rows)
        {
            foreach (var cell in rowModel.Cells)
                neededColumns = Math.Max(neededColumns, cell.GridColumn + Math.Max(1, cell.GridSpan));
        }
        var columnCount = Math.Max(1, Math.Max(neededColumns, Math.Max(sourceTable.Columns.Count, diff.ColumnCount)));
        var widths = BuildColumnWidths(sourceTable, columnCount);

        var covered = new HashSet<(int Row, int Column)>();
        foreach (var rowModel in sourceTable.Rows)
        {
            foreach (var cell in rowModel.Cells)
            {
                if (cell.RowSpan <= 1)
                    continue;
                for (var offset = 1; offset < cell.RowSpan; offset++)
                    covered.Add((rowModel.Index + offset, cell.GridColumn));
            }
        }

        var gridFallback = !sourceTable.HasBorders
                           && sourceTable.Rows.SelectMany(item => item.Cells).All(cell => cell.Borders is null);
        var tableRows = new List<TablePaneRowViewModel>();
        var changedCells = 0;
        foreach (var rowModel in sourceTable.Rows)
        {
            rowDiffs.TryGetValue(rowModel.Index, out var rowDiff);
            var cells = new List<TablePaneCellViewModel>();
            var cellIndex = 0;
            foreach (var cell in rowModel.Cells)
            {
                if (cell.VerticalMerge == TableVerticalMerge.Continue
                    && covered.Contains((rowModel.Index, cell.GridColumn)))
                {
                    cellIndex++;
                    continue;
                }

                var cellDiff = rowDiff is not null && cellIndex < rowDiff.Cells.Count
                    ? rowDiff.Cells[cellIndex]
                    : null;
                cellIndex++;
                var changed = cellDiff is not null && cellDiff.ChangeType != DiffChangeType.Unchanged;
                if (changed)
                    changedCells++;

                var columnSpan = Math.Max(1, Math.Min(cell.GridSpan, columnCount - cell.GridColumn));
                cells.Add(new TablePaneCellViewModel
                {
                    Row = rowModel.Index,
                    Column = cell.GridColumn,
                    RowSpan = Math.Max(1, Math.Min(cell.RowSpan, sourceTable.Rows.Count - rowModel.Index)),
                    ColumnSpan = columnSpan,
                    Content = BuildCellContent(cell, cellDiff, isOld),
                    IsChanged = changed,
                    IsStructureChanged = cellDiff?.IsStructureChanged == true,
                    IsHeader = rowModel.IsHeader,
                    Note = cellDiff?.Note,
                    Shading = cell.Shading,
                    VerticalContentAlignment = ParseVerticalAlignment(cell.VerticalAlignment),
                    Borders = BuildCellBorders(cell)
                });
            }

            tableRows.Add(new TablePaneRowViewModel
            {
                RowNumber = (rowModel.Index + 1).ToString(),
                IsHeader = rowModel.IsHeader,
                IsChanged = rowDiff is not null && rowDiff.ChangeType != DiffChangeType.Unchanged,
                MinHeight = rowModel.HeightTwips is > 0 ? rowModel.HeightTwips.Value / 15.0 : 30,
                Cells = cells
            });
        }

        var title = $"表格 · {sourceTable.Rows.Count} 行 × {columnCount} 列";
        if (sourceTable.HasMergedCells)
            title += $" · {sourceTable.MergedCellCount} 个合并单元格";
        if (changedCells > 0)
            title += $" · {changedCells} 个单元格变化";
        if (diff.StructureChanged && changedCells == 0)
            title += " · 表格结构变化";
        title += isOld ? " · 原文" : " · 修改后";

        var subtitleParts = new List<string> { "按文档表格网格渲染" };
        if (diff.StructureChanged)
            subtitleParts.Add("已检测到行列/合并结构变化");
        if (gridFallback)
            subtitleParts.Add("未声明显式边框，显示参考网格");
        if (widths.Sum() > 640)
            subtitleParts.Add("宽表支持横向滚动");

        return new TablePaneViewModel
        {
            Title = title,
            Subtitle = string.Join(" · ", subtitleParts),
            IsOldSide = isOld,
            HasMergedCells = sourceTable.HasMergedCells,
            HasChanges = changedCells > 0 || diff.StructureChanged,
            StructureChanged = diff.StructureChanged,
            IsWide = widths.Sum() > 640,
            ShowGridFallback = gridFallback,
            TableAlignment = sourceTable.TableAlignment ?? "left",
            Columns = widths.Select(width => new TableColumnViewModel { Width = width }).ToList(),
            Rows = tableRows,
            TotalWidth = widths.Sum()
        };
    }

    private static double[] BuildColumnWidths(TableBlock table, int columnCount)
    {
        var widths = new double[columnCount];
        var knownTotal = 0.0;
        var knownCount = 0;
        for (var i = 0; i < columnCount; i++)
        {
            var width = i < table.Columns.Count ? table.Columns[i].WidthPx : 0;
            widths[i] = width;
            if (width > 0)
            {
                knownTotal += width;
                knownCount++;
            }
        }

        var fallbackWidth = knownCount > 0
            ? Math.Max(72, knownTotal / knownCount)
            : table.TableWidthTwips is > 0
                ? Math.Max(64, table.TableWidthTwips.Value / 15.0 / columnCount)
                : 120;
        for (var i = 0; i < columnCount; i++)
        {
            if (widths[i] <= 0)
                widths[i] = fallbackWidth;
            widths[i] = Math.Clamp(widths[i], 42, 560);
        }
        return widths;
    }

    private static TableCellBordersViewModel BuildCellBorders(TableCellModel cell)
    {
        if (cell.Borders is null)
        {
            return new TableCellBordersViewModel
            {
                Top = true,
                Bottom = true,
                Left = true,
                Right = true
            };
        }

        var color = cell.Borders.Top?.Color
                    ?? cell.Borders.Left?.Color
                    ?? cell.Borders.Right?.Color
                    ?? cell.Borders.Bottom?.Color;
        return new TableCellBordersViewModel
        {
            Top = cell.Borders.Top?.Visible == true,
            Bottom = cell.Borders.Bottom?.Visible == true,
            Left = cell.Borders.Left?.Visible == true,
            Right = cell.Borders.Right?.Visible == true,
            Color = color
        };
    }

    private static ParagraphContentViewModel BuildCellContent(
        TableCellModel cell,
        TableCellDiff? cellDiff,
        bool isOld)
    {
        var text = cellDiff is null
            ? cell.Text
            : isOld ? cellDiff.OldText ?? "" : cellDiff.NewText ?? "";
        var tokens = isOld ? cellDiff?.InlineDiff?.OldTokens : cellDiff?.InlineDiff?.NewTokens;
        var cleaned = RemoveObjectLabels(text, cell.Objects);
        var parts = new List<ParagraphPartViewModel>();

        if (tokens is { Count: > 0 }
            && (!string.IsNullOrWhiteSpace(cleaned) || cell.Objects.Count == 0))
        {
            var textTokens = tokens.Where(token => !token.IsObject).ToList();
            if (textTokens.Count > 0)
            {
                parts.Add(new ParagraphPartViewModel
                {
                    Kind = ParagraphPartKind.Text,
                    Tokens = textTokens,
                    IsChanged = cellDiff is not null && cellDiff.ChangeType != DiffChangeType.Unchanged
                });
            }
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(cleaned))
            {
                parts.Add(new ParagraphPartViewModel
                {
                    Kind = ParagraphPartKind.Text,
                    Tokens = new[] { new DiffToken { Text = cleaned, Format = TextFormat.Default } },
                    IsChanged = cellDiff is not null && cellDiff.ChangeType != DiffChangeType.Unchanged
                });
            }
        }

        var badge = (cellDiff?.ChangeType) switch
        {
            DiffChangeType.Added => "新增",
            DiffChangeType.Deleted => "删除",
            DiffChangeType.Modified when cellDiff?.Note?.Contains("对象", StringComparison.Ordinal) == true => "修改",
            DiffChangeType.Moved => "移动",
            _ => ""
        };
        var objectBadge = badge is "修改" or "新增" or "删除" or "移动" ? badge : "";

        foreach (var obj in cell.Objects)
        {
            if (obj.Kind == InlineObjectKind.Image)
            {
                foreach (var image in obj.Images)
                {
                    parts.Add(new ParagraphPartViewModel
                    {
                        Kind = ParagraphPartKind.Image,
                        Image = new InlineImageViewModel(image, objectBadge, objectBadge.Length > 0),
                        Label = obj.DisplayLabel,
                        IsChanged = objectBadge.Length > 0
                    });
                }
                if (obj.Images.Count == 0)
                    parts.Add(BuildObjectPart(InlineObjectKind.Image, obj.DisplayLabel, obj.Detail, objectBadge, objectBadge.Length > 0));
                continue;
            }

            parts.Add(BuildObjectPart(obj.Kind, obj.DisplayLabel, obj.Detail, objectBadge, objectBadge.Length > 0));
        }

        return new ParagraphContentViewModel
        {
            Parts = parts,
            TextAlignment = ParseTextAlignment(cell.HorizontalAlignment),
            EmptyText = " ",
            Margin = new Thickness(0),
            IsChanged = cellDiff is not null && cellDiff.ChangeType != DiffChangeType.Unchanged,
            ChangeBadge = badge.Length > 0 ? badge : null
        };
    }

    private static string RemoveObjectLabels(string text, IEnumerable<InlineObject> objects)
    {
        foreach (var obj in objects)
        {
            if (!string.IsNullOrEmpty(obj.DisplayLabel))
                text = text.Replace(obj.DisplayLabel, "", StringComparison.Ordinal);
        }
        return text.Trim();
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

public enum ReaderDisplayMode
{
    FullText,
    ChangesOnly,
    ChangesWithContext
}

public sealed class DisplayModeOption
{
    public ReaderDisplayMode Mode { get; init; }
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public override string ToString() => Name;
}
