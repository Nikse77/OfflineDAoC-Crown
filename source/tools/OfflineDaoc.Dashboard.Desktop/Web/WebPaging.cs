#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>Paging and text search of the lists the service returns.</summary>
internal static class WebPaging
{
    public const int DefaultPageSize = 200, MaximumPageSize = 1000;

    /// <summary>The page asked for, clamped to the list: a page past the end is the last page, a size past the maximum is the maximum.</summary>
    public static (IReadOnlyList<T> Items, int Total, int Page, int PageSize) Slice<T>(IReadOnlyList<T> all, int? page, int? pageSize,
        int defaultSize = DefaultPageSize, int maximumSize = MaximumPageSize)
    {
        int size = Math.Clamp(pageSize ?? defaultSize, 1, maximumSize);
        int pages = Math.Max(1, (all.Count + size - 1) / size);
        int number = Math.Clamp(page ?? 1, 1, pages);
        var items = all.Skip((number - 1) * size).Take(size).ToList();
        return (items, all.Count, number, size);
    }

    /// <summary>
    /// The rows in the order of a column the page asked for (owner 2026-11-18): the sort has to happen on the whole list, before it is cut into
    /// pages, or a column would only reorder the page on screen. An unknown or empty column leaves the default order, by name. Text compares
    /// ignoring case and with numbers by value; a tie always falls back to the name, ascending.
    /// </summary>
    public static IReadOnlyList<T> Order<T>(IEnumerable<T> rows, string? sort, bool descending, IReadOnlyDictionary<string, Func<T, IComparable>> keys,
        Func<T, string> name)
    {
        if (!string.IsNullOrEmpty(sort) && keys.TryGetValue(sort, out Func<T, IComparable>? key))
        {
            var list = rows.ToList();
            // List.Sort is not stable, so the name breaks every tie explicitly.
            list.Sort((a, b) =>
            {
                int result = Compare(key(a), key(b));
                if (descending) result = -result;
                return result != 0 ? result : string.Compare(name(a), name(b), StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }
        return rows.OrderBy(name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static int Compare(IComparable a, IComparable b) =>
        a is string x && b is string y
            ? string.Compare(x, y, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.NumericOrdering)
            : a.CompareTo(b);

    /// <summary>True when the text is empty or any of the fields contains it, ignoring case.</summary>
    public static bool Matches(string? query, params string?[] fields)
    {
        if (string.IsNullOrWhiteSpace(query))
            return true;
        string needle = query.Trim();
        return fields.Any(field => field != null && field.Contains(needle, StringComparison.OrdinalIgnoreCase));
    }
}
