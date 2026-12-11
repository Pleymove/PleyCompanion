// Le contenu de repli des étapes 3 (voix), 5 (IA) et 6 (mémoire), tant que la page de leur mission n’est pas
// enregistrée (OnboardingStepPage.cs). Il garde ce que l’accueil précédent savait déjà faire : modèles vocaux conseillés
// selon le PC, essai réel de la dictée, test réel du fournisseur IA, Pley Memory et Obsidian. Aucune réussite n’y est
// simulée : seule une vraie dictée reconnue ou un vrai test réussi compte.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Onboarding;
using OpenClicky.Core.Settings;
using OpenClicky.Windows.Theme;
using static OpenClicky.Windows.Onboarding.OnboardingUi;

namespace OpenClicky.Windows.Onboarding;

internal static class OnboardingFallbackPages
{
    public static IOnboardingStepPage For(OnboardingStep step) => step switch
    {
        OnboardingStep.Voice => new VoiceFallbackPage(),
        OnboardingStep.Ai => new ProviderFallbackPage(),
        OnboardingStep.Memory => new MemoryFallbackPage(),
        _ => new EmptyPage(step),
    };

    private sealed class EmptyPage(OnboardingStep step) : IOnboardingStepPage
    {
        public OnboardingStep Step => step;
        public FrameworkElement Enter(OnboardingStepHost host) => new StackPanel();
        public void Leave() { }
    }

    /// <summary>Étape 3 en repli : matériel, modèles vocaux recommandés, puis essai de la dictée.</summary>
    private sealed class VoiceFallbackPage : IOnboardingStepPage
    {
        private Action? leave;

        public OnboardingStep Step => OnboardingStep.Voice;

        public FrameworkElement Enter(OnboardingStepHost host)
        {
            var panel = new StackPanel();
            var services = host.Services;
            var models = new StackPanel();
            panel.Children.Add(Section("Modèles vocaux"));
            panel.Children.Add(models);
            void Refill()
            {
                models.Children.Clear();
                foreach (var model in services.VoiceModels.Recommended()) models.Children.Add(ModelCard(services, model));
                models.Children.Add(Actions(MakeButton("Pley.Button.Ghost", "Tous les modèles…", () => services.OpenSettings(DictationSettingsPage.Recognition))));
            }
            void OnChanged() => host.Dispatcher.InvokeAsync(() => { if (host.IsCurrent) Refill(); });
            services.VoiceModels.Changed += OnChanged;
            Refill();

            panel.Children.Add(Section("Essayez la dictée"));
            var field = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 80, Tag = "Cliquez ici, maintenez la touche de dictée et parlez…" };
            field.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Field");
            AutomationProperties.SetName(field, "Zone d’essai de la dictée");
            var result = new ContentControl { Focusable = false, Margin = new Thickness(0, 8, 0, 0) };
            panel.Children.Add(field);
            panel.Children.Add(result);
            var test = services.DictationTest;
            void OnListening() => host.Dispatcher.InvokeAsync(() =>
            {
                // La narration a son propre lecteur : la couper dès l’écoute, sinon le micro transcrit les consignes de Pley.
                services.Narrator.Stop();
                result.Content = PleyTheme.Message(PleyMessageKind.Info, "J’écoute… relâchez la touche quand vous avez fini.");
            });
            void OnFinished(string text, double loudest) => host.Dispatcher.InvokeAsync(() =>
            {
                if (!host.IsCurrent) return;
                var outcome = DictationCheck.Evaluate(text, loudest);
                result.Content = PleyTheme.Message(outcome == DictationCheckResult.Heard ? PleyMessageKind.Success : PleyMessageKind.Warning,
                    DictationCheck.Message(outcome, text, services.MicrophoneName()));
                AppLog.Write($"onboarding: dictation test {outcome}");
                if (outcome == DictationCheckResult.Heard) host.Succeeded("Bravo ! Votre dictée fonctionne.");
            });
            test.Listening += OnListening;
            test.Finished += OnFinished;
            test.Begin();
            leave = () =>
            {
                services.VoiceModels.Changed -= OnChanged;
                test.End();
                test.Listening -= OnListening;
                test.Finished -= OnFinished;
            };
            return panel;
        }

        public void Leave()
        {
            leave?.Invoke();
            leave = null;
        }

        private static Border ModelCard(IOnboardingServices services, OnboardingVoiceModel model)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel();
            text.Children.Add(Styled(new TextBlock { Text = model.Name }, "Pley.Heading.Title"));
            text.Children.Add(Text($"{model.Detail} · {model.SizeLabel}", "Pley.Body.Secondary", 2));
            var state = model.Phase switch
            {
                OnboardingModelPhase.Installed => model.IsSelected ? "✓ Installé et utilisé" : "✓ Installé",
                OnboardingModelPhase.Downloading => $"Téléchargement… {(int)(model.Progress * 100)} %",
                OnboardingModelPhase.Unpacking => "Installation…",
                OnboardingModelPhase.Failed => "Le téléchargement a échoué. Vérifiez votre connexion, puis réessayez.",
                _ => "Pas encore installé",
            };
            text.Children.Add(Text(state, "Pley.Caption", 0));
            if (model.Phase is OnboardingModelPhase.Downloading or OnboardingModelPhase.Unpacking)
            {
                var bar = new ProgressBar { Minimum = 0, Maximum = 1, Value = model.Progress, Height = 6, Margin = new Thickness(0, 6, 0, 0), IsIndeterminate = model.Phase == OnboardingModelPhase.Unpacking };
                bar.SetResourceReference(FrameworkElement.StyleProperty, "Pley.ProgressBar");
                AutomationProperties.SetName(bar, $"Progression de {model.Name}");
                text.Children.Add(bar);
            }
            grid.Children.Add(text);
            Button? action = model.Phase switch
            {
                OnboardingModelPhase.NotInstalled or OnboardingModelPhase.Failed => MakeButton("Pley.Button.Secondary", "Télécharger", () => services.VoiceModels.Download(model.Id), $"Télécharger {model.Name}"),
                OnboardingModelPhase.Downloading => MakeButton("Pley.Button.Ghost", "Annuler", () => services.VoiceModels.Cancel(model.Id), $"Annuler le téléchargement de {model.Name}"),
                OnboardingModelPhase.Installed when !model.IsSelected => MakeButton("Pley.Button.Secondary", "Utiliser", () => services.VoiceModels.Select(model.Id), $"Utiliser {model.Name}"),
                _ => null,
            };
            if (action is not null)
            {
                action.VerticalAlignment = VerticalAlignment.Center;
                action.Margin = new Thickness(12, 0, 0, 0);
                Grid.SetColumn(action, 1);
                grid.Children.Add(action);
            }
            return Card(grid);
        }
    }

    /// <summary>Étape 5 en repli : le fournisseur actuel, le test réel, et la page Fournisseurs IA.</summary>
    private sealed class ProviderFallbackPage : IOnboardingStepPage
    {
        public OnboardingStep Step => OnboardingStep.Ai;

        public FrameworkElement Enter(OnboardingStepHost host)
        {
            var providers = host.Services.Providers;
            var current = providers.Current();
            var panel = new StackPanel();
            var content = new StackPanel();
            content.Children.Add(Styled(new TextBlock { Text = current.IsConfigured ? current.Name : "Aucun fournisseur connecté" }, "Pley.Heading.Title"));
            content.Children.Add(Text(current.IsConfigured ? current.KindLabel
                : "Les fonctions de l’assistant seront disponibles dès qu’un fournisseur sera connecté. Le launcher, la dictée locale et les notes fonctionnent déjà sans.", "Pley.Body.Secondary", 0));
            if (current.IsConfigured && current.Status.Length > 0) content.Children.Add(Text(current.Status, "Pley.Caption", 0));
            panel.Children.Add(Card(content));
            var status = Text("", "Pley.Body.Secondary", 8);
            var test = MakeButton("Pley.Button.Secondary", "Tester la connexion", () => { });
            test.IsEnabled = current.IsConfigured && providers.CanTest;
            test.Click += async (_, _) =>
            {
                test.IsEnabled = false;
                status.Text = "Test en cours…";
                try
                {
                    var check = await providers.TestAsync(CancellationToken.None);
                    if (!host.IsCurrent) return;
                    status.Text = check.Result == OnboardingProviderCheckResult.Working ? "✓ " + check.Message : check.Message;
                    if (check.Result == OnboardingProviderCheckResult.Working) host.Succeeded("Bravo ! Votre fournisseur IA répond.");
                }
                catch (Exception error)
                {
                    AppLog.Write($"onboarding: provider test failed ({error.GetType().Name})");
                    status.Text = "Le test n’a pas pu se faire. Vérifiez le fournisseur dans les paramètres.";
                }
                finally { test.IsEnabled = providers.CanTest; }
            };
            panel.Children.Add(Actions(
                MakeButton("Pley.Button.Primary", current.IsConfigured ? "Changer de fournisseur…" : "Connecter un fournisseur…", providers.OpenProviderSettings),
                test));
            panel.Children.Add(status);
            return panel;
        }

        public void Leave() { }
    }

    /// <summary>Étape 6 en repli : Pley Memory et le coffre Obsidian.</summary>
    private sealed class MemoryFallbackPage : IOnboardingStepPage
    {
        public OnboardingStep Step => OnboardingStep.Memory;

        public FrameworkElement Enter(OnboardingStepHost host)
        {
            var services = host.Services;
            var panel = new StackPanel();
            panel.Children.Add(Switch("Activer Pley Memory", services.MemoryEnabled, on =>
            {
                services.MemoryEnabled = on;
                host.Refresh();
            }));
            if (services.HasObsidianVault) panel.Children.Add(Message(PleyMessageKind.Success, "Un coffre Obsidian est déjà choisi."));
            panel.Children.Add(Actions(
                MakeButton("Pley.Button.Primary", "Configurer mon espace Obsidian", services.ShowObsidianSetup),
                MakeButton("Pley.Button.Secondary", "Ouvrir Pley Memory", services.ShowMemory)));
            return panel;
        }

        public void Leave() { }
    }
}
