// PleyCompanion's built-in extensions: the modules it already had, described by a manifest and run through the
// extension host, plus the first actions of the common registry (used by routines and local extensions).
//
// Providers keep their id, order and keywords: wrapping them changes nothing for the person, except that each one
// can now be turned off in the management window. The actions run only through the services given here, which the
// app sends to the UI thread where needed.

using OpenClicky.Core.FileSearch;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Extensions;

/// <summary>What the built-in actions may use. Each delegate is safe to call from any thread.</summary>
public sealed class BuiltInServices
{
    public IDesktopActionExecutor? Desktop { get; init; }
    public IFileActions? Files { get; init; }

    /// <summary>Creates a note (title, text) and opens it; false when it could not.</summary>
    public Func<string, string, Task<bool>>? CreateNote { get; init; }

    public Func<string, Task>? CopyText { get; init; }

    /// <summary>A short notice in the companion's bubble.</summary>
    public Func<string, Task>? ShowNotice { get; init; }

    public Func<Task>? OpenSettings { get; init; }
    public Func<Task>? StartDictation { get; init; }
}

public static class BuiltInExtensions
{
    public const string Calculator = "pley.calculatrice";
    public const string Clipboard = "pley.presse-papiers";
    public const string Notes = "pley.notes";
    public const string Drawings = "pley.dessins";
    public const string SystemCommands = "pley.systeme";
    public const string Quicklinks = "pley.liens-rapides";
    public const string Snippets = "pley.extraits";
    public const string Files = "pley.fichiers";
    public const string Routines = "pley.routines";

    /// <summary>The built-in extensions need at least the version they shipped with.</summary>
    public const string MinAppVersion = "0.13.0";

    public static ExtensionManifest Manifest(string id, string name, string description, string glyph,
        IReadOnlyList<ExtensionPermission> permissions, params ExtensionCommand[] commands) =>
        new(ExtensionManifestReader.CurrentSchema, id, name, description, "1.0.0", glyph, permissions, commands)
        {
            Author = "PleyCompanion",
            MinAppVersion = MinAppVersion,
        };

    private static ExtensionCommand Command(string id, string title, string subtitle, string glyph, params string[] keywords) =>
        new(id, title, subtitle, glyph, keywords);

    public static ExtensionManifest CalculatorManifest { get; } = Manifest(Calculator, "Calculatrice",
        "Calculs, pourcentages et conversions d’unités directement dans Alt + Espace, sans rien envoyer.", "",
        [ExtensionPermission.ClipboardWrite],
        Command("calculer", "Calculer", "Tapez un calcul ou « calc … »", "", "calc", "calcul"));

    public static ExtensionManifest ClipboardManifest { get; } = Manifest(Clipboard, "Historique du presse-papiers",
        "Retrouve ce que vous avez copié (« pp »), chiffré sur ce PC, sans les copies des gestionnaires de mots de passe.", "",
        [ExtensionPermission.ClipboardRead, ExtensionPermission.ClipboardWrite, ExtensionPermission.TextInsert],
        Command("historique", "Historique du presse-papiers", "Tapez « pp »", "", "pp"));

    public static ExtensionManifest NotesManifest { get; } = Manifest(Notes, "Pley Notes",
        "Cherche, ouvre et crée des notes flottantes depuis le lanceur.", "",
        [ExtensionPermission.NotesRead, ExtensionPermission.NotesWrite, ExtensionPermission.ClipboardWrite],
        Command("rechercher", "Rechercher dans les notes", "Tapez le titre ou le contenu", ""),
        Command("nouvelle", "Nouvelle note", "« note … » crée une note", "", "note"));

    public static ExtensionManifest DrawingsManifest { get; } = Manifest(Drawings, "Bibliothèque des dessins",
        "Retrouve vos dessins et animations enregistrés et les rouvre dans la scène de dessin.", "",
        [ExtensionPermission.DrawingsRead, ExtensionPermission.FilesRead, ExtensionPermission.ClipboardWrite],
        Command("dessins", "Rechercher dans les dessins", "Tapez le titre d’un dessin", ""));

    public static ExtensionManifest QuicklinksManifest { get; } = Manifest(Quicklinks, "Liens rapides",
        "Ouvre vos sites favoris et vos recherches enregistrées avec un mot-clé.", "",
        [ExtensionPermission.WebOpen, ExtensionPermission.ClipboardWrite],
        Command("liens", "Liens rapides", "Tapez le mot-clé d’un lien", ""));

    public static ExtensionManifest SnippetsManifest { get; } = Manifest(Snippets, "Extraits",
        "Insère vos textes enregistrés dans la fenêtre active, jamais dans un champ de mot de passe.", "",
        [ExtensionPermission.TextInsert, ExtensionPermission.ClipboardWrite],
        Command("extraits", "Extraits", "Tapez le nom ou le mot-clé d’un extrait", ""));

    public static ExtensionManifest FilesManifest { get; } = Manifest(Files, "Recherche de fichiers",
        "Cherche vos fichiers par l’index de Windows, hors des dossiers exclus.", "",
        [ExtensionPermission.FilesRead, ExtensionPermission.ClipboardWrite],
        Command("fichiers", "Rechercher des fichiers", "Tapez au moins deux lettres", ""));

    public static ExtensionManifest RoutinesManifest { get; } = Manifest(Routines, "Routines",
        "Enchaîne plusieurs actions autorisées (applications, sites, dossiers, notes) en une commande, avec aperçu et annulation.", "\uE945",
        [ExtensionPermission.AppsLaunch, ExtensionPermission.WebOpen, ExtensionPermission.FilesRead, ExtensionPermission.NotesWrite,
         ExtensionPermission.ClipboardWrite, ExtensionPermission.PleyApp],
        Command("lancer", "Lancer une routine", "Tapez le nom ou l’alias d’une routine", "\uE945", "routine"));

    public static ExtensionManifest SystemManifest { get; } = Manifest(SystemCommands, "Commandes système",
        "Ouvre des applications, des sites, des dossiers et des fichiers, et les fenêtres de PleyCompanion. Fournit les actions des routines.", "",
        [ExtensionPermission.AppsLaunch, ExtensionPermission.WebOpen, ExtensionPermission.FilesRead, ExtensionPermission.PleyApp,
         ExtensionPermission.ClipboardWrite, ExtensionPermission.SystemSettings, ExtensionPermission.SystemAudio,
         ExtensionPermission.SystemSession, ExtensionPermission.SystemInfo, ExtensionPermission.WindowsManage]);

    // MARK: - Actions

    /// <summary>The system extension's actions (apps, sites, folders, files, waiting, notices, PleyCompanion windows).</summary>
    public static IReadOnlyList<ActionDefinition> SystemActions(BuiltInServices services) =>
    [
        new("apps.open", "Ouvrir une application", "Lance une application installée, trouvée par son nom dans le menu Démarrer.", "",
            ExtensionPermission.AppsLaunch, (arguments, context, _) =>
            {
                var name = arguments["app"].Trim();
                if (services.Desktop is not { } desktop) return Task.FromResult(ActionResult.Failed("Indisponible."));
                context.Report($"Ouverture de {name}…");
                if (desktop.FindApplication(name) is not { } target) return Task.FromResult(ActionResult.Failed($"Application introuvable : « {name} »."));
                return Task.FromResult(desktop.LaunchApplication(target) ? ActionResult.Ok($"{target.DisplayName} ouverte.") : ActionResult.Failed($"{target.DisplayName} n’a pas pu être lancée."));
            })
        {
            Parameters = [new ActionParameter("app", "Application", ActionParameterKind.Application) { MaxLength = 120, Placeholder = "Visual Studio Code" }],
            Describe = arguments => $"Ouvrir l’application « {arguments["app"]} »",
        },
        new("web.open", "Ouvrir un site", "Ouvre une adresse http ou https dans le navigateur par défaut.", "",
            ExtensionPermission.WebOpen, (arguments, context, _) =>
            {
                if (services.Desktop is not { } desktop || !ExtensionTemplate.IsSafeUrl(arguments["url"], out var url)) return Task.FromResult(ActionResult.Failed("Adresse refusée."));
                context.Report($"Ouverture de {url!.Host}…");
                return Task.FromResult(desktop.OpenUrl(url) ? ActionResult.Ok() : ActionResult.Failed("Le navigateur n’a pas pu être ouvert."));
            })
        {
            Parameters = [new ActionParameter("url", "Adresse", ActionParameterKind.Url) { MaxLength = 2048, Placeholder = "https://" }],
            Describe = arguments => $"Ouvrir {arguments["url"]}",
        },
        new("folders.open", "Ouvrir un dossier", "Ouvre un dossier dans l’Explorateur de fichiers.", "",
            ExtensionPermission.FilesRead, (arguments, context, _) =>
            {
                var path = arguments["path"].Trim();
                if (services.Desktop is not { } desktop) return Task.FromResult(ActionResult.Failed("Indisponible."));
                if (!Directory.Exists(path)) return Task.FromResult(ActionResult.Failed($"Dossier introuvable : {path}"));
                context.Report($"Ouverture de {Path.GetFileName(path.TrimEnd('\\', '/'))}…");
                return Task.FromResult(desktop.OpenFolder(path) ? ActionResult.Ok() : ActionResult.Failed("Le dossier n’a pas pu être ouvert."));
            })
        {
            Parameters = [new ActionParameter("path", "Dossier", ActionParameterKind.Folder) { MaxLength = 260 }],
            Describe = arguments => $"Ouvrir le dossier {arguments["path"]}",
        },
        new("files.open", "Ouvrir un fichier", "Ouvre un document avec son application habituelle. Les programmes et les scripts sont refusés.", "",
            ExtensionPermission.FilesRead, (arguments, context, _) =>
            {
                var path = arguments["path"].Trim();
                if (services.Files is not { } files) return Task.FromResult(ActionResult.Failed("Indisponible."));
                if (ActionRegistry.IsExecutable(path)) return Task.FromResult(ActionResult.Failed("Les programmes et les scripts ne sont jamais ouverts par une action."));
                if (!File.Exists(path)) return Task.FromResult(ActionResult.Failed($"Fichier introuvable : {path}"));
                context.Report($"Ouverture de {Path.GetFileName(path)}…");
                files.Open(path);
                return Task.FromResult(ActionResult.Ok());
            })
        {
            Parameters = [new ActionParameter("path", "Fichier", ActionParameterKind.File) { MaxLength = 260 }],
            IsSensitive = true,
            Describe = arguments => $"Ouvrir le fichier {arguments["path"]}",
        },
        new("routine.wait", "Attendre", "Attend quelques secondes avant l’étape suivante (une application qui démarre).", "",
            ExtensionPermission.PleyApp, async (arguments, context, cancellation) =>
            {
                var seconds = Math.Clamp(arguments.Number("seconds", 1), 1, 60);
                context.Report($"Attente de {seconds} s…");
                await Task.Delay(TimeSpan.FromSeconds(seconds), cancellation).ConfigureAwait(false);
                return ActionResult.Ok();
            })
        {
            Parameters = [new ActionParameter("seconds", "Secondes", ActionParameterKind.Number) { Minimum = 1, Maximum = 60 }],
            Describe = arguments => $"Attendre {arguments["seconds"]} s",
        },
        new("pley.notice", "Afficher un message", "Affiche un court message dans la bulle de PleyCompanion.", "",
            ExtensionPermission.PleyApp, async (arguments, _, _) =>
            {
                if (services.ShowNotice is not { } show) return ActionResult.Failed("Indisponible.");
                await show(arguments["text"].Trim()).ConfigureAwait(false);
                return ActionResult.Ok();
            })
        {
            Parameters = [new ActionParameter("text", "Message", ActionParameterKind.Text) { MaxLength = 200 }],
            Describe = arguments => $"Afficher « {arguments["text"]} »",
        },
        new("pley.settings", "Ouvrir les paramètres de PleyCompanion", "Ouvre la fenêtre des paramètres.", "",
            ExtensionPermission.PleyApp, async (_, _, _) =>
            {
                if (services.OpenSettings is not { } open) return ActionResult.Failed("Indisponible.");
                await open().ConfigureAwait(false);
                return ActionResult.Ok();
            }),
        new("pley.dictation", "Lancer la dictée", "Démarre une dictée, comme le bouton de l’orbe.", "",
            ExtensionPermission.PleyApp, async (_, _, _) =>
            {
                if (services.StartDictation is not { } start) return ActionResult.Failed("Indisponible.");
                await start().ConfigureAwait(false);
                return ActionResult.Ok();
            }),
    ];

    /// <summary>The notes extension's actions.</summary>
    public static IReadOnlyList<ActionDefinition> NotesActions(BuiltInServices services) =>
    [
        new("notes.create", "Créer une note", "Crée une note Pley Notes avec un titre et un texte, puis l’ouvre.", "",
            ExtensionPermission.NotesWrite, async (arguments, context, _) =>
            {
                if (services.CreateNote is not { } create) return ActionResult.Failed("Indisponible.");
                context.Report("Création de la note…");
                return await create(arguments["title"].Trim(), arguments["text"]).ConfigureAwait(false)
                    ? ActionResult.Ok("Note créée.") : ActionResult.Failed("La note n’a pas pu être créée.");
            })
        {
            Parameters =
            [
                new ActionParameter("title", "Titre", ActionParameterKind.Text, Required: false) { MaxLength = 120 },
                new ActionParameter("text", "Texte", ActionParameterKind.Text, Required: false) { MaxLength = 20000 },
            ],
            Describe = arguments => arguments["title"].Trim().Length > 0 ? $"Créer la note « {arguments["title"].Trim()} »" : "Créer une note",
        },
    ];

    /// <summary>The clipboard extension's actions.</summary>
    public static IReadOnlyList<ActionDefinition> ClipboardActions(BuiltInServices services) =>
    [
        new("clipboard.copy", "Copier un texte", "Met un texte dans le presse-papiers.", "",
            ExtensionPermission.ClipboardWrite, async (arguments, _, _) =>
            {
                if (services.CopyText is not { } copy) return ActionResult.Failed("Indisponible.");
                await copy(arguments["text"]).ConfigureAwait(false);
                return ActionResult.Ok("Texte copié.");
            })
        {
            Parameters = [new ActionParameter("text", "Texte", ActionParameterKind.Text) { MaxLength = 20000 }],
            Describe = arguments => "Copier un texte dans le presse-papiers",
        },
    ];

    /// <summary>The launcher provider ids each built-in extension owns (Core/Launcher's ids, unchanged).</summary>
    public static IReadOnlyDictionary<string, string> ProviderOwners { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [LauncherProviderIds.Calculator] = Calculator,
        [LauncherProviderIds.Clipboard] = Clipboard,
        ["notes"] = Notes,
        ["drawings"] = Drawings,
        ["quicklinks"] = Quicklinks,
        ["snippets"] = Snippets,
        [LauncherProviderIds.Files] = Files,
        ["system"] = SystemCommands,
        ["windows"] = SystemCommands,
        ["audio"] = SystemCommands,
        ["routines"] = Routines,
        // Pley Tasks (0.14, Core/TaskAssistant/TaskActions.cs): added by the app with its actions.
        ["tasks"] = "pley.taches",
    };

    /// <summary>
    /// Adds every built-in extension to the host, with its actions. Providers given here are wrapped at once; the app
    /// usually passes none and lets <see cref="ExtensionHost.Adopt"/> wrap the providers it already registered.
    /// </summary>
    public static void AddAll(ExtensionHost host, BuiltInServices services,
        ILauncherProvider? calculator = null, ILauncherProvider? clipboard = null, ILauncherProvider? notes = null,
        ILauncherProvider? drawings = null, ILauncherProvider? quicklinks = null, ILauncherProvider? snippets = null,
        IAsyncLauncherProvider? files = null, IEnumerable<ILauncherProvider>? system = null)
    {
        host.AddBuiltIn(CalculatorManifest, Some(calculator));
        host.AddBuiltIn(ClipboardManifest, Some(clipboard), actions: ClipboardActions(services));
        host.AddBuiltIn(NotesManifest, Some(notes), actions: NotesActions(services));
        host.AddBuiltIn(DrawingsManifest, Some(drawings));
        host.AddBuiltIn(QuicklinksManifest, Some(quicklinks));
        host.AddBuiltIn(SnippetsManifest, Some(snippets));
        host.AddBuiltIn(FilesManifest, asyncProviders: files is null ? [] : [files]);
        host.AddBuiltIn(SystemManifest, system, actions: SystemActions(services));
        // Pley Tasks (0.14): its provider « tasks » is registered by TaskRemindersModule and adopted like the others.
        host.AddBuiltIn(TaskAssistant.TaskActions.Manifest,
            actions: TaskAssistant.TaskActions.Actions(() => TaskAssistant.TaskAssistantHub.Current, services.ShowNotice, openManager: null));
    }

    private static IEnumerable<ILauncherProvider> Some(ILauncherProvider? provider) => provider is null ? [] : [provider];
}
