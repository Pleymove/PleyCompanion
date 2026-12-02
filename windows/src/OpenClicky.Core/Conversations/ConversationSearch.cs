// Search in the saved conversations, and a conversation written out as Markdown for Pley Notes.
// The search folds case and accents (NoteSearch.Fold), needs every word typed, and ranks a word in the first question
// above one in an answer, then the most recent first.

using System.Globalization;
using System.Text;
using OpenClicky.Core.Notes;

namespace OpenClicky.Core.Conversations;

public sealed record ConversationMatch(Conversation Conversation, int Score, string Snippet);

public static class ConversationSearch
{
    public const int SnippetLength = 110;

    /// <summary>The conversations holding every word of <paramref name="query"/>, best first. An empty query lists all, most recent first.</summary>
    public static IReadOnlyList<ConversationMatch> Find(IEnumerable<Conversation> conversations, string query, int limit = 100)
    {
        var words = Words(query);
        var results = new List<ConversationMatch>();
        foreach (var conversation in conversations)
        {
            if (words.Count == 0)
            {
                results.Add(new ConversationMatch(conversation, 1, Preview(conversation)));
                continue;
            }
            var score = Score(conversation, words, out var snippet);
            if (score > 0) results.Add(new ConversationMatch(conversation, score, snippet));
        }
        return results.OrderByDescending(match => match.Score).ThenByDescending(match => match.Conversation.UpdatedAt).Take(limit).ToList();
    }

    /// <summary>0 when a word is missing; otherwise higher for words in the title and in questions.</summary>
    public static int Score(Conversation conversation, IReadOnlyList<string> words, out string snippet)
    {
        snippet = "";
        var title = NoteSearch.Fold(conversation.Title);
        var questions = NoteSearch.Fold(string.Join("\n", conversation.Exchanges.Select(exchange => exchange.Question)));
        var answers = NoteSearch.Fold(string.Join("\n", conversation.Exchanges.Select(exchange => exchange.Answer)));
        var score = 0;
        foreach (var word in words)
        {
            if (title.Contains(word, StringComparison.Ordinal)) score += 30;
            else if (questions.Contains(word, StringComparison.Ordinal)) score += 20;
            else if (answers.Contains(word, StringComparison.Ordinal)) score += 10;
            else return 0;
        }
        snippet = Snippet(conversation, words[0]);
        return Math.Min(100, score);
    }

    /// <summary>The words of a query, folded; one-letter words are dropped.</summary>
    public static IReadOnlyList<string> Words(string? query) =>
        NoteSearch.Fold(query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.Trim('«', '»', '"', '“', '”', ',', '.', '?', '!', ';', ':'))
            .Where(word => word.Length > 1)
            .Distinct()
            .ToList();

    /// <summary>The line where the word appears, with a little around it.</summary>
    public static string Snippet(Conversation conversation, string foldedWord)
    {
        foreach (var exchange in conversation.Exchanges)
        {
            foreach (var text in new[] { exchange.Question, exchange.Answer })
            {
                var folded = NoteSearch.Fold(text);
                var index = folded.IndexOf(foldedWord, StringComparison.Ordinal);
                if (index < 0) continue;
                // Fold keeps the length, so the index is the same in the original text.
                var start = Math.Max(0, index - 30);
                var part = text.Substring(start, Math.Min(SnippetLength, text.Length - start));
                return (start > 0 ? "…" : "") + ConversationText.Shorten(part, SnippetLength);
            }
        }
        return Preview(conversation);
    }

    /// <summary>The last answer, shortened.</summary>
    public static string Preview(Conversation conversation) =>
        conversation.Exchanges.Count == 0 ? "" : ConversationText.Shorten(conversation.Exchanges[^1].Answer, SnippetLength);
}

public static class ConversationExport
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>« Conversation du 2 décembre 2026 à 07:45 ».</summary>
    public static string Title(Conversation conversation) =>
        $"Conversation du {conversation.StartedAt.ToLocalTime().ToString("d MMMM yyyy 'à' HH:mm", French)}";

    /// <summary>The conversation as Markdown: each question as a quote, each answer as it was given.</summary>
    public static string Markdown(Conversation conversation)
    {
        var builder = new StringBuilder();
        foreach (var exchange in conversation.Exchanges)
        {
            if (builder.Length > 0) builder.Append("\n\n");
            builder.Append("**Vous** · ").Append(exchange.At.ToLocalTime().ToString("HH:mm", French)).Append('\n');
            foreach (var line in exchange.Question.Trim().Split('\n')) builder.Append("> ").Append(line.TrimEnd()).Append('\n');
            builder.Append("\n**Pley**\n\n").Append(exchange.Answer.Trim());
        }
        return builder.ToString();
    }

    /// <summary>How long ago, for the history list (« il y a 5 min », « hier à 18:02 », « 28 nov. »).</summary>
    public static string When(DateTimeOffset at, DateTimeOffset now)
    {
        var local = at.ToLocalTime();
        var today = now.ToLocalTime().Date;
        var elapsed = now - at;
        if (elapsed < TimeSpan.FromMinutes(1)) return "à l’instant";
        if (elapsed < TimeSpan.FromHours(1)) return $"il y a {(int)elapsed.TotalMinutes} min";
        if (local.Date == today) return $"aujourd’hui à {local.ToString("HH:mm", French)}";
        if (local.Date == today.AddDays(-1)) return $"hier à {local.ToString("HH:mm", French)}";
        return local.ToString(local.Year == today.Year ? "d MMM" : "d MMM yyyy", French);
    }
}
