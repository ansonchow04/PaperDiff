using System.Windows;
using System.Windows.Media;
using PaperDiff.App.Services;
using PaperDiff.Core.Models;

namespace PaperDiff.App.ViewModels;

public enum ParagraphPartKind
{
    Text,
    Image,
    Object
}

public sealed class ParagraphContentViewModel
{
    public IReadOnlyList<ParagraphPartViewModel> Parts { get; init; } = [];
    public TextAlignment TextAlignment { get; init; } = TextAlignment.Left;
    public string EmptyText { get; init; } = "（空段落）";
    public bool IsHeading { get; init; }
    public bool IsChanged { get; init; }
    public string? ChangeBadge { get; init; }
    public Thickness Margin { get; init; } = new(0, 3, 0, 3);
    public bool HasParts => Parts.Count > 0;
}

public sealed class ParagraphPartViewModel
{
    public ParagraphPartKind Kind { get; init; }
    public IReadOnlyList<DiffToken> Tokens { get; init; } = [];
    public InlineImageViewModel? Image { get; init; }
    public string Label { get; init; } = "";
    public string? Detail { get; init; }
    public InlineObjectKind? ObjectKind { get; init; }
    public bool IsUnsupported { get; init; }
    public bool IsChanged { get; init; }
    public string? Badge { get; init; }
    public bool IsText => Kind == ParagraphPartKind.Text;
    public bool IsImage => Kind == ParagraphPartKind.Image;
    public bool IsObject => Kind == ParagraphPartKind.Object;
}

public sealed class InlineImageViewModel
{
    private readonly InlineImageData _image;
    private bool _loaded;
    private string? _unavailableReason;

    public InlineImageViewModel(InlineImageData image, string badge, bool isChanged)
    {
        _image = image;
        Badge = badge;
        IsChanged = isChanged;
        if (!image.HasBytes)
            _unavailableReason = "图片数据未嵌入文档或为外链，无法在本地预览。";
    }

    public ImageSource? Source { get; private set; }
    public bool HasPreview { get; private set; }
    public string Badge { get; } = "";
    public bool IsChanged { get; }
    public string? AltText => _image.AltText;
    public bool IsFloating => _image.IsFloating;
    public double DisplayWidthPx => _image.DisplayWidthPx;
    public double DisplayHeightPx => _image.DisplayHeightPx;
    public string ContentType => _image.ContentType;
    public string? UnavailableReason => _unavailableReason;
    public string SizeLabel
    {
        get
        {
            var size = DisplayWidthPx > 0 && DisplayHeightPx > 0
                ? $"{DisplayWidthPx:0} × {DisplayHeightPx:0} px"
                : "原始尺寸";
            return IsFloating ? size + " · 浮动" : size;
        }
    }

    public string PreferredLabel => string.IsNullOrWhiteSpace(AltText) ? "文档图片" : AltText!;

    public void EnsureLoaded()
    {
        if (_loaded)
            return;
        _loaded = true;
        Source = ImagePreviewCache.Load(_image, out var error);
        HasPreview = Source is not null;
        if (!HasPreview)
            _unavailableReason = error ?? "图片无法预览。";
    }
}

public sealed class TablePaneViewModel
{
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public bool IsOldSide { get; init; }
    public bool HasMergedCells { get; init; }
    public bool HasChanges { get; init; }
    public bool StructureChanged { get; init; }
    public bool IsWide { get; init; }
    public bool ShowGridFallback { get; init; }
    public string TableAlignment { get; init; } = "left";
    public IReadOnlyList<TableColumnViewModel> Columns { get; init; } = [];
    public IReadOnlyList<TablePaneRowViewModel> Rows { get; init; } = [];
    public double TotalWidth { get; init; }
    public bool IsEmpty => Rows.Count == 0 || Columns.Count == 0;
}

public sealed class TableColumnViewModel
{
    public double Width { get; init; } = 110;
}

public sealed class TablePaneRowViewModel
{
    public string RowNumber { get; init; } = "";
    public bool IsHeader { get; init; }
    public bool IsChanged { get; init; }
    public double MinHeight { get; init; } = 30;
    public IReadOnlyList<TablePaneCellViewModel> Cells { get; init; } = [];
}

public sealed class TablePaneCellViewModel
{
    public int Row { get; init; }
    public int Column { get; init; }
    public int RowSpan { get; init; } = 1;
    public int ColumnSpan { get; init; } = 1;
    public ParagraphContentViewModel Content { get; init; } = new();
    public bool IsChanged { get; init; }
    public bool IsStructureChanged { get; init; }
    public bool IsHeader { get; init; }
    public string? Note { get; init; }
    public string? Shading { get; init; }
    public VerticalAlignment VerticalContentAlignment { get; init; } = VerticalAlignment.Top;
    public TableCellBordersViewModel Borders { get; init; } = new();
}

public sealed class TableCellBordersViewModel
{
    public bool Top { get; init; } = true;
    public bool Bottom { get; init; } = true;
    public bool Left { get; init; } = true;
    public bool Right { get; init; } = true;
    public string? Color { get; init; }
    public bool HasAny => Top || Bottom || Left || Right;
}
