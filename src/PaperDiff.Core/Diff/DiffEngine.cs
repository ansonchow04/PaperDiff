using System.Diagnostics;
using PaperDiff.Core.Docx;
using PaperDiff.Core.Models;

namespace PaperDiff.Core.Diff;

public sealed class DiffEngine
{
    public const string Version = "0.2.0";

    private readonly DocxDocumentReader _reader = new();
    private readonly BlockAligner _aligner = new();
    private readonly TextDiffEngine _textDiff = new();
    private readonly TableDiffBuilder _tableDiff;

    public DiffEngine()
    {
        _tableDiff = new TableDiffBuilder(_textDiff);
    }

    public DiffResult CompareFiles(
        string oldPath,
        string newPath,
        ComparisonOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new ComparisonOptions();
        var total = Stopwatch.StartNew();
        var parseOld = Stopwatch.StartNew();
        var oldDocument = _reader.Read(oldPath);
        parseOld.Stop();
        cancellationToken.ThrowIfCancellationRequested();
        var parseNew = Stopwatch.StartNew();
        var newDocument = _reader.Read(newPath);
        parseNew.Stop();
        var result = CompareDocuments(oldDocument, newDocument, options, cancellationToken);
        result.Timings.ParseOldMs = parseOld.Elapsed.TotalMilliseconds;
        result.Timings.ParseNewMs = parseNew.Elapsed.TotalMilliseconds;
        result.Timings.TotalMs = total.Elapsed.TotalMilliseconds;
        return result;
    }

    public DiffResult CompareDocuments(
        DocumentModel oldDocument,
        DocumentModel newDocument,
        ComparisonOptions options,
        CancellationToken cancellationToken = default)
    {
        var total = Stopwatch.StartNew();
        var alignWatch = Stopwatch.StartNew();
        var alignment = _aligner.Align(oldDocument.Blocks, newDocument.Blocks, options.DetectMoves);
        alignWatch.Stop();

        var rows = new List<DiffRow>(alignment.Slots.Count);
        var textWatch = Stopwatch.StartNew();
        foreach (var slot in alignment.Slots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = BuildRow(slot, oldDocument, newDocument, options);
            row.RowIndex = rows.Count;
            if (row.MoveCounterpartRowIndex is { } counterpart && counterpart >= 0 && counterpart < rows.Count)
                rows[counterpart].MoveCounterpartRowIndex = row.RowIndex;
            rows.Add(row);
        }
        textWatch.Stop();

        // Move counterpart indices were computed from slot numbers, which are row numbers.
        foreach (var row in rows)
        {
            if (row.MoveCounterpartRowIndex is { } counterpart && counterpart >= 0 && counterpart < rows.Count)
            {
                rows[counterpart].MoveCounterpartRowIndex = row.RowIndex;
                if (rows[counterpart].MoveGroupId is null)
                    rows[counterpart].MoveGroupId = row.MoveGroupId;
            }
        }

        var result = new DiffResult
        {
            OldDocument = oldDocument,
            NewDocument = newDocument,
            Options = options,
            Rows = rows,
            Sections = BuildSectionList(rows),
            Issues = CombineIssues(oldDocument.Issues, newDocument.Issues),
            EngineVersion = Version
        };
        result.Statistics = BuildStatistics(result, alignment.MoveGroupCount);
        AddComparisonIssues(result);
        result.Timings = new PerformanceTimings
        {
            AlignMs = alignWatch.Elapsed.TotalMilliseconds,
            TextDiffMs = textWatch.Elapsed.TotalMilliseconds,
            TotalMs = total.Elapsed.TotalMilliseconds,
            ManagedMemoryBytes = GC.GetTotalMemory(false),
            PeakWorkingSetBytes = Process.GetCurrentProcess().PeakWorkingSet64
        };
        return result;
    }

    private DiffRow BuildRow(
        AlignmentSlot slot,
        DocumentModel oldDocument,
        DocumentModel newDocument,
        ComparisonOptions options)
    {
        var oldBlock = slot.OldBlock;
        var newBlock = slot.NewBlock;
        var row = new DiffRow
        {
            OldBlock = oldBlock,
            NewBlock = newBlock,
            SectionPath = newBlock?.SectionPath ?? oldBlock?.SectionPath ?? "",
            MoveGroupId = slot.MoveGroupId,
            MoveCounterpartRowIndex = slot.MoveCounterpartSlotIndex,
            IsMoveSource = slot.IsMoveSource
        };

        if (oldBlock is null && newBlock is null)
        {
            row.ChangeType = DiffChangeType.Unchanged;
            return row;
        }

        if (options.IgnorePageBreaks
            && (oldBlock ?? newBlock) is ParagraphBlock pageBreakParagraph
            && pageBreakParagraph.IsEmpty
            && pageBreakParagraph.Objects.Count == 0
            && pageBreakParagraph.PageBreakCount > 0)
        {
            row.ChangeType = DiffChangeType.Unchanged;
            row.IsChanged = false;
            FinalizeRow(row, oldDocument, newDocument);
            return row;
        }

        if (oldBlock is null)
        {
            row.ChangeType = slot.MoveGroupId is null ? DiffChangeType.Added : DiffChangeType.Moved;
            row.Categories = CategoriesForSingleBlock(newBlock!, true);
            if (slot.MoveGroupId is not null)
                row.Categories |= ChangeCategory.Move;
            AddSingleBlockDetails(row, newBlock!, true);
            if (newBlock is TableBlock addedTable)
                row.TableDiff = _tableDiff.Build(null, addedTable, options);
            row.IsChanged = true;
            FinalizeRow(row, oldDocument, newDocument);
            return row;
        }

        if (newBlock is null)
        {
            row.ChangeType = slot.MoveGroupId is null ? DiffChangeType.Deleted : DiffChangeType.Moved;
            row.Categories = CategoriesForSingleBlock(oldBlock, false);
            if (slot.MoveGroupId is not null)
                row.Categories |= ChangeCategory.Move;
            AddSingleBlockDetails(row, oldBlock, false);
            if (oldBlock is TableBlock deletedTable)
                row.TableDiff = _tableDiff.Build(deletedTable, null, options);
            row.IsChanged = true;
            FinalizeRow(row, oldDocument, newDocument);
            return row;
        }

        var categories = ChangeCategory.None;
        var details = new List<ChangeDetail>();

        if (oldBlock.Kind != newBlock.Kind)
        {
            categories |= ChangeCategory.Structure;
            details.Add(new ChangeDetail
            {
                Category = ChangeCategory.Structure,
                Label = "内容类型变化",
                OldValue = oldBlock.Kind.ToString(),
                NewValue = newBlock.Kind.ToString()
            });
            if (oldBlock is TableBlock || newBlock is TableBlock)
            {
                categories |= ChangeCategory.Table;
                row.TableDiff = _tableDiff.Build(oldBlock as TableBlock, newBlock as TableBlock, options);
            }
        }
        else if (oldBlock is ParagraphBlock oldParagraph && newBlock is ParagraphBlock newParagraph)
        {
            var inline = _textDiff.BuildParagraphDiff(oldParagraph, newParagraph, options);
            row.InlineDiff = inline;
            if (inline is not null)
            {
                var hasTextChange = HasTextChange(inline);
                var hasObjectChange = HasObjectChange(inline);
                if (hasTextChange)
                    categories |= ChangeCategory.Text;
                if (inline.FormattingChanged)
                    categories |= ChangeCategory.Formatting;
                categories |= CategoriesForObjectTokens(inline, details);
                if (!hasTextChange && !hasObjectChange && inline.FormattingChanged)
                    categories |= ChangeCategory.Formatting;
                if (!hasTextChange && !hasObjectChange && !inline.FormattingChanged)
                    row.InlineDiff = null;
            }

            if (!options.IgnoreFormatting
                && !string.Equals(oldParagraph.ParagraphFormatSignature, newParagraph.ParagraphFormatSignature, StringComparison.Ordinal))
            {
                categories |= ChangeCategory.Formatting;
                details.Add(new ChangeDetail
                {
                    Category = ChangeCategory.Formatting,
                    Label = "段落格式变化",
                    OldValue = "旧版段落格式",
                    NewValue = "新版段落格式"
                });
            }

            if (oldParagraph.OutlineLevel != newParagraph.OutlineLevel
                || oldParagraph.Category != newParagraph.Category)
            {
                categories |= ChangeCategory.Structure | ChangeCategory.Heading;
                details.Add(new ChangeDetail
                {
                    Category = ChangeCategory.Heading,
                    Label = "标题/段落层级变化",
                    OldValue = DescribeCategory(oldParagraph),
                    NewValue = DescribeCategory(newParagraph)
                });
            }

            if (oldParagraph.Category == ParagraphCategory.Caption && newParagraph.Category == ParagraphCategory.Caption
                && !string.Equals(oldParagraph.CaptionLabel, newParagraph.CaptionLabel, StringComparison.Ordinal))
            {
                categories |= ChangeCategory.Caption;
            }

            if (oldParagraph.Category == ParagraphCategory.Reference || newParagraph.Category == ParagraphCategory.Reference)
            {
                if (!string.Equals(oldParagraph.DisplayText, newParagraph.DisplayText, StringComparison.Ordinal))
                    categories |= ChangeCategory.Reference;
            }

            if (options.CompareFields)
            {
                var fieldDetails = CompareFields(oldParagraph, newParagraph);
                if (fieldDetails.Count > 0)
                {
                    categories |= ChangeCategory.Field;
                    details.AddRange(fieldDetails);
                }
            }

            if (options.CompareFootnotes)
            {
                var noteDetails = CompareFootnotes(oldParagraph, newParagraph);
                if (noteDetails.Count > 0)
                {
                    categories |= ChangeCategory.Footnote;
                    details.AddRange(noteDetails);
                }
            }

            var imageDetails = CompareImages(oldParagraph, newParagraph);
            if (imageDetails.Count > 0)
            {
                categories |= ChangeCategory.Figure;
                details.AddRange(imageDetails);
            }

            if (!options.IgnorePageBreaks
                && (oldParagraph.PageBreakCount != newParagraph.PageBreakCount
                    || oldParagraph.HasSectionBreak != newParagraph.HasSectionBreak))
            {
                categories |= ChangeCategory.PageBreak;
                details.Add(new ChangeDetail
                {
                    Category = ChangeCategory.PageBreak,
                    Label = "分页/分节变化",
                    OldValue = $"{oldParagraph.PageBreakCount} 个分页符",
                    NewValue = $"{newParagraph.PageBreakCount} 个分页符"
                });
            }

            if (!string.IsNullOrEmpty(oldParagraph.NumberingSignature)
                && !string.Equals(oldParagraph.NumberingSignature, newParagraph.NumberingSignature, StringComparison.Ordinal))
            {
                categories |= ChangeCategory.Formatting | ChangeCategory.Structure;
            }

        }
        else if (oldBlock is TableBlock oldTable2 && newBlock is TableBlock newTable2)
        {
            row.TableDiff = _tableDiff.Build(oldTable2, newTable2, options);
            var changed = row.TableDiff.Rows.Any(r => r.ChangeType != DiffChangeType.Unchanged);
            if (changed || row.TableDiff.StructureChanged)
            {
                categories |= ChangeCategory.Table;
                details.Add(new ChangeDetail
                {
                    Category = ChangeCategory.Table,
                    Label = "表格变化",
                    OldValue = $"{oldTable2.Rows.Count} 行 × {oldTable2.ColumnCount} 列",
                    NewValue = $"{newTable2.Rows.Count} 行 × {newTable2.ColumnCount} 列"
                });
            }
            if (row.TableDiff.StructureChanged)
                categories |= ChangeCategory.Structure;
            if (row.TableDiff.Rows.SelectMany(r => r.Cells).Any(c => c.Note?.Contains("嵌入对象", StringComparison.Ordinal) == true))
            {
                categories |= ChangeCategory.Figure;
                details.Add(new ChangeDetail
                {
                    Category = ChangeCategory.Figure,
                    Label = "表格内图片/对象变化",
                    OldValue = "旧版单元格对象",
                    NewValue = "新版单元格对象"
                });
            }
        }

        if (categories != ChangeCategory.None)
        {
            var newCategory = newBlock.Category;
            var oldCategory = oldBlock.Category;
            if (newCategory is ParagraphCategory.Heading or ParagraphCategory.Title
                || oldCategory is ParagraphCategory.Heading or ParagraphCategory.Title)
                categories |= ChangeCategory.Heading;
            if (newCategory is ParagraphCategory.Abstract or ParagraphCategory.AbstractHeading
                || oldCategory is ParagraphCategory.Abstract or ParagraphCategory.AbstractHeading)
                categories |= ChangeCategory.Abstract;
            if (newCategory == ParagraphCategory.Caption || oldCategory == ParagraphCategory.Caption)
                categories |= ChangeCategory.Caption;
            if (newCategory == ParagraphCategory.Reference || oldCategory == ParagraphCategory.Reference)
                categories |= ChangeCategory.Reference;
        }

        if (categories == ChangeCategory.None)
        {
            var same = BlocksEquivalent(oldBlock, newBlock, options);
            if (!same)
                categories |= ChangeCategory.Text;
        }

        if (categories != ChangeCategory.None)
        {
            row.Categories = categories;
            row.Details = details;
            row.IsChanged = true;
            row.ChangeType = slot.MoveGroupId is null
                ? DiffChangeType.Modified
                : DiffChangeType.Moved;
            if (slot.MoveGroupId is not null)
                row.Categories |= ChangeCategory.Move;
        }
        else
        {
            row.ChangeType = DiffChangeType.Unchanged;
            row.IsChanged = false;
        }

        FinalizeRow(row, oldDocument, newDocument);
        return row;
    }

    private static bool HasTextChange(InlineDiff inline)
        => inline.OldTokens.Any(t => t.Kind == DiffTokenKind.Deleted)
           || inline.NewTokens.Any(t => t.Kind == DiffTokenKind.Inserted);

    private static bool HasObjectChange(InlineDiff inline)
        => inline.OldTokens.Any(t => t.Kind == DiffTokenKind.ObjectChanged)
           || inline.NewTokens.Any(t => t.Kind == DiffTokenKind.ObjectChanged);

    private static ChangeCategory CategoriesForObjectTokens(InlineDiff inline, List<ChangeDetail> details)
    {
        var categories = ChangeCategory.None;
        var tokens = inline.OldTokens.Concat(inline.NewTokens)
            .Where(t => t.IsObject && t.ObjectKind is not null
                        && t.Kind is DiffTokenKind.Deleted or DiffTokenKind.Inserted or DiffTokenKind.ObjectChanged)
            .GroupBy(t => t.ObjectKind!.Value);
        foreach (var group in tokens)
        {
            var category = CategoryForObject(group.Key);
            categories |= category;
            if (group.Key == InlineObjectKind.Image)
                continue;
            details.Add(new ChangeDetail
            {
                Category = category,
                Label = ObjectKindLabel(group.Key),
                OldValue = "旧版对象",
                NewValue = "新版对象"
            });
        }
        return categories;
    }

    private static ChangeCategory CategoriesForSingleBlock(DocumentBlock block, bool added)
    {
        var categories = block is TableBlock ? ChangeCategory.Table : ChangeCategory.Text;
        categories |= block.Category switch
        {
            ParagraphCategory.Heading or ParagraphCategory.Title => ChangeCategory.Heading,
            ParagraphCategory.Abstract or ParagraphCategory.AbstractHeading => ChangeCategory.Abstract,
            ParagraphCategory.Caption => ChangeCategory.Caption,
            ParagraphCategory.Reference => ChangeCategory.Reference,
            _ => ChangeCategory.None
        };
        if (block.PageBreakCount > 0)
            categories |= ChangeCategory.PageBreak;
        if (block is ParagraphBlock paragraph)
        {
            foreach (var obj in paragraph.Objects)
                categories |= CategoryForObject(obj.Kind);
            if (paragraph.Fields.Count > 0)
                categories |= ChangeCategory.Field;
            if (paragraph.Footnotes.Count > 0)
                categories |= ChangeCategory.Footnote;
        }
        if (block is TableBlock table)
        {
            foreach (var obj in table.Rows.SelectMany(r => r.Cells).SelectMany(c => c.Objects))
                categories |= CategoryForObject(obj.Kind);
        }
        return categories;
    }

    private static ChangeCategory CategoryForObject(InlineObjectKind kind) => kind switch
    {
        InlineObjectKind.Image or InlineObjectKind.Chart or InlineObjectKind.TextBox
            or InlineObjectKind.EmbeddedObject or InlineObjectKind.Shape => ChangeCategory.Figure,
        InlineObjectKind.Equation => ChangeCategory.Equation,
        InlineObjectKind.Footnote or InlineObjectKind.Endnote => ChangeCategory.Footnote,
        _ => ChangeCategory.None
    };

    private static string ObjectKindLabel(InlineObjectKind kind) => kind switch
    {
        InlineObjectKind.Image => "图片内容变化",
        InlineObjectKind.Chart => "图表对象变化",
        InlineObjectKind.TextBox => "文本框内容变化",
        InlineObjectKind.EmbeddedObject => "嵌入对象变化",
        InlineObjectKind.Shape => "图形对象变化",
        InlineObjectKind.Equation => "公式内容变化",
        InlineObjectKind.Footnote => "脚注内容变化",
        InlineObjectKind.Endnote => "尾注内容变化",
        _ => "对象变化"
    };

    private static void AddSingleBlockDetails(DiffRow row, DocumentBlock block, bool added)
    {
        if (block is not ParagraphBlock paragraph)
            return;
        var images = paragraph.Objects.Where(obj => obj.Kind == InlineObjectKind.Image).ToList();
        if (images.Count > 0)
        {
            row.Details.Add(new ChangeDetail
            {
                Category = ChangeCategory.Figure,
                Label = added ? "新增图片" : "删除图片",
                NewValue = added ? DescribeImages(images) : null,
                OldValue = added ? null : DescribeImages(images)
            });
        }
        if (paragraph.Fields.Count > 0)
        {
            row.Details.Add(new ChangeDetail
            {
                Category = ChangeCategory.Field,
                Label = added ? "新增域" : "删除域",
                NewValue = $"{paragraph.Fields.Count} 个域",
                OldValue = added ? null : $"{paragraph.Fields.Count} 个域"
            });
        }
        if (paragraph.Footnotes.Count > 0)
        {
            row.Details.Add(new ChangeDetail
            {
                Category = ChangeCategory.Footnote,
                Label = added ? "新增脚注引用" : "删除脚注引用",
                NewValue = string.Join(" ", paragraph.Footnotes.Select(n => $"[{n.Number}]")),
                OldValue = added ? null : string.Join(" ", paragraph.Footnotes.Select(n => $"[{n.Number}]"))
            });
        }
    }

    private static List<ChangeDetail> CompareImages(ParagraphBlock oldParagraph, ParagraphBlock newParagraph)
    {
        var oldImages = oldParagraph.Objects.Where(obj => obj.Kind == InlineObjectKind.Image).ToList();
        var newImages = newParagraph.Objects.Where(obj => obj.Kind == InlineObjectKind.Image).ToList();
        if (oldImages.Count == 0 && newImages.Count == 0)
            return [];

        var details = new List<ChangeDetail>();
        var count = Math.Max(oldImages.Count, newImages.Count);
        for (var i = 0; i < count; i++)
        {
            var oldImage = i < oldImages.Count ? oldImages[i] : null;
            var newImage = i < newImages.Count ? newImages[i] : null;
            if (oldImage is null)
            {
                details.Add(new ChangeDetail
                {
                    Category = ChangeCategory.Figure,
                    Label = "新增图片",
                    NewValue = DescribeImage(newImage!)
                });
                continue;
            }
            if (newImage is null)
            {
                details.Add(new ChangeDetail
                {
                    Category = ChangeCategory.Figure,
                    Label = "删除图片",
                    OldValue = DescribeImage(oldImage)
                });
                continue;
            }

            var contentChanged = !string.Equals(oldImage.Hash, newImage.Hash, StringComparison.Ordinal);
            var sizeChanged = !string.Equals(oldImage.SizeSignature, newImage.SizeSignature, StringComparison.Ordinal);
            if (contentChanged)
            {
                details.Add(new ChangeDetail
                {
                    Category = ChangeCategory.Figure,
                    Label = "图片替换",
                    OldValue = DescribeImage(oldImage),
                    NewValue = DescribeImage(newImage)
                });
            }
            else if (sizeChanged)
            {
                details.Add(new ChangeDetail
                {
                    Category = ChangeCategory.Figure,
                    Label = "图片尺寸变化",
                    OldValue = DescribeImage(oldImage),
                    NewValue = DescribeImage(newImage)
                });
            }
            else if (oldImage.IsFloating != newImage.IsFloating)
            {
                details.Add(new ChangeDetail
                {
                    Category = ChangeCategory.Figure,
                    Label = "图片版式变化",
                    OldValue = oldImage.IsFloating ? "浮动图片" : "嵌入图片",
                    NewValue = newImage.IsFloating ? "浮动图片" : "嵌入图片"
                });
            }
        }
        return details;
    }

    private static string DescribeImages(List<InlineObject> images)
        => images.Count == 1 ? DescribeImage(images[0]) : $"{images.Count} 张图片（{DescribeImage(images[0])} 等）";

    private static string DescribeImage(InlineObject image)
    {
        if (image.Images.Count == 0)
            return "无图像数据（外链或缺失）";
        var sizes = string.Join(" / ", image.Images.Select(item =>
            item.DisplayWidthPx > 0 && item.DisplayHeightPx > 0
                ? $"{item.DisplayWidthPx:0}×{item.DisplayHeightPx:0} px"
                : "原始尺寸"));
        return $"{image.Images.Count} 张，{sizes}{(image.IsFloating ? "，浮动" : "")}";
    }

    private static List<ChangeDetail> CompareFields(ParagraphBlock oldParagraph, ParagraphBlock newParagraph)
    {
        var details = new List<ChangeDetail>();
        var max = Math.Max(oldParagraph.Fields.Count, newParagraph.Fields.Count);
        for (var i = 0; i < max; i++)
        {
            var oldField = i < oldParagraph.Fields.Count ? oldParagraph.Fields[i] : null;
            var newField = i < newParagraph.Fields.Count ? newParagraph.Fields[i] : null;
            if (oldField is null)
            {
                details.Add(new ChangeDetail
                {
                    Category = ChangeCategory.Field,
                    Label = $"新增{FieldKindLabel(newField!.Kind)}",
                    NewValue = Truncate(newField.Result, 240)
                });
            }
            else if (newField is null)
            {
                details.Add(new ChangeDetail
                {
                    Category = ChangeCategory.Field,
                    Label = $"删除{FieldKindLabel(oldField.Kind)}",
                    OldValue = Truncate(oldField.Result, 240)
                });
            }
            else if (!string.Equals(oldField.Hash, newField.Hash, StringComparison.Ordinal)
                     || oldField.Kind != newField.Kind)
            {
                details.Add(new ChangeDetail
                {
                    Category = ChangeCategory.Field,
                    Label = FieldKindLabel(newField.Kind),
                    OldValue = Truncate(oldField.Result, 240),
                    NewValue = Truncate(newField.Result, 240)
                });
            }
        }
        return details;
    }

    private static List<ChangeDetail> CompareFootnotes(ParagraphBlock oldParagraph, ParagraphBlock newParagraph)
    {
        var details = new List<ChangeDetail>();
        var max = Math.Max(oldParagraph.Footnotes.Count, newParagraph.Footnotes.Count);
        for (var i = 0; i < max; i++)
        {
            var oldNote = i < oldParagraph.Footnotes.Count ? oldParagraph.Footnotes[i] : null;
            var newNote = i < newParagraph.Footnotes.Count ? newParagraph.Footnotes[i] : null;
            if (oldNote is null)
            {
                details.Add(new ChangeDetail
                {
                    Category = ChangeCategory.Footnote,
                    Label = $"新增脚注 {newNote!.Number}",
                    NewValue = Truncate(newNote.Text, 400)
                });
            }
            else if (newNote is null)
            {
                details.Add(new ChangeDetail
                {
                    Category = ChangeCategory.Footnote,
                    Label = $"删除脚注 {oldNote.Number}",
                    OldValue = Truncate(oldNote.Text, 400)
                });
            }
            else if (!string.Equals(oldNote.Hash, newNote.Hash, StringComparison.Ordinal))
            {
                details.Add(new ChangeDetail
                {
                    Category = ChangeCategory.Footnote,
                    Label = $"脚注 {newNote.Number} 内容变化",
                    OldValue = Truncate(oldNote.Text, 400),
                    NewValue = Truncate(newNote.Text, 400)
                });
            }
        }
        return details;
    }

    private static string FieldKindLabel(FieldKind kind) => kind switch
    {
        FieldKind.Citation => "文献引用字段",
        FieldKind.CrossReference => "交叉引用字段",
        FieldKind.PageReference => "页码/页引用字段",
        FieldKind.TableOfContents => "目录字段",
        FieldKind.Equation => "公式字段",
        FieldKind.Date => "日期字段",
        _ => "域"
    };

    private static bool BlocksEquivalent(DocumentBlock oldBlock, DocumentBlock newBlock, ComparisonOptions options)
    {
        var oldText = NormalizeTextForEquivalence(oldBlock.DisplayText, options);
        var newText = NormalizeTextForEquivalence(newBlock.DisplayText, options);
        if (!string.Equals(oldText, newText, StringComparison.Ordinal))
            return false;
        if (oldBlock.PageBreakCount != newBlock.PageBreakCount && !options.IgnorePageBreaks)
            return false;
        if (oldBlock is ParagraphBlock oldP && newBlock is ParagraphBlock newP)
        {
            if (oldP.Objects.Count != newP.Objects.Count)
                return false;
            for (var i = 0; i < oldP.Objects.Count; i++)
            {
                if (oldP.Objects[i].Kind != newP.Objects[i].Kind
                    || oldP.Objects[i].Hash != newP.Objects[i].Hash)
                    return false;
            }
            if (!options.IgnoreFormatting && !string.Equals(oldP.ParagraphFormatSignature, newP.ParagraphFormatSignature, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    private static string NormalizeTextForEquivalence(string text, ComparisonOptions options)
    {
        if (options.IgnoreLineBreaks)
            text = text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
        if (options.IgnoreWhitespace)
            text = TextNormalization.NormalizeWhitespace(text);
        return text;
    }

    private static void FinalizeRow(DiffRow row, DocumentModel oldDocument, DocumentModel newDocument)
    {
        var oldSignature = row.OldBlock is null ? "null" : $"{row.OldBlock.Index}:{row.OldBlock.Kind}:{row.OldBlock.AlignmentText}";
        var newSignature = row.NewBlock is null ? "null" : $"{row.NewBlock.Index}:{row.NewBlock.Kind}:{row.NewBlock.AlignmentText}";
        row.ChangeId = TextNormalization.StableHash(
            oldDocument.Sha256,
            newDocument.Sha256,
            oldSignature,
            newSignature,
            row.ChangeType.ToString(),
            row.Categories.ToString())[..20];
        row.ChangeSummary = BuildChangeSummary(row);
    }

    private static string BuildChangeSummary(DiffRow row)
    {
        if (!row.IsChanged)
            return "无变化";
        var blockLabel = row.NewBlock?.Category switch
        {
            ParagraphCategory.Title or ParagraphCategory.Heading => "标题",
            ParagraphCategory.Abstract or ParagraphCategory.AbstractHeading => "摘要",
            ParagraphCategory.Caption => "图表标题",
            ParagraphCategory.Reference => "参考文献",
            _ => row.NewBlock is TableBlock || row.OldBlock is TableBlock ? "表格" : "正文"
        };
        return row.ChangeType switch
        {
            DiffChangeType.Added => $"新增{blockLabel}",
            DiffChangeType.Deleted => $"删除{blockLabel}",
            DiffChangeType.Moved => row.IsMoveSource ? "内容移出" : "内容移入",
            _ => $"修改{blockLabel}：{row.Categories.ToDisplayNames()}"
        };
    }

    private static string DescribeCategory(ParagraphBlock paragraph)
        => $"{paragraph.Category} (级别 {paragraph.OutlineLevel})";

    private static string Truncate(string? text, int max)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        return text.Length <= max ? text : text[..max] + "…";
    }

    private static List<DocumentIssue> CombineIssues(List<DocumentIssue> oldIssues, List<DocumentIssue> newIssues)
    {
        var issues = new List<DocumentIssue>();
        var codes = oldIssues.Select(i => i.Code)
            .Concat(newIssues.Select(i => i.Code))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var code in codes)
        {
            var oldMessages = oldIssues.Where(i => string.Equals(i.Code, code, StringComparison.OrdinalIgnoreCase))
                .Select(i => i.Message).Distinct(StringComparer.Ordinal).ToList();
            var newMessages = newIssues.Where(i => string.Equals(i.Code, code, StringComparison.OrdinalIgnoreCase))
                .Select(i => i.Message).Distinct(StringComparer.Ordinal).ToList();
            if (oldMessages.Count == 0 && newMessages.Count == 0)
                continue;

            var level = oldIssues.Concat(newIssues)
                .Where(i => string.Equals(i.Code, code, StringComparison.OrdinalIgnoreCase))
                .Max(i => i.Level);
            string message;
            if (oldMessages.Count == 0)
                message = newMessages[0];
            else if (newMessages.Count == 0)
                message = oldMessages[0];
            else if (oldMessages.SequenceEqual(newMessages))
                message = oldMessages[0];
            else
                message = "旧版：" + string.Join("；", oldMessages) + "；新版：" + string.Join("；", newMessages);

            var location = oldIssues.Concat(newIssues)
                .FirstOrDefault(i => string.Equals(i.Code, code, StringComparison.OrdinalIgnoreCase)
                                     && !string.IsNullOrEmpty(i.Location))?.Location;
            issues.Add(new DocumentIssue(level, code, message, location));
        }
        return issues;
    }

    private static void AddComparisonIssues(DiffResult result)
    {
        if (string.Equals(result.OldDocument.Sha256, result.NewDocument.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            result.Issues.Add(new DocumentIssue(IssueLevel.Info, "identical_bytes",
                "两个文件的 SHA-256 完全相同。"));
        }
        else if (result.Statistics.ChangedRows == 0)
        {
            result.Issues.Add(new DocumentIssue(IssueLevel.Info, "xml_only_difference",
                "两个文件的字节内容不同，但在当前比较选项下未发现可显示的差异（可能仅底层 XML 结构或元数据不同）。"));
        }
        if (!result.Options.CompareTables)
            result.Issues.Add(new DocumentIssue(IssueLevel.Info, "tables_disabled", "本次比较已关闭表格内容差异检测。"));
        if (!result.Options.CompareFields)
            result.Issues.Add(new DocumentIssue(IssueLevel.Info, "fields_disabled", "本次比较未检测域代码内部变化，仅比较域显示结果。"));
        if (!result.Options.CompareFootnotes)
            result.Issues.Add(new DocumentIssue(IssueLevel.Info, "footnotes_disabled", "本次比较忽略脚注和尾注内容变化。"));
    }

    private static List<SectionInfo> BuildSectionList(List<DiffRow> rows)
    {
        var sections = new List<SectionInfo>();
        foreach (var group in rows
                     .Where(r => !string.IsNullOrWhiteSpace(r.SectionPath))
                     .GroupBy(r => r.SectionPath))
        {
            var first = group.First();
            var parts = group.Key.Split(" › ", StringSplitOptions.RemoveEmptyEntries);
            sections.Add(new SectionInfo
            {
                Id = TextNormalization.Sha256Hex(group.Key)[..12],
                Title = parts.Length == 0 ? group.Key : parts[^1],
                FullPath = group.Key,
                Level = Math.Max(1, parts.Length),
                StartBlockIndex = first.RowIndex,
                EndBlockIndex = group.Last().RowIndex
            });
        }
        return sections
            .OrderBy(s => s.StartBlockIndex)
            .ThenBy(s => s.Level)
            .ToList();
    }

    private static DiffStatistics BuildStatistics(DiffResult result, int moveGroups)
    {
        var rows = result.Rows;
        var stats = new DiffStatistics
        {
            TotalRows = rows.Count,
            UnchangedRows = rows.Count(r => !r.IsChanged),
            ChangedRows = rows.Count(r => r.IsChanged),
            AddedRows = rows.Count(r => r.ChangeType == DiffChangeType.Added),
            DeletedRows = rows.Count(r => r.ChangeType == DiffChangeType.Deleted),
            ModifiedRows = rows.Count(r => r.ChangeType == DiffChangeType.Modified),
            MovedRows = moveGroups,
            FormattingOnlyRows = rows.Count(r => r.IsChanged && r.Categories != ChangeCategory.None
                && (r.Categories & ~(ChangeCategory.Formatting | ChangeCategory.Structure)) == 0),
            AddedCharacters = rows.Sum(r => r.InlineDiff?.AddedCharacters ?? 0),
            RemovedCharacters = rows.Sum(r => r.InlineDiff?.RemovedCharacters ?? 0),
            TableChanges = rows.Count(r => r.IsChanged && r.Categories.HasFlag(ChangeCategory.Table)),
            FigureChanges = rows.Count(r => r.IsChanged && r.Categories.HasFlag(ChangeCategory.Figure)),
            EquationChanges = rows.Count(r => r.IsChanged && r.Categories.HasFlag(ChangeCategory.Equation)),
            ReferenceChanges = rows.Count(r => r.IsChanged && r.Categories.HasFlag(ChangeCategory.Reference)),
            FieldChanges = rows.Count(r => r.IsChanged && r.Categories.HasFlag(ChangeCategory.Field)),
            FootnoteChanges = rows.Count(r => r.IsChanged && r.Categories.HasFlag(ChangeCategory.Footnote)),
            OldWords = result.OldDocument.Statistics.Words,
            NewWords = result.NewDocument.Statistics.Words,
            OldParagraphs = result.OldDocument.Statistics.Paragraphs,
            NewParagraphs = result.NewDocument.Statistics.Paragraphs
        };
        return stats;
    }
}
