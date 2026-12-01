using System.Text;
using PaperDiff.Core.Models;

namespace PaperDiff.Core.Diff;

internal sealed class TextToken
{
    public string RawText { get; set; } = "";
    public int Index { get; set; }
    public int Start { get; set; }
    public int Length { get; set; }
    public TextFormat Format { get; set; } = TextFormat.Default;
    public InlineObject? Object { get; set; }
    public bool IsWhitespace { get; set; }
    public bool IsObject => Object is not null;
    public string DisplayText => Object?.DisplayLabel.Trim() ?? RawText;
}

internal sealed class DiffUnit
{
    public string Key { get; init; } = "";
    public TextToken Token { get; init; } = new();
}

internal enum DiffOperationKind
{
    Equal,
    Delete,
    Insert
}

internal readonly record struct DiffOperation(DiffOperationKind Kind, int OldIndex, int NewIndex);

public sealed class TextDiffEngine
{
    public InlineDiff? BuildParagraphDiff(ParagraphBlock? oldBlock, ParagraphBlock? newBlock, ComparisonOptions options)
    {
        List<TextToken> oldTokens = oldBlock is null
            ? []
            : Tokenize(oldBlock, options);
        List<TextToken> newTokens = newBlock is null
            ? []
            : Tokenize(newBlock, options);

        var result = BuildDiff(oldTokens, newTokens, options);
        if (result is null)
            return null;

        result.OldText = oldBlock?.DisplayText ?? "";
        result.NewText = newBlock?.DisplayText ?? "";
        return result;
    }

    public InlineDiff? BuildTextDiff(string oldText, string newText, ComparisonOptions options)
    {
        var oldTokens = TokenizePlain(oldText);
        var newTokens = TokenizePlain(newText);
        var result = BuildDiff(oldTokens, newTokens, options);
        if (result is null)
            return null;
        result.OldText = oldText;
        result.NewText = newText;
        return result;
    }

    public static IReadOnlyList<DiffToken> BuildNeutralTokens(ParagraphBlock block)
    {
        var tokens = Tokenize(block, new ComparisonOptions());
        return tokens.Select(token => new DiffToken
        {
            Text = token.DisplayText,
            Kind = DiffTokenKind.Equal,
            IsObject = token.IsObject,
            ObjectKind = token.Object?.Kind,
            ObjectLabel = token.Object?.DisplayLabel,
            ObjectDetail = token.Object?.Detail,
            Images = token.Object?.Images.ToList() ?? [],
            Format = token.Format
        }).ToList();
    }

    private static InlineDiff? BuildDiff(List<TextToken> oldTokens, List<TextToken> newTokens, ComparisonOptions options)
    {
        for (var i = 0; i < oldTokens.Count; i++)
            oldTokens[i].Index = i;
        for (var i = 0; i < newTokens.Count; i++)
            newTokens[i].Index = i;

        var oldUnits = BuildUnits(oldTokens, options);
        var newUnits = BuildUnits(newTokens, options);

        var oldStatus = new DiffTokenKind[oldTokens.Count];
        var newStatus = new DiffTokenKind[newTokens.Count];
        Array.Fill(oldStatus, DiffTokenKind.Equal);
        Array.Fill(newStatus, DiffTokenKind.Equal);

        var formattingChangedOld = new bool[oldTokens.Count];
        var formattingChangedNew = new bool[newTokens.Count];
        var objectChangedOld = new bool[oldTokens.Count];
        var objectChangedNew = new bool[newTokens.Count];
        var objectSizeChangedOld = new bool[oldTokens.Count];
        var objectSizeChangedNew = new bool[newTokens.Count];

        var operations = MyersDiff.Diff(
            oldUnits.Select(u => u.Key).ToList(),
            newUnits.Select(u => u.Key).ToList());

        foreach (var operation in operations)
        {
            if (operation.Kind == DiffOperationKind.Equal)
            {
                if (operation.OldIndex < 0 || operation.NewIndex < 0)
                    continue;
                var oldToken = oldUnits[operation.OldIndex].Token;
                var newToken = newUnits[operation.NewIndex].Token;
                var oldTokenIndex = oldToken.Index;
                var newTokenIndex = newToken.Index;

                if (oldToken.IsObject && newToken.IsObject)
                {
                    var oldObject = oldToken.Object!;
                    var newObject = newToken.Object!;
                    var compareObject = ShouldCompareObject(oldObject, options);
                    var contentChanged = !string.Equals(oldObject.Hash, newObject.Hash, StringComparison.Ordinal);
                    var sizeChanged = oldObject.Kind == InlineObjectKind.Image
                                      && !string.Equals(oldObject.SizeSignature, newObject.SizeSignature, StringComparison.Ordinal);
                    if (compareObject && (contentChanged || sizeChanged))
                    {
                        oldStatus[oldTokenIndex] = DiffTokenKind.ObjectChanged;
                        newStatus[newTokenIndex] = DiffTokenKind.ObjectChanged;
                        objectChangedOld[oldTokenIndex] = true;
                        objectChangedNew[newTokenIndex] = true;
                        if (sizeChanged)
                        {
                            objectSizeChangedOld[oldTokenIndex] = true;
                            objectSizeChangedNew[newTokenIndex] = true;
                        }
                    }
                }

                if (!options.IgnoreFormatting && !oldToken.IsWhitespace && !newToken.IsWhitespace
                    && !oldToken.Format.SameAs(newToken.Format))
                {
                    formattingChangedOld[oldTokenIndex] = true;
                    formattingChangedNew[newTokenIndex] = true;
                }
            }
            else if (operation.Kind == DiffOperationKind.Delete)
            {
                if (operation.OldIndex >= 0 && operation.OldIndex < oldUnits.Count)
                {
                    var token = oldUnits[operation.OldIndex].Token;
                    oldStatus[token.Index] = DiffTokenKind.Deleted;
                }
            }
            else
            {
                if (operation.NewIndex >= 0 && operation.NewIndex < newUnits.Count)
                {
                    var token = newUnits[operation.NewIndex].Token;
                    newStatus[token.Index] = DiffTokenKind.Inserted;
                }
            }
        }

        var oldChanged = oldStatus.Any(s => s != DiffTokenKind.Equal)
                         || formattingChangedOld.Any(v => v)
                         || objectChangedOld.Any(v => v);
        var newChanged = newStatus.Any(s => s != DiffTokenKind.Equal)
                         || formattingChangedNew.Any(v => v)
                         || objectChangedNew.Any(v => v);
        if (!oldChanged && !newChanged)
            return null;

        var result = new InlineDiff
        {
            HasChanges = true,
            FormattingChanged = formattingChangedOld.Any(v => v) || formattingChangedNew.Any(v => v),
            OldTokens = BuildOutputTokens(oldTokens, oldStatus, formattingChangedOld, objectChangedOld, objectSizeChangedOld),
            NewTokens = BuildOutputTokens(newTokens, newStatus, formattingChangedNew, objectChangedNew, objectSizeChangedNew),
            AddedCharacters = newTokens.Where((t, i) => newStatus[i] == DiffTokenKind.Inserted).Sum(t => Math.Max(1, t.DisplayText.Length)),
            RemovedCharacters = oldTokens.Where((t, i) => oldStatus[i] == DiffTokenKind.Deleted).Sum(t => Math.Max(1, t.DisplayText.Length))
        };

        // Whitespace-only differences can still produce insert/delete tokens. If whitespace comparison is
        // disabled, those tokens were removed from the edit script and are marked equal.
        return result;
    }

    private static bool ShouldCompareObject(InlineObject obj, ComparisonOptions options)
    {
        return obj.Kind is not (InlineObjectKind.Footnote or InlineObjectKind.Endnote) || options.CompareFootnotes;
    }

    private static List<DiffToken> BuildOutputTokens(
        List<TextToken> tokens,
        DiffTokenKind[] status,
        bool[] formattingChanged,
        bool[] objectChanged,
        bool[] objectSizeChanged)
    {
        var output = new List<DiffToken>(tokens.Count);
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            var kind = status[i];
            if (objectChanged[i])
                kind = DiffTokenKind.ObjectChanged;
            output.Add(new DiffToken
            {
                Text = token.DisplayText,
                Kind = kind,
                IsObject = token.IsObject,
                ObjectKind = token.Object?.Kind,
                ObjectLabel = token.Object?.DisplayLabel,
                ObjectDetail = token.Object?.Detail,
                Images = token.Object?.Images.ToList() ?? [],
                ObjectSizeChanged = objectSizeChanged[i],
                Format = token.Format,
                FormatChanged = formattingChanged[i]
            });
        }
        return output;
    }

    private static List<DiffUnit> BuildUnits(List<TextToken> tokens, ComparisonOptions options)
    {
        var units = new List<DiffUnit>(tokens.Count);
        foreach (var token in tokens)
        {
            if (token.IsWhitespace && options.IgnoreWhitespace)
                continue;
            var key = token.IsWhitespace ? WhitespaceKey(token.RawText, options) : token.RawText;
            units.Add(new DiffUnit { Key = key, Token = token });
        }
        return units;
    }

    private static string WhitespaceKey(string text, ComparisonOptions options)
    {
        if (options.IgnoreLineBreaks && text.Any(c => c is '\n' or '\r'))
            return " ";
        return text;
    }

    private static List<TextToken> Tokenize(ParagraphBlock block, ComparisonOptions options)
    {
        var tokens = TokenizePlain(block.Text);
        var objects = block.Objects
            .GroupBy(o => o.TextOffset)
            .ToDictionary(g => g.Key, g => g.First());
        var formatByChar = BuildFormatMap(block);
        foreach (var token in tokens)
        {
            if (block.Text[token.Start] == '\uFFFC' && objects.TryGetValue(token.Start, out var obj))
            {
                token.Object = obj;
                token.Format = formatByChar[token.Start];
            }
            else
            {
                token.Format = formatByChar[Math.Clamp(token.Start, 0, Math.Max(0, formatByChar.Length - 1))];
            }
        }
        return SplitAtFormatBoundaries(tokens, formatByChar);
    }

    private static List<TextToken> TokenizePlain(string text)
    {
        var tokens = new List<TextToken>(Math.Max(4, text.Length / 2));
        var i = 0;
        while (i < text.Length)
        {
            var start = i;
            var ch = text[i];
            if (ch == '\uFFFC')
            {
                tokens.Add(new TextToken { RawText = "\uFFFC", Start = i, Length = 1 });
                i++;
                continue;
            }
            if (char.IsWhiteSpace(ch))
            {
                while (i < text.Length && char.IsWhiteSpace(text[i]))
                    i++;
                tokens.Add(new TextToken
                {
                    RawText = text[start..i],
                    Start = start,
                    Length = i - start,
                    IsWhitespace = true
                });
                continue;
            }
            if (IsCjk(ch))
            {
                tokens.Add(new TextToken { RawText = ch.ToString(), Start = i, Length = 1 });
                i++;
                continue;
            }
            if (IsLatinWordStart(ch))
            {
                i++;
                while (i < text.Length)
                {
                    var current = text[i];
                    if (IsLatinWordPart(current))
                    {
                        i++;
                        continue;
                    }
                    if (current is '\'' or '’' or '-' or '_' or '.'
                        && i + 1 < text.Length
                        && IsLatinWordPart(text[i + 1]))
                    {
                        i++;
                        continue;
                    }
                    break;
                }
                tokens.Add(new TextToken
                {
                    RawText = text[start..i],
                    Start = start,
                    Length = i - start
                });
                continue;
            }

            tokens.Add(new TextToken { RawText = ch.ToString(), Start = i, Length = 1 });
            i++;
        }
        return tokens;
    }

    private static List<TextToken> SplitAtFormatBoundaries(List<TextToken> tokens, TextFormat[] formatByChar)
    {
        var result = new List<TextToken>(tokens.Count);
        foreach (var token in tokens)
        {
            if (token.IsObject || token.RawText.Length <= 1)
            {
                result.Add(token);
                continue;
            }
            var tokenEnd = token.Start + token.RawText.Length;
            var segmentStart = token.Start;
            var segmentFormat = formatByChar[segmentStart];
            for (var position = token.Start + 1; position <= tokenEnd; position++)
            {
                var atEnd = position == tokenEnd;
                if (!atEnd && formatByChar[position].SameAs(segmentFormat))
                    continue;
                var segmentLength = position - segmentStart;
                if (segmentLength > 0)
                {
                    result.Add(new TextToken
                    {
                        RawText = token.RawText.Substring(segmentStart - token.Start, segmentLength),
                        Start = segmentStart,
                        Length = segmentLength,
                        IsWhitespace = token.IsWhitespace,
                        Format = segmentFormat
                    });
                }
                segmentStart = position;
                if (!atEnd)
                    segmentFormat = formatByChar[position];
            }
        }
        return result;
    }

    private static TextFormat[] BuildFormatMap(ParagraphBlock block)
    {
        var map = new TextFormat[block.Text.Length];
        Array.Fill(map, TextFormat.Default);
        foreach (var span in block.Spans)
        {
            var end = Math.Min(map.Length, span.Start + span.Text.Length);
            for (var i = Math.Max(0, span.Start); i < end; i++)
                map[i] = span.Format;
        }
        return map;
    }

    private static bool IsCjk(char ch)
        => ch is >= '\u3400' and <= '\u9FFF'
           or >= '\uF900' and <= '\uFAFF'
           or >= '\u3040' and <= '\u30FF'
           or >= '\uAC00' and <= '\uD7AF';

    private static bool IsLatinWordStart(char ch)
        => char.IsLetterOrDigit(ch) && !IsCjk(ch) && ch is not ('\uFFFC');

    private static bool IsLatinWordPart(char ch)
        => char.IsLetterOrDigit(ch) && !IsCjk(ch);
}

internal static class MyersDiff
{
    public static List<DiffOperation> Diff(IReadOnlyList<string> oldKeys, IReadOnlyList<string> newKeys)
    {
        var n = oldKeys.Count;
        var m = newKeys.Count;
        if (n == 0 && m == 0)
            return [];
        if (n == 0)
            return Enumerable.Range(0, m).Select(i => new DiffOperation(DiffOperationKind.Insert, -1, i)).ToList();
        if (m == 0)
            return Enumerable.Range(0, n).Select(i => new DiffOperation(DiffOperationKind.Delete, i, -1)).ToList();

        // Myers trace memory grows with (N+M)^2 in the pathological all-different case.
        // Very long paragraphs fall back to a linear prefix/suffix diff instead of risking OOM.
        if (n + m > 2500)
            return CoarseDiff(oldKeys, newKeys);

        var max = n + m;
        var offset = max + 1;
        var vector = new int[2 * max + 3];
        var trace = new List<int[]>(max + 1);
        var endDistance = -1;

        for (var distance = 0; distance <= max; distance++)
        {
            trace.Add((int[])vector.Clone());
            for (var diagonal = -distance; diagonal <= distance; diagonal += 2)
            {
                var index = diagonal + offset;
                int x;
                if (diagonal == -distance
                    || (diagonal != distance && vector[index - 1] < vector[index + 1]))
                {
                    x = vector[index + 1];
                }
                else
                {
                    x = vector[index - 1] + 1;
                }
                var y = x - diagonal;
                while (x < n && y < m && string.Equals(oldKeys[x], newKeys[y], StringComparison.Ordinal))
                {
                    x++;
                    y++;
                }
                vector[index] = x;
                if (x >= n && y >= m)
                {
                    endDistance = distance;
                    break;
                }
            }
            if (endDistance >= 0)
                break;
        }

        var operations = new List<DiffOperation>(n + m);
        var currentX = n;
        var currentY = m;
        for (var distance = endDistance; distance >= 0; distance--)
        {
            var vectorAtDistance = trace[distance];
            var diagonal = currentX - currentY;
            var index = diagonal + offset;
            int previousDiagonal;
            if (diagonal == -distance
                || (diagonal != distance && vectorAtDistance[index - 1] < vectorAtDistance[index + 1]))
            {
                previousDiagonal = diagonal + 1;
            }
            else
            {
                previousDiagonal = diagonal - 1;
            }
            var previousX = vectorAtDistance[previousDiagonal + offset];
            var previousY = previousX - previousDiagonal;

            while (currentX > previousX && currentY > previousY)
            {
                operations.Add(new DiffOperation(DiffOperationKind.Equal, currentX - 1, currentY - 1));
                currentX--;
                currentY--;
            }

            if (distance == 0)
                break;
            if (currentX == previousX)
            {
                operations.Add(new DiffOperation(DiffOperationKind.Insert, -1, currentY - 1));
                currentY--;
            }
            else
            {
                operations.Add(new DiffOperation(DiffOperationKind.Delete, currentX - 1, -1));
                currentX--;
            }
        }

        operations.Reverse();
        return operations;
    }

    private static List<DiffOperation> CoarseDiff(IReadOnlyList<string> oldKeys, IReadOnlyList<string> newKeys)
    {
        var prefix = 0;
        while (prefix < oldKeys.Count && prefix < newKeys.Count
               && string.Equals(oldKeys[prefix], newKeys[prefix], StringComparison.Ordinal))
            prefix++;

        var oldEnd = oldKeys.Count - 1;
        var newEnd = newKeys.Count - 1;
        while (oldEnd >= prefix && newEnd >= prefix
               && string.Equals(oldKeys[oldEnd], newKeys[newEnd], StringComparison.Ordinal))
        {
            oldEnd--;
            newEnd--;
        }

        var operations = new List<DiffOperation>(oldKeys.Count + newKeys.Count);
        for (var i = 0; i < prefix; i++)
            operations.Add(new DiffOperation(DiffOperationKind.Equal, i, i));
        for (var i = prefix; i <= oldEnd; i++)
            operations.Add(new DiffOperation(DiffOperationKind.Delete, i, -1));
        for (var i = prefix; i <= newEnd; i++)
            operations.Add(new DiffOperation(DiffOperationKind.Insert, -1, i));
        var suffixLength = oldKeys.Count - (oldEnd + 1);
        for (var i = 0; i < suffixLength; i++)
            operations.Add(new DiffOperation(DiffOperationKind.Equal, oldEnd + 1 + i, newEnd + 1 + i));
        return operations;
    }
}
