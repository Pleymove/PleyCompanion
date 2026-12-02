// The voice model manager (Reconnaissance vocale, Synthèse vocale), redrawn after Handy's model list
// in 0.12.7: one card per model with its badges (in use, installed, recommended), what it is, its
// languages and size, indicative accuracy (or naturalness) and speed bars, the download's progress,
// and its actions; the model in use is outlined in violet. Removing a model asks first.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Settings;
using OpenClicky.Core.Speech;
using OpenClicky.Windows.Platform;
using WpfUi = Wpf.Ui.Controls;

namespace OpenClicky.Windows.AppWindow;

internal sealed partial class SettingsRowFactory
{
    private readonly AudioPlayer localPreviewPlayer = new();
    private CancellationTokenSource? localPreview;

    private UIElement? VoiceModelRow(SettingsItem item, string query)
    {
        if (!item.Id.StartsWith("voiceModel.", StringComparison.Ordinal)) return null;
        if (item.Id == "voiceModel.stt.test") return Ui.Card(new VoiceDiagnosticsRow(item, query, services, transcriptionOnly: true));
        if (services.VoiceModels is not { } runtime)
            return Ui.Card(Ui.Row(item.Title, "Moteur indisponible dans ce contexte.", query, null));
        if (item.Id == "voiceModel.stt.moonshine")
            return new LiveContent(() => MoonshineCard(runtime, item, query), RecognitionChanges(runtime));

        var id = item.Id[(item.Id.LastIndexOf('.') + 1)..];
        if (VoiceModelCatalog.Recognition.FirstOrDefault(model => model.Info.Id == id) is { } stt
            && runtime.FindRecognizer(stt) is { } recognizer)
            return new LiveContent(() => RecognizerCard(runtime, stt, recognizer, item, query), RecognitionChanges(runtime, recognizer));

        if (VoiceModelCatalog.Synthesis.FirstOrDefault(model => model.Info.Id == id) is { } tts
            && runtime.FindVoice(tts.Choice) is { } voice)
            return new LiveContent(() => SynthesisCard(runtime, voice, item, query), Changes.Of(voice), Changes.Shell);

        return null;
    }

    private Func<Action, IDisposable>[] RecognitionChanges(VoiceModelRuntime runtime, ParakeetDictation? rowModel = null) =>
    [
        Changes.Shell,
        Changes.Of(Settings, nameof(DictationSettings.Engine), nameof(DictationSettings.LanguageCode)),
        .. runtime.Models.OfType<ParakeetDictation>().Select(model =>
            model == rowModel ? Changes.Of(model) : Changes.WhenChanged(model, () => model.IsModelInstalled)),
    ];

    private UIElement MoonshineCard(VoiceModelRuntime runtime, SettingsItem item, string query)
    {
        var model = VoiceModelCatalog.Moonshine;
        var installed = MoonshineFacts.IsInstalled;
        var active = ActiveRecognitionRoles(model.Id, DictationEngineChoice.Moonshine, MoonshineFacts.Hears, installed);
        var canUse = MoonshineFacts.Hears(Settings.Language.BareCode) && MoonshineFacts.Hears(ReplyLanguage.CurrentCode);
        var selected = Settings.Engine == DictationEngineChoice.Moonshine && OpenClickyConfiguration.Settings.TranscriptionProvider == "moonshine";
        var activate = installed && canUse && !selected
            ? Ui.Button("Utiliser", () => SetRecognition(() => runtime.SelectMoonshine(Settings)), WpfUi.ControlAppearance.Primary)
            : null;
        var detail = installed && !canUse
            ? "Sélectionnez l’anglais pour l’assistant et l’anglais ou la détection automatique pour la dictée."
            : null;
        return VoiceCard(item, model, query, recognition: true, installed, installed ? (active.Any ? active.Label : null) : "Indisponible dans ce build",
            active.Any, detail, activate);
    }

    private UIElement RecognizerCard(VoiceModelRuntime runtime, LocalSttModel model, ParakeetDictation recognizer,
        SettingsItem item, string query)
    {
        var selected = ParakeetDictation.SelectedModel == model;
        var installed = recognizer.IsModelInstalled;
        var active = ActiveRecognitionRoles(model.Info.Id, selected ? DictationEngineChoice.Parakeet : null, model.Hears, installed);
        var canUse = model.Hears(Settings.Language.BareCode) && model.Hears(ReplyLanguage.CurrentCode);
        var pinned = selected && Settings.Engine == DictationEngineChoice.Parakeet && OpenClickyConfiguration.Settings.TranscriptionProvider == "parakeet";
        var activate = installed && canUse && !pinned
            ? Ui.Button("Utiliser", () => SetRecognition(() => runtime.SelectRecognizer(model, Settings)), WpfUi.ControlAppearance.Primary)
            : null;
        var detail = installed && !canUse ? VoiceModelPresentation.LanguageMismatch(model.Info) : null;
        return DownloadCard(recognizer, item, query, recognition: true, active.Any ? active.Label : null, active.Any, activate, detail,
            () => SetRecognition(() => _ = runtime.RemoveRecognizerAsync(model)));
    }

    private (string Label, bool Any) ActiveRecognitionRoles(string id, DictationEngineChoice? engine,
        Func<string?, bool> hears, bool installed)
    {
        var dictation = installed && Settings.Engine == engine && hears(Settings.Language.BareCode);
        var assistant = installed && services.AssistantLocalSttId() == id;
        return (dictation, assistant) switch
        {
            (true, true) => ("Actif · dictée et assistant", true),
            (true, false) => ("Actif · dictée", true),
            (false, true) => ("Actif · assistant", true),
            _ => ("Installé", false),
        };
    }

    private void SetRecognition(Action select)
    {
        if (services.IsVoiceInputBusy())
        {
            MessageBox.Show(actions.OwnerWindow, "Arrêtez la dictée ou la conversation vocale avant de changer de modèle.",
                "Reconnaissance vocale", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        select();
        ShellSettingsRevision.NoteChanged();
    }

    private UIElement SynthesisCard(VoiceModelRuntime runtime, LocalSpeechVoice voice, SettingsItem item, string query)
    {
        var model = voice.Model;
        var language = ReplyLanguage.CurrentCode;
        var installed = voice.IsModelInstalled;
        var active = installed && SpeechVoiceChoices.Current() == model.Choice;
        var canUse = model.SpeakerFor(language, null) is not null;
        var activate = installed && canUse && OpenClickyConfiguration.Settings.SpeechVoice != model.Choice.StoredValue()
            ? Ui.Button("Utiliser", () =>
            {
                runtime.SelectVoice(model);
                ShellSettingsRevision.NoteChanged();
            }, WpfUi.ControlAppearance.Primary)
            : null;
        var detail = installed && !canUse ? "Pour activer cette voix, sélectionnez une langue prise en charge dans Clicky." : null;
        var preview = installed && !voice.State.IsBusy ? VoicePreview(voice, canUse ? language : "fr") : null;
        return DownloadCard(voice, item, query, recognition: false, active ? "Actif · assistant" : null, active, activate, detail, footer: preview);
    }

    private UIElement VoicePreview(LocalSpeechVoice voice, string language)
    {
        var message = Ui.Text("", SettingsLook.CaptionSize, SettingsLook.TextSecondary);
        message.Visibility = Visibility.Collapsed;
        message.Margin = new Thickness(0, 8, 0, 0);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(message, System.Windows.Automation.AutomationLiveSetting.Polite);
        CancellationTokenSource? here = null;
        Button? listen = null;

        async Task PreviewAsync()
        {
            if (here is not null)
            {
                here.Cancel();
                return;
            }
            localPreview?.Cancel();
            using var preview = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            here = localPreview = preview;
            listen!.Content = "Arrêter";
            message.Text = "Préparation de l’aperçu…";
            message.Visibility = Visibility.Visible;
            try
            {
                var audio = await voice.AudioAsync(ReplyLanguage.PreviewSentence(language), language, preview.Token);
                message.Visibility = Visibility.Collapsed;
                await localPreviewPlayer.PlayToCompletionAsync(audio, preview.Token);
            }
            catch (OperationCanceledException) when (preview.IsCancellationRequested)
            {
                message.Visibility = Visibility.Collapsed;
            }
            catch (Exception error)
            {
                AppLog.Write($"voice preview ({voice.Info.Id}): {error.Message}");
                message.Text = "Impossible de lire cet aperçu. " + error.Message;
                message.Visibility = Visibility.Visible;
            }
            finally
            {
                if (localPreview == preview) localPreview = null;
                here = null;
                listen.Content = "Écouter";
                if (SpeechVoiceChoices.Current() != voice.Model.Choice) _ = voice.UnloadAsync();
            }
        }

        listen = Ui.Button("Écouter", () => _ = PreviewAsync());
        UIElement? speakers = null;
        if (voice.Model.Choice == SpeechVoiceChoice.Kokoro)
        {
            var options = services.Services.KokoroSpeakers(language);
            if (options.Count > 1)
            {
                speakers = Ui.Picker(options.Select(option => (option.Id, option.Title)),
                    services.Services.CurrentKokoroSpeaker(language) ?? "", id =>
                    {
                        if (int.TryParse(id, out var speaker))
                            OpenClickyConfiguration.Update(shell => shell.KokoroSpeaker = speaker);
                    }, 160);
            }
        }
        var body = new StackPanel();
        body.Children.Add(Ui.Row("Aperçu", language == "fr" ? "Extrait en français" : $"Extrait · {ReplyLanguage.EnglishName(language)}", "",
            Ui.HStack(8, speakers, listen)));
        body.Children.Add(message);
        body.Unloaded += (_, _) => here?.Cancel();
        body.IsVisibleChanged += (_, _) => { if (!body.IsVisible) here?.Cancel(); };
        return body;
    }

    private UIElement DownloadCard(DownloadableVoiceModel model, SettingsItem item, string query, bool recognition,
        string? activeLabel, bool active, UIElement? activate, string? detail, Action? remove = null, UIElement? footer = null)
    {
        var installed = model.IsModelInstalled;
        string? status = installed ? activeLabel : null;
        UIElement? primary = installed ? activate : Ui.Button("Télécharger", model.Download, WpfUi.ControlAppearance.Primary);
        UIElement? secondary = installed ? RemoveButton(model.Info, remove ?? (() => _ = model.RemoveAsync())) : null;
        ProgressBar? progress = null;
        string? progressText = null;
        switch (model.State)
        {
            case ModelInstallState.DownloadingState download:
                progressText = VoiceModelPresentation.DownloadProgress(download.Fraction, model.Info.Size);
                progress = new ProgressBar { Minimum = 0, Maximum = 1, Value = download.Fraction, Height = 4 };
                primary = Ui.Button("Annuler", model.CancelDownload);
                secondary = null;
                footer = null;
                break;
            case ModelInstallState.UnpackingState:
                progressText = "Vérification et extraction…";
                progress = new ProgressBar { IsIndeterminate = true, Height = 4 };
                primary = Ui.Button("Annuler", model.CancelDownload);
                secondary = null;
                footer = null;
                break;
            case ModelInstallState.RemovingState:
                progressText = "Suppression…";
                primary = null;
                secondary = null;
                footer = null;
                break;
            case ModelInstallState.FailedState failure:
                detail = installed ? failure.Message : $"Échec du téléchargement. {failure.Message}";
                if (!installed) primary = Ui.Button("Réessayer", model.Download, WpfUi.ControlAppearance.Primary);
                break;
        }

        return VoiceCard(item, model.Info, query, recognition, installed, status, active, detail, primary, secondary, progress, progressText, footer);
    }

    /// <summary>The bin beside a model's main button: asks before freeing the space, since the model must be downloaded again.</summary>
    private UIElement RemoveButton(VoiceModelInfo model, Action remove)
    {
        var glyph = new TextBlock { Text = "\uE74D", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14 };
        var button = new WpfUi.Button
        {
            Content = glyph,
            Appearance = WpfUi.ControlAppearance.Secondary,
            Padding = new Thickness(9, 7, 9, 7),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = "Supprimer de ce PC",
        };
        Ui.AutomationProperties(button, $"Supprimer {model.Name}");
        button.Click += (_, _) =>
        {
            if (!SheetWindow.Confirm(actions.OwnerWindow, Settings, $"Supprimer {model.Name} ?",
                    VoiceModelPresentation.RemovalQuestion(model), "Supprimer", "Annuler")) return;
            remove();
        };
        return button;
    }

    private static UIElement VoiceCard(SettingsItem item, VoiceModelInfo model, string query, bool recognition, bool installed, string? status,
        bool active, string? detail, UIElement? primary, UIElement? secondary = null, ProgressBar? progress = null, string? progressText = null,
        UIElement? footer = null)
    {
        // Title line: the name, then its badges; the actions on the right.
        var titleLine = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var name = Ui.Highlighted(item.Title, query, 15, SettingsLook.TextPrimary, FontWeights.SemiBold);
        name.VerticalAlignment = VerticalAlignment.Center;
        titleLine.Children.Add(name);
        var badges = VoiceModelPresentation.Badges(model, installed, status);
        foreach (var badge in badges)
        {
            var tag = badge == "Recommandé" ? AccentTag(badge) : Ui.Tag(badge, isPositive: active && badge == status);
            tag.Margin = new Thickness(8, 2, 0, 0);
            titleLine.Children.Add(tag);
        }

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 160 });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(titleLine);
        var engine = Ui.Highlighted(model.Detail, query, SettingsLook.CaptionSize, SettingsLook.TextSecondary);
        engine.Margin = new Thickness(0, 3, 0, 0);
        text.Children.Add(engine);
        header.Children.Add(text);
        if (primary is not null || secondary is not null)
        {
            var buttons = Ui.HStack(8, primary, secondary);
            buttons.Margin = new Thickness(16, 0, 0, 0);
            buttons.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(buttons, 1);
            header.Children.Add(buttons);
        }

        var body = new StackPanel();
        body.Children.Add(header);

        // Facts: languages, size and licence (with its restriction, if any), then the two bars.
        var facts = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        facts.Children.Add(Fact("\uE774", Ui.Highlighted(model.Languages, query, SettingsLook.CaptionSize, SettingsLook.TextSecondary)));
        facts.Children.Add(Fact("\uEDA2", Ui.Text(model.Size, SettingsLook.CaptionSize, SettingsLook.TextSecondary, wrap: false)));
        if (VoiceModelPresentation.LicenseFact(model) is { } license)
            facts.Children.Add(Fact("\uE8A5", Ui.Text(license, SettingsLook.CaptionSize, SettingsLook.TextSecondary, wrap: false)));
        body.Children.Add(facts);
        if (VoiceModelPresentation.LicenseNote(model) is { } licenseNote)
        {
            var restriction = Ui.Text(licenseNote, SettingsLook.CaptionSize, SettingsLook.TextSecondary);
            restriction.Margin = new Thickness(0, 4, 0, 0);
            body.Children.Add(restriction);
        }
        if (model.Quality > 0 || model.Speed > 0)
        {
            var scores = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            scores.Children.Add(ScoreBar(VoiceModelPresentation.QualityLabel(recognition), model.Quality));
            scores.Children.Add(ScoreBar(VoiceModelPresentation.SpeedLabel, model.Speed));
            body.Children.Add(scores);
        }

        if (progress is not null || progressText is not null)
        {
            var progressArea = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            if (progress is not null) progressArea.Children.Add(progress);
            if (progressText is not null)
            {
                var line = Ui.Text(progressText, SettingsLook.CaptionSize, SettingsLook.TextSecondary, wrap: false);
                line.Margin = new Thickness(0, progress is null ? 0 : 6, 0, 0);
                System.Windows.Automation.AutomationProperties.SetLiveSetting(line, System.Windows.Automation.AutomationLiveSetting.Polite);
                progressArea.Children.Add(line);
            }
            body.Children.Add(progressArea);
        }
        if (!string.IsNullOrWhiteSpace(detail))
        {
            var note = Ui.Text(detail, SettingsLook.CaptionSize, SettingsLook.TextSecondary);
            note.Margin = new Thickness(0, 10, 0, 0);
            body.Children.Add(note);
        }
        if (footer is not null)
        {
            var hairline = new Border { Height = 1, Margin = new Thickness(0, 14, 0, 12) };
            hairline.SetResourceReference(Border.BackgroundProperty, SettingsLook.Divider);
            body.Children.Add(hairline);
            body.Children.Add(footer);
        }

        var card = new Border
        {
            Child = body,
            Padding = new Thickness(18, 16, 18, 16),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(active ? 1.5 : 1),
            Margin = new Thickness(0, 0, 0, 10),
        };
        card.SetResourceReference(Border.BackgroundProperty, SettingsLook.ModelCard);
        card.SetResourceReference(Border.BorderBrushProperty, active ? SettingsLook.ModelCardActiveStroke : SettingsLook.CardStroke);
        Ui.AutomationProperties(card, item.Title, string.Join(", ", badges));
        return card;
    }

    /// <summary>"Recommandé": violet text on a soft violet tag.</summary>
    private static Border AccentTag(string text)
    {
        var label = Ui.Text(text, SettingsLook.MicroSize, SettingsLook.Accent, FontWeights.SemiBold, wrap: false);
        var tag = new Border { Child = label, Padding = new Thickness(6, 1, 6, 2), CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center };
        tag.SetResourceReference(Border.BackgroundProperty, SettingsLook.AccentTint);
        return tag;
    }

    /// <summary>A small glyph and its fact (the languages, the size).</summary>
    private static StackPanel Fact(string glyph, TextBlock value)
    {
        var icon = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, Margin = new Thickness(0, 1, 6, 0) };
        icon.SetResourceReference(TextBlock.ForegroundProperty, SettingsLook.TextTertiary);
        value.VerticalAlignment = VerticalAlignment.Center;
        var fact = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 22, 2) };
        fact.Children.Add(icon);
        fact.Children.Add(value);
        return fact;
    }

    /// <summary>Handy's bars: the label, then five steps, the first <paramref name="score"/> in violet.</summary>
    private static StackPanel ScoreBar(string label, int score)
    {
        var steps = VoiceModelPresentation.Steps(score);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center };
        var caption = Ui.Text(label, SettingsLook.CaptionSize, SettingsLook.TextSecondary, wrap: false);
        caption.MinWidth = 62;
        caption.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(caption);
        for (var index = 0; index < VoiceModelPresentation.ScoreSteps; index++)
        {
            var step = new Border { Width = 16, Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(0, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center };
            step.SetResourceReference(Border.BackgroundProperty, index < steps ? SettingsLook.Accent : SettingsLook.ScoreTrack);
            bar.Children.Add(step);
        }
        Ui.AutomationProperties(bar, VoiceModelPresentation.ScoreDescription(label, score));
        return bar;
    }
}
