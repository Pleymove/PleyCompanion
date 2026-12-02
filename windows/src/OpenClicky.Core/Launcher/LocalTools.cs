namespace OpenClicky.Core.Launcher;

public sealed record LocalTool(string Id, string Name, Action Execute);

public sealed class LocalToolRegistry
{
    private readonly Dictionary<string, LocalTool> tools = new(StringComparer.Ordinal);
    public void Register(LocalTool tool) => tools.Add(tool.Id, tool);
    public IReadOnlyCollection<LocalTool> Tools => tools.Values;
    public void Execute(string id) => tools[id].Execute();
}

public static class LauncherSearch
{
    /// <summary>
    /// How well <paramref name="query"/> matches <paramref name="name"/>, from 0 (hidden) to 100 (the same text).
    /// Case and accents are ignored (« parametres » finds « Paramètres »). Best first: the same text (100), the start of
    /// the text (85), the start of a word (78, « code » → « Visual Studio Code »), the initials (75, « vsc »),
    /// anywhere (70), one letter wrong (60), the letters in order (35).
    /// </summary>
    public static int Score(string name, string query)
    {
        var text = Fold(name).ToUpperInvariant();
        var term = Fold(query).ToUpperInvariant();
        if (term.Length == 0) return 1;
        if (text == term) return 100;
        if (text.StartsWith(term, StringComparison.Ordinal)) return 85;
        var words = text.Split(WordSeparators, StringSplitOptions.RemoveEmptyEntries);
        if (words.Skip(1).Any(word => word.StartsWith(term, StringComparison.Ordinal))) return 78;
        if (term.Length >= 2 && words.Length >= 2 && !term.Contains(' ') &&
            string.Concat(words.Select(word => word[0])) == term) return 75;
        if (text.Contains(term, StringComparison.Ordinal)) return 70;
        if (term.Length >= 3 && text.Split(' ').Any(word => OneEdit(word, term))) return 60;
        var matched = 0;
        foreach (var letter in text)
            if (letter == term[matched] && ++matched == term.Length) return 35;
        return 0;
    }

    /// <summary>The best score of the name and of its search words; a word match counts a little less than the name.</summary>
    public static int ScoreAny(string name, IEnumerable<string> keywords, string query)
    {
        var best = Score(name, query);
        if (best >= 85) return best;
        foreach (var keyword in keywords)
        {
            var score = Score(keyword, query);
            if (score > 0) best = Math.Max(best, Math.Min(90, score - 5));
        }
        return best;
    }

    private static readonly char[] WordSeparators = [' ', '-', '_', '.', '/', '\\', '(', ')', '’', '\''];

    /// <summary>The text trimmed and without accents (« Paramètres » → « Parametres »); quick for plain ASCII.</summary>
    public static string Fold(string text)
    {
        var trimmed = text.Trim();
        foreach (var letter in trimmed)
            if (letter > 0x7F) return LauncherActions.Fold(trimmed);
        return trimmed;
    }

    private static bool OneEdit(string a, string b)
    {
        if (a.Length < b.Length) return OneEdit(b, a);
        if (a.Length - b.Length > 1) return false;
        var i = 0;
        while (i < b.Length && a[i] == b[i]) i++;
        if (i == b.Length) return true;
        if (a.Length != b.Length) return a.AsSpan(i + 1).SequenceEqual(b.AsSpan(i));
        return a.AsSpan(i + 1).SequenceEqual(b.AsSpan(i + 1)) ||
            (i + 1 < b.Length && a[i] == b[i + 1] && a[i + 1] == b[i] &&
             a.AsSpan(i + 2).SequenceEqual(b.AsSpan(i + 2)));
    }
}
