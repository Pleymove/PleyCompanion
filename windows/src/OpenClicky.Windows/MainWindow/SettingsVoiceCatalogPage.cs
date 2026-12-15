// The dynamic voice catalog on the models pages, Handy-style: the catalog's header (sources, last check,
// « Actualiser », the models recommended for French with why), the full catalog of the models the
// public sources add (search, filters, real status of each: compatible, engine to come, too heavy…,
// quantization picker, download with a confirmation for the experimental or very large ones), and the
// storage card (folder, sizes, open, move to another drive with a verified copy). The decisions and texts
// are in Core (VoiceCatalogPresentation, VoiceRecommendations), tested there.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Settings;
using OpenClicky.Core.Speech;
using OpenClicky.Core.Speech.Catalog;
using WpfUi = Wpf.Ui.Controls;

namespace OpenClicky.Windows.AppWindow;

internal sealed partial class SettingsRowFactory
{
    /// <summary>The page shows this many catalog models, then « Afficher les N autres ».</summary>
    private const int CatalogPageSize = 20;

    private readonly Dictionary<string, string> chosenVariants = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> engineHardwareSummaries = new(StringComparer.Ordinal);
    private string catalogQuery = "";
    private CatalogFilter catalogFilter = CatalogFilter.All;
    private bool catalogShowAll;
    private bool catalogRefreshing;
    private string? modelsMoveProgress;
    /// <summary>The list's search, filter and picks changed (only the list redraws, not the header or the storage card).</summary>
    private event Action? CatalogUiChanged;
    /// <summary>A check of the sources started or ended.</summary>
    private event Action? CatalogHeaderChanged;
    /// <summary>The models folder is moving.</summary>
    private event Action? ModelsStorageChanged;

    private UIElement? VoiceCatalogRow(SettingsItem item, string query)
    {
        switch (item.Id)
        {
            case "voiceModel.stt.catalog":
                return CatalogHeader(VoiceModelKind.Stt, item, query);
            case "voiceModel.tts.catalog":
                return CatalogHeader(VoiceModelKind.Tts, item, query);
            case "voiceModel.stt.browse":
                return services.VoiceModels is { } runtime ? CatalogBrowser(runtime, item, query) : null;
            case "voiceModel.stt.storage":
            case "voiceModel.tts.storage":
                return services.VoiceModels is { } models ? StorageCard(models, item, query) : null;
            default:
                return null;
        }
    }

    private static VoiceCatalogStore CatalogStore
    {
        get
        {
            var store = VoiceCatalogStore.EnsureShared();
            // Start-up checks the sources; opening the page does it too when that check is old or never ran.
            if (VoiceCatalogStore.AutomaticRefreshAllowed) store.RefreshInBackgroundIfDue(TimeSpan.Zero);
            return store;
        }
    }

    private static HardwareProfile ThisPc
    {
        get
        {
            HardwareProfile.VideoProbe ??= () => Platform.GraphicsCards.Biggest() is { } card
                ? ((long)(card.MemoryGB * 1024 * 1024 * 1024), card.Name)
                : (null, null);
            return HardwareProfile.Current;
        }
    }

    private Func<Action, IDisposable>[] ListSources() =>
    [
        StoreChanges,
        Changes.Event(add => CatalogUiChanged += add, remove => CatalogUiChanged -= remove),
        Changes.Shell,
    ];

    private Func<Action, IDisposable>[] HeaderSources() =>
    [
        StoreChanges,
        Changes.Event(add => CatalogHeaderChanged += add, remove => CatalogHeaderChanged -= remove),
        Changes.Shell,
    ];

    private Func<Action, IDisposable>[] StorageSources() =>
    [
        Changes.Event(add => ModelsStorageChanged += add, remove => ModelsStorageChanged -= remove),
        Changes.Shell,
    ];

    /// <summary>The store's Changed event (raised on a background thread; LiveContent moves to the dispatcher).</summary>
    private static Func<Action, IDisposable> StoreChanges => changed =>
    {
        var store = VoiceCatalogStore.EnsureShared();
        void OnChanged(object? sender, EventArgs arguments) => changed();
        store.Changed += OnChanged;
        return new Unsubscriber(() => store.Changed -= OnChanged);
    };

    private sealed class Unsubscriber(Action dispose) : IDisposable
    {
        private Action? action = dispose;
        public void Dispose() => Interlocked.Exchange(ref action, null)?.Invoke();
    }

    // MARK: Header: sources, last check, recommendations

    private UIElement CatalogHeader(VoiceModelKind kind, SettingsItem item, string query) =>
        new LiveContent(() => BuildCatalogHeader(kind, item, query), HeaderSources());

    private UIElement BuildCatalogHeader(VoiceModelKind kind, SettingsItem item, string query)
    {
        var store = CatalogStore;
        var snapshot = store.Current;
        var body = new StackPanel();

        var refresh = Ui.Button(catalogRefreshing || store.IsRefreshing ? "Vérification…" : "Actualiser", () => _ = RefreshCatalogAsync());
        refresh.IsEnabled = !(catalogRefreshing || store.IsRefreshing);
        Ui.AutomationProperties(refresh, "Actualiser le catalogue des modèles");
        body.Children.Add(Ui.Row(item.Title,
            "Mis à jour tout seul depuis le catalogue public de Handy, vérifié (signature du registre npm, empreintes SHA-256). Aucun modèle n’est téléchargé sans votre accord.",
            query, refresh));

        var sources = string.Join(" · ", snapshot.Sources.Select(source => source.Name == "Handy"
            ? $"Handy {source.Version} ({source.Models} modèles)"
            : $"Modèles intégrés ({source.Models})"));
        var status = Ui.Text($"{VoiceCatalogPresentation.RefreshText(store.RefreshState)}\n{sources}", SettingsLook.CaptionSize, SettingsLook.TextTertiary);
        status.Margin = new Thickness(0, 6, 0, 0);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(status, System.Windows.Automation.AutomationLiveSetting.Polite);
        body.Children.Add(status);

        var automatic = Ui.Row("Chercher les nouveaux modèles au démarrage",
            "Une requête vers registry.npmjs.org, au plus une fois par jour, sans aucune donnée personnelle. Désactivée, seul « Actualiser » vérifie.",
            query, Ui.Toggle(VoiceCatalogStore.AutomaticRefreshAllowed, on => OpenClickyConfiguration.Update(shell => shell.VoiceCatalogAutoRefresh = on ? null : false)));
        automatic.Margin = new Thickness(0, 12, 0, 0);
        body.Children.Add(automatic);

        var picks = kind == VoiceModelKind.Stt
            ? VoiceRecommendations.Recognition(snapshot.Models, CanRunHere)
            : VoiceRecommendations.Synthesis(snapshot.Models);
        if (picks.Count > 0)
        {
            var title = Ui.Text(kind == VoiceModelKind.Stt ? "Recommandés pour le français" : "Voix recommandées",
                SettingsLook.RowTitleSize, SettingsLook.TextPrimary, FontWeights.SemiBold);
            title.Margin = new Thickness(0, 16, 0, 2);
            body.Children.Add(title);
            var why = Ui.Text(kind == VoiceModelKind.Stt
                    ? "Choisis à partir des mesures publiées (taux d’erreur FLEURS, vitesse), parmi les modèles qui tournent sur ce PC et autorisent l’usage professionnel."
                    : "Les voix de la configuration conseillée.",
                SettingsLook.CaptionSize, SettingsLook.TextSecondary);
            body.Children.Add(why);
            foreach (var pick in picks) body.Children.Add(RecommendationLine(pick, query));
        }
        return ModelPanel(body, item.Title);
    }

    private bool CanRunHere(VoiceCatalogModel model) =>
        InferenceEngineRegistry.Check(model, VoiceCatalogStore.AppVersionText).Support == EngineSupport.Supported
        && VoiceCatalogPresentation.Status(model, ThisPc, installed: false, VoiceCatalogStore.AppVersionText).Status != CatalogStatus.TooHeavy;

    private UIElement RecommendationLine(VoiceRecommendation pick, string query)
    {
        var model = pick.Model;
        var line = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel();
        var titleLine = new WrapPanel();
        var name = Ui.Highlighted(model.Name, query, SettingsLook.RowTitleSize, SettingsLook.TextPrimary, FontWeights.SemiBold);
        titleLine.Children.Add(name);
        var role = AccentTag(pick.Label);
        role.Margin = new Thickness(8, 2, 0, 0);
        titleLine.Children.Add(role);
        text.Children.Add(titleLine);
        var facts = model.Kind == VoiceModelKind.Stt
            ? $"{VoiceCatalogPresentation.AccuracyText(model)} · {VoiceCatalogPresentation.SpeedText(model)} · {VoiceCatalogPresentation.SizeOf(model)}"
            : $"{VoiceCatalogPresentation.AccuracyText(model)} · {VoiceCatalogPresentation.SpeedText(model)}";
        var caption = Ui.Text(facts, SettingsLook.CaptionSize, SettingsLook.TextSecondary);
        caption.Margin = new Thickness(0, 2, 0, 0);
        text.Children.Add(caption);
        line.Children.Add(text);

        if (RecommendationStatus(model) is { } status)
        {
            status.Margin = new Thickness(12, 0, 0, 0);
            status.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(status, 1);
            line.Children.Add(status);
        }
        Ui.AutomationProperties(line, model.Name, $"{pick.Label}. {facts}");
        return line;
    }

    /// <summary>« Installé » for a model on this PC, else nothing: its own card below has the download button.</summary>
    private FrameworkElement? RecommendationStatus(VoiceCatalogModel model)
    {
        if (services.VoiceModels is not { } runtime) return null;
        DownloadableVoiceModel? downloadable = model.Kind == VoiceModelKind.Stt
            ? CatalogModels.FindStt(model.Origin == VoiceCatalogModel.Origins.Handy ? CatalogModels.DefaultRunnableId(model) : model.Id) is { } stt
                ? runtime.FindRecognizer(stt) : null
            : VoiceModelCatalog.Synthesis.FirstOrDefault(tts => tts.Info.Id == model.Id) is { } voice ? runtime.FindVoice(voice.Choice) : null;
        return downloadable?.IsModelInstalled == true ? Ui.Tag("Installé", isPositive: true) : null;
    }

    private async Task RefreshCatalogAsync()
    {
        if (catalogRefreshing) return;
        catalogRefreshing = true;
        CatalogHeaderChanged?.Invoke();
        try
        {
            await Task.Run(() => VoiceCatalogStore.EnsureShared().RefreshAsync());
        }
        catch (Exception error)
        {
            AppLog.Write($"voice catalog: refresh from the page failed ({error.GetType().Name})");
        }
        finally
        {
            catalogRefreshing = false;
            CatalogHeaderChanged?.Invoke();
        }
    }

    // MARK: Full catalog: search, filters, one card per model

    private UIElement CatalogBrowser(VoiceModelRuntime runtime, SettingsItem item, string query)
    {
        var body = new StackPanel();
        body.Children.Add(Ui.Row(item.Title,
            "Tous les modèles de reconnaissance publiés par les sources, y compris ceux que cette version ne sait pas encore faire tourner, avec leur statut réel.",
            query, null));

        var search = new WpfUi.TextBox
        {
            PlaceholderText = "Rechercher un modèle, une langue, un éditeur…",
            Text = catalogQuery,
            MinWidth = 240,
            Margin = new Thickness(0, 12, 8, 0),
        };
        Ui.AutomationProperties(search, "Rechercher dans le catalogue");
        search.TextChanged += (_, _) =>
        {
            catalogQuery = search.Text ?? "";
            catalogShowAll = false;
            CatalogUiChanged?.Invoke();
        };
        var filter = Ui.Picker(Enum.GetValues<CatalogFilter>().Select(value => (value, VoiceCatalogPresentation.FilterLabel(value))), catalogFilter, value =>
        {
            catalogFilter = value;
            catalogShowAll = false;
            CatalogUiChanged?.Invoke();
        }, 150);
        filter.Margin = new Thickness(0, 12, 0, 0);
        var controls = new Grid();
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controls.Children.Add(search);
        Grid.SetColumn(filter, 1);
        controls.Children.Add(filter);
        body.Children.Add(controls);

        // Only the list redraws as the search changes: the box keeps its focus.
        body.Children.Add(new LiveContent(() => CatalogList(runtime), ListSources()));
        return ModelPanel(body, item.Title);
    }

    private UIElement CatalogList(VoiceModelRuntime runtime)
    {
        var hardware = ThisPc;
        var appVersion = VoiceCatalogStore.AppVersionText;
        var cards = CatalogStore.Current.Models
            .Where(model => model.Kind == VoiceModelKind.Stt && model.Origin != VoiceCatalogModel.Origins.BuiltIn)
            .Select(model => VoiceCatalogPresentation.Describe(Runnable(model), hardware, IsInstalled(model), appVersion))
            .Where(card => VoiceCatalogPresentation.Matches(card, catalogQuery, catalogFilter))
            .ToList();
        var ordered = VoiceCatalogPresentation.Ordered(cards);

        var list = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var count = Ui.Text(ordered.Count switch
        {
            0 => "Aucun modèle ne correspond.",
            1 => "1 modèle",
            _ => $"{ordered.Count} modèles",
        }, SettingsLook.CaptionSize, SettingsLook.TextTertiary);
        count.Margin = new Thickness(0, 0, 0, 8);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(count, System.Windows.Automation.AutomationLiveSetting.Polite);
        list.Children.Add(count);

        var shown = catalogShowAll ? ordered : ordered.Take(CatalogPageSize).ToList();
        foreach (var card in shown) list.Children.Add(CatalogEntryCard(runtime, card));
        if (shown.Count < ordered.Count)
        {
            list.Children.Add(Ui.Button($"Afficher les {ordered.Count - shown.Count} autres", () =>
            {
                catalogShowAll = true;
                CatalogUiChanged?.Invoke();
            }));
        }
        return list;
    }

    /// <summary>The entry narrowed to the quantization picked here, else the installed one, else the default.</summary>
    private VoiceCatalogModel Runnable(VoiceCatalogModel entry)
    {
        if (entry.Variants is not { Count: > 0 } variants) return entry;
        var slug = chosenVariants.GetValueOrDefault(entry.Id)
            ?? variants.Select(variant => HandyCatalog.Slug(variant.Name)).FirstOrDefault(candidate => VariantInstalled(entry, candidate))
            ?? HandyCatalog.SplitVariantId(CatalogModels.DefaultRunnableId(entry)).Variant;
        return slug is not null && CatalogModels.WithVariant(entry, slug) is { } runnable ? runnable : entry;
    }

    private static bool VariantInstalled(VoiceCatalogModel entry, string slug) =>
        CatalogModels.WithVariant(entry, slug) is { Download: { Files: [{ Path: { } path }] } download }
        && File.Exists(Path.Combine(OpenClickyPaths.ModelsDirectory, download.StorageFolder, path));

    private bool IsInstalled(VoiceCatalogModel entry)
    {
        var runnable = Runnable(entry);
        if (CatalogModels.Bind(runnable) is { } model) return model.Package.IsInstalled;
        return runnable.Download is { Files: [{ Path: { } path }] } download
            && File.Exists(Path.Combine(OpenClickyPaths.ModelsDirectory, download.StorageFolder, path));
    }

    private UIElement CatalogEntryCard(VoiceModelRuntime runtime, CatalogCard card)
    {
        var runnable = card.Model;
        var entryId = HandyCatalog.SplitVariantId(runnable.Id).ModelId;
        var entry = CatalogModels.FindEntry(entryId) ?? runnable;
        var item = new SettingsItem { Id = "voiceModel.stt." + runnable.Id, Title = entry.Name };
        UIElement? Footer() => CatalogFooter(entry, runnable, card);

        var downloadable = card.Status is CatalogStatus.Available or CatalogStatus.Installed or CatalogStatus.TooHeavy;
        if (downloadable && CatalogModels.Bind(runnable) is { } model && runtime.FindRecognizer(model) is { } recognizer)
        {
            bool Confirm() => ConfirmCatalogDownload(card);
            return new LiveContent(() => RecognizerCard(runtime, model, recognizer, item, catalogQuery, Confirm, Footer), RecognitionChanges(runtime, recognizer));
        }
        return VoiceCard(item, CatalogBindings.Info(runnable), catalogQuery, recognition: true, installed: card.Status == CatalogStatus.Installed,
            card.Tag, active: false, card.StatusText, primary: null, footer: Footer());
    }

    /// <summary>Asks before an experimental, very large or too heavy model: never downloaded without a yes.</summary>
    private bool ConfirmCatalogDownload(CatalogCard card)
    {
        if (!card.NeedsConfirmation && card.Status != CatalogStatus.TooHeavy) return true;
        var size = VoiceCatalogPresentation.SizeOf(card.Model);
        var reasons = new List<string>();
        if (card.Model.Tier == VoiceModelTier.Experimental) reasons.Add("Ce modèle est expérimental : il demande un PC puissant et peut être lent.");
        if (card.Status == CatalogStatus.TooHeavy) reasons.Add(card.StatusText);
        if (card.Memory is { } memory) reasons.Add(memory + ".");
        reasons.Add($"Le téléchargement fait {size}.");
        return SheetWindow.Confirm(actions.OwnerWindow, Settings, $"Télécharger {card.Model.Name} ?", string.Join("\n\n", reasons), "Télécharger");
    }

    /// <summary>Under a catalog card: the quantization picker, the memory against this PC, the publisher and the sources.</summary>
    private UIElement CatalogFooter(VoiceCatalogModel entry, VoiceCatalogModel runnable, CatalogCard card)
    {
        var footer = new StackPanel();
        if (entry.Variants is { Count: > 1 } variants)
        {
            var current = HandyCatalog.SplitVariantId(runnable.Id).Variant ?? "";
            var picker = Ui.Picker(variants.Select(variant => (HandyCatalog.Slug(variant.Name), $"{variant.Name} · {SizeText.Format(variant.File.Bytes)}")),
                current, slug =>
                {
                    chosenVariants[entry.Id] = slug;
                    CatalogUiChanged?.Invoke();
                }, 180);
            footer.Children.Add(Ui.Row("Version du modèle",
                "Les versions plus légères (Q4, Q5) prennent moins de place et de mémoire, au prix d’un peu de précision. Les mesures sont celles de la version de référence.",
                "", picker));
        }

        var facts = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, footer.Children.Count > 0 ? 10 : 0, 0, 0) };
        var memory = Ui.Text(card.Memory ?? "Mémoire nécessaire : non publiée", SettingsLook.CaptionSize, SettingsLook.TextSecondary);
        facts.Children.Add(Fact("", memory));
        facts.Children.Add(Fact("", Ui.Text(card.ProfessionalUse, SettingsLook.CaptionSize, SettingsLook.TextSecondary, wrap: false)));
        if (entry.Publisher is { Length: > 0 } publisher)
            facts.Children.Add(Fact("", Ui.Text(publisher, SettingsLook.CaptionSize, SettingsLook.TextSecondary, wrap: false)));
        footer.Children.Add(facts);
        EngineHardwareSummary(runnable, memory);

        if (entry.Notice is { Length: > 0 } notice)
        {
            var note = Ui.Text(notice, SettingsLook.CaptionSize, SettingsLook.TextSecondary);
            note.Margin = new Thickness(0, 6, 0, 0);
            footer.Children.Add(note);
        }

        var links = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        if (entry.Homepage is { Length: > 0 } homepage)
            links.Children.Add(Ui.LinkButton("Page du modèle", () => Ui.OpenExternal(homepage)));
        if (entry.Benchmarks.FirstOrDefault()?.Source is { Length: > 0 } source)
        {
            var link = Ui.LinkButton("Source des mesures", () => Ui.OpenExternal(source));
            link.Margin = new Thickness(16, 0, 0, 0);
            links.Children.Add(link);
        }
        if (links.Children.Count > 0) footer.Children.Add(links);
        return footer;
    }

    /// <summary>The engine's own reading of this PC (graphics memory, mode), when it gives one; computed once per model.</summary>
    private void EngineHardwareSummary(VoiceCatalogModel runnable, TextBlock target)
    {
        if (InferenceEngineRegistry.Find(runnable.Engine)?.HardwareSummary is not { } summary) return;
        if (engineHardwareSummaries.TryGetValue(runnable.Id, out var known))
        {
            if (known is not null) target.Text = known;
            return;
        }
        engineHardwareSummaries[runnable.Id] = null;
        _ = Task.Run(async () =>
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var text = await summary(runnable, timeout.Token).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(text)) return;
                await target.Dispatcher.InvokeAsync(() =>
                {
                    engineHardwareSummaries[runnable.Id] = text;
                    CatalogUiChanged?.Invoke();
                });
            }
            catch (Exception error)
            {
                AppLog.Write($"voice catalog: hardware summary failed for {runnable.Id} ({error.GetType().Name})");
            }
        });
    }

    /// <summary>Under every model card: the published accuracy (or naturalness) and speed, with their source.</summary>
    private static UIElement MeasuredFacts(VoiceCatalogModel? entry, bool recognition)
    {
        var facts = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var accuracy = entry is null
            ? recognition ? "Précision en français : non évaluée" : "Naturel : non évalué"
            : VoiceCatalogPresentation.AccuracyText(entry);
        var speed = entry is null ? "Vitesse : non évaluée" : VoiceCatalogPresentation.SpeedText(entry);
        facts.Children.Add(Fact("", Ui.Text(accuracy, SettingsLook.CaptionSize, SettingsLook.TextSecondary)));
        facts.Children.Add(Fact("", Ui.Text(speed, SettingsLook.CaptionSize, SettingsLook.TextSecondary)));
        var measure = entry?.Benchmarks.FirstOrDefault();
        var tip = measure is null
            ? "Aucune mesure publiée pour ce modèle."
            : string.Join(" · ", new[] { measure.Dataset, measure.Hardware, measure.Conditions, measure.Source }.Where(part => !string.IsNullOrWhiteSpace(part)));
        facts.ToolTip = tip;
        Ui.AutomationProperties(facts, $"{accuracy}. {speed}.", tip);
        return facts;
    }

    // MARK: Storage: the models folder, its size, moving it

    private UIElement StorageCard(VoiceModelRuntime runtime, SettingsItem item, string query) =>
        new LiveContent(() => BuildStorageCard(runtime, item, query), StorageSources());

    private UIElement BuildStorageCard(VoiceModelRuntime runtime, SettingsItem item, string query)
    {
        var folder = ModelStorage.CurrentFolder;
        var body = new StackPanel();
        var open = Ui.Button("Ouvrir le dossier", () =>
        {
            Directory.CreateDirectory(folder);
            Ui.RevealInExplorer(folder);
        });
        body.Children.Add(Ui.Row(item.Title, "Les modèles téléchargés restent sur ce PC. Rien n’est retéléchargé quand un modèle compatible est déjà présent.", query, open));

        var path = new TextBox
        {
            Text = folder,
            IsReadOnly = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            FontSize = SettingsLook.CaptionSize,
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap,
        };
        path.SetResourceReference(TextBox.ForegroundProperty, SettingsLook.TextSecondary);
        Ui.AutomationProperties(path, "Dossier des modèles", folder);
        body.Children.Add(path);

        var sizes = Ui.Text("Calcul de la place occupée…", SettingsLook.CaptionSize, SettingsLook.TextSecondary);
        sizes.Margin = new Thickness(0, 6, 0, 0);
        body.Children.Add(sizes);
        var installed = runtime.Models.Where(model => model.IsModelInstalled)
            .Select(model => (model.Info.Name, model.Package.Folder))
            .DistinctBy(model => model.Folder, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _ = Task.Run(() =>
        {
            var lines = installed.Select(model => (model.Name, Bytes: ModelStorage.SizeOf(model.Folder))).Where(model => model.Bytes > 0).ToList();
            var total = ModelStorage.SizeOf(folder);
            long? free = null;
            try { free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace; }
            catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException) { }
            var text = $"Total : {SizeText.Format(total)}{(free is { } space ? $" · {SizeText.Format(space)} libres sur ce disque" : "")}";
            if (lines.Count > 0) text += "\n" + string.Join("\n", lines.Select(line => $"{line.Name} : {SizeText.Format(line.Bytes)}"));
            sizes.Dispatcher.InvokeAsync(() => sizes.Text = text);
        });

        if (modelsMoveProgress is { } progress)
        {
            var moving = Ui.Text(progress, SettingsLook.CaptionSize, SettingsLook.TextPrimary);
            moving.Margin = new Thickness(0, 10, 0, 0);
            System.Windows.Automation.AutomationProperties.SetLiveSetting(moving, System.Windows.Automation.AutomationLiveSetting.Polite);
            body.Children.Add(moving);
        }
        else if (ModelStorage.StoredFolderApplied)
        {
            var change = Ui.Button("Changer de dossier…", () => _ = MoveModelsAsync(runtime, null));
            var reset = ModelStorage.IsDefaultFolder ? null : Ui.Button("Revenir au dossier par défaut", () => _ = MoveModelsAsync(runtime, OpenClickyPaths.DefaultModelsDirectory));
            var buttons = Ui.HStack(8, change, reset);
            buttons.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(buttons);
        }
        return ModelPanel(body, item.Title);
    }

    /// <summary>Moves every model to another folder: unloads them, copies and checks each file (or renames on the same drive), then switches.</summary>
    private async Task MoveModelsAsync(VoiceModelRuntime runtime, string? target)
    {
        // Reserved before the first question and kept until the switch is saved: no download or removal can start
        // meanwhile (Revue Codex), so nothing is written into the folder being left.
        using var lease = services.IsVoiceInputBusy() || runtime.AnyBusy ? null : ModelStorage.TryBeginMove();
        if (lease is null || runtime.AnyBusy)
        {
            MessageBox.Show(actions.OwnerWindow, "Arrêtez la dictée ou la conversation vocale, et attendez la fin des téléchargements, avant de déplacer les modèles.",
                "Dossier des modèles", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (target is null)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choisir où ranger les modèles vocaux", Multiselect = false };
            if (dialog.ShowDialog(actions.OwnerWindow) != true || string.IsNullOrWhiteSpace(dialog.FolderName)) return;
            target = ModelStorage.TargetFor(dialog.FolderName);
        }
        var current = ModelStorage.CurrentFolder;
        var size = await Task.Run(() => ModelStorage.SizeOf(current));
        if (ModelStorage.CheckTarget(current, target, size) is { } problem)
        {
            MessageBox.Show(actions.OwnerWindow, problem, "Dossier des modèles", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!SheetWindow.Confirm(actions.OwnerWindow, Settings, "Déplacer les modèles ?",
                $"Les modèles ({SizeText.Format(size)}) seront copiés dans {target} et vérifiés fichier par fichier, puis retirés de l’ancien dossier. Rien n’est retéléchargé.",
                "Déplacer")) return;

        modelsMoveProgress = "Préparation du déplacement…";
        ModelsStorageChanged?.Invoke();
        var shownPercent = -1;
        var progress = new Progress<ModelMoveProgress>(step =>
        {
            var percent = (int)(step.Fraction * 100);
            if (percent == shownPercent) return;
            shownPercent = percent;
            modelsMoveProgress = $"Déplacement des modèles… {percent} %";
            ModelsStorageChanged?.Invoke();
        });
        string? outcome = null;
        try
        {
            await runtime.UnloadAllAsync();
            // Pley Local: llama-server keeps its model open, so it stops before the folder moves.
            if (Core.LocalLlm.PleyLocalRuntime.Supervisor is { } localLlm) await localLlm.StopAsync();
            await Task.Run(() => ModelStorage.MoveAsync(current, target, progress, CancellationToken.None));
            if (!ModelStorage.SaveFolder(target))
            {
                // The settings were not written: the next start would look in the old place, so the move is undone.
                var restored = await Task.Run(() => ModelStorage.UndoMove(current, target));
                outcome = restored
                    ? $"Le déplacement est annulé : le fichier de réglages n’a pas pu être enregistré. Les modèles restent dans {current}."
                    : $"Le fichier de réglages n’a pas pu être enregistré et les modèles n’ont pas pu être remis à leur place. Ils sont dans {target} : déplacez ce dossier vers {current} avant de relancer PleyCompanion.";
            }
            else
            {
                var removed = await Task.Run(() => ModelStorage.RemoveOld(current));
                if (!removed) outcome = $"Les modèles sont dans {target}. Une partie de l’ancien dossier était en cours d’utilisation et n’a pas été supprimée : {current}";
            }
        }
        catch (Exception error)
        {
            AppLog.Write($"models: move failed ({error.GetType().Name})");
            outcome = $"Le déplacement n’a pas abouti. Les modèles restent dans {current}. {error.Message}";
        }
        finally
        {
            modelsMoveProgress = null;
            lease.Dispose();
            runtime.RefreshInstalledStates();
            _ = LocalLlm.PleyLocalHost.RefreshReadinessAsync();
            ShellSettingsRevision.NoteChanged();
            ModelsStorageChanged?.Invoke();
        }
        if (outcome is not null) MessageBox.Show(actions.OwnerWindow, outcome, "Dossier des modèles", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>A card of the models page (the same fill and outline as a model's card).</summary>
    private static Border ModelPanel(UIElement content, string name)
    {
        var card = new Border
        {
            Child = content,
            Padding = new Thickness(18, 16, 18, 16),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 10),
        };
        card.SetResourceReference(Border.BackgroundProperty, SettingsLook.ModelCard);
        card.SetResourceReference(Border.BorderBrushProperty, SettingsLook.CardStroke);
        Ui.AutomationProperties(card, name);
        return card;
    }
}
