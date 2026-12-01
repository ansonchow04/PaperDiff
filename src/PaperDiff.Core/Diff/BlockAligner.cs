using PaperDiff.Core.Models;

namespace PaperDiff.Core.Diff;

public sealed class AlignmentSlot
{
    public int SlotIndex { get; set; }
    public DocumentBlock? OldBlock { get; set; }
    public DocumentBlock? NewBlock { get; set; }
    public bool IsExactKeyMatch { get; set; }
    public int? MoveGroupId { get; set; }
    public bool IsMoveSource { get; set; }
    public int? MoveCounterpartSlotIndex { get; set; }
}

public sealed class AlignmentResult
{
    public List<AlignmentSlot> Slots { get; set; } = [];
    public int MoveGroupCount { get; set; }
}

public sealed class BlockAligner
{
    private const int MaxDpCells = 400_000;

    public AlignmentResult Align(IReadOnlyList<DocumentBlock> oldBlocks, IReadOnlyList<DocumentBlock> newBlocks, bool detectMoves)
    {
        var oldKeys = oldBlocks.Select(KeyOf).ToList();
        var newKeys = newBlocks.Select(KeyOf).ToList();
        var operations = MyersDiff.Diff(oldKeys, newKeys);

        var slots = new List<AlignmentSlot>();
        var pendingOld = new List<DocumentBlock>();
        var pendingNew = new List<DocumentBlock>();

        foreach (var operation in operations)
        {
            switch (operation.Kind)
            {
                case DiffOperationKind.Equal:
                    var oldBlock = oldBlocks[operation.OldIndex];
                    var newBlock = newBlocks[operation.NewIndex];
                    if (SectionsCompatible(oldBlock, newBlock))
                    {
                        FlushGap(pendingOld, pendingNew, slots);
                        slots.Add(new AlignmentSlot
                        {
                            OldBlock = oldBlock,
                            NewBlock = newBlock,
                            IsExactKeyMatch = true
                        });
                    }
                    else
                    {
                        // Identical text in incompatible sections is usually a moved paragraph.
                        // Do not let a text-only anchor cross a section boundary.
                        pendingOld.Add(oldBlock);
                        pendingNew.Add(newBlock);
                    }
                    break;
                case DiffOperationKind.Delete:
                    pendingOld.Add(oldBlocks[operation.OldIndex]);
                    break;
                case DiffOperationKind.Insert:
                    pendingNew.Add(newBlocks[operation.NewIndex]);
                    break;
            }
        }
        FlushGap(pendingOld, pendingNew, slots);

        for (var i = 0; i < slots.Count; i++)
            slots[i].SlotIndex = i;

        var moveCount = 0;
        if (detectMoves)
            moveCount = DetectMoves(slots);

        return new AlignmentResult { Slots = slots, MoveGroupCount = moveCount };
    }

    private static string KeyOf(DocumentBlock block)
    {
        var prefix = block is TableBlock ? "T:" : "P:";
        var text = block.AlignmentText;
        if (block is ParagraphBlock paragraph
            && paragraph.Objects.Count > 0
            && string.IsNullOrWhiteSpace(paragraph.Text.Replace("\uFFFC", "")))
        {
            var objects = string.Join("|", paragraph.Objects.Select(obj => obj.ComparisonSignature));
            return $"{prefix}{text}||{objects}";
        }
        return prefix + (string.IsNullOrWhiteSpace(text) ? "\u0000EMPTY" : text);
    }

    private static void FlushGap(List<DocumentBlock> oldGap, List<DocumentBlock> newGap, List<AlignmentSlot> slots)
    {
        if (oldGap.Count == 0 && newGap.Count == 0)
            return;

        if (oldGap.Count == 0)
        {
            foreach (var block in newGap)
                slots.Add(new AlignmentSlot { NewBlock = block });
            newGap.Clear();
            return;
        }
        if (newGap.Count == 0)
        {
            foreach (var block in oldGap)
                slots.Add(new AlignmentSlot { OldBlock = block });
            oldGap.Clear();
            return;
        }

        var aligned = oldGap.Count * newGap.Count <= MaxDpCells
            ? AlignGapWithDp(oldGap, newGap)
            : AlignGapByPosition(oldGap, newGap);
        slots.AddRange(aligned);
        oldGap.Clear();
        newGap.Clear();
    }

    private static List<AlignmentSlot> AlignGapWithDp(List<DocumentBlock> oldGap, List<DocumentBlock> newGap)
    {
        var n = oldGap.Count;
        var m = newGap.Count;
        var costs = new double[n + 1, m + 1];
        var choice = new byte[n + 1, m + 1];
        for (var i = 1; i <= n; i++)
        {
            costs[i, 0] = i;
            choice[i, 0] = 1;
        }
        for (var j = 1; j <= m; j++)
        {
            costs[0, j] = j;
            choice[0, j] = 2;
        }

        for (var i = 1; i <= n; i++)
        {
            for (var j = 1; j <= m; j++)
            {
                var deleteCost = costs[i - 1, j] + 1.0;
                var insertCost = costs[i, j - 1] + 1.0;
                var best = deleteCost;
                var move = (byte)1;
                if (insertCost < best)
                {
                    best = insertCost;
                    move = 2;
                }

                var similarity = Similarity(oldGap[i - 1], newGap[j - 1]);
                var pairAllowed = similarity >= 0.28
                                  || (n == 1 && m == 1)
                                  || (similarity >= 0.14 && Math.Abs(n - m) <= 1 && n <= 3 && m <= 3);
                if (pairAllowed)
                {
                    var pairCost = costs[i - 1, j - 1] + 0.18 + (1.0 - similarity) * 1.15;
                    if (pairCost < best)
                    {
                        best = pairCost;
                        move = 3;
                    }
                }
                costs[i, j] = best;
                choice[i, j] = move;
            }
        }

        var reversed = new List<AlignmentSlot>();
        var x = n;
        var y = m;
        while (x > 0 || y > 0)
        {
            if (x > 0 && y > 0 && choice[x, y] == 3)
            {
                reversed.Add(new AlignmentSlot
                {
                    OldBlock = oldGap[x - 1],
                    NewBlock = newGap[y - 1],
                    IsExactKeyMatch = false
                });
                x--;
                y--;
            }
            else if (x > 0 && (y == 0 || choice[x, y] == 1))
            {
                reversed.Add(new AlignmentSlot { OldBlock = oldGap[x - 1] });
                x--;
            }
            else
            {
                reversed.Add(new AlignmentSlot { NewBlock = newGap[y - 1] });
                y--;
            }
        }
        reversed.Reverse();
        return reversed;
    }

    private static List<AlignmentSlot> AlignGapByPosition(List<DocumentBlock> oldGap, List<DocumentBlock> newGap)
    {
        var result = new List<AlignmentSlot>();
        var count = Math.Min(oldGap.Count, newGap.Count);
        for (var i = 0; i < count; i++)
        {
            var sim = Similarity(oldGap[i], newGap[i]);
            if (sim >= 0.25 || oldGap.Count == newGap.Count)
            {
                result.Add(new AlignmentSlot { OldBlock = oldGap[i], NewBlock = newGap[i] });
            }
            else
            {
                result.Add(new AlignmentSlot { OldBlock = oldGap[i] });
                result.Add(new AlignmentSlot { NewBlock = newGap[i] });
            }
        }
        for (var i = count; i < oldGap.Count; i++)
            result.Add(new AlignmentSlot { OldBlock = oldGap[i] });
        for (var i = count; i < newGap.Count; i++)
            result.Add(new AlignmentSlot { NewBlock = newGap[i] });
        return result;
    }

    private static double Similarity(DocumentBlock oldBlock, DocumentBlock newBlock)
    {
        var score = TextSimilarity(oldBlock, newBlock);
        var oldKind = oldBlock is TableBlock ? 2 : oldBlock.OutlineLevel > 0 ? 1 : 0;
        var newKind = newBlock is TableBlock ? 2 : newBlock.OutlineLevel > 0 ? 1 : 0;
        if (oldKind != newKind)
            score *= oldKind == 2 || newKind == 2 ? 0.25 : 0.70;

        // Body paragraphs are allowed to move with their section. Pairing body text across a
        // different section is a common source of false "modified" rows after a section move.
        if (oldKind == 0 && newKind == 0)
        {
            var sectionSimilarity = SectionPathSimilarity(oldBlock.SectionPath, newBlock.SectionPath);
            if (sectionSimilarity < 0.42)
                score *= 0.10;
        }
        return Math.Clamp(score, 0, 1);
    }

    private static double TextSimilarity(DocumentBlock oldBlock, DocumentBlock newBlock)
    {
        var a = TextNormalization.CanonicalText(oldBlock.AlignmentText);
        var b = TextNormalization.CanonicalText(newBlock.AlignmentText);
        if (a.Length == 0 && b.Length == 0)
            return 1.0;
        if (a.Length == 0 || b.Length == 0)
            return 0.0;
        if (string.Equals(a, b, StringComparison.Ordinal))
            return 1.0;

        var bigram = BigramDice(a, b);
        var lengthRatio = (double)Math.Min(a.Length, b.Length) / Math.Max(a.Length, b.Length);
        var prefix = CommonPrefixRatio(a, b);
        return Math.Clamp(0.60 * bigram + 0.25 * lengthRatio + 0.15 * prefix, 0, 1);
    }

    private static bool SectionsCompatible(DocumentBlock oldBlock, DocumentBlock newBlock)
    {
        if (oldBlock.OutlineLevel > 0 || newBlock.OutlineLevel > 0)
            return true; // Headings are structural anchors; their own text determines alignment.
        var oldPath = oldBlock.SectionPath;
        var newPath = newBlock.SectionPath;
        if (string.IsNullOrWhiteSpace(oldPath) && string.IsNullOrWhiteSpace(newPath))
            return true;
        if (string.Equals(oldPath, newPath, StringComparison.Ordinal))
            return true;
        return SectionPathSimilarity(oldPath, newPath) >= 0.42;
    }

    private static double SectionPathSimilarity(string? oldPath, string? newPath)
    {
        if (string.IsNullOrWhiteSpace(oldPath) && string.IsNullOrWhiteSpace(newPath))
            return 1.0;
        if (string.IsNullOrWhiteSpace(oldPath) || string.IsNullOrWhiteSpace(newPath))
            return 0.0;
        var a = TextNormalization.CanonicalText(oldPath);
        var b = TextNormalization.CanonicalText(newPath);
        if (string.Equals(a, b, StringComparison.Ordinal))
            return 1.0;
        return Math.Clamp(0.75 * BigramDice(a, b) + 0.25 * CommonPrefixRatio(a, b), 0, 1);
    }

    private static double BigramDice(string a, string b)
    {
        if (a.Length < 2 || b.Length < 2)
        {
            var setA = a.ToHashSet();
            var setB = b.ToHashSet();
            var intersection = setA.Intersect(setB).Count();
            return (2.0 * intersection) / Math.Max(1, setA.Count + setB.Count);
        }
        var gramsA = new HashSet<string>(a.Length - 1);
        var gramsB = new HashSet<string>(b.Length - 1);
        for (var i = 0; i < a.Length - 1; i++)
            gramsA.Add(a.Substring(i, 2));
        for (var i = 0; i < b.Length - 1; i++)
            gramsB.Add(b.Substring(i, 2));
        var common = 0;
        foreach (var gram in gramsA)
        {
            if (gramsB.Contains(gram))
                common++;
        }
        return (2.0 * common) / Math.Max(1, gramsA.Count + gramsB.Count);
    }

    private static double CommonPrefixRatio(string a, string b)
    {
        var length = Math.Min(a.Length, b.Length);
        var common = 0;
        while (common < length && a[common] == b[common])
            common++;
        return length == 0 ? 0 : (double)common / length;
    }

    private static int DetectMoves(List<AlignmentSlot> slots)
    {
        var oldOnly = slots.Where(s => s.OldBlock is not null && s.NewBlock is null).ToList();
        var newOnly = slots.Where(s => s.NewBlock is not null && s.OldBlock is null).ToList();
        if (oldOnly.Count == 0 || newOnly.Count == 0)
            return 0;
        if ((long)oldOnly.Count * newOnly.Count > 250_000)
            return DetectExactMoves(oldOnly, newOnly);

        var candidates = new List<(AlignmentSlot Old, AlignmentSlot New, double Score)>();
        foreach (var oldSlot in oldOnly)
        {
            var oldText = TextNormalization.CanonicalText(oldSlot.OldBlock!.AlignmentText);
            if (oldText.Length < 12)
                continue;
            foreach (var newSlot in newOnly)
            {
                var newText = TextNormalization.CanonicalText(newSlot.NewBlock!.AlignmentText);
                if (newText.Length < 12)
                    continue;
                var similarity = TextSimilarity(oldSlot.OldBlock, newSlot.NewBlock);
                if (similarity < 0.88)
                    continue;
                candidates.Add((oldSlot, newSlot, similarity));
            }
        }

        var usedOld = new HashSet<int>();
        var usedNew = new HashSet<int>();
        var group = 0;
        foreach (var candidate in candidates.OrderByDescending(c => c.Score).ThenBy(c => c.Old.SlotIndex))
        {
            if (usedOld.Contains(candidate.Old.SlotIndex) || usedNew.Contains(candidate.New.SlotIndex))
                continue;
            group++;
            usedOld.Add(candidate.Old.SlotIndex);
            usedNew.Add(candidate.New.SlotIndex);
            candidate.Old.MoveGroupId = group;
            candidate.Old.IsMoveSource = true;
            candidate.New.MoveGroupId = group;
            candidate.Old.MoveCounterpartSlotIndex = candidate.New.SlotIndex;
            candidate.New.MoveCounterpartSlotIndex = candidate.Old.SlotIndex;
        }
        return group;
    }

    private static int DetectExactMoves(List<AlignmentSlot> oldOnly, List<AlignmentSlot> newOnly)
    {
        var buckets = new Dictionary<string, Queue<AlignmentSlot>>(StringComparer.Ordinal);
        foreach (var slot in newOnly)
        {
            var key = TextNormalization.CanonicalText(slot.NewBlock?.AlignmentText ?? "");
            if (key.Length < 12)
                continue;
            if (!buckets.TryGetValue(key, out var queue))
            {
                queue = new Queue<AlignmentSlot>();
                buckets[key] = queue;
            }
            queue.Enqueue(slot);
        }

        var group = 0;
        foreach (var oldSlot in oldOnly)
        {
            var key = TextNormalization.CanonicalText(oldSlot.OldBlock?.AlignmentText ?? "");
            if (key.Length < 12 || !buckets.TryGetValue(key, out var queue) || queue.Count == 0)
                continue;
            var newSlot = queue.Dequeue();
            group++;
            oldSlot.MoveGroupId = group;
            oldSlot.IsMoveSource = true;
            newSlot.MoveGroupId = group;
            oldSlot.MoveCounterpartSlotIndex = newSlot.SlotIndex;
            newSlot.MoveCounterpartSlotIndex = oldSlot.SlotIndex;
        }
        return group;
    }
}
