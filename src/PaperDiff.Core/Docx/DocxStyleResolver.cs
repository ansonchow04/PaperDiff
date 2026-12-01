using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using PaperDiff.Core.Models;

namespace PaperDiff.Core.Docx;

internal sealed class ParagraphStyleInfo
{
    public string? StyleId { get; init; }
    public string StyleName { get; init; } = "";
    public int OutlineLevel { get; init; }
    public string ParagraphSignature { get; init; } = "";
    public TextFormat DefaultRunFormat { get; init; } = TextFormat.Default;
    public bool IsListItem { get; init; }
    public string TextAlignment { get; init; } = "Left";
}

internal sealed class DocxStyleResolver
{
    private readonly Styles? _styles;
    private readonly Dictionary<string, Style> _byId = new(StringComparer.OrdinalIgnoreCase);
    private readonly OpenXmlElement? _docDefaultRunProperties;
    private readonly OpenXmlElement? _docDefaultParagraphProperties;
    private readonly string? _defaultParagraphStyleId;

    public DocxStyleResolver(MainDocumentPart mainPart)
    {
        var stylePart = mainPart.StyleDefinitionsPart;
        _styles = stylePart?.Styles;
        if (_styles is null)
            return;

        foreach (var style in _styles.Elements<Style>())
        {
            var id = style.StyleId?.Value;
            if (!string.IsNullOrWhiteSpace(id))
                _byId[id] = style;
        }

        _docDefaultRunProperties = _styles.DocDefaults?.RunPropertiesDefault?.RunPropertiesBaseStyle;
        _docDefaultParagraphProperties = _styles.DocDefaults?.ParagraphPropertiesDefault?.ParagraphPropertiesBaseStyle;
        _defaultParagraphStyleId = _styles.Elements<Style>()
            .FirstOrDefault(s => s.Type?.Value == StyleValues.Paragraph && (s.Default?.Value ?? false))
            ?.StyleId?.Value
            ?? _styles.Elements<Style>()
                .FirstOrDefault(s => string.Equals(s.StyleId?.Value, "Normal", StringComparison.OrdinalIgnoreCase))
                ?.StyleId?.Value;
    }

    public ParagraphStyleInfo ResolveParagraph(ParagraphProperties? paragraphProperties)
    {
        var styleId = paragraphProperties?.ParagraphStyleId?.Val?.Value ?? _defaultParagraphStyleId;
        var chain = GetStyleChain(styleId).ToList();
        var name = chain.Select(s => s.StyleName?.Val?.Value).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))
                   ?? styleId
                   ?? "Normal";

        var outline = ResolveOutlineLevel(paragraphProperties, chain, styleId, name);
        var signature = BuildParagraphSignature(paragraphProperties, chain, styleId);
        var format = ResolveRunFormatCore(null, chain, null, paragraphProperties);
        var alignment = ResolveParagraphAlignment(paragraphProperties, chain);

        var numPr = paragraphProperties?.NumberingProperties;
        var isList = numPr?.NumberingId?.Val?.Value is not null
                     || chain.Any(s => s.StyleParagraphProperties?.NumberingProperties?.NumberingId?.Val?.Value is not null);

        return new ParagraphStyleInfo
        {
            StyleId = styleId,
            StyleName = name,
            OutlineLevel = outline,
            ParagraphSignature = signature,
            DefaultRunFormat = format,
            IsListItem = isList,
            TextAlignment = alignment
        };
    }

    public TextFormat ResolveRunFormat(RunProperties? runProperties, string? paragraphStyleId, int? outlineLevel)
    {
        var paragraphChain = GetStyleChain(paragraphStyleId).ToList();
        var runStyleId = runProperties?.RunStyle?.Val?.Value;
        var runChain = GetStyleChain(runStyleId).ToList();
        return ResolveRunFormatCore(runProperties, paragraphChain, runChain, null);
    }

    private TextFormat ResolveRunFormatCore(
        RunProperties? directRunProperties,
        List<Style> paragraphChain,
        List<Style>? runChain,
        ParagraphProperties? paragraphProperties)
    {
        var bag = new FormatBag();
        bag.Apply(_docDefaultRunProperties);
        foreach (var style in Enumerable.Reverse(paragraphChain))
            bag.Apply(style.StyleRunProperties);
        if (runChain is not null)
        {
            foreach (var style in Enumerable.Reverse(runChain))
                bag.Apply(style.StyleRunProperties);
        }
        bag.Apply(directRunProperties);
        return bag.ToFormat();
    }

    public string? GetStyleName(string? styleId)
    {
        var chain = GetStyleChain(styleId).ToList();
        return chain.Select(s => s.StyleName?.Val?.Value).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
    }

    private IEnumerable<Style> GetStyleChain(string? styleId)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var current = styleId;
        while (!string.IsNullOrWhiteSpace(current) && seen.Add(current) && _byId.TryGetValue(current, out var style))
        {
            yield return style;
            current = style.BasedOn?.Val?.Value;
        }
    }

    private int ResolveOutlineLevel(
        ParagraphProperties? properties,
        List<Style> chain,
        string? styleId,
        string styleName)
    {
        var direct = properties?.OutlineLevel?.Val?.Value;
        if (direct.HasValue)
            return Math.Clamp(direct.Value + 1, 1, 9);

        foreach (var style in chain)
        {
            var outline = style.StyleParagraphProperties?.OutlineLevel?.Val?.Value;
            if (outline.HasValue)
                return Math.Clamp(outline.Value + 1, 1, 9);
        }

        var styleKey = (styleId ?? "").Replace(" ", "", StringComparison.OrdinalIgnoreCase);
        var nameKey = (styleName ?? "").Replace(" ", "", StringComparison.OrdinalIgnoreCase);
        if (styleKey.Equals("Title", StringComparison.OrdinalIgnoreCase) ||
            nameKey.Equals("Title", StringComparison.OrdinalIgnoreCase) ||
            nameKey.Equals("标题", StringComparison.OrdinalIgnoreCase))
            return 1;
        if (styleKey.Equals("Subtitle", StringComparison.OrdinalIgnoreCase) ||
            nameKey.Equals("Subtitle", StringComparison.OrdinalIgnoreCase) ||
            nameKey.Equals("副标题", StringComparison.OrdinalIgnoreCase))
            return 2;

        for (var level = 1; level <= 9; level++)
        {
            if (styleKey.Equals($"Heading{level}", StringComparison.OrdinalIgnoreCase) ||
                nameKey.Equals($"Heading{level}", StringComparison.OrdinalIgnoreCase) ||
                nameKey.Equals($"标题{level}", StringComparison.OrdinalIgnoreCase))
                return level;
        }

        return 0;
    }

    private string ResolveParagraphAlignment(ParagraphProperties? properties, List<Style> chain)
    {
        var direct = properties?.Justification?.Val;
        if (direct is not null)
            return NormalizeAlignment(direct.Value.ToString());

        foreach (var style in chain)
        {
            var value = style.StyleParagraphProperties?.Justification?.Val;
            if (value is not null)
                return NormalizeAlignment(value.Value.ToString());
        }

        var defaultValue = _docDefaultParagraphProperties?
            .GetFirstChild<Justification>()?.Val;
        return defaultValue is null ? "Left" : NormalizeAlignment(defaultValue.Value.ToString());
    }

    private static string NormalizeAlignment(string? value)
    {
        return (value ?? "").ToLowerInvariant() switch
        {
            "center" => "Center",
            "right" or "end" => "Right",
            "both" or "distribute" or "thaidistribute" => "Justify",
            _ => "Left"
        };
    }

    private string BuildParagraphSignature(ParagraphProperties? properties, List<Style> chain, string? styleId)
    {
        var sb = new StringBuilder();
        sb.Append("style=").Append(styleId ?? "");

        // Resolved chain values for the common structural properties.
        AppendParagraphProperties(sb, _docDefaultParagraphProperties, "default");
        foreach (var style in Enumerable.Reverse(chain))
            AppendParagraphProperties(sb, style.StyleParagraphProperties, style.StyleId?.Value ?? "style");
        AppendParagraphProperties(sb, properties, "direct");
        return sb.ToString();
    }

    private static void AppendParagraphProperties(StringBuilder sb, OpenXmlElement? properties, string source)
    {
        if (properties is null)
            return;
        var justification = properties.GetFirstChild<Justification>();
        var jc = justification?.Val is { } justificationValue ? justificationValue.ToString() : null;
        var indentation = properties.GetFirstChild<Indentation>();
        var left = indentation?.Left?.Value ?? indentation?.Start?.Value;
        var firstLine = indentation?.FirstLine?.Value;
        var spacing = properties.GetFirstChild<SpacingBetweenLines>();
        var before = spacing?.Before?.Value;
        var after = spacing?.After?.Value;
        var line = spacing?.Line?.Value;
        var keepNext = properties.GetFirstChild<KeepNext>() is not null;
        var pageBreakBefore = properties.GetFirstChild<PageBreakBefore>() is not null;
        var numbering = properties.GetFirstChild<NumberingProperties>();
        var numId = numbering?.NumberingId?.Val?.Value;
        var ilvl = numbering?.NumberingLevelReference?.Val?.Value;

        if (!string.IsNullOrEmpty(jc)) sb.Append('|').Append(source).Append(":jc=").Append(jc);
        if (!string.IsNullOrEmpty(left)) sb.Append('|').Append(source).Append(":left=").Append(left);
        if (!string.IsNullOrEmpty(firstLine)) sb.Append('|').Append(source).Append(":first=").Append(firstLine);
        if (!string.IsNullOrEmpty(before)) sb.Append('|').Append(source).Append(":before=").Append(before);
        if (!string.IsNullOrEmpty(after)) sb.Append('|').Append(source).Append(":after=").Append(after);
        if (!string.IsNullOrEmpty(line)) sb.Append('|').Append(source).Append(":line=").Append(line);
        if (keepNext) sb.Append('|').Append(source).Append(":keepNext");
        if (pageBreakBefore) sb.Append('|').Append(source).Append(":pageBreakBefore");
        if (numId is not null) sb.Append('|').Append(source).Append(":num=").Append(numId).Append(':').Append(ilvl);
    }

    private sealed class FormatBag
    {
        private bool? _bold;
        private bool? _italic;
        private bool? _underline;
        private bool? _strike;
        private string? _verticalAlign;
        private string? _fontName;
        private double? _fontSize;
        private string? _color;
        private string? _highlight;

        public void Apply(OpenXmlElement? properties)
        {
            if (properties is null)
                return;

            foreach (var child in properties.ChildElements)
            {
                switch (child)
                {
                    case Bold bold:
                        _bold = ReadOnOff(bold.Val);
                        break;
                    case BoldComplexScript boldCs:
                        _bold = ReadOnOff(boldCs.Val);
                        break;
                    case Italic italic:
                        _italic = ReadOnOff(italic.Val);
                        break;
                    case ItalicComplexScript italicCs:
                        _italic = ReadOnOff(italicCs.Val);
                        break;
                    case Underline underline:
                        _underline = underline.Val is null || underline.Val.Value != UnderlineValues.None;
                        break;
                    case Strike strike:
                        _strike = ReadOnOff(strike.Val);
                        break;
                    case DoubleStrike doubleStrike:
                        _strike = ReadOnOff(doubleStrike.Val);
                        break;
                    case VerticalTextAlignment vert:
                        _verticalAlign = vert.Val?.InnerText;
                        break;
                    case RunFonts fonts:
                        _fontName = fonts.EastAsia?.Value
                                    ?? fonts.Ascii?.Value
                                    ?? fonts.HighAnsi?.Value
                                    ?? fonts.ComplexScript?.Value
                                    ?? _fontName;
                        break;
                    case FontSize size:
                        if (double.TryParse(size.Val?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var halfPoints))
                            _fontSize = halfPoints / 2.0;
                        break;
                    case FontSizeComplexScript sizeCs:
                        if (double.TryParse(sizeCs.Val?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var halfPointsCs))
                            _fontSize = halfPointsCs / 2.0;
                        break;
                    case Color color:
                        _color = string.Equals(color.Val?.Value, "auto", StringComparison.OrdinalIgnoreCase)
                            ? null
                            : color.Val?.Value;
                        break;
                    case Highlight highlight:
                        _highlight = highlight.Val?.InnerText;
                        break;
                }
            }
        }

        public TextFormat ToFormat()
        {
            var font = string.IsNullOrWhiteSpace(_fontName) ? null : _fontName;
            var color = string.IsNullOrWhiteSpace(_color) ? null : _color;
            var highlight = string.IsNullOrWhiteSpace(_highlight) ? null : _highlight;
            return new TextFormat(
                _bold ?? false,
                _italic ?? false,
                _underline ?? false,
                _strike ?? false,
                string.IsNullOrWhiteSpace(_verticalAlign) ? null : _verticalAlign,
                font,
                _fontSize,
                color,
                highlight);
        }

        private static bool ReadOnOff(OnOffValue? value)
        {
            return value is null || value.Value;
        }
    }
}
