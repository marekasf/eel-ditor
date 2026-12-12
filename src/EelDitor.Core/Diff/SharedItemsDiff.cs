using DiffPlex;
using DiffPlex.Chunkers;

namespace EelDitor.Core.Diff;

/// <summary>A changed place: items of the old sequence replaced by items of the new one (either count may be 0).</summary>
public readonly record struct ItemBlock(int OldStart, int OldCount, int NewStart, int NewCount);

/// <summary>
/// The differences of two sequences of items (lines, words) by the shortest edit script, with GNU diff's first step:
/// an item that occurs on one side only can pair with nothing, so it is left out before the comparison (it is
/// changed whatever the rest). The longest common part is the same; the time is not: the comparison takes time by
/// the number of differences, which made two very different files of 40 000 lines take 13 s, and now no time at all.
/// </summary>
public static class SharedItemsDiff
{
    public static List<ItemBlock> Compute(IReadOnlyList<string> oldItems, IReadOnlyList<string> newItems)
    {
        // Each distinct item gets a number; the comparison is of the numbers of the items found on both sides.
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        int Id(string item)
        {
            if (!ids.TryGetValue(item, out int id)) ids[item] = id = ids.Count;
            return id;
        }
        var oldIds = oldItems.Select(Id).ToArray();
        var newIds = newItems.Select(Id).ToArray();
        var inOld = new bool[ids.Count];
        var inNew = new bool[ids.Count];
        foreach (int id in oldIds) inOld[id] = true;
        foreach (int id in newIds) inNew[id] = true;
        var keptOld = Enumerable.Range(0, oldIds.Length).Where(i => inNew[oldIds[i]]).ToList();
        var keptNew = Enumerable.Range(0, newIds.Length).Where(i => inOld[newIds[i]]).ToList();

        // The pairs of equal items, in order, by the comparison of what is left.
        var pairs = new List<(int Old, int New)>();
        if (keptOld.Count > 0 && keptNew.Count > 0)
        {
            string a = string.Join('\n', keptOld.Select(i => oldIds[i]));
            string b = string.Join('\n', keptNew.Select(i => newIds[i]));
            var diff = new Differ().CreateDiffs(a, b, false, false, new LineChunker());
            int x = 0, y = 0;
            foreach (var d in diff.DiffBlocks)
            {
                for (; x < d.DeleteStartA; x++, y++) pairs.Add((keptOld[x], keptNew[y]));
                x = d.DeleteStartA + d.DeleteCountA;
                y = d.InsertStartB + d.InsertCountB;
            }
            for (; x < keptOld.Count; x++, y++) pairs.Add((keptOld[x], keptNew[y]));
        }

        // What lies between two pairs is a changed place.
        var blocks = new List<ItemBlock>();
        int oldNext = 0, newNext = 0;
        foreach (var (o, n) in pairs.Append((oldIds.Length, newIds.Length)))
        {
            if (o > oldNext || n > newNext) blocks.Add(new ItemBlock(oldNext, o - oldNext, newNext, n - newNext));
            oldNext = o + 1;
            newNext = n + 1;
        }
        return blocks;
    }
}
