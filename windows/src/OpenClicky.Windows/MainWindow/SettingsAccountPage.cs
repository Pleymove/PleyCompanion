// Ports Dictation/UI/SettingsAccountPage.swift, rebuilt in 0.15 as the « Fournisseurs IA » page: who answers and the
// backup the person may choose (never another paid service behind their back), each provider set up with how it is paid
// for, its model and its last real test (text, vision, streaming, tools), adding a key, the ChatGPT plan through Codex
// App Server and its official sign-in, and the voice keys folded at the bottom. The legacy OpenClicky account rows stay
// below for builds that turn hosted accounts on. The words and choices are in Core (ProviderPage, CodexPlan).

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenClicky.Core.Answers;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Settings;
using WpfUi = Wpf.Ui.Controls;

namespace OpenClicky.Windows.AppWindow;

internal sealed partial class SettingsRowFactory
{
    // MARK: - Fournisseurs IA

    /// <summary>What the provider rows remember between redraws: what is being tested, and the provider being added.</summary>
    private sealed class ProvidersState
    {
        public readonly HashSet<AnswerSource> Testing = [];
        public readonly Dictionary<AnswerSource, string> Notes = [];
        public ProviderKey NewProvider = ProviderKey.Anthropic;
        public string? AddStatus;
    }

    private readonly ProvidersState providersState = new();

    /// <summary>What the voice keys list remembers between redraws: the key being added, and what the last Test or Save said.</summary>
    private sealed class ProviderKeysState
    {
        public ProviderKey NewProvider = ProviderKey.ElevenLabs;
        public string? AddStatus;
        public readonly Dictionary<ProviderKey, string> RowStatus = [];
        public readonly HashSet<ProviderKey> Checking = [];
    }

    private readonly ProviderKeysState keysState = new();

    private UIElement? KeysRow(SettingsItem item, string query)
    {
        switch (item.Id)
        {
            case "providers.main":
            {
                Action<ProviderUsage.Answered>? onAnswered = null;
                var usageChanges = Changes.Event(changed =>
                {
                    onAnswered = _ => changed();
                    ProviderUsage.Shared.Changed += onAnswered;
                }, _ =>
                {
                    if (onAnswered is not null) ProviderUsage.Shared.Changed -= onAnswered;
                });
                return new LiveContent(() => ProvidersMainCard(item, query), Changes.Shell, usageChanges,
                    Changes.Of(services.Companion, nameof(ICompanionSettings.SelectedModel)));
            }
            case "providers.list":
            {
                LiveContent? list = null;
                list = new LiveContent(() => ProvidersList(query, () => list?.Rebuild()), Changes.Shell,
                    Changes.Of(services.Companion, nameof(ICompanionSettings.SelectedModel)));
                return list;
            }
            case "providers.add":
            {
                LiveContent? add = null;
                add = new LiveContent(() => ProviderAddRow(item, query, () => add?.Rebuild()), Changes.Shell);
                return add;
            }
            case "providers.claudeCode":
                return new LiveContent(() => ClaudeCodeNoticeRow(item, query), Changes.Shell);
            case "providers.codex":
                return new CodexPlanCard(item, query, services);
            case "providers.local":
                return new PleyLocalCard(item, query, services, actions);
            case "account.keys":
                LiveContent? keys = null;
                keys = new LiveContent(() => ProviderKeysList(query, () => keys?.Rebuild()), Changes.Shell, Changes.Of(Settings, nameof(Core.Dictation.DictationSettings.Region)));
                return keys;
            default:
                return null;
        }
    }

    /// <summary>The main provider, the backup, who answers now and who answered last.</summary>
    private UIElement ProvidersMainCard(SettingsItem item, string query)
    {
        var credentials = ProviderCredentials.Current();
        var mainPicker = Ui.Picker(ProviderPage.MainChoices(credentials), credentials.PreferredAnswerSource?.Id() ?? ProviderPage.AutomaticId, choice =>
        {
            OpenClickyConfiguration.Update(saved =>
            {
                saved.AnswerSource = ProviderPage.StoredMain(choice);
                // The backup is never the main provider itself.
                if (saved.AnswerFallbackSource == saved.AnswerSource) saved.AnswerFallbackSource = null;
            });
            ShellSettingsRevision.NoteChanged();
        }, 260, maxWidth: 340);
        var backupPicker = Ui.Picker(ProviderPage.BackupChoices(credentials), credentials.FallbackAnswerSource?.Id() ?? ProviderPage.NoBackupId, choice =>
        {
            OpenClickyConfiguration.Update(saved => saved.AnswerFallbackSource = ProviderPage.StoredBackup(choice));
            ShellSettingsRevision.NoteChanged();
        }, 260, maxWidth: 340);
        Ui.AutomationProperties(mainPicker, "Fournisseur principal");
        Ui.AutomationProperties(backupPicker, "Fournisseur de secours");

        var stack = new StackPanel();
        stack.Children.Add(Ui.Row("Fournisseur principal", "Il répond à vos questions. Automatique prend le premier configuré : vos clés, puis vos modèles locaux, puis ChatGPT.", query, mainPicker));
        stack.Children.Add(Ui.Divider());
        stack.Children.Add(Ui.Row("Secours", "Facultatif. Il ne répond que si le principal échoue avant d’avoir commencé sa réponse.", query, backupPicker));
        if (ProviderPage.BackupWarning(credentials) is { } warning)
        {
            var warningText = Ui.Text(warning, SettingsLook.CaptionSize, SettingsLook.Caution);
            warningText.Margin = new Thickness(0, 6, 0, 0);
            stack.Children.Add(warningText);
        }
        stack.Children.Add(Ui.Divider());
        var now = Ui.Text(ProviderPage.NowSentence(credentials), SettingsLook.CaptionSize, SettingsLook.TextPrimary);
        var last = Ui.Text(ProviderUsage.Sentence(ProviderUsage.Shared.Last), SettingsLook.CaptionSize, SettingsLook.TextSecondary);
        last.Margin = new Thickness(0, 2, 0, 0);
        stack.Children.Add(now);
        stack.Children.Add(last);
        return Ui.Card(stack);
    }

    /// <summary>Each provider set up: how it is paid for, its model, its last real test, and Tester / Retirer.</summary>
    private UIElement ProvidersList(string query, Action redraw)
    {
        var credentials = ProviderCredentials.Current();
        var shell = OpenClickyConfiguration.Settings;
        // The ChatGPT plan has its own card below, with its sign-in.
        var configured = ProviderPage.Configured(credentials).Where(source => source != AnswerSource.CodexPlan).ToList();
        var stack = new StackPanel();
        if (configured.Count == 0)
        {
            stack.Children.Add(Ui.Card(Ui.Row("Aucun fournisseur configuré",
                "Ajoutez une clé ci-dessous, connectez votre abonnement ChatGPT, ou activez un modèle local (Ollama, LM Studio) plus bas.", query, null)));
            return stack;
        }
        foreach (var source in configured) stack.Children.Add(ProviderCard(source, credentials, shell, query, redraw));
        return stack;
    }

    private UIElement ProviderCard(AnswerSource source, ProviderCredentials credentials, OpenClickyShellSettings shell, string query, Action redraw)
    {
        var anthropicModel = services.Companion.SelectedModel;
        var fingerprint = ProviderConnectionTest.Fingerprint(source, credentials);
        var currentModel = ProviderPage.EffectiveModel(source, shell, anthropicModel);
        // A test counts only for the key and the model it asked: another model is « Non testé » again.
        var status = ProviderPage.Status(ProviderCheckStore.Live.Current(source, fingerprint, currentModel), fingerprint, currentModel);
        var isTesting = providersState.Testing.Contains(source);

        var titleLine = new WrapPanel { Orientation = Orientation.Horizontal };
        titleLine.Children.Add(Ui.Highlighted(source.DisplayName(), query));
        var billing = Ui.Tag(source.BillingLabel(), isPositive: !source.MayBillPerUse());
        billing.Margin = new Thickness(8, 1, 0, 0);
        titleLine.Children.Add(billing);
        var state = Ui.Tag(isTesting ? "Test en cours" : ProviderPage.StateTag(status.State), isPositive: !isTesting && status.State == ProviderCheckState.Works);
        state.Margin = new Thickness(6, 1, 0, 0);
        titleLine.Children.Add(state);

        var lines = new StackPanel();
        lines.Children.Add(titleLine);
        var key = ProviderKeyFor(source) is { } providerKey && providerKey.SavedKey(shell) is { } saved ? $" · clé {ProviderKeys.Masked(saved)}" : "";
        var model = Ui.Text(ProviderPage.ModelSentence(source, shell, anthropicModel) + key, SettingsLook.CaptionSize, SettingsLook.TextSecondary);
        model.Margin = new Thickness(0, 2, 0, 0);
        lines.Children.Add(model);
        var sentence = providersState.Notes.TryGetValue(source, out var note) ? note : status.Sentence;
        var statusText = Ui.Text(sentence, SettingsLook.CaptionSize, status.State == ProviderCheckState.Failed ? SettingsLook.Danger : SettingsLook.TextSecondary);
        statusText.Margin = new Thickness(0, 2, 0, 0);
        lines.Children.Add(statusText);
        if (status.Capabilities is { } capabilities)
        {
            var capabilitiesText = Ui.Text(capabilities, SettingsLook.CaptionSize, SettingsLook.TextSecondary);
            capabilitiesText.Margin = new Thickness(0, 2, 0, 0);
            lines.Children.Add(capabilitiesText);
        }

        var testButton = Ui.Button(isTesting ? "Test en cours…" : "Tester", () => TestProvider(source, redraw), isEnabled: !isTesting,
            toolTip: "Deux vraies questions avec votre clé ou votre compte : une image à décrire, puis un outil à utiliser.");
        UIElement? modelControl = source switch
        {
            AnswerSource.Anthropic => Ui.Picker(new[] { ("claude-sonnet-4-6", "Sonnet"), ("claude-opus-4-6", "Opus") }, anthropicModel,
                services.Companion.SetSelectedModel, 120),
            _ when source.IsSelfHosted() => null, // its model is picked in « Modèles locaux », below
            AnswerSource.PleyLocal => null, // its model is installed and picked in its own card, above
            _ => ModelField(source, shell),
        };
        UIElement? removeButton = ProviderKeyFor(source) is { } removable
            ? Ui.Button("Retirer", () =>
            {
                if (!SheetWindow.Confirm(actions.OwnerWindow, Settings, $"Retirer la clé {removable.Title()} ?",
                        "Elle est supprimée de %LOCALAPPDATA%\\PleyCompanion\\shell.json. Gardez-en une copie si vous en aurez encore besoin.", "Retirer")) return;
                SaveKey(removable, null);
                ProviderCheckStore.Live.Forget(source);
                providersState.Notes.Remove(source);
                redraw();
            })
            : null;
        var controls = Ui.HStack(8, modelControl, testButton, removeButton);
        controls.Margin = new Thickness(0, 8, 0, 0);
        controls.HorizontalAlignment = HorizontalAlignment.Left;
        lines.Children.Add(controls);
        return Ui.Card(lines);
    }

    /// <summary>The model a key-based source asks, typed by the person; blank goes back to the default.</summary>
    private static UIElement ModelField(AnswerSource source, OpenClickyShellSettings shell)
    {
        var field = new WpfUi.TextBox
        {
            Width = 220,
            PlaceholderText = source.DefaultModel() ?? "Modèle",
            Text = ProviderPage.PickedModel(source, shell) ?? "",
            VerticalAlignment = VerticalAlignment.Center,
        };
        Ui.AutomationProperties(field, $"Modèle {source.DisplayName()}");
        void Save()
        {
            var typed = field.Text;
            if ((ProviderPage.PickedModel(source, OpenClickyConfiguration.Settings) ?? "") == typed.Trim()) return;
            OpenClickyConfiguration.Update(saved => ProviderPage.StoreModel(saved, source, typed));
            ShellSettingsRevision.NoteChanged();
        }
        field.LostFocus += (_, _) => Save();
        field.KeyDown += (_, arguments) => { if (arguments.Key == System.Windows.Input.Key.Enter) Save(); };
        return field;
    }

    private static ProviderKey? ProviderKeyFor(AnswerSource source) =>
        ProviderKeys.AllCases.Where(provider => provider.AnswerSource() == source).Select(provider => (ProviderKey?)provider).FirstOrDefault();

    private void TestProvider(AnswerSource source, Action redraw)
    {
        if (!providersState.Testing.Add(source)) return;
        providersState.Notes[source] = "Test en cours : deux questions avec votre clé ou votre compte…";
        redraw();
        _ = RunAsync();

        async Task RunAsync()
        {
            var check = await RunProviderCheckAsync(source, ProviderCredentials.Current(), services.Companion.SelectedModel);
            providersState.Testing.Remove(source);
            if (check is null) providersState.Notes[source] = "Le test n’a pas pu être lancé.";
            else providersState.Notes.Remove(source);
            redraw();
        }
    }

    /// <summary>
    /// A real test of `source` (ProviderConnectionTest, off the interface thread), kept with the fingerprint of what it
    /// tested. The person pressed « Tester »: their key or account is used for these two questions only.
    /// </summary>
    private static async Task<ProviderCheck?> RunProviderCheckAsync(AnswerSource source, ProviderCredentials credentials, string anthropicModel)
    {
        try
        {
            var shell = OpenClickyConfiguration.Settings;
            IReadOnlyDictionary<string, string> overrides = shell.AnswerModels is { } models ? new Dictionary<string, string>(models) : new Dictionary<string, string>();
            var model = ProviderPage.EffectiveModel(source, shell, anthropicModel);
            var fingerprint = ProviderConnectionTest.Fingerprint(source, credentials);
            var check = await Task.Run(() => ProviderConnectionTest.RunAsync(source, model, fingerprint,
                ProviderConnectionTest.ThroughClaudeAPI(source, credentials, anthropicModel, overrides)));
            await Task.Run(() => ProviderCheckStore.Live.Save(check));
            AppLog.Write($"providers: tested {source.Id()} works={check.Works} vision={check.Vision} streaming={check.Streaming} tools={check.Tools}");
            return check;
        }
        catch (Exception error)
        {
            AppLog.Write($"providers: test of {source.Id()} could not run ({error.GetType().Name})");
            return null;
        }
    }

    /// <summary>Adding a key-based provider: its key is saved, then tested at once.</summary>
    private UIElement ProviderAddRow(SettingsItem item, string query, Action redraw)
    {
        var shell = OpenClickyConfiguration.Settings;
        var unsaved = ProviderKeys.Unsaved(shell, Settings.Region).Where(provider => provider.AnswerSource() is not null).ToList();
        if (unsaved.Count == 0) return Ui.Card(Ui.Row("Chaque fournisseur a sa clé", providersState.AddStatus, query, null));
        if (!unsaved.Contains(providersState.NewProvider)) providersState.NewProvider = unsaved[0];
        var picker = Ui.Picker(unsaved.Select(provider => (provider, provider.Title())), providersState.NewProvider, provider =>
        {
            providersState.NewProvider = provider;
            providersState.AddStatus = null;
            redraw();
        }, 170);
        var picked = providersState.NewProvider;
        var keyField = new WpfUi.PasswordBox { Width = 180, PlaceholderText = picked.Placeholder(), VerticalAlignment = VerticalAlignment.Center };
        Ui.AutomationProperties(keyField, $"Clé {picked.Title()}");
        var addButton = Ui.Button("Ajouter et tester", () => { }, WpfUi.ControlAppearance.Primary, isEnabled: false);
        void Add()
        {
            var trimmed = keyField.Password.Trim();
            if (trimmed.Length == 0 || picked.AnswerSource() is not { } source) return;
            SaveKey(picked, trimmed);
            providersState.AddStatus = $"Clé {picked.Title()} enregistrée. Test en cours dans « Vos fournisseurs ».";
            // The list redraws from the settings change; the test runs right away so the state is real, not assumed.
            TestProvider(source, () => ShellSettingsRevision.NoteChanged());
        }
        keyField.PasswordChanged += (_, _) => addButton.IsEnabled = keyField.Password.Trim().Length > 0;
        keyField.KeyDown += (_, arguments) => { if (arguments.Key == System.Windows.Input.Key.Enter) Add(); };
        addButton.Click += (_, _) => Add();
        var link = ProviderCatalog.Descriptor(picked.AnswerSource()!.Value).SetupUrl is { } url
            ? Ui.LinkButton("Obtenir une clé ↗", () => Ui.OpenExternal(url))
            : null;
        var detail = providersState.AddStatus ?? $"{picked.Detail()} {picked.AnswerSource()!.Value.BillingLabel()}.";
        var stack = new StackPanel();
        stack.Children.Add(Ui.Row(item.Title, detail, query, Ui.HStack(8, picker, keyField, addButton)));
        if (link is not null)
        {
            link.Margin = new Thickness(0, 6, 0, 0);
            stack.Children.Add(link);
        }
        return Ui.Card(stack);
    }

    /// <summary>Only for an old shell.json with the Claude Code plan switched on: why it no longer answers, and the way out.</summary>
    private static UIElement ClaudeCodeNoticeRow(SettingsItem item, string query)
    {
        if (ProviderPage.ClaudeCodeNotice(OpenClickyConfiguration.Settings) is not { } notice) return new StackPanel();
        var off = Ui.Button("Désactiver l’ancien réglage", () =>
        {
            OpenClickyConfiguration.Update(saved => saved.UseClaudeCodePlan = false);
            ShellSettingsRevision.NoteChanged();
        });
        var key = Ui.Button("Obtenir une clé Anthropic ↗", () => Ui.OpenExternal(ProviderCatalog.AnthropicKeyUrl));
        return Ui.Card(Ui.VStack(8, Ui.TitleAndDetail(item.Title, notice, query), Ui.HStack(8, key, off)));
    }

    /// <summary>
    /// The ChatGPT plan through Codex App Server: installed or not, signed in with ChatGPT or not (OpenAI's own sign-in in
    /// the browser; Codex keeps the tokens), the model, the plan's usage, the real test, and the switch that lets it answer.
    /// </summary>
    private sealed class CodexPlanCard : ContentControl
    {
        private readonly SettingsItem item;
        private readonly string query;
        private readonly MainWindowServices services;
        private CodexPlanState? state;
        private bool isReading;
        private bool isTesting;
        private CancellationTokenSource? signIn;
        private string? note;

        public CodexPlanCard(SettingsItem item, string query, MainWindowServices services)
        {
            this.item = item;
            this.query = query;
            this.services = services;
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Render();
            Loaded += (_, _) =>
            {
                ShellSettingsRevision.Changed += OnShellChanged;
                if (state is null) _ = RefreshAsync();
            };
            Unloaded += (_, _) =>
            {
                ShellSettingsRevision.Changed -= OnShellChanged;
                // Leaving the page gives the browser sign-in up (Codex stops its own sign-in server too).
                signIn?.Cancel();
            };
        }

        private void OnShellChanged() => Dispatcher.BeginInvoke(Render);

        private async Task RefreshAsync()
        {
            isReading = true;
            Render();
            try { state = await Task.Run(() => CodexPlan.Live.ReadAsync()); }
            catch (Exception error)
            {
                AppLog.Write($"codex: state could not be read ({error.GetType().Name})");
                state = new CodexPlanState(true, null, [], null, "L’état de Codex n’a pas pu être lu.");
            }
            isReading = false;
            Render();
        }

        private async void SignIn()
        {
            signIn?.Cancel();
            using var cancellation = new CancellationTokenSource();
            signIn = cancellation;
            note = "Connexion en cours : terminez-la dans la page d’OpenAI ouverte dans votre navigateur.";
            Render();
            CodexSignInOutcome outcome;
            try
            {
                outcome = await Task.Run(() => CodexPlan.Live.SignInAsync(url => Dispatcher.BeginInvoke(() => Ui.OpenExternal(url)), cancellation.Token));
            }
            catch (Exception error)
            {
                AppLog.Write($"codex: sign-in failed ({error.GetType().Name})");
                outcome = new CodexSignInOutcome(false, "La connexion n’a pas pu démarrer.");
            }
            if (ReferenceEquals(signIn, cancellation)) signIn = null;
            note = outcome.SignedIn ? $"{outcome.Sentence} Activez « Utiliser » pour qu’il puisse répondre, puis testez-le." : outcome.Sentence;
            await RefreshAsync();
        }

        private async void Test()
        {
            isTesting = true;
            note = "Test en cours : deux questions sur votre abonnement, cela prend quelques secondes…";
            Render();
            // Tested even before « Utiliser » is on: the person pressed Tester, so the plan answers these two questions.
            var credentials = ProviderCredentials.Current() with { CodexPlanOn = true };
            var check = await RunProviderCheckAsync(AnswerSource.CodexPlan, credentials, services.Companion.SelectedModel);
            isTesting = false;
            note = check is null ? "Le test n’a pas pu être lancé." : null;
            await RefreshAsync();
        }

        private void Render()
        {
            var shell = OpenClickyConfiguration.Settings;
            var isOn = shell.UseCodexPlan == true;
            var credentials = ProviderCredentials.Current();
            var fingerprint = ProviderConnectionTest.Fingerprint(AnswerSource.CodexPlan, credentials with { CodexPlanOn = true });
            var currentModel = ProviderPage.EffectiveModel(AnswerSource.CodexPlan, shell, services.Companion.SelectedModel);
            var status = ProviderPage.Status(ProviderCheckStore.Live.Current(AnswerSource.CodexPlan, fingerprint, currentModel), fingerprint, currentModel);

            var titleLine = new WrapPanel { Orientation = Orientation.Horizontal };
            titleLine.Children.Add(Ui.Highlighted(item.Title, query));
            var billing = Ui.Tag(AnswerSource.CodexPlan.BillingLabel(), isPositive: true);
            billing.Margin = new Thickness(8, 1, 0, 0);
            titleLine.Children.Add(billing);
            if (state?.SignedInWithChatGpt == true)
            {
                var tag = Ui.Tag(isTesting ? "Test en cours" : ProviderPage.StateTag(status.State), isPositive: !isTesting && status.State == ProviderCheckState.Works);
                tag.Margin = new Thickness(6, 1, 0, 0);
                titleLine.Children.Add(tag);
            }

            var lines = new StackPanel();
            lines.Children.Add(titleLine);
            void Line(string? text, string brush = SettingsLook.TextSecondary)
            {
                if (string.IsNullOrEmpty(text)) return;
                var block = Ui.Text(text, SettingsLook.CaptionSize, brush);
                block.Margin = new Thickness(0, 2, 0, 0);
                lines.Children.Add(block);
            }
            Line(state is null || isReading ? "Lecture de l’état de Codex…" : CodexPlan.StateSentence(state));
            Line(CodexPlan.UsageSentence(state?.Usage), state?.Usage?.LimitReached == true ? SettingsLook.Caution : SettingsLook.TextSecondary);
            if (state?.SignedInWithChatGpt == true)
            {
                Line(ProviderPage.ModelSentence(AnswerSource.CodexPlan, shell, services.Companion.SelectedModel));
                Line(status.Sentence, status.State == ProviderCheckState.Failed ? SettingsLook.Danger : SettingsLook.TextSecondary);
                Line(status.Capabilities);
            }
            Line(note, SettingsLook.TextPrimary);

            var controls = new List<UIElement?>();
            if (state is { Installed: false })
            {
                controls.Add(Ui.Button("Installer Codex ↗", () => Ui.OpenExternal(ProviderCatalog.CodexInstallUrl), WpfUi.ControlAppearance.Primary));
                controls.Add(Ui.Button("Vérifier à nouveau", () => _ = RefreshAsync(), isEnabled: !isReading));
            }
            else if (state is { Installed: true } && !state.SignedInWithChatGpt)
            {
                controls.Add(signIn is null
                    ? Ui.Button("Se connecter avec ChatGPT", SignIn, WpfUi.ControlAppearance.Primary, isEnabled: !isReading && state.Problem is null)
                    : Ui.Button("Annuler la connexion", () => signIn?.Cancel()));
                controls.Add(Ui.Button("Vérifier à nouveau", () => _ = RefreshAsync(), isEnabled: !isReading && signIn is null));
            }
            else if (state?.SignedInWithChatGpt == true)
            {
                var picked = ProviderPage.PickedModel(AnswerSource.CodexPlan, shell) ?? "";
                var modelPicker = Ui.Picker(CodexPlan.ModelChoices(state.Models, picked), picked, choice =>
                {
                    OpenClickyConfiguration.Update(saved => ProviderPage.StoreModel(saved, AnswerSource.CodexPlan, choice));
                    ShellSettingsRevision.NoteChanged();
                }, 200, maxWidth: 260);
                Ui.AutomationProperties(modelPicker, "Modèle ChatGPT");
                controls.Add(modelPicker);
                controls.Add(Ui.Button(isTesting ? "Test en cours…" : "Tester", Test, isEnabled: !isTesting,
                    toolTip: "Deux vraies questions sur votre abonnement : une image à décrire, puis une action rapide."));
            }
            var useLabel = Ui.Text("Utiliser", SettingsLook.CaptionSize, SettingsLook.TextSecondary, wrap: false);
            var toggle = Ui.Toggle(isOn, newValue =>
            {
                OpenClickyConfiguration.Update(saved => saved.UseCodexPlan = newValue);
                ShellSettingsRevision.NoteChanged();
            }, isEnabled: state?.SignedInWithChatGpt == true || isOn);
            Ui.AutomationProperties(toggle, "Utiliser l’abonnement ChatGPT");
            controls.Add(useLabel);
            controls.Add(toggle);
            var controlRow = Ui.HStack(8, [.. controls]);
            controlRow.Margin = new Thickness(0, 8, 0, 0);
            controlRow.HorizontalAlignment = HorizontalAlignment.Left;
            lines.Children.Add(controlRow);

            var privacy = Ui.Text("Connexion officielle d’OpenAI dans votre navigateur : Codex garde la connexion, PleyCompanion ne voit ni votre mot de passe ni vos jetons. Les questions comptent dans les limites de votre abonnement ChatGPT ; Codex ne peut rien modifier sur ce PC.",
                SettingsLook.CaptionSize, SettingsLook.TextTertiary);
            privacy.Margin = new Thickness(0, 8, 0, 0);
            lines.Children.Add(privacy);
            Content = Ui.Card(lines);
        }
    }

    // MARK: - Clés des services vocaux

    /// <summary>
    /// The voice keys (and Spotify): one row per saved key (Test, Remove) and an "Add a key" row whose menu holds the
    /// providers without one. The AI providers' keys are in « Vos fournisseurs ».
    /// </summary>
    private StackPanel ProviderKeysList(string query, Action redraw)
    {
        var shell = OpenClickyConfiguration.Settings;
        var saved = ProviderKeys.Saved(shell).Where(provider => provider.AnswerSource() is null).ToList();
        var unsaved = ProviderKeys.Unsaved(shell, Settings.Region).Where(provider => provider.AnswerSource() is null).ToList();
        var stack = new StackPanel();
        foreach (var provider in saved)
        {
            var isChecking = keysState.Checking.Contains(provider);
            var detail = keysState.RowStatus.TryGetValue(provider, out var status) ? status : $"{provider.Detail()} {ProviderKeys.Masked(provider.SavedKey(shell)!)}";
            var testButton = Ui.Button(isChecking ? "Test en cours…" : "Tester", () => TestKey(provider, redraw), isEnabled: !isChecking,
                toolTip: provider == ProviderKey.Spotify ? "Rechercher un morceau" : "Lui faire dire un mot");
            var removeButton = Ui.Button("Retirer", () =>
            {
                if (!SheetWindow.Confirm(actions.OwnerWindow, Settings, $"Retirer la clé {provider.Title()} ?",
                        "Elle est supprimée de %LOCALAPPDATA%\\PleyCompanion\\shell.json. Gardez-en une copie si vous en aurez encore besoin.", "Retirer")) return;
                SaveKey(provider, null);
                keysState.RowStatus.Remove(provider);
                keysState.AddStatus = $"Clé {provider.Title()} retirée.";
                keysState.NewProvider = provider;
                redraw();
            });
            stack.Children.Add(Ui.Card(Ui.Row(provider.Title(), detail, query, Ui.HStack(8, testButton, removeButton))));
        }
        if (unsaved.Count == 0)
        {
            stack.Children.Add(Ui.Card(Ui.Row("Chaque service vocal a sa clé", keysState.AddStatus, query, null)));
            return stack;
        }
        if (!unsaved.Contains(keysState.NewProvider)) keysState.NewProvider = unsaved[0];
        var providerPicker = Ui.Picker(unsaved.Select(provider => (provider, provider.Title())), keysState.NewProvider, provider =>
        {
            keysState.NewProvider = provider;
            keysState.AddStatus = null;
            redraw();
        }, 170);
        var keyField = new WpfUi.PasswordBox { Width = 160, PlaceholderText = keysState.NewProvider.Placeholder(), VerticalAlignment = VerticalAlignment.Center };
        Ui.AutomationProperties(keyField, $"Clé {keysState.NewProvider.Title()}");
        var addButton = Ui.Button("Ajouter", () => { }, WpfUi.ControlAppearance.Primary, isEnabled: false);
        void Add()
        {
            var trimmed = keyField.Password.Trim();
            if (trimmed.Length == 0) return;
            var provider = keysState.NewProvider;
            SaveKey(provider, trimmed);
            keysState.AddStatus = null;
            if (ProviderKeys.Unsaved(OpenClickyConfiguration.Settings, Settings.Region).FirstOrDefault(next => next.AnswerSource() is null) is var next) keysState.NewProvider = next;
            // Find out straight away whether it works.
            TestKey(provider, redraw);
        }
        keyField.PasswordChanged += (_, _) => addButton.IsEnabled = keyField.Password.Trim().Length > 0;
        keyField.KeyDown += (_, arguments) => { if (arguments.Key == System.Windows.Input.Key.Enter) Add(); };
        addButton.Click += (_, _) => Add();
        stack.Children.Add(Ui.Card(Ui.Row("Ajouter une clé", keysState.AddStatus ?? keysState.NewProvider.Detail(), query,
            Ui.HStack(8, providerPicker, keyField, addButton))));
        return stack;
    }

    private static void SaveKey(ProviderKey provider, string? key)
    {
        OpenClickyConfiguration.Update(shell => provider.Store(shell, key));
        // A changed key is a changed credential: a live realtime session reconnects with it.
        // (Wired: the Mac posted credentialsChangedNotification here; the settings-file
        // watcher raises OpenClickyConfiguration.CredentialsChanged once it sees the write, and CompanionManager reconnects.)
        ShellSettingsRevision.NoteChanged();
    }

    private void TestKey(ProviderKey provider, Action redraw)
    {
        if (provider.SavedKey(OpenClickyConfiguration.Settings) is null) return;
        keysState.Checking.Add(provider);
        keysState.RowStatus[provider] = "Vérification…";
        redraw();
        _ = RunTestAsync();

        async Task RunTestAsync()
        {
            string sentence;
            try
            {
                // A voice key is checked by having it say one word.
                if (provider.SpeechVoiceId() is { } voiceId) sentence = await services.Services.TestVoiceKeyAsync(voiceId);
                // Spotify credentials are checked by looking one song up.
                else if (provider == ProviderKey.Spotify) sentence = await Core.Actions.MusicLookup.TestCredentialsAsync(provider.SavedKey(OpenClickyConfiguration.Settings));
                else sentence = "Enregistrée.";
            }
            catch (Exception error)
            {
                sentence = error.Message;
            }
            keysState.RowStatus[provider] = sentence;
            keysState.Checking.Remove(provider);
            redraw();
        }
    }

    // MARK: - Account

    private UIElement? AccountRow(SettingsItem item, string query)
    {
        switch (item.Id)
        {
            case "account.profile":
                return new AccountProfileRow(services, actions);
            case "account.plan":
                return new PlanSummaryRow(item, query);
            case "account.usage.offline":
                return Ui.Card(Ui.Row(item.Title, item.Detail, query, Ui.Tag("Gratuit", isPositive: true)));
            case "account.usage.sarvam":
                return Ui.Card(Ui.Row(item.Title, item.Detail, query, Ui.Button("Tableau de bord ↗", () => Ui.OpenExternal("https://dashboard.sarvam.ai"))));
            case "account.usage.backend":
                return new LiveContent(() =>
                {
                    var (detail, badge) = AccountRows.BackendEngineUsage(OpenClickyConfiguration.UsesOwnKeys, OpenClickyConfiguration.HasAccountToken);
                    var badgeText = Ui.Text(badge, 12, SettingsLook.TextSecondary, wrap: false);
                    badgeText.FontFamily = new FontFamily("Cascadia Mono, Consolas");
                    return Ui.Card(Ui.Row(item.Title, detail, query, badgeText));
                }, Changes.Shell);
            case "account.backendHost":
                return new LiveContent(() =>
                {
                    var button = Ui.Button("Afficher shell.json", () => Ui.RevealInExplorer(OpenClickyConfiguration.SettingsFilePath), toolTip: OpenClickyConfiguration.BackendBaseUrl);
                    return Ui.Card(Ui.Row(item.Title, OpenClickyConfiguration.BackendHostDescription, query, button));
                }, Changes.Shell);
            case "account.backendToken":
                return new LiveContent(() =>
                {
                    var token = Ui.Text(AccountRows.MaskedToken(OpenClickyConfiguration.Token), 12, SettingsLook.TextSecondary, wrap: false);
                    token.FontFamily = new FontFamily("Cascadia Mono, Consolas");
                    return Ui.Card(Ui.Row(item.Title, item.Detail, query, token));
                }, Changes.Shell);
            default:
                return null;
        }
    }

    /// <summary>The "Free allowance" row: the meter, or why there is none.</summary>
    private sealed class PlanSummaryRow : ContentControl
    {
        private readonly BillingStatusModel billing = new();
        private readonly SettingsItem item;
        private readonly string query;
        private bool showsDetails;

        public PlanSummaryRow(SettingsItem item, string query)
        {
            this.item = item;
            this.query = query;
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            billing.PropertyChanged += (_, _) => Dispatcher.BeginInvoke(Render);
            Render();
            Loaded += (_, _) =>
            {
                billing.Refresh();
                ShellSettingsRevision.Changed += OnShellChanged;
            };
            Unloaded += (_, _) => ShellSettingsRevision.Changed -= OnShellChanged;
        }

        private void OnShellChanged() => Dispatcher.BeginInvoke(() => { billing.Refresh(); Render(); });

        private void Render()
        {
            var state = AccountRows.PlanSummary(billing.Summary, billing.ErrorText, OpenClickyConfiguration.UsesOwnKeys, OpenClickyConfiguration.HasAccountToken);
            var header = new DockPanel();
            var trailing = Ui.Text(state.Trailing, 12, SettingsLook.TextSecondary, wrap: false);
            DockPanel.SetDock(trailing, Dock.Right);
            header.Children.Add(trailing);
            header.Children.Add(Ui.Highlighted(item.Title, query));
            var stack = new StackPanel();
            stack.Children.Add(header);
            if (state.FractionUsed is { } fraction)
            {
                stack.Children.Add(new ProgressBar { Maximum = 1, Value = fraction, Height = 4, Margin = new Thickness(0, 10, 0, 2) });
            }
            if (state.Caption is { } caption)
            {
                var captionText = Ui.Text(caption, SettingsLook.CaptionSize, SettingsLook.TextSecondary);
                captionText.Margin = new Thickness(0, 4, 0, 0);
                stack.Children.Add(captionText);
            }
            if (state.Details is { } details)
            {
                var expander = new Expander
                {
                    Header = Ui.Text("Détails", SettingsLook.CaptionSize, SettingsLook.TextSecondary),
                    Content = Ui.Text(details, SettingsLook.CaptionSize, SettingsLook.TextSecondary),
                    IsExpanded = showsDetails,
                    Margin = new Thickness(0, 6, 0, 0),
                };
                expander.Expanded += (_, _) => showsDetails = true;
                expander.Collapsed += (_, _) => showsDetails = false;
                stack.Children.Add(expander);
            }
            Content = Ui.Card(stack);
        }
    }
}
