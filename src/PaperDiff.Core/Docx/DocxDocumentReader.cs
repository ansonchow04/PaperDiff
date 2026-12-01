using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using PaperDiff.Core.Models;
using W = DocumentFormat.OpenXml.Wordprocessing;
using WP = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using V = DocumentFormat.OpenXml.Vml;

namespace PaperDiff.Core.Docx;

public sealed class DocumentReadException : Exception
{
    public DocumentReadException(string code, string message, Exception? inner = null) : base(message, inner)
    {
        Code = code;
    }

    public string Code { get; }
}

public sealed class DocxDocumentReader
{
    private static readonly byte[] OleMagic = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    public DocumentModel Read(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new DocumentReadException("empty_path", "未提供文件路径。");
        if (!File.Exists(path))
            throw new DocumentReadException("not_found", $"找不到文件：{path}");

        var fullPath = Path.GetFullPath(path);
        var extension = Path.GetExtension(fullPath).ToLowerInvariant();
        if (extension == ".doc")
            throw new DocumentReadException("legacy_doc", "不支持旧版 .doc 格式。请在 Word 中另存为 .docx 后再比较。");
        if (extension is not (".docx" or ".docm" or ".dotx" or ".dotm"))
            throw new DocumentReadException("unsupported_extension",
                $"不支持的文件类型：{extension}。仅支持 .docx/.docm/.dotx/.dotm。");

        var fileInfo = new FileInfo(fullPath);
        if (fileInfo.Length == 0)
            throw new DocumentReadException("empty_file", "文件为空。");

        string hash;
        try
        {
            using var hashStream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            hash = Convert.ToHexString(SHA256.HashData(hashStream)).ToLowerInvariant();
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new DocumentReadException("access_denied", "没有读取该文件的权限。", ex);
        }
        catch (IOException ex)
        {
            throw new DocumentReadException("io_error", "读取文件时发生 I/O 错误。文件可能正被其他程序占用。", ex);
        }

        try
        {
            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var header = new byte[8];
            var read = stream.Read(header, 0, header.Length);
            stream.Position = 0;
            if (read == 8 && header.SequenceEqual(OleMagic))
            {
                throw new DocumentReadException("encrypted_or_binary",
                    "该文件看起来是加密文档或旧版二进制文档（OLE/CFB），无法直接解析。请先在 Word 中取消密码保护并另存为 .docx。");
            }

            using var package = WordprocessingDocument.Open(stream, false);
            var mainPart = package.MainDocumentPart;
            if (mainPart?.Document?.Body is null)
                throw new DocumentReadException("missing_body", "文档缺少正文内容，可能已损坏。");

            var model = new DocumentModel
            {
                FilePath = fullPath,
                FileName = Path.GetFileName(fullPath),
                Sha256 = hash,
                FileSize = fileInfo.Length,
                Title = NullIfEmpty(package.PackageProperties.Title),
                Author = NullIfEmpty(package.PackageProperties.Creator),
                Created = package.PackageProperties.Created is { } created
                    ? new DateTimeOffset(created)
                    : null,
                Modified = package.PackageProperties.Modified is { } modified
                    ? new DateTimeOffset(modified)
                    : null,
                ParsedAt = DateTimeOffset.Now
            };

            var context = new ReadContext(mainPart, model.Issues);
            if (extension is ".docm" or ".dotm" || mainPart.VbaProjectPart is not null)
            {
                context.AddIssue(IssueLevel.Warning, "macros",
                    "文档包含 VBA 宏。PaperDiff 只读取文本与结构，从不执行宏。");
            }

            context.LoadNotes();
            model.Blocks = ReadBody(mainPart, context);
            // Count revision wrappers from the raw tree as a safety net. Run-level parsing can
            // intentionally skip deleted content, but the user still needs an explicit warning.
            var revisionCount = mainPart.Document!.Body!
                .Descendants()
                .Count(element => element.NamespaceUri == "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
                                  && element.LocalName is "ins" or "del" or "moveFrom" or "moveTo");
            context.TrackedRevisions = Math.Max(context.TrackedRevisions, revisionCount);
            ClassifyBlocks(model);
            model.Statistics = BuildStatistics(model, context);
            AddResultingIssues(context, model, mainPart);
            return model;
        }
        catch (DocumentReadException)
        {
            throw;
        }
        catch (OpenXmlPackageException ex)
        {
            throw new DocumentReadException("invalid_ooxml",
                "无法打开 Word 文档。文件可能已损坏、受密码保护，或不是有效的 .docx 文件。", ex);
        }
        catch (InvalidDataException ex)
        {
            throw new DocumentReadException("invalid_zip",
                "文件不是有效的 DOCX（ZIP/OOXML）包，可能已损坏或经过加密。", ex);
        }
        catch (FileFormatException ex)
        {
            throw new DocumentReadException("invalid_zip",
                "文件不是有效的 DOCX（ZIP/OOXML）包，可能已损坏或经过加密。", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new DocumentReadException("access_denied", "没有读取该文件的权限。", ex);
        }
        catch (IOException ex)
        {
            throw new DocumentReadException("io_error", "读取文档时发生 I/O 错误。文件可能被占用或损坏。", ex);
        }
    }

    private static List<DocumentBlock> ReadBody(MainDocumentPart mainPart, ReadContext context)
    {
        var blocks = new List<DocumentBlock>();
        foreach (var element in EnumerateBlockElements(mainPart.Document!.Body!, context))
        {
            if (element is W.Paragraph paragraph)
            {
                var block = ReadParagraph(paragraph, context);
                block.Index = blocks.Count;
                blocks.Add(block);
            }
            else if (element is W.Table table)
            {
                var block = ReadTable(table, context, blocks.Count);
                block.Index = blocks.Count;
                blocks.Add(block);
            }
        }
        return blocks;
    }

    private static IEnumerable<OpenXmlElement> EnumerateBlockElements(OpenXmlElement container, ReadContext context)
    {
        foreach (var child in container.ChildElements)
        {
            switch (child.LocalName)
            {
                case "p":
                case "tbl":
                    yield return child;
                    break;
                case "sdt":
                {
                    var content = child.ChildElements.FirstOrDefault(c => c.LocalName == "sdtContent");
                    if (content is not null)
                    {
                        context.HasContentControl = true;
                        foreach (var nested in EnumerateBlockElements(content, context))
                            yield return nested;
                    }
                    break;
                }
                case "customXml":
                case "ins":
                case "moveTo":
                    if (child.LocalName is "ins" or "moveTo")
                        context.TrackedRevisions++;
                    foreach (var nested in EnumerateBlockElements(child, context))
                        yield return nested;
                    break;
                case "del":
                case "moveFrom":
                    context.TrackedRevisions++;
                    break;
                case "altChunk":
                    context.AddIssue(IssueLevel.Unsupported, "altchunk",
                        "文档包含 AltChunk 外部内容块，未纳入比较。请先在 Word 中转换或合并该内容。");
                    break;
                case "sectPr":
                case "bookmarkStart":
                case "bookmarkEnd":
                case "commentRangeStart":
                case "commentRangeEnd":
                    break;
                default:
                    if (child.HasChildren && child.LocalName is not ("r" or "rPr" or "pPr"))
                    {
                        foreach (var nested in EnumerateBlockElements(child, context))
                            yield return nested;
                    }
                    break;
            }
        }
    }

    private static ParagraphBlock ReadParagraph(W.Paragraph paragraph, ReadContext context)
    {
        var style = context.Styles.ResolveParagraph(paragraph.ParagraphProperties);
        var content = new ParagraphContentReader(paragraph, style, context).Read();
        var displayText = BuildDisplayText(content.Text, content.Objects);
        var pageBreakCount = content.PageBreakCount;
        if (paragraph.ParagraphProperties?.PageBreakBefore is not null)
            pageBreakCount++;

        var block = new ParagraphBlock
        {
            StyleId = style.StyleId,
            StyleName = style.StyleName,
            OutlineLevel = style.OutlineLevel,
            Text = content.Text,
            DisplayText = displayText,
            AlignmentText = TextNormalization.NormalizeForAlignment(displayText),
            ParagraphFormatSignature = style.ParagraphSignature,
            PageBreakCount = pageBreakCount,
            HasSectionBreak = paragraph.ParagraphProperties?.SectionProperties is not null,
            HasComment = content.HasComment,
            Spans = content.Spans,
            Objects = content.Objects,
            Fields = content.Fields,
            Footnotes = content.Footnotes,
            IsListItem = style.IsListItem,
            NumberingSignature = content.NumberingSignature,
            TextAlignment = style.TextAlignment
        };

        block.IsBoldLikely = content.Spans
            .Where(s => s.Text.Any(ch => !char.IsWhiteSpace(ch)))
            .All(s => s.Format.Bold)
            && content.Spans.Any(s => s.Text.Any(ch => !char.IsWhiteSpace(ch)));

        if (content.PageBreakCount > 0)
            context.HasPageBreaks = true;
        context.HasImages |= content.Objects.Any(o => o.Kind == InlineObjectKind.Image);
        context.HasEquations |= content.Objects.Any(o => o.Kind == InlineObjectKind.Equation);
        context.HasCharts |= content.Objects.Any(o => o.Kind == InlineObjectKind.Chart);
        context.HasTextBoxes |= content.Objects.Any(o => o.Kind == InlineObjectKind.TextBox);
        context.HasEmbeddedObjects |= content.Objects.Any(o => o.Kind == InlineObjectKind.EmbeddedObject);
        return block;
    }

    private static TableBlock ReadTable(W.Table table, ReadContext context, int blockIndex)
    {
        var rows = new List<TableRowModel>();
        var maxColumns = 0;
        var hasMergedCells = false;
        var hasNestedTable = false;
        var tableProperties = table.GetFirstChild<W.TableProperties>();
        var tableBorders = tableProperties?.GetFirstChild<W.TableBorders>();
        var hasBorders = HasVisibleBorder(tableBorders);
        var gridWidths = table.GetFirstChild<W.TableGrid>()?
            .Elements<W.GridColumn>()
            .Select(column => ParseTwips(column.Width?.Value))
            .ToList() ?? [];

        foreach (var row in EnumerateTableRows(table))
        {
            var cells = new List<TableCellModel>();
            var rowProperties = row.GetFirstChild<W.TableRowProperties>();
            var rowHeight = ParseTwips(rowProperties?.GetFirstChild<W.TableRowHeight>()?.Val?.Value.ToString());
            foreach (var cell in EnumerateTableCells(row))
            {
                var cellProperties = cell.TableCellProperties;
                var gridSpan = Math.Max(1, cellProperties?.GridSpan?.Val?.Value ?? 1);
                var verticalMergeElement = cellProperties?.VerticalMerge;
                var verticalMerge = TableVerticalMerge.None;
                if (verticalMergeElement is not null)
                {
                    var mergeValue = verticalMergeElement.Val is null
                        ? "continue"
                        : verticalMergeElement.Val.Value.ToString().ToLowerInvariant();
                    verticalMerge = mergeValue == "restart"
                        ? TableVerticalMerge.Restart
                        : TableVerticalMerge.Continue;
                }

                var verticalMerged = verticalMerge != TableVerticalMerge.None;
                if (gridSpan > 1 || verticalMerged)
                    hasMergedCells = true;

                var cellParagraphs = new List<ParagraphBlock>();
                foreach (var blockElement in EnumerateCellBlocks(cell, context))
                {
                    if (blockElement is W.Paragraph paragraph)
                    {
                        cellParagraphs.Add(ReadParagraph(paragraph, context));
                    }
                    else if (blockElement is W.Table nestedTable)
                    {
                        hasNestedTable = true;
                        context.HasNestedTables = true;
                        var nestedText = string.Join("\n", nestedTable.Descendants<W.Paragraph>().Select(p => p.InnerText));
                        cellParagraphs.Add(new ParagraphBlock
                        {
                            Text = nestedText,
                            DisplayText = nestedText,
                            AlignmentText = TextNormalization.NormalizeForAlignment(nestedText)
                        });
                    }
                }

                var gridColumn = cells.Sum(existing => Math.Max(1, existing.GridSpan));
                var text = string.Join("\n", cellParagraphs.Select(p => p.DisplayText));
                cells.Add(new TableCellModel
                {
                    Row = rows.Count,
                    Column = gridColumn,
                    GridColumn = gridColumn,
                    GridSpan = gridSpan,
                    VerticalMerge = verticalMerge,
                    IsVerticallyMerged = verticalMerged,
                    WidthTwips = ParseNullableTwips(GetAttributeValue(cellProperties?.TableCellWidth, "w")),
                    Shading = NormalizeShading(cellProperties?.Shading?.Fill?.Value),
                    HorizontalAlignment = cellParagraphs.FirstOrDefault()?.TextAlignment ?? "Left",
                    VerticalAlignment = NormalizeVerticalAlignment(cellProperties?.TableCellVerticalAlignment?.Val?.Value.ToString()),
                    Borders = ReadCellBorders(cellProperties?.TableCellBorders),
                    Text = text,
                    ParagraphFormatSignature = string.Join("|", cellParagraphs.Select(p => p.ParagraphFormatSignature)),
                    Objects = cellParagraphs.SelectMany(p => p.Objects).ToList(),
                    Fields = cellParagraphs.SelectMany(p => p.Fields).ToList()
                });
            }

            var rowText = string.Join("\t", cells.Select(c => c.Text));
            rows.Add(new TableRowModel
            {
                Index = rows.Count,
                Cells = cells,
                Text = rowText,
                IsHeader = rowProperties?.GetFirstChild<W.TableHeader>() is not null,
                HeightTwips = rowHeight > 0 ? rowHeight : null
            });
            maxColumns = Math.Max(maxColumns, cells.Sum(c => Math.Max(1, c.GridSpan)));
        }

        ComputeVerticalSpans(rows);
        var columns = new List<TableColumnModel>();
        for (var i = 0; i < maxColumns; i++)
        {
            columns.Add(new TableColumnModel
            {
                Index = i,
                WidthTwips = i < gridWidths.Count ? gridWidths[i] : 0
            });
        }

        var tableText = string.Join("\n", rows.Select(r => r.Text));
        if (hasNestedTable)
            context.AddIssue(IssueLevel.Warning, "nested_table",
                "表格中包含嵌套表格；嵌套表格仅按扁平文本比较，嵌套结构不会按原样渲染。", $"块索引 {blockIndex}");

        return new TableBlock
        {
            Text = tableText,
            DisplayText = tableText,
            AlignmentText = TextNormalization.NormalizeForAlignment(tableText),
            ParagraphFormatSignature = $"table:{rows.Count}x{maxColumns}",
            Rows = rows,
            Columns = columns,
            ColumnCount = maxColumns,
            HasMergedCells = hasMergedCells,
            HasNestedTable = hasNestedTable,
            HasBorders = hasBorders,
            TableAlignment = NormalizeTableAlignment(tableProperties?.TableJustification?.Val?.Value.ToString()),
            TableWidthTwips = ParseNullableTwips(GetAttributeValue(tableProperties?.TableWidth, "w")),
            MergedCellCount = rows.Sum(row => row.Cells.Count(cell =>
                cell.GridSpan > 1 || cell.VerticalMerge != TableVerticalMerge.None))
        };
    }

    private static void ComputeVerticalSpans(List<TableRowModel> rows)
    {
        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            foreach (var cell in rows[rowIndex].Cells)
            {
                if (cell.VerticalMerge != TableVerticalMerge.Restart)
                    continue;
                var span = 1;
                for (var next = rowIndex + 1; next < rows.Count; next++)
                {
                    var continuation = rows[next].Cells.FirstOrDefault(candidate =>
                        candidate.GridColumn == cell.GridColumn
                        && candidate.VerticalMerge == TableVerticalMerge.Continue);
                    if (continuation is null)
                        break;
                    span++;
                }
                cell.RowSpan = span;
            }
        }
    }

    private static double ParseTwips(string? value)
    {
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;
    }

    private static double? ParseNullableTwips(string? value)
    {
        var parsed = ParseTwips(value);
        return parsed > 0 ? parsed : null;
    }

    private static string? NormalizeShading(string? fill)
    {
        if (string.IsNullOrWhiteSpace(fill))
            return null;
        var value = fill.Trim();
        return value.Equals("auto", StringComparison.OrdinalIgnoreCase) ? null : value;
    }

    private static string NormalizeVerticalAlignment(string? value)
    {
        return (value ?? "").ToLowerInvariant() switch
        {
            "center" => "Center",
            "bottom" => "Bottom",
            _ => "Top"
        };
    }

    private static string? NormalizeTableAlignment(string? value)
    {
        var normalized = (value ?? "").ToLowerInvariant();
        return normalized is "center" or "right" ? normalized : normalized == "left" ? "left" : null;
    }

    private static bool HasVisibleBorder(OpenXmlElement? borders)
    {
        if (borders is null)
            return false;
        foreach (var edge in borders.ChildElements)
        {
            var value = edge.GetAttributes()
                .FirstOrDefault(attribute => attribute.LocalName == "val")
                .Value;
            if (!string.IsNullOrWhiteSpace(value)
                && !value.Equals("nil", StringComparison.OrdinalIgnoreCase)
                && !value.Equals("none", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static TableCellBordersModel? ReadCellBorders(OpenXmlElement? borders)
    {
        if (borders is null)
            return null;
        var model = new TableCellBordersModel();
        var sawEdge = false;
        foreach (var edge in borders.ChildElements)
        {
            var border = ReadBorderEdge(edge);
            switch (edge.LocalName)
            {
                case "top":
                    model.Top = border;
                    sawEdge = true;
                    break;
                case "bottom":
                    model.Bottom = border;
                    sawEdge = true;
                    break;
                case "left" or "start":
                    model.Left = border;
                    sawEdge = true;
                    break;
                case "right" or "end":
                    model.Right = border;
                    sawEdge = true;
                    break;
            }
        }
        return sawEdge ? model : null;
    }

    private static TableBorderEdge ReadBorderEdge(OpenXmlElement edge)
    {
        var attributes = edge.GetAttributes()
            .ToDictionary(attribute => attribute.LocalName, attribute => attribute.Value);
        var style = attributes.GetValueOrDefault("val");
        var visible = !string.IsNullOrWhiteSpace(style)
                      && !style.Equals("nil", StringComparison.OrdinalIgnoreCase)
                      && !style.Equals("none", StringComparison.OrdinalIgnoreCase);
        _ = double.TryParse(attributes.GetValueOrDefault("sz"), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var size);
        return new TableBorderEdge
        {
            Visible = visible,
            Style = style,
            Color = attributes.GetValueOrDefault("color"),
            SizeEighths = size
        };
    }

    private static string? GetAttributeValue(OpenXmlElement? element, string localName)
    {
        return element?.GetAttributes()
            .FirstOrDefault(attribute => attribute.LocalName == localName)
            .Value;
    }

    private static IEnumerable<W.TableRow> EnumerateTableRows(W.Table table)
    {
        foreach (var child in table.ChildElements)
        {
            if (child is W.TableRow row)
            {
                yield return row;
            }
            else if (child.LocalName == "sdt")
            {
                var content = child.ChildElements.FirstOrDefault(c => c.LocalName == "sdtContent");
                if (content is not null)
                {
                    foreach (var nested in EnumerateTableRows(content))
                        yield return nested;
                }
            }
        }
    }

    private static IEnumerable<W.TableRow> EnumerateTableRows(OpenXmlElement container)
    {
        foreach (var child in container.ChildElements)
        {
            if (child is W.TableRow row)
                yield return row;
            else if (child.LocalName == "sdt")
            {
                var content = child.ChildElements.FirstOrDefault(c => c.LocalName == "sdtContent");
                if (content is not null)
                {
                    foreach (var nested in EnumerateTableRows(content))
                        yield return nested;
                }
            }
        }
    }

    private static IEnumerable<W.TableCell> EnumerateTableCells(W.TableRow row)
    {
        foreach (var child in row.ChildElements)
        {
            if (child is W.TableCell cell)
            {
                yield return cell;
            }
            else if (child.LocalName == "sdt")
            {
                var content = child.ChildElements.FirstOrDefault(c => c.LocalName == "sdtContent");
                if (content is not null)
                {
                    foreach (var nested in EnumerateTableCells(content))
                        yield return nested;
                }
            }
        }
    }

    private static IEnumerable<W.TableCell> EnumerateTableCells(OpenXmlElement container)
    {
        foreach (var child in container.ChildElements)
        {
            if (child is W.TableCell cell)
                yield return cell;
            else if (child.LocalName == "sdt")
            {
                var content = child.ChildElements.FirstOrDefault(c => c.LocalName == "sdtContent");
                if (content is not null)
                {
                    foreach (var nested in EnumerateTableCells(content))
                        yield return nested;
                }
            }
        }
    }

    private static IEnumerable<OpenXmlElement> EnumerateCellBlocks(OpenXmlElement container, ReadContext context)
    {
        foreach (var child in container.ChildElements)
        {
            switch (child.LocalName)
            {
                case "p":
                case "tbl":
                    yield return child;
                    break;
                case "sdt":
                {
                    var content = child.ChildElements.FirstOrDefault(c => c.LocalName == "sdtContent");
                    if (content is not null)
                    {
                        context.HasContentControl = true;
                        foreach (var nested in EnumerateCellBlocks(content, context))
                            yield return nested;
                    }
                    break;
                }
                case "customXml":
                case "ins":
                case "moveTo":
                    if (child.LocalName is "ins" or "moveTo")
                        context.TrackedRevisions++;
                    foreach (var nested in EnumerateCellBlocks(child, context))
                        yield return nested;
                    break;
                case "del":
                case "moveFrom":
                    context.TrackedRevisions++;
                    break;
            }
        }
    }

    private static void ClassifyBlocks(DocumentModel model)
    {
        var headingStack = new List<(int Level, string Text)>();
        var sections = new List<SectionInfo>();
        SectionInfo? currentSection = null;
        var inAbstract = false;
        var inReferences = false;

        foreach (var block in model.Blocks)
        {
            if (block is not ParagraphBlock paragraph)
            {
                block.SectionPath = BuildHeadingPath(headingStack);
                continue;
            }

            var text = paragraph.DisplayText.Trim();
            var level = paragraph.OutlineLevel;
            var isHeading = level > 0;

            if (!isHeading && !inReferences && TryInferHeading(text, paragraph, out var inferredLevel))
            {
                level = inferredLevel;
                isHeading = true;
            }

            if (IsAbstractHeading(text))
            {
                paragraph.Category = ParagraphCategory.AbstractHeading;
                inAbstract = true;
                inReferences = false;
                level = Math.Max(level, 1);
                isHeading = true;
            }
            else if (IsReferencesHeading(text))
            {
                paragraph.Category = ParagraphCategory.Heading;
                inAbstract = false;
                inReferences = true;
                level = Math.Max(level, 1);
                isHeading = true;
            }
            else if (isHeading)
            {
                paragraph.Category = level == 1 && IsTitleStyle(paragraph)
                    ? ParagraphCategory.Title
                    : ParagraphCategory.Heading;
                inAbstract = false;
                inReferences = false;
            }
            else
            {
                paragraph.Category = inReferences
                    ? ParagraphCategory.Reference
                    : inAbstract
                        ? ParagraphCategory.Abstract
                        : DetectCaption(text) is not null
                            ? ParagraphCategory.Caption
                            : ParagraphCategory.Body;
            }

            if (isHeading)
            {
                level = Math.Clamp(level <= 0 ? 1 : level, 1, 9);
                while (headingStack.Count > 0 && headingStack[^1].Level >= level)
                    headingStack.RemoveAt(headingStack.Count - 1);
                headingStack.Add((level, text));
                paragraph.OutlineLevel = level;

                if (currentSection is not null)
                    currentSection.EndBlockIndex = block.Index - 1;
                currentSection = new SectionInfo
                {
                    Id = TextNormalization.Sha256Hex($"{block.Index}|{text}")[..12],
                    Title = text,
                    FullPath = BuildHeadingPath(headingStack),
                    Level = level,
                    StartBlockIndex = block.Index,
                    EndBlockIndex = model.Blocks.Count - 1
                };
                sections.Add(currentSection);
                block.SectionPath = currentSection.FullPath;
            }
            else
            {
                block.SectionPath = BuildHeadingPath(headingStack);
                if (paragraph.Category == ParagraphCategory.Caption)
                    paragraph.CaptionLabel = DetectCaption(text);
            }
        }

        if (currentSection is not null)
            currentSection.EndBlockIndex = Math.Max(currentSection.StartBlockIndex, model.Blocks.Count - 1);
        model.Sections = sections;
    }

    private static bool IsTitleStyle(ParagraphBlock paragraph)
    {
        var key = (paragraph.StyleId ?? "").Replace(" ", "", StringComparison.OrdinalIgnoreCase);
        var name = (paragraph.StyleName ?? "").Replace(" ", "", StringComparison.OrdinalIgnoreCase);
        return key.Equals("Title", StringComparison.OrdinalIgnoreCase)
               || name.Equals("Title", StringComparison.OrdinalIgnoreCase)
               || name.Equals("标题", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryInferHeading(string text, ParagraphBlock paragraph, out int level)
    {
        level = 0;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 100)
            return false;
        if (text.EndsWith('.') || text.EndsWith('。') || text.EndsWith('！') || text.EndsWith('？'))
            return false;

        if (Regex.IsMatch(text, @"^第[一二三四五六七八九十百零〇0-9]+[章节部分篇]\s*\S"))
        {
            level = 1;
            return true;
        }

        var numbered = Regex.Match(text, @"^(?<num>\d+(?:\.\d+){0,5})[\.、]?\s+\S");
        if (numbered.Success && (numbered.Groups["num"].Value.Contains('.') || paragraph.IsBoldLikely))
        {
            level = Math.Clamp(numbered.Groups["num"].Value.Count(c => c == '.') + 1, 1, 9);
            return true;
        }

        if (Regex.IsMatch(text, @"^[一二三四五六七八九十]+[、.]\s*\S") && paragraph.IsBoldLikely)
        {
            level = 2;
            return true;
        }

        return false;
    }

    private static bool IsAbstractHeading(string text)
        => Regex.IsMatch(text, @"^(abstract|摘\s*要)\s*[:：]?$", RegexOptions.IgnoreCase);

    private static bool IsReferencesHeading(string text)
        => Regex.IsMatch(text, @"^(references|bibliography|literature\s+cited|参考文献)\s*[:：]?$", RegexOptions.IgnoreCase);

    private static string? DetectCaption(string text)
    {
        if (text.Length > 400)
            return null;
        var match = Regex.Match(text,
            @"^\s*(figure|fig\.?|table|图|表)\s*[A-Za-z]?\s*\d+(?:[\.\-]\d+)*",
            RegexOptions.IgnoreCase);
        return match.Success ? match.Value.Trim() : null;
    }

    private static string BuildHeadingPath(List<(int Level, string Text)> stack)
        => string.Join(" › ", stack.Select(item => item.Text));

    private static DocumentStatistics BuildStatistics(DocumentModel model, ReadContext context)
    {
        var paragraphs = model.Blocks.OfType<ParagraphBlock>().ToList();
        var tables = model.Blocks.OfType<TableBlock>().ToList();
        var stats = new DocumentStatistics
        {
            Blocks = model.Blocks.Count,
            Paragraphs = paragraphs.Count,
            Tables = tables.Count,
            TrackedRevisions = context.TrackedRevisions,
            Comments = context.CommentIds.Count,
            Characters = model.Blocks.Sum(b => b.DisplayText.Length),
            Words = model.Blocks.Sum(b => TextNormalization.CountWords(b.DisplayText)),
            Images = paragraphs.Sum(p => p.Objects.Count(o => o.Kind == InlineObjectKind.Image))
                     + tables.Sum(t => t.Rows.Sum(r => r.Cells.Sum(c => c.Objects.Count(o => o.Kind == InlineObjectKind.Image)))),
            Equations = paragraphs.Sum(p => p.Objects.Count(o => o.Kind == InlineObjectKind.Equation))
                        + tables.Sum(t => t.Rows.Sum(r => r.Cells.Sum(c => c.Objects.Count(o => o.Kind == InlineObjectKind.Equation)))),
            Footnotes = paragraphs.Sum(p => p.Footnotes.Count),
            Fields = paragraphs.Sum(p => p.Fields.Count)
                     + tables.Sum(t => t.Rows.Sum(r => r.Cells.Sum(c => c.Fields.Count)))
        };
        return stats;
    }

    private static void AddResultingIssues(ReadContext context, DocumentModel model, MainDocumentPart mainPart)
    {
        var hasHeaderFooterContent = mainPart.HeaderParts.Any(h => !string.IsNullOrWhiteSpace(h.Header?.InnerText))
                                     || mainPart.FooterParts.Any(f => !string.IsNullOrWhiteSpace(f.Footer?.InnerText));
        if (hasHeaderFooterContent)
            context.AddIssue(IssueLevel.Warning, "headers_footers",
                "页眉/页脚未参与逐段比较；如需比较，请复制到正文后另行比较。");

        if (context.CommentIds.Count > 0)
            context.AddIssue(IssueLevel.Warning, "comments",
                $"文档包含 {context.CommentIds.Count} 条批注。批注锚点被忽略，批注内容未参与比较。");

        if (context.TrackedRevisions > 0)
            context.AddIssue(IssueLevel.Warning, "tracked_changes",
                $"文档包含 {context.TrackedRevisions} 处修订记录，已按“接受修订”后的文本比较。");

        if (context.HasTextBoxes)
            context.AddIssue(IssueLevel.Unsupported, "text_boxes",
                "文档包含文本框。文本框内容以对象哈希进行变化检测，不进行逐段或渲染比较。");

        if (context.HasCharts)
            context.AddIssue(IssueLevel.Warning, "charts",
                "文档包含图表对象。图表以 XML 哈希检测变化，界面显示占位提示，不比较图表内部数据系列的可视化。");

        if (context.HasFloatingImages)
            context.AddIssue(IssueLevel.Info, "floating_images",
                "文档包含浮动图片。图片内容可见，但按所在段落顺序排版，不还原绝对页面坐标。");

        if (context.HasEmbeddedObjects)
            context.AddIssue(IssueLevel.Unsupported, "embedded_objects",
                "文档包含 OLE 嵌入对象。仅以对象哈希检测变化，不解析其内部内容。");

        if (context.HasEquations)
            context.AddIssue(IssueLevel.Info, "equations",
                "公式按 OMML 文本和规范化哈希比较，界面不渲染公式排版。");

        if (context.HasContentControl)
            context.AddIssue(IssueLevel.Info, "content_controls",
                "文档包含内容控件（SDT），已展开其内容进行比较。");

        if (context.HasToc)
            context.AddIssue(IssueLevel.Warning, "toc",
                "文档包含目录域（TOC）。目录条目通常随正文变化，未做独立修改分类。");

        if (context.HasNestedTables)
            context.AddIssue(IssueLevel.Warning, "nested_tables", "嵌套表格仅按扁平文本比较。");

        if (context.HasPageBreaks)
            context.AddIssue(IssueLevel.Info, "page_breaks",
                "分页位置以分页符和段前分页计数检测；页面布局变化仅供参考。");

        if (model.Blocks.Count == 0)
            context.AddIssue(IssueLevel.Warning, "empty_body", "文档正文为空。");
    }

    private static string BuildDisplayText(string text, List<InlineObject> objects)
    {
        if (text.Length == 0)
            return "";
        if (!text.Contains('\uFFFC'))
            return text;
        var byOffset = objects
            .GroupBy(o => o.TextOffset)
            .ToDictionary(g => g.Key, g => g.First());
        var sb = new StringBuilder(text.Length + objects.Count * 4);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\uFFFC' && byOffset.TryGetValue(i, out var obj))
                sb.Append(obj.DisplayLabel);
            else
                sb.Append(text[i]);
        }
        return sb.ToString();
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed class ReadContext
    {
        private readonly HashSet<string> _issueCodes = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (byte[] Bytes, string ContentType, string Hash)?> _imageCache =
            new(StringComparer.Ordinal);

        public ReadContext(MainDocumentPart mainPart, List<DocumentIssue> issues)
        {
            MainPart = mainPart;
            Issues = issues;
            Styles = new DocxStyleResolver(mainPart);
        }

        public MainDocumentPart MainPart { get; }
        public DocxStyleResolver Styles { get; }
        public List<DocumentIssue> Issues { get; }
        public Dictionary<string, FootnoteInfo> Footnotes { get; } = new();
        public Dictionary<string, FootnoteInfo> Endnotes { get; } = new();
        public Dictionary<string, int> FootnoteNumbers { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> CommentIds { get; } = new(StringComparer.OrdinalIgnoreCase);
        public int TrackedRevisions { get; set; }
        public bool HasImages { get; set; }
        public bool HasFloatingImages { get; set; }
        public bool HasEquations { get; set; }
        public bool HasCharts { get; set; }
        public bool HasTextBoxes { get; set; }
        public bool HasEmbeddedObjects { get; set; }
        public bool HasContentControl { get; set; }
        public bool HasToc { get; set; }
        public bool HasNestedTables { get; set; }
        public bool HasPageBreaks { get; set; }

        public void AddIssue(IssueLevel level, string code, string message, string? location = null)
        {
            var key = $"{level}|{code}";
            if (_issueCodes.Add(key))
                Issues.Add(new DocumentIssue(level, code, message, location));
        }

        public (byte[] Bytes, string ContentType, string Hash)? TryLoadImage(string relationshipId)
        {
            if (_imageCache.TryGetValue(relationshipId, out var cached))
                return cached;
            try
            {
                var part = MainPart.GetPartById(relationshipId);
                if (part is not ImagePart imagePart)
                {
                    AddIssue(IssueLevel.Warning, "image_not_image_part",
                        $"图片关系 rId={relationshipId} 未指向图片部件，已显示占位提示。");
                    _imageCache[relationshipId] = null;
                    return null;
                }

                using var stream = imagePart.GetStream(FileMode.Open, FileAccess.Read);
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                var bytes = memory.ToArray();
                if (bytes.Length == 0)
                {
                    AddIssue(IssueLevel.Warning, "empty_image_part",
                        $"图片部件 rId={relationshipId} 为空，无法显示。");
                    _imageCache[relationshipId] = null;
                    return null;
                }

                var result = (bytes, imagePart.ContentType ?? "", TextNormalization.Sha256Hex(bytes));
                _imageCache[relationshipId] = result;
                return result;
            }
            catch (Exception ex)
            {
                AddIssue(IssueLevel.Warning, "missing_image_part",
                    $"无法读取图片关联部件（rId={relationshipId}），该图片显示为占位提示：{ex.Message}");
                _imageCache[relationshipId] = null;
                return null;
            }
        }

        public void LoadNotes()
        {
            var footnotesPart = MainPart.FootnotesPart;
            if (footnotesPart?.Footnotes is not null)
            {
                foreach (var note in footnotesPart.Footnotes.Elements<W.Footnote>())
                {
                    var id = note.Id?.Value.ToString(CultureInfo.InvariantCulture);
                    if (string.IsNullOrEmpty(id) || IsNoteSeparator(note.Type?.Value.ToString()))
                        continue;
                    var text = string.Join("\n", note.Descendants<W.Paragraph>().Select(p => p.InnerText));
                    Footnotes[id] = new FootnoteInfo
                    {
                        Id = id,
                        Text = text,
                        Hash = TextNormalization.Sha256Hex(text),
                        IsEndnote = false
                    };
                }
            }

            var endnotesPart = MainPart.EndnotesPart;
            if (endnotesPart?.Endnotes is not null)
            {
                foreach (var note in endnotesPart.Endnotes.Elements<W.Endnote>())
                {
                    var id = note.Id?.Value.ToString(CultureInfo.InvariantCulture);
                    if (string.IsNullOrEmpty(id) || IsNoteSeparator(note.Type?.Value.ToString()))
                        continue;
                    var text = string.Join("\n", note.Descendants<W.Paragraph>().Select(p => p.InnerText));
                    Endnotes[id] = new FootnoteInfo
                    {
                        Id = id,
                        Text = text,
                        Hash = TextNormalization.Sha256Hex(text),
                        IsEndnote = true
                    };
                }
            }
        }

        private static bool IsNoteSeparator(string? value)
            => value is "separator" or "continuationSeparator" or "continuationNotice";
    }

    private sealed class ParagraphContent
    {
        public string Text { get; set; } = "";
        public List<TextRunSpan> Spans { get; set; } = [];
        public List<InlineObject> Objects { get; set; } = [];
        public List<FieldInfo> Fields { get; set; } = [];
        public List<FootnoteInfo> Footnotes { get; set; } = [];
        public bool HasComment { get; set; }
        public int PageBreakCount { get; set; }
        public string? NumberingSignature { get; set; }
    }

    private sealed class ParagraphContentReader
    {
        private readonly W.Paragraph _paragraph;
        private readonly ParagraphStyleInfo _style;
        private readonly ReadContext _context;
        private readonly StringBuilder _text = new();
        private readonly List<TextRunSpan> _spans = [];
        private readonly List<InlineObject> _objects = [];
        private readonly List<FieldInfo> _fields = [];
        private readonly List<FootnoteInfo> _footnotes = [];
        private readonly Stack<FieldState> _fieldStack = new();
        private bool _hasComment;
        private int _pageBreaks;

        public ParagraphContentReader(W.Paragraph paragraph, ParagraphStyleInfo style, ReadContext context)
        {
            _paragraph = paragraph;
            _style = style;
            _context = context;
        }

        public ParagraphContent Read()
        {
            var numbering = _paragraph.ParagraphProperties?.NumberingProperties;
            var numberingSignature = numbering is null
                ? null
                : $"num={numbering.NumberingId?.Val?.Value};ilvl={numbering.NumberingLevelReference?.Val?.Value}";

            foreach (var child in _paragraph.ChildElements)
            {
                if (child is W.ParagraphProperties)
                    continue;
                ProcessInline(child, _style.DefaultRunFormat);
            }

            while (_fieldStack.Count > 0)
                FinalizeField(_fieldStack.Pop(), incomplete: true);

            return new ParagraphContent
            {
                Text = _text.ToString(),
                Spans = _spans,
                Objects = _objects,
                Fields = _fields,
                Footnotes = _footnotes,
                HasComment = _hasComment,
                PageBreakCount = _pageBreaks,
                NumberingSignature = numberingSignature
            };
        }

        private void ProcessInline(OpenXmlElement element, TextFormat inheritedFormat)
        {
            switch (element)
            {
                case W.Run run:
                    ProcessRun(run);
                    break;
                case W.Hyperlink hyperlink:
                    foreach (var child in hyperlink.ChildElements)
                        ProcessInline(child, inheritedFormat);
                    break;
                case W.SimpleField simpleField:
                    ProcessSimpleField(simpleField, inheritedFormat);
                    break;
                case W.Inserted inserted:
                    _context.TrackedRevisions++;
                    foreach (var child in inserted.ChildElements)
                        ProcessInline(child, inheritedFormat);
                    break;
                case W.MoveTo moveTo:
                    _context.TrackedRevisions++;
                    foreach (var child in moveTo.ChildElements)
                        ProcessInline(child, inheritedFormat);
                    break;
                case W.Deleted:
                    _context.TrackedRevisions++;
                    break;
                case W.MoveFrom:
                    _context.TrackedRevisions++;
                    break;
                case W.SdtRun sdtRun:
                    _context.HasContentControl = true;
                    if (sdtRun.SdtContentRun is not null)
                    {
                        foreach (var child in sdtRun.SdtContentRun.ChildElements)
                            ProcessInline(child, inheritedFormat);
                    }
                    break;
                case W.CustomXmlRun customXml:
                    foreach (var child in customXml.ChildElements)
                        ProcessInline(child, inheritedFormat);
                    break;
                case W.BookmarkStart:
                case W.BookmarkEnd:
                case W.CommentRangeStart:
                case W.CommentRangeEnd:
                case W.ProofError:
                case W.PermStart:
                case W.PermEnd:
                    break;
                case W.CommentReference commentReference:
                    _hasComment = true;
                    if (!string.IsNullOrEmpty(commentReference.Id?.Value))
                        _context.CommentIds.Add(commentReference.Id.Value!);
                    break;
                case W.FootnoteReference footnoteReference:
                    AddNoteObject(footnoteReference.Id?.Value.ToString(CultureInfo.InvariantCulture), false, inheritedFormat);
                    break;
                case W.EndnoteReference endnoteReference:
                    AddNoteObject(endnoteReference.Id?.Value.ToString(CultureInfo.InvariantCulture), true, inheritedFormat);
                    break;
                case W.Drawing drawing:
                    AddDrawingObject(drawing, inheritedFormat);
                    break;
                case W.Picture picture:
                    AddVmlPictureObject(picture, inheritedFormat);
                    break;
                case DocumentFormat.OpenXml.AlternateContent alternateContent:
                    ProcessAlternateContent(alternateContent, inheritedFormat);
                    break;
                default:
                    if (TryAddSpecialInline(element, inheritedFormat))
                        break;
                    if (element.HasChildren)
                    {
                        foreach (var child in element.ChildElements)
                            ProcessInline(child, inheritedFormat);
                    }
                    break;
            }
        }

        private bool TryAddSpecialInline(OpenXmlElement element, TextFormat format)
        {
            if (element.NamespaceUri == "http://schemas.openxmlformats.org/officeDocument/2006/math"
                && element.LocalName is "oMath" or "oMathPara")
            {
                AddEquationObject(element, format);
                return true;
            }
            if (element.LocalName == "object")
            {
                AddEmbeddedObject(element, format);
                return true;
            }
            if (element.LocalName == "txbxContent")
            {
                AddTextBoxObject(element, format);
                return true;
            }
            if (element.LocalName == "instrText")
            {
                if (_fieldStack.Count > 0)
                    _fieldStack.Peek().Instruction.Append(element.InnerText);
                return true;
            }
            return false;
        }

        private void ProcessAlternateContent(DocumentFormat.OpenXml.AlternateContent alternateContent, TextFormat format)
        {
            var choice = alternateContent.ChildElements.FirstOrDefault(c => c.LocalName == "Choice");
            if (choice is not null)
            {
                foreach (var child in choice.ChildElements)
                    ProcessInline(child, format);
                return;
            }
            var fallback = alternateContent.ChildElements.FirstOrDefault(c => c.LocalName == "Fallback");
            if (fallback is not null)
            {
                foreach (var child in fallback.ChildElements)
                    ProcessInline(child, format);
            }
        }

        private void ProcessRun(W.Run run)
        {
            var format = _context.Styles.ResolveRunFormat(run.RunProperties, _style.StyleId, _style.OutlineLevel);
            foreach (var child in run.ChildElements)
            {
                switch (child)
                {
                    case W.Text text:
                        AppendText(text.Text, format);
                        break;
                    case W.TabChar:
                        AppendText("\t", format);
                        break;
                    case W.Break breakElement:
                        if (breakElement.Type?.Value == W.BreakValues.Page)
                            _pageBreaks++;
                        else
                            AppendText("\n", format);
                        break;
                    case W.CarriageReturn:
                        AppendText("\n", format);
                        break;
                    case W.NoBreakHyphen:
                        AppendText("\u2011", format);
                        break;
                    case W.SoftHyphen:
                        break;
                    case W.SymbolChar symbol:
                        AddSymbol(symbol, format);
                        break;
                    case W.FieldChar fieldChar:
                        ProcessFieldChar(fieldChar);
                        break;
                    case W.FieldCode fieldCode:
                        if (_fieldStack.Count > 0)
                            _fieldStack.Peek().Instruction.Append(fieldCode.Text);
                        break;
                    case W.DeletedText:
                        break;
                    case W.RunProperties:
                        break;
                    case W.Drawing drawing:
                        AddDrawingObject(drawing, format);
                        break;
                    case W.Picture picture:
                        AddVmlPictureObject(picture, format);
                        break;
                    case W.FootnoteReference footnoteRef:
                        AddNoteObject(footnoteRef.Id?.Value.ToString(CultureInfo.InvariantCulture), false, format);
                        break;
                    case W.EndnoteReference endnoteRef:
                        AddNoteObject(endnoteRef.Id?.Value.ToString(CultureInfo.InvariantCulture), true, format);
                        break;
                    case W.CommentReference commentRef:
                        _hasComment = true;
                        if (!string.IsNullOrEmpty(commentRef.Id?.Value))
                            _context.CommentIds.Add(commentRef.Id.Value!);
                        break;
                    case W.LastRenderedPageBreak:
                        break;
                    default:
                        if (TryAddSpecialInline(child, format))
                            break;
                        if (child.HasChildren)
                        {
                            foreach (var nested in child.ChildElements)
                                ProcessInline(nested, format);
                        }
                        break;
                }
            }
        }

        private void ProcessSimpleField(W.SimpleField simpleField, TextFormat format)
        {
            var start = _text.Length;
            var instruction = simpleField.Instruction?.Value ?? "";
            var kind = ClassifyField(instruction);
            var resultStart = _text.Length;
            foreach (var child in simpleField.ChildElements)
            {
                if (child.LocalName is "fldData" or "fldPr")
                    continue;
                ProcessInline(child, format);
            }
            var result = _text.ToString(resultStart, _text.Length - resultStart);
            _fields.Add(CreateFieldInfo(kind, instruction, result, start, resultStart, false));
        }

        private void ProcessFieldChar(W.FieldChar fieldChar)
        {
            var type = fieldChar.FieldCharType?.Value;
            if (type == W.FieldCharValues.Begin)
            {
                _fieldStack.Push(new FieldState { Start = _text.Length, ResultStart = _text.Length });
            }
            else if (type == W.FieldCharValues.Separate && _fieldStack.Count > 0)
            {
                var state = _fieldStack.Peek();
                state.InResult = true;
                state.ResultStart = _text.Length;
            }
            else if (type == W.FieldCharValues.End && _fieldStack.Count > 0)
            {
                FinalizeField(_fieldStack.Pop(), incomplete: false);
            }
        }

        private void FinalizeField(FieldState state, bool incomplete)
        {
            var resultStart = Math.Clamp(state.ResultStart, 0, _text.Length);
            var result = _text.ToString(resultStart, _text.Length - resultStart);
            var instruction = state.Instruction.ToString();
            if (string.IsNullOrWhiteSpace(instruction) && !incomplete)
                return;
            var kind = ClassifyField(instruction);
            _fields.Add(CreateFieldInfo(kind, instruction, result, state.Start, resultStart, true));
        }

        private FieldInfo CreateFieldInfo(FieldKind kind, string instruction, string result, int start, int resultStart, bool complex)
        {
            var normalized = NormalizeFieldInstruction(instruction);
            var citationIds = kind == FieldKind.Citation ? ExtractCitationIds(instruction) : "";
            var hash = kind == FieldKind.Citation
                ? TextNormalization.StableHash(result.Trim(), citationIds)
                : TextNormalization.StableHash(normalized, result.Trim());
            if (kind == FieldKind.TableOfContents)
                _context.HasToc = true;
            return new FieldInfo
            {
                Kind = kind,
                Instruction = instruction.Trim(),
                Result = result.Trim(),
                Hash = hash,
                StartOffset = start,
                ResultOffset = resultStart,
                IsComplex = complex,
                NormalizedCitation = citationIds
            };
        }

        private static FieldKind ClassifyField(string instruction)
        {
            var upper = instruction.ToUpperInvariant();
            if (upper.Contains("CSL_CITATION") || upper.Contains("ZOTERO") || upper.Contains("MENDELEY")
                || upper.Contains("ENDNOTE") || upper.Contains("ADDIN EN.CITE") || upper.StartsWith("CITATION"))
                return FieldKind.Citation;
            if (upper.Contains("PAGEREF"))
                return FieldKind.PageReference;
            if (upper.StartsWith("REF ") || upper.Contains(" REF "))
                return FieldKind.CrossReference;
            if (upper.StartsWith("TOC") || upper.Contains(" TOC "))
                return FieldKind.TableOfContents;
            if (upper.StartsWith("EQ ") || upper.Contains(" EQ "))
                return FieldKind.Equation;
            if (upper.StartsWith("DATE") || upper.StartsWith("TIME") || upper.StartsWith("CREATEDATE"))
                return FieldKind.Date;
            if (upper.StartsWith("PAGE") || upper.StartsWith("NUMPAGES"))
                return FieldKind.PageReference;
            return FieldKind.Other;
        }

        private static string NormalizeFieldInstruction(string instruction)
            => Regex.Replace(instruction ?? "", @"\s+", " ").Trim();

        private static string ExtractCitationIds(string instruction)
            => string.Join(",",
                Regex.Matches(instruction ?? "", "\"id\"\\s*:\\s*\"([^\"]+)\"")
                    .Select(m => m.Groups[1].Value)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(x => x, StringComparer.Ordinal));

        private void AddSymbol(W.SymbolChar symbol, TextFormat format)
        {
            var value = symbol.Char?.Value;
            if (!string.IsNullOrWhiteSpace(value)
                && int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code)
                && code is > 0 and <= 0xFFFF)
            {
                AppendText(((char)code).ToString(), format);
            }
        }

        private void AppendText(string text, TextFormat format)
        {
            if (string.IsNullOrEmpty(text))
                return;
            var start = _text.Length;
            _text.Append(text);
            if (_spans.Count > 0)
            {
                var last = _spans[^1];
                if (last.Start + last.Text.Length == start && last.Format.SameAs(format))
                {
                    last.Text += text;
                    return;
                }
            }
            _spans.Add(new TextRunSpan { Start = start, Text = text, Format = format });
        }

        private void AddPlaceholder(InlineObject obj, TextFormat format)
        {
            obj.TextOffset = _text.Length;
            _text.Append('\uFFFC');
            _objects.Add(obj);
            _spans.Add(new TextRunSpan { Start = obj.TextOffset, Text = "\uFFFC", Format = format });
        }

        private void AddNoteObject(string? id, bool endnote, TextFormat format)
        {
            if (string.IsNullOrEmpty(id))
                return;
            var dictionary = endnote ? _context.Endnotes : _context.Footnotes;
            if (!dictionary.TryGetValue(id, out var note))
            {
                _context.AddIssue(IssueLevel.Warning, endnote ? "missing_endnote" : "missing_footnote",
                    $"正文引用了不存在的{(endnote ? "尾注" : "脚注")} id={id}。");
                note = new FootnoteInfo
                {
                    Id = id,
                    IsEndnote = endnote,
                    Text = "",
                    Hash = TextNormalization.Sha256Hex("")
                };
            }

            var key = (endnote ? "e:" : "f:") + id;
            if (!_context.FootnoteNumbers.TryGetValue(key, out var number))
            {
                number = _context.FootnoteNumbers.Count(p => p.Key.StartsWith(endnote ? "e:" : "f:", StringComparison.Ordinal)) + 1;
                _context.FootnoteNumbers[key] = number;
            }

            _footnotes.Add(new FootnoteInfo
            {
                Id = note.Id,
                IsEndnote = endnote,
                Text = note.Text,
                Hash = note.Hash,
                Number = number
            });

            AddPlaceholder(new InlineObject
            {
                Kind = endnote ? InlineObjectKind.Endnote : InlineObjectKind.Footnote,
                Hash = note.Hash,
                DisplayLabel = endnote ? $" [尾注 {number}]" : $" [脚注 {number}]",
                FootnoteId = id,
                Detail = note.Text
            }, format);
        }

        private void AddDrawingObject(W.Drawing drawing, TextFormat format)
        {
            var imageHashes = new List<string>();
            var images = new List<InlineImageData>();
            string? externalLink = null;
            var extent = drawing.Descendants<WP.Extent>().FirstOrDefault();
            var widthPx = EmuToPixels(extent?.Cx?.Value ?? 0);
            var heightPx = EmuToPixels(extent?.Cy?.Value ?? 0);
            var isFloating = drawing.Descendants<WP.Anchor>().Any()
                             || drawing.Descendants<DocumentFormat.OpenXml.Vml.Shape>().Any();
            var docProperties = drawing.Descendants<WP.DocProperties>().FirstOrDefault();
            var altText = NullIfEmpty(docProperties?.Description?.Value)
                          ?? NullIfEmpty(docProperties?.Title?.Value);
            var firstRelationshipId = (string?)null;

            foreach (var blip in drawing.Descendants<DocumentFormat.OpenXml.Drawing.Blip>())
            {
                var embed = blip.Embed?.Value;
                var link = blip.Link?.Value;
                if (!string.IsNullOrEmpty(embed))
                {
                    firstRelationshipId ??= embed;
                    var image = LoadImageData(embed, widthPx, heightPx, isFloating, altText);
                    if (image is not null)
                    {
                        images.Add(image);
                        imageHashes.Add(image.Hash);
                    }
                    else
                    {
                        imageHashes.Add(TextNormalization.Sha256Hex("missing-image:" + embed));
                    }
                }
                else if (!string.IsNullOrEmpty(link))
                {
                    externalLink = link;
                    imageHashes.Add(TextNormalization.Sha256Hex("external:" + link));
                    _context.AddIssue(IssueLevel.Warning, "external_image",
                        "文档包含外链图片；PaperDiff 不联网读取图片，因此仅显示占位提示。");
                }
            }

            var chartHashes = new List<string>();
            foreach (var chartRef in drawing.Descendants<DocumentFormat.OpenXml.Drawing.Charts.ChartReference>())
            {
                var relationshipId = chartRef.Id?.Value;
                if (string.IsNullOrEmpty(relationshipId))
                    continue;
                var chartHash = HashChartPart(relationshipId);
                if (chartHash is not null)
                    chartHashes.Add(chartHash);
            }

            var textBoxes = drawing.Descendants<W.TextBoxContent>().ToList();
            var textBoxText = string.Join("\n",
                textBoxes.SelectMany(t => t.Descendants<W.Paragraph>()).Select(p => p.InnerText));
            var name = docProperties?.Name?.Value;

            var kind = imageHashes.Count > 0
                ? InlineObjectKind.Image
                : chartHashes.Count > 0
                    ? InlineObjectKind.Chart
                    : textBoxes.Count > 0
                        ? InlineObjectKind.TextBox
                        : InlineObjectKind.Shape;

            string objectHash;
            string label;
            switch (kind)
            {
                case InlineObjectKind.Image:
                    objectHash = TextNormalization.StableHash(imageHashes.OrderBy(x => x, StringComparer.Ordinal).ToArray());
                    label = images.Count switch
                    {
                        > 1 => $"[图片组：{images.Count} 张]",
                        > 0 => "[图片]",
                        _ => externalLink is not null ? "[外链图片]" : "[图片不可用]"
                    };
                    _context.HasImages = true;
                    if (isFloating)
                        _context.HasFloatingImages = true;
                    break;
                case InlineObjectKind.Chart:
                    objectHash = TextNormalization.StableHash(chartHashes.OrderBy(x => x, StringComparer.Ordinal).ToArray());
                    label = "[图表]";
                    _context.HasCharts = true;
                    break;
                case InlineObjectKind.TextBox:
                    objectHash = TextNormalization.StableHash(textBoxText);
                    label = "[文本框]";
                    _context.HasTextBoxes = true;
                    break;
                default:
                    objectHash = TextNormalization.Sha256Hex(RemoveVolatileDrawingIds(drawing.OuterXml));
                    label = "[图形]";
                    break;
            }

            AddPlaceholder(new InlineObject
            {
                Kind = kind,
                Hash = objectHash,
                DisplayLabel = label,
                Name = name,
                RelationshipId = firstRelationshipId,
                IsFloating = isFloating,
                AltText = altText,
                Images = images,
                Detail = kind == InlineObjectKind.TextBox
                    ? textBoxText
                    : kind == InlineObjectKind.Image && images.Count == 0
                        ? externalLink is not null
                            ? "外链图片未联网加载；仅显示占位提示和链接变化。"
                            : "图片部件缺失或无法读取；未加载图像数据。"
                        : null
            }, format);
        }

        private void AddVmlPictureObject(W.Picture picture, TextFormat format)
        {
            var imageData = picture.Descendants<V.ImageData>().FirstOrDefault();
            var relationshipId = imageData?.RelationshipId?.Value;
            var shape = picture.Descendants<V.Shape>().FirstOrDefault();
            var (widthPx, heightPx) = ParseVmlSize(shape?.Style?.Value);
            var image = string.IsNullOrEmpty(relationshipId)
                ? null
                : LoadImageData(relationshipId, widthPx, heightPx, isFloating: true, altText: null);
            var hash = image?.Hash
                       ?? TextNormalization.StableHash("vml-image",
                           relationshipId ?? TextNormalization.Sha256Hex(picture.OuterXml));
            _context.HasImages = true;
            if (image is not null)
                _context.HasFloatingImages = true;
            AddPlaceholder(new InlineObject
            {
                Kind = InlineObjectKind.Image,
                Hash = hash,
                DisplayLabel = image is null ? "[VML 图片]" : "[图片]",
                RelationshipId = relationshipId,
                IsFloating = true,
                Images = image is null ? [] : [image],
                Detail = image is null ? "VML 图片部件缺失或无法读取；未加载图像数据。" : null
            }, format);
        }

        private InlineImageData? LoadImageData(
            string relationshipId,
            double widthPx,
            double heightPx,
            bool isFloating,
            string? altText)
        {
            var loaded = _context.TryLoadImage(relationshipId);
            if (loaded is null)
                return null;
            return new InlineImageData
            {
                Bytes = loaded.Value.Bytes,
                ContentType = loaded.Value.ContentType,
                Hash = loaded.Value.Hash,
                DisplayWidthPx = widthPx,
                DisplayHeightPx = heightPx,
                IsFloating = isFloating,
                AltText = altText
            };
        }

        private static double EmuToPixels(long emu) => emu <= 0 ? 0 : emu / 9525.0;

        private static (double Width, double Height) ParseVmlSize(string? style)
        {
            double width = 0;
            double height = 0;
            if (string.IsNullOrWhiteSpace(style))
                return (width, height);
            foreach (var part in style.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var pair = part.Split(':', 2);
                if (pair.Length != 2)
                    continue;
                var key = pair[0].Trim();
                if (key is not ("width" or "height"))
                    continue;
                var pixels = ParseCssLengthToPixels(pair[1].Trim());
                if (key == "width")
                    width = pixels;
                else
                    height = pixels;
            }
            return (width, height);
        }

        private static double ParseCssLengthToPixels(string value)
        {
            var units = new[] { "px", "pt", "in", "cm", "mm" };
            var unit = units.FirstOrDefault(u => value.EndsWith(u, StringComparison.OrdinalIgnoreCase)) ?? "";
            var numberText = unit.Length == 0 ? value : value[..^unit.Length];
            if (!double.TryParse(numberText, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                return 0;
            return unit.ToLowerInvariant() switch
            {
                "pt" => number * 96.0 / 72.0,
                "in" => number * 96.0,
                "cm" => number * 96.0 / 2.54,
                "mm" => number * 96.0 / 25.4,
                _ => number
            };
        }

        private void AddEquationObject(OpenXmlElement math, TextFormat format)
        {
            var formulaText = string.Concat(
                math.Descendants<DocumentFormat.OpenXml.Math.Text>().Select(t => t.Text)).Trim();
            var hash = TextNormalization.Sha256Hex(RemoveVolatileMathIds(math.OuterXml));
            var label = string.IsNullOrWhiteSpace(formulaText)
                ? "[公式]"
                : $"[公式: {(formulaText.Length > 60 ? formulaText[..60] + "…" : formulaText)}]";
            _context.HasEquations = true;
            AddPlaceholder(new InlineObject
            {
                Kind = InlineObjectKind.Equation,
                Hash = hash,
                DisplayLabel = label,
                Detail = formulaText
            }, format);
        }

        private void AddTextBoxObject(OpenXmlElement textBox, TextFormat format)
        {
            var text = string.Join("\n", textBox.Descendants<W.Paragraph>().Select(p => p.InnerText));
            _context.HasTextBoxes = true;
            AddPlaceholder(new InlineObject
            {
                Kind = InlineObjectKind.TextBox,
                Hash = TextNormalization.Sha256Hex(text),
                DisplayLabel = "[文本框]",
                Detail = text
            }, format);
        }

        private void AddEmbeddedObject(OpenXmlElement embedded, TextFormat format)
        {
            _context.HasEmbeddedObjects = true;
            var progId = embedded.GetAttributes()
                .FirstOrDefault(a => a.LocalName.Equals("ProgID", StringComparison.OrdinalIgnoreCase))
                .Value;
            AddPlaceholder(new InlineObject
            {
                Kind = InlineObjectKind.EmbeddedObject,
                Hash = TextNormalization.Sha256Hex(embedded.OuterXml),
                DisplayLabel = "[嵌入对象]",
                Name = progId
            }, format);
        }

        private string? HashChartPart(string relationshipId)
        {
            try
            {
                var part = _context.MainPart.GetPartById(relationshipId);
                if (part is ChartPart chartPart && chartPart.ChartSpace is not null)
                    return TextNormalization.Sha256Hex(chartPart.ChartSpace.OuterXml);
                using var stream = part.GetStream(FileMode.Open, FileAccess.Read);
                return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException)
            {
                _context.AddIssue(IssueLevel.Warning, "missing_chart_part",
                    $"无法读取图表部件（rId={relationshipId}）。");
                return null;
            }
        }

        private static string RemoveVolatileDrawingIds(string xml)
            => Regex.Replace(xml, @"\s(?:id|name|descr|title)=""[^""]*""", "", RegexOptions.IgnoreCase);

        private static string RemoveVolatileMathIds(string xml)
            => Regex.Replace(xml, @"\s(?:id|rsid\w*)=""[^""]*""", "", RegexOptions.IgnoreCase);

        private sealed class FieldState
        {
            public int Start { get; set; }
            public int ResultStart { get; set; }
            public bool InResult { get; set; }
            public StringBuilder Instruction { get; } = new();
        }
    }
}
