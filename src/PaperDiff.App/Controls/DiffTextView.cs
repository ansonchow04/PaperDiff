using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using PaperDiff.Core.Models;

namespace PaperDiff.App.Controls;

public sealed class DiffTextView : TextBlock
{
    public static readonly DependencyProperty TokensProperty = DependencyProperty.Register(
        nameof(Tokens), typeof(IReadOnlyList<DiffToken>), typeof(DiffTextView),
        new PropertyMetadata(null, OnContentChanged));

    public static readonly DependencyProperty PlainTextProperty = DependencyProperty.Register(
        nameof(PlainText), typeof(string), typeof(DiffTextView),
        new PropertyMetadata("", OnContentChanged));

    public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(
        nameof(EmptyText), typeof(string), typeof(DiffTextView),
        new PropertyMetadata("（空段落）", OnContentChanged));

    public static readonly DependencyProperty IsDeletedSideProperty = DependencyProperty.Register(
        nameof(IsDeletedSide), typeof(bool), typeof(DiffTextView),
        new PropertyMetadata(false, OnContentChanged));

    public DiffTextView()
    {
        TextWrapping = TextWrapping.Wrap;
        SnapsToDevicePixels = true;
        SetResourceReference(ForegroundProperty, "TextPrimary");
    }

    public IReadOnlyList<DiffToken>? Tokens
    {
        get => (IReadOnlyList<DiffToken>?)GetValue(TokensProperty);
        set => SetValue(TokensProperty, value);
    }

    public string PlainText
    {
        get => (string)GetValue(PlainTextProperty);
        set => SetValue(PlainTextProperty, value);
    }

    public string EmptyText
    {
        get => (string)GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    public bool IsDeletedSide
    {
        get => (bool)GetValue(IsDeletedSideProperty);
        set => SetValue(IsDeletedSideProperty, value);
    }

    private static void OnContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((DiffTextView)d).Rebuild();

    private void Rebuild()
    {
        Inlines.Clear();
        var tokens = Tokens;
        if (tokens is { Count: > 0 })
        {
            foreach (var token in tokens)
            {
                if (string.IsNullOrEmpty(token.Text))
                    continue;
                Inlines.Add(BuildRun(token));
            }
            return;
        }

        if (!string.IsNullOrEmpty(PlainText))
        {
            var run = new Run(PlainText);
            if (IsDeletedSide)
            {
                run.Foreground = Brush("DiffDeleteForeground", Brushes.DarkRed);
                run.TextDecorations = System.Windows.TextDecorations.Strikethrough;
            }
            Inlines.Add(run);
            return;
        }

        var empty = new Run(EmptyText)
        {
            Foreground = Brush("TextMuted", Brushes.Gray),
            FontStyle = FontStyles.Italic,
            FontSize = Math.Max(10, FontSize - 1)
        };
        Inlines.Add(empty);
    }

    private Run BuildRun(DiffToken token)
    {
        var run = new Run(token.Text);
        if (token.IsObject)
        {
            run.Background = Brush("DiffObjectBackground", Brushes.Lavender);
            run.Foreground = Brush("DiffObjectForeground", Brushes.Purple);
            run.FontWeight = FontWeights.SemiBold;
            run.FontSize = Math.Max(10, FontSize - 1);
        }

        if (token.Kind == DiffTokenKind.Deleted)
        {
            run.Background = Brush("DiffDeleteBackground", Brushes.MistyRose);
            run.Foreground = Brush("DiffDeleteForeground", Brushes.DarkRed);
            run.TextDecorations = System.Windows.TextDecorations.Strikethrough;
        }
        else if (token.Kind == DiffTokenKind.Inserted)
        {
            run.Background = Brush("DiffInsertBackground", Brushes.Honeydew);
            run.Foreground = Brush("DiffInsertForeground", Brushes.DarkGreen);
        }
        else if (token.Kind == DiffTokenKind.ObjectChanged)
        {
            run.Background = Brush("DiffFormatBackground", Brushes.LemonChiffon);
            run.Foreground = Brush("DiffFormatForeground", Brushes.DarkGoldenrod);
            run.FontWeight = FontWeights.SemiBold;
        }
        else if (token.FormatChanged)
        {
            run.Background = Brush("DiffFormatBackground", Brushes.LemonChiffon);
            run.Foreground = Brush("DiffFormatForeground", Brushes.DarkGoldenrod);
        }

        if (token.Format.Bold)
            run.FontWeight = FontWeights.Bold;
        if (token.Format.Italic)
            run.FontStyle = FontStyles.Italic;
        if (token.Format.IsSuperscript)
            run.BaselineAlignment = BaselineAlignment.Superscript;
        else if (token.Format.IsSubscript)
            run.BaselineAlignment = BaselineAlignment.Subscript;

        var decorations = new TextDecorationCollection();
        if (token.Format.Underline || token.FormatChanged)
            decorations.Add(System.Windows.TextDecorations.Underline[0]);
        if (token.Format.Strike)
            decorations.Add(System.Windows.TextDecorations.Strikethrough[0]);
        if (decorations.Count > 0)
            run.TextDecorations = decorations;

        return run;
    }

    private Brush Brush(string key, Brush fallback)
    {
        return TryFindResource(key) as Brush
               ?? Application.Current?.TryFindResource(key) as Brush
               ?? fallback;
    }
}
