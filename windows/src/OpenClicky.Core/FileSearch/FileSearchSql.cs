// The Windows Search query for a FileSearchQuery. Windows Search is the indexer already running on Windows 11: it
// answers in tens of milliseconds without PleyCompanion indexing anything itself. Its SQL dialect is documented at
// https://learn.microsoft.com/windows/win32/search/-search-sql-windowssearch-entry.
//
// Everything the person typed goes through Literal and LikePattern: quotes are doubled and the LIKE wildcards
// (% _ [) are escaped, so a file name like "50%_[final]" is searched as written and can never change the query.

using System.Text;

namespace OpenClicky.Core.FileSearch;

/// <summary>One file or folder found by the index or the folder scan.</summary>
/// <param name="TypeText">The kind as Windows names it ("Document PDF"), or "" when unknown.</param>
/// <param name="Attributes">The Win32 file attributes (hidden 0x2, system 0x4, directory 0x10), 0 when unknown.</param>
public sealed record FileHit(string Path, string TypeText, long? Size, DateTimeOffset? Modified, uint Attributes)
{
    public const uint Hidden = 0x2;
    public const uint System = 0x4;
    public const uint Directory = 0x10;

    public string Name => FileSearchText.FileName(Path) is { Length: > 0 } name ? name : Path;

    public bool IsFolder => (Attributes & Directory) != 0;

    public bool IsHiddenOrSystem => (Attributes & (Hidden | System)) != 0;
}

public static class FileSearchSql
{
    /// <summary>Rows asked from the index before PleyCompanion ranks them: enough to find the best names among recent files.</summary>
    public const int DefaultFetch = 60;

    /// <summary>The columns, in the order <see cref="Columns"/> lists them.</summary>
    public static readonly IReadOnlyList<string> Columns =
        ["System.ItemPathDisplay", "System.ItemTypeText", "System.Size", "System.DateModified", "System.FileAttributes"];

    public static string Build(FileSearchQuery query, FileExclusions exclusions, int fetch = DefaultFetch)
    {
        var sql = new StringBuilder();
        sql.Append("SELECT TOP ").Append(Math.Clamp(fetch, 1, 500)).Append(' ')
            .Append(string.Join(", ", Columns))
            .Append(" FROM SYSTEMINDEX WHERE System.ItemUrl LIKE 'file:%'");
        foreach (var term in query.Terms)
            sql.Append(" AND System.FileName LIKE '%").Append(LikePattern(term)).Append("%'");
        if (query.Extensions.Count > 0)
            sql.Append(" AND (").Append(string.Join(" OR ", query.Extensions.Select(e => $"System.FileExtension = {Literal(e)}"))).Append(')');
        foreach (var folder in exclusions.Paths)
        {
            var prefix = folder.EndsWith('\\') ? folder : folder + "\\";
            sql.Append(" AND NOT System.ItemPathDisplay LIKE '").Append(LikePattern(prefix)).Append("%'");
            if (!folder.EndsWith('\\')) sql.Append(" AND System.ItemPathDisplay <> ").Append(Literal(folder));
        }
        foreach (var name in exclusions.Names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
            sql.Append(" AND NOT System.ItemPathDisplay LIKE '%\\").Append(LikePattern(name)).Append("\\%'")
                .Append(" AND System.FileName <> ").Append(Literal(name));
        sql.Append(" ORDER BY System.DateModified DESC");
        return sql.ToString();
    }

    /// <summary>A quoted SQL string literal.</summary>
    public static string Literal(string text) => "'" + text.Replace("'", "''") + "'";

    /// <summary>The inside of a LIKE pattern matching <paramref name="text"/> literally (still to be quoted).</summary>
    public static string LikePattern(string text) => text
        .Replace("[", "[[]")
        .Replace("%", "[%]")
        .Replace("_", "[_]")
        .Replace("'", "''");
}
