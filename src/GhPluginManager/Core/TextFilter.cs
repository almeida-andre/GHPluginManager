using System;
using System.Linq;

namespace Grid.GhPluginManager.Core
{
    public static class TextFilter
    {
        /// <summary>Every typed word must appear in one of the fields, ignoring case. An empty query matches everything.</summary>
        public static bool Matches(string query, params string[] fields) =>
            (query ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .All(w => fields.Any(f => f != null && f.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0));
    }
}
