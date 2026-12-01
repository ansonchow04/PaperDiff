using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using PaperDiff.App.ViewModels;
using PaperDiff.Core.Models;

namespace PaperDiff.App.Controls;

public sealed class PaperParagraphView : ContentControl
{
    public static readonly DependencyProperty ParagraphProperty = DependencyProperty.Register(
        nameof(Paragraph), typeof(ParagraphContentViewModel), typeof(PaperParagraphView),
        new PropertyMetadata(null, OnParagraphChanged));

    public static readonly DependencyProperty MaxImageWidthProperty = DependencyProperty.Register(
        nameof(MaxImageWidth), typeof(double), typeof(PaperParagraphView),
        new PropertyMetadata(520.0, OnParagraphChanged));

    private double _lastAvailableWidth;

    public PaperParagraphView()
    {
        Focusable = false;
        IsTabStop = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Top;
        SnapsToDevicePixels = true;
        SizeChanged += (_, e) =>
        {
            if (Paragraph is null)
                return;
            if (Math.Abs(e.NewSize.Width - _lastAvailableWidth) < 12)
                return;
            _lastAvailableWidth = e.NewSize.Width;
            Rebuild();
        };
    }

    public ParagraphContentViewModel? Paragraph
    {
        get => (ParagraphContentViewModel?)GetValue(ParagraphProperty);
        set => SetValue(ParagraphProperty, value);
    }

    public double MaxImageWidth
    {
        get => (double)GetValue(MaxImageWidthProperty);
        set => SetValue(MaxImageWidthProperty, value);
    }

    private static void OnParagraphChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((PaperParagraphView)d).Rebuild();

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if ((e.Property == FontSizeProperty || e.Property == ForegroundProperty) && Paragraph is not null)
            Rebuild();
    }

    private void Rebuild()
    {
        var content = Paragraph;
        if (content is null)
        {
            Content = null;
            return;
        }

        var panel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        if (!content.HasParts)
        {
            if (!string.IsNullOrEmpty(content.EmptyText))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = content.EmptyText,
                    FontSize = Math.Max(10, this.FontSize - 1),
                    FontStyle = FontStyles.Italic,
                    Foreground = ThemeBrush("TextMuted", Brushes.Gray),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = content.Margin
                });
            }
        }
        else
        {
            foreach (var part in content.Parts)
            {
                switch (part.Kind)
                {
                    case ParagraphPartKind.Text:
                        var textBlock = BuildTextBlock(part, content);
                        if (textBlock is not null)
                            panel.Children.Add(textBlock);
                        break;
                    case ParagraphPartKind.Image when part.Image is not null:
                        panel.Children.Add(BuildImageCard(part.Image, content.TextAlignment));
                        break;
                    case ParagraphPartKind.Object:
                        panel.Children.Add(BuildObjectCard(part));
                        break;
                }
            }
        }

        Content = panel;
    }

    private TextBlock? BuildTextBlock(ParagraphPartViewModel part, ParagraphContentViewModel content)
    {
        var tokens = part.Tokens.Where(token => !string.IsNullOrEmpty(token.Text)).ToList();
        if (tokens.Count == 0)
            return null;

        var fontScale = FontSize / 14.0;
        var maxTokenFontSize = tokens
            .Select(token => token.Format.FontSize is > 0
                ? Math.Clamp(token.Format.FontSize.Value * 96.0 / 72.0 * fontScale, 7, 64)
                : FontSize)
            .DefaultIfEmpty(FontSize)
            .Max();
        var textBlock = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = content.TextAlignment,
            FontSize = this.FontSize,
            FontFamily = this.FontFamily,
            FontWeight = this.FontWeight,
            FontStyle = this.FontStyle,
            Foreground = this.Foreground ?? ThemeBrush("TextPrimary", Brushes.Black),
            LineHeight = Math.Max(maxTokenFontSize * 1.35, FontSize * 1.55),
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            Margin = content.Margin,
            SnapsToDevicePixels = true
        };

        foreach (var token in tokens)
        {
            if (token.IsObject)
            {
                textBlock.Inlines.Add(BuildObjectRun(token));
                continue;
            }

            var segments = token.Text.Split('\n');
            for (var index = 0; index < segments.Length; index++)
            {
                if (segments[index].Length > 0)
                {
                    var run = BuildRun(token);
                    run.Text = segments[index];
                    textBlock.Inlines.Add(run);
                }
                if (index < segments.Length - 1)
                    textBlock.Inlines.Add(new LineBreak());
            }
        }
        return textBlock;
    }

    private Run BuildRun(DiffToken token)
    {
        var run = new Run(token.Text);

        if (token.Kind == DiffTokenKind.Deleted)
        {
            run.Background = ThemeBrush("DiffDeleteBackground", Brushes.MistyRose);
            run.Foreground = ThemeBrush("DiffDeleteForeground", Brushes.DarkRed);
            run.TextDecorations = TextDecorations.Strikethrough;
        }
        else if (token.Kind == DiffTokenKind.Inserted)
        {
            run.Background = ThemeBrush("DiffInsertBackground", Brushes.Honeydew);
            run.Foreground = ThemeBrush("DiffInsertForeground", Brushes.DarkGreen);
        }
        else if (token.Kind == DiffTokenKind.ObjectChanged)
        {
            run.Background = ThemeBrush("DiffFormatBackground", Brushes.LemonChiffon);
            run.Foreground = ThemeBrush("DiffFormatForeground", Brushes.DarkGoldenrod);
            run.FontWeight = FontWeights.SemiBold;
        }
        else if (token.FormatChanged)
        {
            run.Background = ThemeBrush("DiffFormatBackground", Brushes.LemonChiffon);
            run.Foreground = ThemeBrush("DiffFormatForeground", Brushes.DarkGoldenrod);
        }

        if (token.Format.Bold)
            run.FontWeight = FontWeights.Bold;
        if (token.Format.Italic)
            run.FontStyle = FontStyles.Italic;
        if (token.Format.IsSuperscript)
            run.BaselineAlignment = BaselineAlignment.Superscript;
        else if (token.Format.IsSubscript)
            run.BaselineAlignment = BaselineAlignment.Subscript;

        if (token.Format.FontSize is > 0)
            run.FontSize = Math.Clamp(token.Format.FontSize.Value * 96.0 / 72.0 * (FontSize / 14.0), 7, 64);
        if (!string.IsNullOrWhiteSpace(token.Format.FontName))
        {
            try
            {
                run.FontFamily = new FontFamily(token.Format.FontName!);
            }
            catch
            {
                // Missing fonts fall back to the inherited family.
            }
        }

        if (token.Kind == DiffTokenKind.Equal && !token.FormatChanged)
        {
            var color = ParseBrush(token.Format.Color);
            if (color is SolidColorBrush colorBrush && HasSufficientContrast(colorBrush.Color))
                run.Foreground = color;
            var highlight = HighlightBrush(token.Format.Highlight);
            if (highlight is not null)
            {
                run.Background = highlight;
                if (highlight is SolidColorBrush highlightBrush)
                {
                    run.Foreground = RelativeLuminance(highlightBrush.Color) > 0.48
                        ? Brushes.Black
                        : Brushes.White;
                }
            }
        }

        var decorations = new TextDecorationCollection();
        if (token.Format.Underline || token.FormatChanged)
            decorations.Add(TextDecorations.Underline[0]);
        if (token.Format.Strike || token.Kind == DiffTokenKind.Deleted)
            decorations.Add(TextDecorations.Strikethrough[0]);
        if (decorations.Count > 0)
            run.TextDecorations = decorations;
        return run;
    }

    private Run BuildObjectRun(DiffToken token)
    {
        var run = new Run(string.IsNullOrWhiteSpace(token.ObjectLabel) ? token.Text : token.ObjectLabel)
        {
            Background = ThemeBrush("DiffObjectBackground", Brushes.Lavender),
            Foreground = ThemeBrush("DiffObjectForeground", Brushes.Purple),
            FontSize = Math.Max(10, this.FontSize - 1),
            FontWeight = FontWeights.SemiBold
        };
        return run;
    }

    private FrameworkElement BuildImageCard(InlineImageViewModel image, TextAlignment alignment)
    {
        image.EnsureLoaded();
        var borderColorKey = image.Badge switch
        {
            "删除" => "RailDeleted",
            "新增" => "RailAdded",
            "替换" or "尺寸变化" or "修改" => "RailFormatting",
            "移动" => "RailMoved",
            _ => "PageBorder"
        };
        var card = new Border
        {
            Background = ThemeBrush("PageBackground", Brushes.White),
            BorderBrush = ThemeBrush(borderColorKey, ThemeBrush("PageBorder", Brushes.LightGray)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5),
            Margin = new Thickness(0, 4, 0, 8),
            HorizontalAlignment = alignment switch
            {
                TextAlignment.Center => HorizontalAlignment.Center,
                TextAlignment.Right => HorizontalAlignment.Right,
                _ => HorizontalAlignment.Left
            },
            SnapsToDevicePixels = true
        };

        var stack = new StackPanel { Orientation = Orientation.Vertical };
        var preview = new Grid();
        if (image.HasPreview && image.Source is not null)
        {
            var available = ActualWidth > 40 ? ActualWidth - 14 : MaxImageWidth;
            var maxWidth = Math.Max(100, Math.Min(MaxImageWidth, available));
            var width = image.DisplayWidthPx > 0 ? Math.Min(image.DisplayWidthPx, maxWidth) : double.NaN;
            var imageControl = new Image
            {
                Source = image.Source,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Left,
                SnapsToDevicePixels = true,
                MaxHeight = 620,
                MaxWidth = maxWidth,
                ToolTip = $"{image.PreferredLabel}\n{image.SizeLabel}\n{image.ContentType}"
            };
            if (!double.IsNaN(width) && width > 0)
                imageControl.Width = width;
            preview.Children.Add(imageControl);
        }
        else
        {
            preview.Children.Add(BuildImageFallback(image));
        }

        if (!string.IsNullOrEmpty(image.Badge))
        {
            var badge = new Border
            {
                Background = ThemeBrush(ImageBadgeBackgroundKey(image.Badge), ThemeBrush("DiffObjectBackground", Brushes.Lavender)),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(6, 2, 6, 2),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(5),
                Child = new TextBlock
                {
                    Text = image.Badge,
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ThemeBrush("TextPrimary", Brushes.Black)
                }
            };
            preview.Children.Add(badge);
        }

        stack.Children.Add(preview);
        stack.Children.Add(new TextBlock
        {
            Text = $"{image.PreferredLabel} · {image.SizeLabel}",
            FontSize = 10,
            Foreground = ThemeBrush("TextMuted", Brushes.Gray),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = alignment,
            Margin = new Thickness(1, 4, 1, 0)
        });
        card.Child = stack;
        return card;
    }

    private FrameworkElement BuildImageFallback(InlineImageViewModel image)
    {
        var available = ActualWidth > 40 ? ActualWidth - 24 : MaxImageWidth;
        var stack = new StackPanel
        {
            MaxWidth = Math.Max(80, Math.Min(MaxImageWidth, available)),
            Margin = new Thickness(4)
        };
        stack.Children.Add(new TextBlock
        {
            Text = "⚠ 图片无法在本地预览",
            FontWeight = FontWeights.SemiBold,
            FontSize = 12,
            Foreground = ThemeBrush("Warning", Brushes.DarkOrange),
            TextWrapping = TextWrapping.Wrap
        });
        stack.Children.Add(new TextBlock
        {
            Text = image.UnavailableReason ?? "图片数据不可用。",
            FontSize = 11,
            Foreground = ThemeBrush("TextSecondary", Brushes.DimGray),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0)
        });
        return stack;
    }

    private FrameworkElement BuildObjectCard(ParagraphPartViewModel part)
    {
        var border = new Border
        {
            Background = part.IsUnsupported
                ? ThemeBrush("WarningSoft", Brushes.LemonChiffon)
                : ThemeBrush("DiffObjectBackground", Brushes.Lavender),
            BorderBrush = part.IsUnsupported
                ? ThemeBrush("Warning", Brushes.DarkOrange)
                : ThemeBrush("Border", Brushes.Gray),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(9, 6, 9, 6),
            Margin = new Thickness(0, 4, 0, 5),
            HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = part.Detail
        };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = part.Label,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeBrush("TextSecondary", Brushes.DimGray),
            TextWrapping = TextWrapping.Wrap
        });
        if (!string.IsNullOrWhiteSpace(part.Detail))
        {
            stack.Children.Add(new TextBlock
            {
                Text = Abbreviate(part.Detail, 300),
                FontSize = 10,
                Foreground = ThemeBrush("TextMuted", Brushes.Gray),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0)
            });
        }
        border.Child = stack;
        return border;
    }

    private Brush ThemeBrush(string key, Brush fallback)
    {
        return TryFindResource(key) as Brush
               ?? Application.Current?.TryFindResource(key) as Brush
               ?? fallback;
    }

    private static string ImageBadgeBackgroundKey(string badge) => badge switch
    {
        "删除" => "DiffDeleteBackground",
        "新增" => "DiffInsertBackground",
        "替换" or "尺寸变化" or "修改" => "DiffFormatBackground",
        "移动" => "DiffObjectBackground",
        _ => "SurfaceAlt"
    };

    private static Brush? ParseBrush(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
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

    private bool HasSufficientContrast(Color foreground)
    {
        if (ThemeBrush("PageBackground", Brushes.White) is not SolidColorBrush background)
            return true;
        var first = RelativeLuminance(foreground);
        var second = RelativeLuminance(background.Color);
        var ratio = (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
        return ratio >= 2.5;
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

    private static Brush? HighlightBrush(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        return value.ToLowerInvariant() switch
        {
            "yellow" => Brushes.Yellow,
            "green" => Brushes.LightGreen,
            "cyan" => Brushes.LightCyan,
            "magenta" => Brushes.Magenta,
            "blue" => Brushes.LightBlue,
            "red" => Brushes.LightCoral,
            "darkblue" => Brushes.DarkBlue,
            "darkcyan" => Brushes.DarkCyan,
            "darkgreen" => Brushes.DarkGreen,
            "darkmagenta" => Brushes.DarkMagenta,
            "darkred" => Brushes.DarkRed,
            "darkyellow" => Brushes.DarkGoldenrod,
            "darkgray" => Brushes.DarkGray,
            "lightgray" => Brushes.LightGray,
            "black" => Brushes.Black,
            _ => null
        };
    }

    private static string Abbreviate(string text, int max)
    {
        var normalized = text.Replace("\r", " ").Replace('\n', ' ').Trim();
        return normalized.Length <= max ? normalized : normalized[..max] + "…";
    }
}
