using System.Collections.ObjectModel;

namespace Erapkey.WinUI.Helpers;

/// <summary>
/// Brings an <see cref="ObservableCollection{T}"/> to a new content in place, so a list shows only what changed: rows that
/// are gone are removed, new ones inserted, and of the rows that stay only those that left their order are moved.
/// </summary>
public static class CollectionSync
{
    /// <param name="key">Identifies an item across the two lists.</param>
    /// <param name="merge">
    /// The item to keep at a place, from the current one and the wanted one with the same key: return the current one to
    /// leave its row alone.
    /// </param>
    public static void Apply<T, TKey>(ObservableCollection<T> current, IReadOnlyList<T> target, Func<T, TKey> key, Func<T, T, T> merge)
        where TKey : notnull
    {
        var targetIndex = new Dictionary<TKey, int>(target.Count);
        for (var index = 0; index < target.Count; index++)
            targetIndex[key(target[index])] = index;

        for (var index = current.Count - 1; index >= 0; index--)
        {
            if (!targetIndex.ContainsKey(key(current[index])))
                current.RemoveAt(index);
        }

        // The rows already in the new order stay where they are; the others are taken out and put back at their place.
        // Moving an edited row to the end of its group then moves that row only, not every row before it.
        var keep = LongestIncreasingRun(current.Select(item => targetIndex[key(item)]).ToArray());
        var moved = new Dictionary<TKey, T>();
        for (var index = current.Count - 1; index >= 0; index--)
        {
            if (keep[index])
                continue;
            moved[key(current[index])] = current[index];
            current.RemoveAt(index);
        }

        for (var index = 0; index < target.Count; index++)
        {
            var wanted = target[index];
            var wantedKey = key(wanted);
            if (index < current.Count && EqualityComparer<TKey>.Default.Equals(key(current[index]), wantedKey))
            {
                var merged = merge(current[index], wanted);
                if (!ReferenceEquals(merged, current[index]))
                    current[index] = merged;
            }
            else
            {
                current.Insert(index, moved.TryGetValue(wantedKey, out var old) ? merge(old, wanted) : wanted);
            }
        }
    }

    /// <summary>Marks the items of one longest strictly increasing subsequence of <paramref name="values"/>.</summary>
    private static bool[] LongestIncreasingRun(int[] values)
    {
        var tails = new List<int>();
        var previous = new int[values.Length];
        for (var index = 0; index < values.Length; index++)
        {
            int low = 0, high = tails.Count;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (values[tails[middle]] < values[index])
                    low = middle + 1;
                else
                    high = middle;
            }
            previous[index] = low > 0 ? tails[low - 1] : -1;
            if (low == tails.Count)
                tails.Add(index);
            else
                tails[low] = index;
        }

        var keep = new bool[values.Length];
        for (var index = tails.Count > 0 ? tails[^1] : -1; index >= 0; index = previous[index])
            keep[index] = true;
        return keep;
    }
}
