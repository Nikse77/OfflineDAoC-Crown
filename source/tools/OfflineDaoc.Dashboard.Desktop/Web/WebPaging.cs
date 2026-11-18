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

    /// <summary>True when the text is empty or any of the fields contains it, ignoring case.</summary>
    public static bool Matches(string? query, params string?[] fields)
    {
        if (string.IsNullOrWhiteSpace(query))
            return true;
        string needle = query.Trim();
        return fields.Any(field => field != null && field.Contains(needle, StringComparison.OrdinalIgnoreCase));
    }
}
