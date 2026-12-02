// Pley Memory's heart: the memories (MemoryStore), the settings (MemorySettings), the spoken commands and the Obsidian
// vault, for the companion (IPleyMemory), the window and the launcher.
//
// Off by default. Once on: « retiens que… » keeps a memory; each question to the assistant carries the memories that
// matter when « Utiliser dans les réponses » is on (sent to the answering provider the person chose, as the question is),
// and excerpts of the matching vault notes when « Lire le coffre » is on. The vault is indexed off the interface thread
// and refreshed every few minutes; the memory file is written into the vault a moment after each change when
// « Écrire dans le coffre » is on, after taking in the lines added or changed there in Obsidian. Nothing is ever
// logged but counts.

using System.Security.Cryptography;
using System.Text;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.PleyMemory;

/// <summary>What the companion needs from Pley Memory. Null (PleyMemoryHub.Current) in tests and tools.</summary>
public interface IPleyMemory
{
    /// <summary>The lines to add to the assistant's instructions for this question ("" for none). Fast, never blocks on files.</summary>
    string PromptLines(string? question);

    /// <summary>Runs a spoken memory command on this PC.</summary>
    MemoryCommandOutcome Execute(MemoryVoiceCommand command);
}

/// <summary>The memory window, implemented by OpenClicky.Windows/PleyMemory.</summary>
public interface IPleyMemoryWindow
{
    void Show();

    /// <summary>Opens a note of the vault (in Obsidian when it is installed, else in the app that opens .md files).</summary>
    void OpenVaultNote(string vaultPath, string relativePath);

    /// <summary>Opens the memory window with the Obsidian setup assistant on top (Paramètres › Mémoire, Alt + Espace).</summary>
    void ShowObsidianSetup();
}

public static class PleyMemoryHub
{
    public static IPleyMemory? Current { get; set; }
    public static IPleyMemoryWindow? Window { get; set; }
}

/// <param name="Sentence">What the caption says (French).</param>
/// <param name="ShowWindow">Whether the memory window should open.</param>
public sealed record MemoryCommandOutcome(string Sentence, bool Succeeded, bool ShowWindow = false);

/// <summary>What taking in the vault's memory file did.</summary>
public sealed record VaultImportResult(int Added, int Updated, string? Problem)
{
    public string Sentence => Problem ?? (Added + Updated == 0 ? "Rien de nouveau dans le coffre."
        : $"Depuis Obsidian : {Added} ajouté{(Added > 1 ? "s" : "")}, {Updated} modifié{(Updated > 1 ? "s" : "")}.");
}

public sealed class PleyMemoryService : IPleyMemory, IDisposable
{
    public const string LastVaultHashKey = "memory.obsidian.lastHash";
    /// <summary>What each line of the last written file held (identity → empreinte), for that vault and folder: a line
    /// still as written is not taken back, so a memory changed or forgotten here since keeps its change (Revue Codex).</summary>
    public const string ExportedLinesKey = "memory.obsidian.exported";
    public static readonly TimeSpan IndexLifetime = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan ExportDelay = TimeSpan.FromSeconds(2);

    private readonly Preferences preferences;
    private readonly Func<DateTimeOffset> now;
    private readonly bool runsInBackground;
    private readonly object vaultGate = new();
    private readonly object indexGate = new();
    private VaultIndex? vaultIndex;
    private int indexing;
    private int saveScheduled;
    private int exportScheduled;
    private string? lastAddedId;
    private bool isDisposed;
    private CancellationTokenSource? indexCancellation;

    /// <param name="runsInBackground">False in tests: saves, exports and indexing then happen only when asked (…Now).</param>
    public PleyMemoryService(MemoryStore store, Preferences preferences, Func<DateTimeOffset>? now = null, bool runsInBackground = true)
    {
        Store = store;
        this.preferences = preferences;
        this.now = now ?? (() => DateTimeOffset.Now);
        this.runsInBackground = runsInBackground;
        store.Changed += OnStoreChanged;
        preferences.Changed += OnPreferenceChanged;
    }

    public MemoryStore Store { get; }

    public MemorySettings Settings => MemorySettings.Load(preferences);

    /// <summary>The last vault index (null before the first); read by the window for its counts.</summary>
    public VaultIndex? VaultIndex
    {
        get { lock (indexGate) return vaultIndex; }
    }

    /// <summary>Why the last write or read of the vault failed (French), null when it worked.</summary>
    public string? LastVaultProblem { get; private set; }

    public DateTimeOffset? LastExportAt { get; private set; }

    /// <summary>The vault was indexed again, written or read.</summary>
    public event Action? VaultChanged;

    /// <summary>Loads the memories off the UI thread, then reads the vault when it is used.</summary>
    public void Start()
    {
        void Load()
        {
            try
            {
                Store.Load();
                AppLog.Write($"memory: {Store.Count} memories ({Store.Problem})");
                if (Settings.SendsVaultExcerpts) RebuildVaultIndexNow();
            }
            catch (Exception error) { AppLog.Write($"memory: load failed ({error.GetType().Name})"); }
        }
        if (runsInBackground) _ = Task.Run(Load);
        else Load();
    }

    // MARK: - Answers

    public string PromptLines(string? question)
    {
        var settings = Settings;
        if (!settings.Enabled) return "";
        var memoryBlock = settings.SendsMemories ? MemoryPrompt.MemoryBlock(Store.Facts, question) : "";
        var vaultBlock = "";
        if (settings.SendsVaultExcerpts && CurrentIndex(settings) is { } index)
            vaultBlock = MemoryPrompt.VaultBlock(ObsidianVault.Search(index, question));
        return MemoryPrompt.Compose(memoryBlock, vaultBlock);
    }

    /// <summary>The vault notes that match a search, on this PC (Alt + Espace), when Pley Memory reads the vault; the
    /// index is the one the answers use (never built here: a missing one is built in the background).</summary>
    public IReadOnlyList<VaultExcerpt> SearchVault(string? query, int maximum = 5)
    {
        var settings = Settings;
        if (!settings.SendsVaultExcerpts || CurrentIndex(settings) is not { } index) return [];
        return ObsidianVault.Search(index, query, maximum);
    }

    /// <summary>The vault's index when it is this vault's; a stale or missing one is rebuilt in the background.</summary>
    private VaultIndex? CurrentIndex(MemorySettings settings)
    {
        VaultIndex? index;
        lock (indexGate) index = vaultIndex;
        var isThisVault = index is not null && string.Equals(index.VaultPath, settings.VaultPath, StringComparison.OrdinalIgnoreCase);
        if (!isThisVault || now() - index!.BuiltAt > IndexLifetime) RebuildVaultIndexSoon();
        return isThisVault ? index : null;
    }

    public void RebuildVaultIndexSoon()
    {
        if (!runsInBackground) return;
        if (Interlocked.Exchange(ref indexing, 1) == 1) return;
        _ = Task.Run(() =>
        {
            try { RebuildVaultIndexNow(); }
            catch (Exception error) { AppLog.Write($"memory: vault index failed ({error.GetType().Name})"); }
            finally { Interlocked.Exchange(ref indexing, 0); }
        });
    }

    /// <summary>Reads the vault's notes now (off the UI thread).</summary>
    public VaultIndex? RebuildVaultIndexNow()
    {
        var settings = Settings;
        if (!settings.HasVault)
        {
            lock (indexGate) vaultIndex = null;
            VaultChanged?.Invoke();
            return null;
        }
        var cancellation = new CancellationTokenSource();
        Interlocked.Exchange(ref indexCancellation, cancellation)?.Cancel();
        VaultIndex built;
        try { built = ObsidianVault.BuildIndex(settings.VaultPath!, settings.VaultFolder, cancellation.Token, now()); }
        catch (OperationCanceledException) { return null; }
        finally { Interlocked.CompareExchange(ref indexCancellation, null, cancellation); cancellation.Dispose(); }
        lock (indexGate) vaultIndex = built;
        AppLog.Write($"memory: vault indexed ({built.Notes.Count} notes{(built.IsTruncated ? ", truncated" : "")}, {built.SkippedPrivate} private)");
        VaultChanged?.Invoke();
        return built;
    }

    // MARK: - Spoken commands

    public MemoryCommandOutcome Execute(MemoryVoiceCommand command)
    {
        var settings = Settings;
        switch (command)
        {
            case MemoryVoiceCommand.Remember remember:
                if (!settings.Enabled)
                    return new("Pley Memory est désactivée. Activez-la dans Paramètres › Mémoire pour que je retienne ce que vous me dites.", false);
                return RememberOutcome(Remember(remember.Text, MemorySources.Voice));
            case MemoryVoiceCommand.ForgetLast:
                if (lastAddedId is { } last && Store.Get(last) is { } fact && Store.Delete(last))
                {
                    lastAddedId = null;
                    return new($"C’est oublié : « {fact.Title} ».", true);
                }
                return new("Je n’ai rien retenu de nouveau à oublier. Ouvrez Pley Memory pour choisir.", false, ShowWindow: true);
            case MemoryVoiceCommand.Forget forget:
                return ForgetOutcome(forget.About);
            case MemoryVoiceCommand.ForgetEverything:
                return new("Pour tout effacer, utilisez « Tout effacer » dans Pley Memory : la mémoire n’est jamais vidée à la voix.", false, ShowWindow: true);
            case MemoryVoiceCommand.Show:
                var count = Store.Count;
                var sentence = !settings.Enabled ? "Pley Memory est désactivée."
                    : count == 0 ? "Je n’ai encore rien retenu."
                    : $"{count} souvenir{(count > 1 ? "s" : "")} gardé{(count > 1 ? "s" : "")} sur ce PC.";
                return new(sentence, true, ShowWindow: true);
            default:
                return new("Commande de mémoire inconnue.", false);
        }
    }

    /// <summary>Keeps a memory (from the voice, the window or the launcher).</summary>
    public MemoryChangeResult Remember(string text, string source = MemorySources.Manual, MemoryKind? kind = null)
    {
        var result = Store.Add(text, kind, source);
        if (result.Change == MemoryChange.Added) lastAddedId = result.Fact!.Id;
        AppLog.Write($"memory: remember from {source} → {result.Change}");
        return result;
    }

    public static string Sentence(MemoryChangeResult result) => result.Change switch
    {
        MemoryChange.Added => $"C’est noté : « {result.Fact!.Title} ».",
        MemoryChange.Updated => $"Souvenir modifié : « {result.Fact!.Title} ».",
        MemoryChange.AlreadyKnown => result.Fact is { } known ? $"Je le savais déjà : « {known.Title} »." : "Rien n’a changé.",
        MemoryChange.LooksLikeSecret => "Cela ressemble à un mot de passe, une clé ou un numéro de carte : je ne le retiens pas.",
        MemoryChange.Full => $"La mémoire est pleine ({MemoryStore.MaximumFacts} souvenirs). Supprimez-en dans Pley Memory.",
        MemoryChange.ReadOnly => "La mémoire est en lecture seule sur ce PC (fichier illisible ou d’une version plus récente).",
        MemoryChange.NotFound => "Ce souvenir n’existe plus.",
        _ => "Je n’ai pas compris quoi retenir.",
    };

    private static MemoryCommandOutcome RememberOutcome(MemoryChangeResult result) =>
        new(Sentence(result), result.Succeeded || result.Change == MemoryChange.AlreadyKnown);

    private MemoryCommandOutcome ForgetOutcome(string about)
    {
        if (FindClosest(about) is not { } fact) return new("Je n’ai rien retenu là-dessus.", false, ShowWindow: true);
        if (!Store.Delete(fact.Id)) return new("Ce souvenir n’a pas pu être oublié.", false, ShowWindow: true);
        if (lastAddedId == fact.Id) lastAddedId = null;
        AppLog.Write("memory: forgot one memory by voice");
        return new($"C’est oublié : « {fact.Title} ».", true);
    }

    /// <summary>The memory closest to what was said: the one sharing the most words, and at least half of them.</summary>
    public MemoryFact? FindClosest(string about)
    {
        var roots = MemoryRelevance.Roots(MemoryRelevance.Words(about));
        if (roots.Count == 0) return null;
        var needed = Math.Max(1, (roots.Count + 1) / 2);
        return Store.Facts
            .Select(fact => (Fact: fact, Score: MemoryRelevance.Score(roots, fact.Text)))
            .Where(entry => entry.Score >= needed)
            .OrderByDescending(entry => entry.Score)
            .ThenByDescending(entry => entry.Fact.UpdatedAt)
            .Select(entry => entry.Fact)
            .FirstOrDefault();
    }

    // MARK: - Saving and the vault

    private void OnStoreChanged()
    {
        if (!runsInBackground || isDisposed) return;
        if (Interlocked.Exchange(ref saveScheduled, 1) == 0)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(SaveDelay);
                Interlocked.Exchange(ref saveScheduled, 0);
                try { Store.Save(); }
                catch (Exception error) { AppLog.Write($"memory: save failed ({error.GetType().Name})"); }
            });
        }
        if (Settings.WritesVault) ExportToVaultSoon();
    }

    private void OnPreferenceChanged(string key)
    {
        if (isDisposed || !key.StartsWith("memory.", StringComparison.Ordinal) || key is LastVaultHashKey or ExportedLinesKey) return;
        if (key is MemorySettings.VaultKey or MemorySettings.ReadVaultKey or MemorySettings.EnabledKey)
        {
            if (key == MemorySettings.VaultKey) lock (indexGate) vaultIndex = null;
            if (Settings.SendsVaultExcerpts) RebuildVaultIndexSoon();
        }
        if ((key is MemorySettings.VaultKey or MemorySettings.WriteVaultKey or MemorySettings.VaultFolderKey or MemorySettings.EnabledKey) && Settings.WritesVault)
            ExportToVaultSoon();
    }

    public void ExportToVaultSoon()
    {
        if (!runsInBackground || isDisposed) return;
        if (Interlocked.Exchange(ref exportScheduled, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(ExportDelay);
            Interlocked.Exchange(ref exportScheduled, 0);
            try { ExportToVaultNow(); }
            catch (Exception error) { AppLog.Write($"memory: vault write failed ({error.GetType().Name})"); }
        });
    }

    /// <summary>
    /// Writes the memory file into the vault, after taking in the lines changed there since the last write (or all of
    /// them the first time, or when it is another vault). Returns null when it worked, else why (French).
    /// </summary>
    public string? ExportToVaultNow()
    {
        var settings = Settings;
        if (!settings.WritesVault) return "L’écriture dans le coffre est désactivée.";
        lock (vaultGate) LastVaultProblem = ExportUnderVaultGate(settings);
        VaultChanged?.Invoke();
        return LastVaultProblem;
    }

    private string? ExportUnderVaultGate(MemorySettings settings)
    {
        var existing = ObsidianVault.ReadMemoryFile(settings.VaultPath!, settings.VaultFolder);
        if (existing is not null && Hash(existing) != preferences.GetString(LastVaultHashKey)
            && MergeUnderVaultGate(existing, settings).Problem is { } refused)
        {
            // Rewriting the file now would drop the refused lines (memory full, read-only, secret) from the vault for
            // good: it is left as the user wrote it until they are dealt with (Revue Codex de la stable 0.14.0).
            AppLog.Write("memory: vault write skipped, lines refused");
            return refused + " Le fichier du coffre n’est pas réécrit tant que ces lignes y restent.";
        }
        var markdown = MemoryMarkdown.Render(Store.Facts, now());
        var problem = ObsidianVault.WriteMemoryFile(settings.VaultPath!, settings.VaultFolder, markdown);
        if (problem is not null)
        {
            AppLog.Write("memory: vault write refused");
            return problem;
        }
        preferences.Set(LastVaultHashKey, Hash(markdown));
        preferences.SetJson(ExportedLinesKey, new ExportedLines
        {
            Place = PlaceOf(settings),
            Lines = Store.Facts.ToDictionary(fact => fact.Id, fact => LineHash(fact.Kind, MemoryMarkdown.LineText(fact.Text)), StringComparer.Ordinal),
        });
        LastExportAt = now();
        AppLog.Write($"memory: written to the vault ({Store.Count} memories)");
        return null;
    }

    /// <summary>Takes in the memory file of the vault: new lines are added, changed lines update their memory.</summary>
    public VaultImportResult ImportFromVaultNow()
    {
        var settings = Settings;
        if (!settings.Enabled) return new(0, 0, "Pley Memory est désactivée.");
        if (!settings.HasVault) return new(0, 0, "Aucun coffre Obsidian choisi.");
        VaultImportResult result;
        lock (vaultGate)
        {
            var text = ObsidianVault.ReadMemoryFile(settings.VaultPath!, settings.VaultFolder);
            if (text is null)
                return new(0, 0, $"Le coffre ne contient pas encore « {settings.VaultFolder}/{ObsidianVault.MemoryFileName} ».");
            result = MergeUnderVaultGate(text, settings);
        }
        LastVaultProblem = result.Problem;
        VaultChanged?.Invoke();
        return result;
    }

    /// <summary>
    /// Takes in the lines of the vault's file. A line with an identity this PC wrote and that is still as written is
    /// skipped: the memory may have been changed or forgotten here since, and that change wins. A line changed in
    /// Obsidian updates its memory (a memory forgotten here stays forgotten). A line this PC never wrote (another PC's
    /// file, the first import) updates or adds its memory; a line without identity is a new memory.
    /// </summary>
    private VaultImportResult MergeUnderVaultGate(string markdown, MemorySettings settings)
    {
        var exported = preferences.GetJson<ExportedLines>(ExportedLinesKey) is { } previous && previous.Place == PlaceOf(settings)
            ? previous.Lines ?? []
            : new Dictionary<string, string>();
        var added = 0;
        var updated = 0;
        var refused = 0;
        foreach (var line in MemoryMarkdown.Parse(markdown))
        {
            MemoryChangeResult change;
            if (line.Id is { } id)
            {
                var known = Store.Get(id);
                if (exported.TryGetValue(id, out var written))
                {
                    if (written == LineHash(line.Kind, line.Text)) continue;
                    if (known is null) continue;
                }
                if (known is not null)
                {
                    if (known.Text == line.Text && known.Kind == line.Kind) continue;
                    change = Store.Update(id, line.Text, line.Kind);
                    if (change.Change == MemoryChange.Updated) updated++;
                }
                else
                {
                    change = Store.Add(line.Text, line.Kind, MemorySources.Obsidian, id);
                    if (change.Change == MemoryChange.Added) added++;
                }
            }
            else
            {
                change = Store.Add(line.Text, line.Kind, MemorySources.Obsidian);
                if (change.Change == MemoryChange.Added) added++;
            }
            if (change.Change is MemoryChange.LooksLikeSecret or MemoryChange.Full or MemoryChange.ReadOnly) refused++;
        }
        AppLog.Write($"memory: from the vault {added} added, {updated} updated, {refused} refused");
        var problem = refused > 0 ? $"{refused} ligne{(refused > 1 ? "s" : "")} du coffre refusée{(refused > 1 ? "s" : "")} (secret, mémoire pleine ou en lecture seule)." : null;
        return new(added, updated, problem);
    }

    private static string PlaceOf(MemorySettings settings) =>
        Hash(Path.GetFullPath(settings.VaultPath ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant() + "|" + settings.VaultFolder);

    private static string LineHash(MemoryKind kind, string text) => Hash(MemoryKinds.Id(kind) + "\u0001" + text)[..16];

    private sealed class ExportedLines
    {
        [System.Text.Json.Serialization.JsonPropertyName("place")] public string? Place { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("lines")] public Dictionary<string, string>? Lines { get; set; }
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n"))))[..32];

    /// <summary>Writes what is not saved yet (on quit).</summary>
    public void Flush()
    {
        try { Store.Save(); }
        catch (Exception error) { AppLog.Write($"memory: save on quit failed ({error.GetType().Name})"); }
    }

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;
        Store.Changed -= OnStoreChanged;
        preferences.Changed -= OnPreferenceChanged;
        Interlocked.Exchange(ref indexCancellation, null)?.Cancel();
        Flush();
    }
}
