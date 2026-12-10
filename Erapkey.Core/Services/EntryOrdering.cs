using Erapkey.Core.Settings;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Erapkey.Core.Services
{
    /// <summary>
    /// Order and headers of the entries list: by name under the first letter (<c>#</c> for other names),
    /// or by date under the month.
    /// </summary>
    public static class EntryOrdering
    {
        /// <summary>The header letter of a name: its first letter in upper case, or <c>#</c>.</summary>
        public static string GetInitial(string name)
        {
            name = name?.TrimStart();
            return !string.IsNullOrEmpty(name) && char.IsLetter(name, 0)
                ? StringInfo.GetNextTextElement(name).ToUpperInvariant().Normalize()
                : "#";
        }

        /// <summary>
        /// Sorts by <paramref name="sort"/>: the initial (by the current culture, then by code), then the full name;
        /// or the creation or modification time.
        /// </summary>
        public static List<T> Sort<T>(IEnumerable<T> items, SortType sort, OrderType order,
            Func<T, string> name, Func<T, DateTime> created, Func<T, DateTime> modified)
        {
            var sorted = sort switch
            {
                SortType.Created => items.OrderBy(created),
                SortType.Modified => items.OrderBy(modified),
                _ => items.OrderBy(item => GetInitial(name(item)), StringComparer.CurrentCulture)
                    .ThenBy(item => GetInitial(name(item)), StringComparer.Ordinal)
                    .ThenBy(name, StringComparer.CurrentCulture)
            };

            var result = sorted.ToList();
            if (order == OrderType.Descending)
                result.Reverse();

            return result;
        }

        /// <summary>
        /// The header an entry goes under: its initial (a string) when sorted by name, otherwise the first day of the
        /// month of the date (a <see cref="DateTime"/>), or null when the entry has no such date.
        /// </summary>
        public static object GetGroupKey(SortType sort, string name, DateTime created, DateTime modified)
        {
            if (sort is not (SortType.Created or SortType.Modified))
                return GetInitial(name);

            var date = sort == SortType.Created ? created : modified;
            return date == default ? null : new DateTime(date.Year, date.Month, 1);
        }
    }
}
