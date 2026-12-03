namespace TutoriaApi.Infrastructure.Repositories;

/// <summary>
/// Builds the pattern for a case-insensitive "contains" search with
/// EF.Functions.ILike. On PostgreSQL, string.Contains translates to a
/// case-sensitive LIKE ("ichi" would not find "Ichigo"), so list searches use
/// ILIKE instead. Wildcards in the term are escaped so a literal % or _ is
/// searched for rather than acting as a pattern.
/// </summary>
internal static class SearchPattern
{
    public static string Contains(string search) => $"%{Escape(search.Trim())}%";

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}
