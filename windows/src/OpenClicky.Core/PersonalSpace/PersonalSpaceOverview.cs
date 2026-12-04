// The « Espace personnel » page (0.14): one place for Obsidian and the vault, the notes, the tasks, the memory, the
// knowledge, the kept exchanges, and where everything is stored and synchronised. This file turns what the app knows
// into the page's sentences, for people who are not technical: what is there, where it lives, and the one thing to do
// next when something needs them. The window (OpenClicky.Windows/PersonalSpace) only draws it.

namespace OpenClicky.Core.PersonalSpace;

public enum PersonalSpaceSection
{
    Obsidian,
    Notes,
    Tasks,
    Memory,
    Knowledge,
    Exchanges,
    Storage,
}

public enum PersonalSpaceTone
{
    /// <summary>Working.</summary>
    Ready,
    /// <summary>Not set up: optional, nothing is wrong.</summary>
    Optional,
    /// <summary>Needs the person (vault missing, removals held, conflicts).</summary>
    Attention,
}

/// <param name="Action">The main button (« Configurer », « Ouvrir »…), or null.</param>
public sealed record PersonalSpaceCard(PersonalSpaceSection Section, string Title, string Glyph, string Status, string Detail, PersonalSpaceTone Tone, string? Action);

/// <summary>What the app knows, read on the interface thread (cheap reads only: no file work).</summary>
public sealed record PersonalSpaceFacts
{
    public string? VaultPath { get; init; }
    /// <summary>Null while not checked yet.</summary>
    public bool? VaultReachable { get; init; }
    public bool ObsidianInstalled { get; init; }
    public int Notes { get; init; }
    public NoteVaultStatus NotesVault { get; init; } = NoteVaultStatus.Off;
    public bool NotesInVault { get; init; }
    public string NotesFolder { get; init; } = NoteVaultSettings.DefaultFolder;
    public bool TasksEnabled { get; init; }
    public bool TasksConnected { get; init; }
    public int OpenTasks { get; init; }
    public string? TasksProblem { get; init; }
    public bool MemoryEnabled { get; init; }
    public int Memories { get; init; }
    public bool MemoryWritesVault { get; init; }
    public bool MemoryUsedInAnswers { get; init; }
    public bool ReadsVault { get; init; }
    public int IndexedNotes { get; init; }
    public bool KeepExchanges { get; init; }
    public int KeptExchanges { get; init; }
    public bool HistoryOn { get; init; }
    public bool SyncOn { get; init; }
}

public static class PersonalSpaceOverview
{
    public const string Title = "Espace personnel";
    public const string Subtitle = "Vos notes, vos tâches, votre mémoire et vos connaissances, au même endroit. Tout reste sur ce PC, ou dans votre coffre Obsidian si vous le choisissez.";

    public static IReadOnlyList<PersonalSpaceCard> Build(PersonalSpaceFacts facts)
    {
        var hasVault = !string.IsNullOrWhiteSpace(facts.VaultPath);
        var vaultName = hasVault ? Path.GetFileName(Path.TrimEndingDirectorySeparator(facts.VaultPath!)) : null;
        var cards = new List<PersonalSpaceCard>();

        // Obsidian and the vault.
        if (!hasVault)
            cards.Add(new(PersonalSpaceSection.Obsidian, "Obsidian", "", "Aucun coffre",
                "Un coffre Obsidian est un dossier de notes Markdown sur votre PC. Il donne une mémoire durable à votre assistant et garde vos notes et vos tâches lisibles sans PleyCompanion.",
                PersonalSpaceTone.Optional, "Configurer mon espace Obsidian"));
        else if (facts.VaultReachable == false)
            cards.Add(new(PersonalSpaceSection.Obsidian, "Obsidian", "", $"Coffre « {vaultName} » introuvable",
                $"{facts.VaultPath} ne répond pas (disque débranché, dossier déplacé ?). Rien n’est recréé ailleurs : vos données restent ici en attendant.",
                PersonalSpaceTone.Attention, "Choisir le coffre"));
        else
            cards.Add(new(PersonalSpaceSection.Obsidian, "Obsidian", "", $"Coffre « {vaultName} »",
                facts.VaultPath + (facts.ObsidianInstalled ? "" : " · Obsidian n’est pas installé : vos fichiers restent lisibles avec n’importe quel éditeur."),
                PersonalSpaceTone.Ready, "Ouvrir dans Obsidian"));

        // Notes.
        var notesCount = $"{facts.Notes} note{(facts.Notes > 1 ? "s" : "")}";
        if (!facts.NotesInVault)
            cards.Add(new(PersonalSpaceSection.Notes, "Mes notes", "", $"{notesCount} sur ce PC",
                hasVault ? "Vos notes fonctionnent sans Obsidian. Vous pouvez les ranger dans votre coffre : sauvegarde, aperçu et vérification inclus."
                         : "Vos notes fonctionnent sans Obsidian, gardées sur ce PC.",
                PersonalSpaceTone.Ready, hasVault ? "Ranger mes notes dans le coffre" : "Nouvelle note"));
        else
        {
            var tone = facts.NotesVault.State is NoteVaultState.Ready or NoteVaultState.Off ? (facts.NotesVault.Conflicts > 0 ? PersonalSpaceTone.Attention : PersonalSpaceTone.Ready) : PersonalSpaceTone.Attention;
            cards.Add(new(PersonalSpaceSection.Notes, "Mes notes", "", $"{notesCount} dans le coffre",
                $"Dossier « {facts.NotesFolder} ». {facts.NotesVault.Sentence}", tone,
                facts.NotesVault.State == NoteVaultState.Holding ? "Vérifier les notes disparues" : "Nouvelle note"));
        }

        // Tasks.
        if (!facts.TasksEnabled || !hasVault)
            cards.Add(new(PersonalSpaceSection.Tasks, "Mes tâches", "", "Pley Tasks n’est pas activé",
                "Vos tâches et vos projets dans une base Obsidian, avec l’encoche, le widget flottant et Alt + Espace.",
                PersonalSpaceTone.Optional, hasVault ? "Activer Pley Tasks" : null));
        else if (!facts.TasksConnected)
            cards.Add(new(PersonalSpaceSection.Tasks, "Mes tâches", "", "Base de tâches à connecter",
                facts.TasksProblem ?? "Choisissez ou créez la base « Pley Tasks » dans votre coffre.", PersonalSpaceTone.Attention, "Connecter la base"));
        else
            cards.Add(new(PersonalSpaceSection.Tasks, "Mes tâches", "", $"{facts.OpenTasks} tâche{(facts.OpenTasks > 1 ? "s" : "")} à faire",
                "Dans votre base Obsidian. Aussi dans l’encoche, le widget flottant et Alt + Espace (« taches »).", PersonalSpaceTone.Ready, "Ouvrir Pley Tasks"));

        // Memory.
        cards.Add(facts.MemoryEnabled
            ? new(PersonalSpaceSection.Memory, "Ma mémoire", "", $"{facts.Memories} souvenir{(facts.Memories > 1 ? "s" : "")}",
                (facts.MemoryUsedInAnswers ? "Joints à vos questions quand ils sont utiles. " : "Gardés, mais pas envoyés avec vos questions. ")
                + (facts.MemoryWritesVault ? "Écrits dans votre coffre." : "Gardés sur ce PC."), PersonalSpaceTone.Ready, "Ouvrir ma mémoire")
            : new(PersonalSpaceSection.Memory, "Ma mémoire", "", "Désactivée",
                "Dites « retiens que… » pour que l’assistant se souvienne de vos préférences. Vous choisissez ce qu’il garde, et vous pouvez tout oublier.",
                PersonalSpaceTone.Optional, "Activer ma mémoire"));

        // Knowledge.
        cards.Add(!hasVault
            ? new(PersonalSpaceSection.Knowledge, "Mes connaissances", "", "Sans coffre",
                "Avec un coffre Obsidian, l’assistant peut chercher dans vos notes pour mieux vous répondre.", PersonalSpaceTone.Optional, null)
            : facts.ReadsVault
                ? new(PersonalSpaceSection.Knowledge, "Mes connaissances", "", $"{facts.IndexedNotes} note{(facts.IndexedNotes > 1 ? "s" : "")} consultable{(facts.IndexedNotes > 1 ? "s" : "")}",
                    "De courts extraits utiles à une question partent vers votre fournisseur IA. Les notes marquées #prive ne sont jamais lues.", PersonalSpaceTone.Ready, "Chercher")
                : new(PersonalSpaceSection.Knowledge, "Mes connaissances", "", "Non utilisées par l’assistant",
                    "Autorisez la lecture de vos notes pour des réponses tenant compte de ce que vous savez déjà. Rien n’est lu sans votre accord.", PersonalSpaceTone.Optional, "Autoriser"));

        // Kept exchanges.
        cards.Add(!hasVault
            ? new(PersonalSpaceSection.Exchanges, "Échanges conservés", "", "Sans coffre", "Avec un coffre, vous pourrez y garder les réponses utiles.", PersonalSpaceTone.Optional, null)
            : !facts.KeepExchanges
                ? new(PersonalSpaceSection.Exchanges, "Échanges conservés", "", "Désactivé", "Gardez dans votre coffre, un par un, les échanges avec l’assistant qui vous ont servi.", PersonalSpaceTone.Optional, "Activer")
                : new(PersonalSpaceSection.Exchanges, "Échanges conservés", "", $"{facts.KeptExchanges} échange{(facts.KeptExchanges > 1 ? "s" : "")}",
                    facts.HistoryOn ? "Choisissez dans votre historique les échanges à garder dans « PleyCompanion/Échanges »."
                                    : "L’historique des conversations est désactivé : activez-le pour choisir les échanges à garder.",
                    PersonalSpaceTone.Ready, "Conserver un échange"));

        // Storage and synchronisation.
        var places = new List<string>
        {
            facts.NotesInVault ? "notes : coffre" : "notes : ce PC",
            facts.TasksEnabled && hasVault ? "tâches : coffre" : null!,
            facts.MemoryEnabled ? (facts.MemoryWritesVault ? "mémoire : ce PC et coffre" : "mémoire : ce PC") : null!,
        }.Where(place => place is not null).ToList();
        var sync = facts.SyncOn
            ? (facts.NotesInVault ? "Pley Sync synchronise vos données entre vos PC ; vos notes passent par la synchronisation de votre coffre." : "Pley Sync synchronise vos données entre vos PC.")
            : "Pley Sync est désactivé : vos données restent sur ce PC.";
        cards.Add(new(PersonalSpaceSection.Storage, "Stockage et synchronisation", "", string.Join(" · ", places), sync,
            PersonalSpaceTone.Ready, "Réglages de Pley Sync"));
        return cards;
    }
}
