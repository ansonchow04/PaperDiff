using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PaperDiff.App.ViewModels;

namespace PaperDiff.App.Controls;

public partial class TableDiffPaneView : UserControl
{
    private double _lastBuildViewportWidth = -1;

    public TableDiffPaneView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Rebuild();
        Loaded += (_, _) => Rebuild();
        TableScroll.PreviewMouseWheel += OnTableWheel;
        TableScroll.SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.NewSize.Width - _lastBuildViewportWidth) >= 6)
                Rebuild();
        };
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == FontSizeProperty && DataContext is TablePaneViewModel)
            Rebuild();
    }

    private void OnTableWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
            return;
        var pageScroll = FindAncestor<ScrollViewer>(this);
        if (pageScroll is null)
            return;
        pageScroll.ScrollToVerticalOffset(pageScroll.VerticalOffset - e.Delta * 0.7);
        e.Handled = true;
    }

    private static T? FindAncestor<T>(DependencyObject start) where T : DependencyObject
    {
        var current = VisualTreeHelper.GetParent(start);
        while (current is not null)
        {
            if (current is T match)
                return match;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private void Rebuild()
    {
        TableGrid.Children.Clear();
        TableGrid.ColumnDefinitions.Clear();
        TableGrid.RowDefinitions.Clear();

        if (DataContext is not TablePaneViewModel table || table.IsEmpty)
        {
            TableGrid.Width = 0;
            return;
        }

        var availableWidth = TableScroll.ActualWidth > 80 ? TableScroll.ActualWidth - 8 : 0;
        _lastBuildViewportWidth = TableScroll.ActualWidth;
        var scale = availableWidth > 0
                    && table.TotalWidth > availableWidth
                    && table.TotalWidth <= availableWidth * 1.65
            ? availableWidth / table.TotalWidth
            : 1.0;
        var scaledWidths = table.Columns
            .Select(column => Math.Max(36, column.Width * scale))
            .ToArray();
        TableGrid.Width = Math.Max(1, scaledWidths.Sum());
        TableGrid.Background = ThemeBrush("PageBackground", Brushes.White);
        TableGrid.HorizontalAlignment = HorizontalAlignment.Left;

        foreach (var width in scaledWidths)
        {
            TableGrid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(width)
            });
        }

        foreach (var row in table.Rows)
        {
            TableGrid.RowDefinitions.Add(new RowDefinition
            {
                Height = GridLength.Auto,
                MinHeight = Math.Max(26, row.MinHeight)
            });
        }

        foreach (var row in table.Rows)
        {
            foreach (var cell in row.Cells)
            {
                var maxImageWidth = 0.0;
                for (var i = cell.Column; i < Math.Min(scaledWidths.Length, cell.Column + cell.ColumnSpan); i++)
                    maxImageWidth += scaledWidths[i];
                maxImageWidth = Math.Max(100, maxImageWidth - 26);

                var view = new PaperParagraphView
                {
                    MaxImageWidth = maxImageWidth,
                    FontSize = this.FontSize,
                    FontWeight = cell.IsHeader || row.IsHeader ? FontWeights.SemiBold : FontWeights.Normal,
                    VerticalAlignment = cell.VerticalContentAlignment,
                    Foreground = cell.IsChanged
                        ? ThemeBrush("TextPrimary", Brushes.Black)
                        : ContrastForeground(cell.Shading),
                    Margin = new Thickness(7, 5, 7, 5)
                };
                view.Paragraph = cell.Content;

                var shading = ParseShading(cell.Shading);
                var layers = new Grid();
                if (cell.IsChanged)
                {
                    var key = table.IsOldSide ? "DiffDeleteCell" : "DiffInsertCell";
                    layers.Children.Add(new Border
                    {
                        Background = ThemeBrush(key, Brushes.LightYellow),
                        Opacity = 0.82
                    });
                }
                layers.Children.Add(view);

                var border = new Border
                {
                    Background = shading ?? ThemeBrush("PageBackground", Brushes.White),
                    BorderBrush = ContrastBorder(cell.Borders.Color),
                    BorderThickness = new Thickness(
                        cell.Borders.Left ? 1 : 0,
                        cell.Borders.Top ? 1 : 0,
                        cell.Borders.Right ? 1 : 0,
                        cell.Borders.Bottom ? 1 : 0),
                    Child = layers,
                    ToolTip = cell.Note,
                    ClipToBounds = true,
                    SnapsToDevicePixels = true
                };

                Grid.SetRow(border, cell.Row);
                Grid.SetColumn(border, cell.Column);
                Grid.SetRowSpan(border, Math.Max(1, cell.RowSpan));
                Grid.SetColumnSpan(border, Math.Max(1, cell.ColumnSpan));
                TableGrid.Children.Add(border);
            }
        }

        if (TableScroll.HorizontalOffset > 0)
            TableScroll.ScrollToHorizontalOffset(0);
    }

    private Brush ThemeBrush(string key, Brush fallback)
    {
        return TryFindResource(key) as Brush
               ?? Application.Current?.TryFindResource(key) as Brush
               ?? fallback;
    }

    private static Brush? ParseShading(string? shading)
    {
        if (string.IsNullOrWhiteSpace(shading) || shading.Equals("auto", StringComparison.OrdinalIgnoreCase))
            return null;
        var value = shading.Trim();
        if (!value.StartsWith('#'))
            value = "#" + value;
        return ParseBrush(value);
    }

    private static Brush? ParseBrush(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)
            || value.Equals("auto", StringComparison.OrdinalIgnoreCase))
            return null;
        if (!value.StartsWith('#'))
            value = "#" + value;
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(value);
            return new SolidColorBrush(color);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private Brush ContrastForeground(string? shading)
    {
        var defaultForeground = ThemeBrush("TextPrimary", Brushes.Black);
        if (ParseShading(shading) is not SolidColorBrush background
            || defaultForeground is not SolidColorBrush foreground)
            return defaultForeground;

        var first = RelativeLuminance(foreground.Color);
        var second = RelativeLuminance(background.Color);
        var ratio = (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
        if (ratio >= 2.5)
            return defaultForeground;
        return second > 0.5 ? Brushes.Black : Brushes.White;
    }

    private Brush ContrastBorder(string? color)
    {
        var fallback = ThemeBrush("BorderStrong", Brushes.Gray);
        if (ParseBrush(color) is not SolidColorBrush border)
            return fallback;
        if (ThemeBrush("PageBackground", Brushes.White) is not SolidColorBrush background)
            return border;

        var first = RelativeLuminance(border.Color);
        var second = RelativeLuminance(background.Color);
        var ratio = (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
        return ratio >= 1.35 ? border : fallback;
    }

    private static double RelativeLuminance(Color color)
    {
        static double Channel(byte value)
        {
            var normalized = value / 255.0;
            return normalized <= 0.03928
                ? normalized / 12.92
                : Math.Pow((normalized + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }
}
