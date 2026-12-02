// Saved conversations in Alt + Espace (Mission 4 asked for it): « conv … » or any words found in a conversation.
// Rows only exist while the local history is on. They are private (never remembered by the launcher): a question
// and its answer can be personal. Enter resumes the conversation, Ctrl + Entrée copies it as Markdown.

using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Conversations;

public sealed class ConversationsLauncherProvider : ILauncherProvider
{
    public const string ProviderId = "conversations";
    public const string Category = "Conversations";
    public const string Glyph = "";   // Chat
    public static readonly IReadOnlyList<string> Keywords = ["conv", "conversation", "conversations"];

    private readonly ConversationStore store;
    private readonly Func<bool> isOn;
    private readonly Action<string> resume;
    private readonly Action<string> keepInNotes;
    private readonly Action<string> copy;
    private readonly Func<DateTimeOffset> now;

    /// <param name="isOn">Whether the local history is on (shell.json "conversationHistory").</param>
    /// <param name="resume">Resumes a conversation by id.</param>
    /// <param name="keepInNotes">Saves a conversation as a Pley note by id.</param>
    public ConversationsLauncherProvider(ConversationStore store, Func<bool> isOn, Action<string> resume, Action<string> keepInNotes,
        Action<string> copy, Func<DateTimeOffset>? now = null)
    {
        this.store = store;
        this.isOn = isOn;
        this.resume = resume;
        this.keepInNotes = keepInNotes;
        this.copy = copy;
        this.now = now ?? (() => DateTimeOffset.Now);
    }

    public string Id => ProviderId;

    public int Order => 45;

    public bool ClaimsQuery(LauncherQuery query) => isOn() && Keywords.Contains(Notes.NoteSearch.Fold(query.Keyword));

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        if (!isOn() || query.IsEmpty) return [];
        var claimed = Keywords.Contains(Notes.NoteSearch.Fold(query.Keyword));
        var text = claimed ? query.Argument : query.Trimmed;
        // Outside its keyword, a word or two of three letters or more, so a launcher search stays fast and quiet.
        if (!claimed && text.Length < 3) return [];
        var matches = ConversationSearch.Find(store.Conversations, text, claimed ? LauncherProviderRegistry.MaxPerScope : LauncherProviderRegistry.MaxPerProvider);
        return matches.Select(match => Row(match, claimed ? Math.Max(1, match.Score) : Math.Clamp(match.Score / 2, 1, 60))).ToList();
    }

    public LauncherItem? Find(string id)
    {
        if (!isOn() || !id.StartsWith(ProviderId + ":", StringComparison.Ordinal)) return null;
        return store.Get(id[(ProviderId.Length + 1)..]) is { } conversation
            ? Row(new ConversationMatch(conversation, 1, ConversationSearch.Preview(conversation)), 1)
            : null;
    }

    private LauncherItem Row(ConversationMatch match, int score)
    {
        var conversation = match.Conversation;
        var id = conversation.Id;
        var count = conversation.Exchanges.Count;
        var subtitle = $"{ConversationExport.When(conversation.UpdatedAt, now())} · {count} échange{(count > 1 ? "s" : "")} · {match.Snippet}";
        return new LauncherItem($"{ProviderId}:{id}", conversation.Title, subtitle, Glyph, Category, score,
            new LauncherAction("Reprendre la conversation", _ => resume(id)) { Glyph = "" },
            new LauncherAction("Copier la conversation", invocation =>
            {
                var markdown = store.Get(id) is { } current ? ConversationExport.Markdown(current) : "";
                copy(markdown);
                invocation.CopyText(markdown);
            }))
        {
            IsPrivate = true,
            Preview = new LauncherPreview(Truncated(ConversationExport.Markdown(conversation), 4000))
            {
                Title = conversation.Title,
                Facts = [new LauncherFact("Échanges", count.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                         new LauncherFact("Dernier échange", ConversationExport.When(conversation.UpdatedAt, now()))],
            },
            Actions =
            [
                new LauncherAction("Garder dans Pley Notes", _ => keepInNotes(id)) { Glyph = "" },
                new LauncherAction("Supprimer la conversation", _ => store.Delete(id), KeepOpen: true)
                {
                    Shortcut = LauncherShortcut.Delete,
                    IsDestructive = true,
                    Confirm = new LauncherConfirmation($"Supprimer la conversation « {conversation.Title} » ?", "Elle est effacée de ce PC.", "Supprimer"),
                    Done = "Conversation supprimée.",
                },
            ],
        };
    }

    private static string Truncated(string text, int length) => text.Length <= length ? text : text[..length] + "…";
}
