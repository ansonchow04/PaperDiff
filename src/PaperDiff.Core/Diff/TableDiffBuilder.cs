using PaperDiff.Core.Models;

namespace PaperDiff.Core.Diff;

public sealed class TableDiffBuilder
{
    private readonly TextDiffEngine _textDiff;

    public TableDiffBuilder(TextDiffEngine textDiff)
    {
        _textDiff = textDiff;
    }

    public TableDiff Build(TableBlock? oldTable, TableBlock? newTable, ComparisonOptions options)
    {
        var diff = new TableDiff
        {
            OldTable = oldTable,
            NewTable = newTable,
            ColumnCount = Math.Max(oldTable?.ColumnCount ?? 0, newTable?.ColumnCount ?? 0)
        };

        if (oldTable is null && newTable is null)
            return diff;

        if (oldTable is null || newTable is null)
        {
            var table = newTable ?? oldTable!;
            var changeType = oldTable is null ? DiffChangeType.Added : DiffChangeType.Deleted;
            diff.StructureChanged = true;
            foreach (var row in table.Rows)
            {
                diff.Rows.Add(new TableRowDiff
                {
                    RowIndex = diff.Rows.Count,
                    OldRowIndex = oldTable is null ? null : row.Index,
                    NewRowIndex = newTable is null ? null : row.Index,
                    ChangeType = changeType,
                    IsStructureChanged = true,
                    Cells = BuildWholeRow(row, oldTable is null, options)
                });
            }
            diff.Summary = $"{(oldTable is null ? "新增" : "删除")}表格：{table.Rows.Count} 行 × {table.ColumnCount} 列";
            return diff;
        }

        if (!options.CompareTables)
        {
            diff.Summary = "已关闭表格内容比较";
            return diff;
        }

        var rowOps = MyersDiff.Diff(
            oldTable.Rows.Select(r => TextNormalization.NormalizeForAlignment(r.Text)).ToList(),
            newTable.Rows.Select(r => TextNormalization.NormalizeForAlignment(r.Text)).ToList());
        var oldGap = new List<TableRowModel>();
        var newGap = new List<TableRowModel>();
        var alignedRows = new List<(TableRowModel? Old, TableRowModel? New, bool Exact)>();

        foreach (var op in rowOps)
        {
            if (op.Kind == DiffOperationKind.Equal)
            {
                FlushRowGap(oldGap, newGap, alignedRows);
                alignedRows.Add((oldTable.Rows[op.OldIndex], newTable.Rows[op.NewIndex], true));
            }
            else if (op.Kind == DiffOperationKind.Delete)
            {
                oldGap.Add(oldTable.Rows[op.OldIndex]);
            }
            else
            {
                newGap.Add(newTable.Rows[op.NewIndex]);
            }
        }
        FlushRowGap(oldGap, newGap, alignedRows);

        diff.StructureChanged = oldTable.Rows.Count != newTable.Rows.Count
                                || oldTable.ColumnCount != newTable.ColumnCount
                                || oldTable.HasMergedCells != newTable.HasMergedCells
                                || alignedRows.Any(r => r.Old is null || r.New is null);

        foreach (var (oldRow, newRow, _) in alignedRows)
        {
            var rowDiff = new TableRowDiff
            {
                RowIndex = diff.Rows.Count,
                OldRowIndex = oldRow?.Index,
                NewRowIndex = newRow?.Index,
                IsStructureChanged = oldRow is null || newRow is null || oldRow.Cells.Count != newRow.Cells.Count
            };

            if (oldRow is null)
            {
                rowDiff.ChangeType = DiffChangeType.Added;
                rowDiff.Cells = BuildWholeRow(newRow!, true, options);
                diff.Rows.Add(rowDiff);
                continue;
            }
            if (newRow is null)
            {
                rowDiff.ChangeType = DiffChangeType.Deleted;
                rowDiff.Cells = BuildWholeRow(oldRow, false, options);
                diff.Rows.Add(rowDiff);
                continue;
            }

            var columnCount = Math.Max(oldRow.Cells.Count, newRow.Cells.Count);
            var rowChanged = rowDiff.IsStructureChanged;
            for (var column = 0; column < columnCount; column++)
            {
                var oldCell = column < oldRow.Cells.Count ? oldRow.Cells[column] : null;
                var newCell = column < newRow.Cells.Count ? newRow.Cells[column] : null;
                var cellDiff = new TableCellDiff
                {
                    OldText = oldCell?.Text,
                    NewText = newCell?.Text,
                    IsStructureChanged = oldCell is null || newCell is null
                };

                if (oldCell is null)
                {
                    cellDiff.ChangeType = DiffChangeType.Added;
                    cellDiff.Note = "新增单元格";
                }
                else if (newCell is null)
                {
                    cellDiff.ChangeType = DiffChangeType.Deleted;
                    cellDiff.Note = "删除单元格";
                }
                else
                {
                    var inline = _textDiff.BuildTextDiff(oldCell.Text, newCell.Text, options);
                    var objectChanged = ObjectSignature(oldCell) != ObjectSignature(newCell);
                    var fieldChanged = options.CompareFields && FieldSignature(oldCell) != FieldSignature(newCell);
                    if (inline is not null || objectChanged || fieldChanged)
                    {
                        cellDiff.ChangeType = DiffChangeType.Modified;
                        cellDiff.InlineDiff = inline;
                        if (objectChanged)
                            cellDiff.Note = JoinNote(cellDiff.Note, "嵌入对象变化");
                        if (fieldChanged)
                            cellDiff.Note = JoinNote(cellDiff.Note, "域代码变化");
                    }
                    else
                    {
                        cellDiff.ChangeType = DiffChangeType.Unchanged;
                    }
                }

                if (cellDiff.ChangeType != DiffChangeType.Unchanged)
                    rowChanged = true;
                rowDiff.Cells.Add(cellDiff);
            }

            rowDiff.ChangeType = rowChanged ? DiffChangeType.Modified : DiffChangeType.Unchanged;
            diff.Rows.Add(rowDiff);
        }

        var changedRows = diff.Rows.Count(r => r.ChangeType != DiffChangeType.Unchanged);
        var changedCells = diff.Rows.Sum(r => r.Cells.Count(c => c.ChangeType != DiffChangeType.Unchanged));
        diff.Summary = changedRows == 0 && !diff.StructureChanged
            ? "表格内容未变"
            : $"表格 {newTable.Rows.Count} 行 × {newTable.ColumnCount} 列：{changedRows} 行、{changedCells} 个单元格发生变化";
        return diff;
    }

    private static void FlushRowGap(
        List<TableRowModel> oldGap,
        List<TableRowModel> newGap,
        List<(TableRowModel? Old, TableRowModel? New, bool Exact)> aligned)
    {
        var count = Math.Max(oldGap.Count, newGap.Count);
        for (var i = 0; i < count; i++)
        {
            var oldRow = i < oldGap.Count ? oldGap[i] : null;
            var newRow = i < newGap.Count ? newGap[i] : null;
            aligned.Add((oldRow, newRow, false));
        }
        oldGap.Clear();
        newGap.Clear();
    }

    private static List<TableCellDiff> BuildWholeRow(TableRowModel row, bool added, ComparisonOptions options)
    {
        return row.Cells.Select(cell => new TableCellDiff
        {
            OldText = added ? null : cell.Text,
            NewText = added ? cell.Text : null,
            ChangeType = added ? DiffChangeType.Added : DiffChangeType.Deleted,
            IsStructureChanged = true
        }).ToList();
    }

    private static string ObjectSignature(TableCellModel cell)
        => string.Join("|", cell.Objects.Select(o => $"{o.Kind}:{o.Hash}:{o.SizeSignature}"));

    private static string FieldSignature(TableCellModel cell)
        => string.Join("|", cell.Fields.Select(f => $"{f.Kind}:{f.Hash}"));

    private static string JoinNote(string? existing, string addition)
        => string.IsNullOrEmpty(existing) ? addition : existing + "；" + addition;
}
