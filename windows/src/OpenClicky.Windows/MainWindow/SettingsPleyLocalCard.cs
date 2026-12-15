// Pley Local dans « Fournisseurs IA » : le matériel détecté, la configuration recommandée, « Installer mon assistant
// gratuit » (après un accord qui dit ce qui sera téléchargé et d’où), la progression, puis l’état du moteur, le test,
// l’arrêt immédiat, la suppression et le délai avant de libérer la mémoire. Les mots et les choix sont dans Core
// (LocalLlmAdvisor, LocalLlmCatalog, LocalPrompt, PleyLocalSetup) ; rien de lent sur le fil de l’interface.

using System.Windows;
using System.Windows.Controls;
using OpenClicky.Core.Answers;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.LocalLlm;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Settings;
using OpenClicky.Windows.LocalLlm;
using WpfUi = Wpf.Ui.Controls;

namespace OpenClicky.Windows.AppWindow;

internal sealed partial class SettingsRowFactory
{
    private sealed class PleyLocalCard : ContentControl
    {
        private static readonly (int Value, string Title)[] IdleChoices =
            [(1, "1 minute"), (5, "5 minutes"), (15, "15 minutes"), (30, "30 minutes"), (60, "1 heure")];

        private readonly SettingsItem item;
        private readonly string query;
        private readonly MainWindowServices services;
        private readonly IMainWindowActions actions;
        private LocalHardware? hardware;
        private LocalLlmRecommendation? advice;
        private string? pickedModelId;
        private bool isTesting;
        private bool choosing;
        private string? note;

        public PleyLocalCard(SettingsItem item, string query, MainWindowServices services, IMainWindowActions actions)
        {
            this.item = item;
            this.query = query;
            this.services = services;
            this.actions = actions;
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Render();
            Loaded += (_, _) =>
            {
                if (PleyLocalRuntime.Supervisor is { } supervisor) supervisor.StateChanged += OnServerState;
                SharedInstall.Changed += OnInstallChanged;
                Render();
                if (hardware is null) _ = DetectAsync();
            };
            Unloaded += (_, _) =>
            {
                if (PleyLocalRuntime.Supervisor is { } supervisor) supervisor.StateChanged -= OnServerState;
                // L’installation continue si la personne quitte la page : la carte suivante reprend son affichage.
                SharedInstall.Changed -= OnInstallChanged;
            };
        }

        /// <summary>
        /// L’installation en cours, commune à toutes les cartes : quitter Fournisseurs IA puis y revenir retrouve la
        /// progression et le bouton Annuler, et une seconde installation ne peut pas démarrer tant que la première tourne
        /// (les deux manipuleraient les mêmes fichiers temporaires). Lu et changé sur le fil de l’interface, sauf la
        /// progression, écrite par le téléchargement.
        /// </summary>
        private static class SharedInstall
        {
            public static CancellationTokenSource? Cancellation;
            public static volatile PleyLocalProgress? Progress;
            public static string? Note;
            public static event Action? Changed;
            public static void NoteChanged() => Changed?.Invoke();
        }

        private void OnServerState(LlamaServerState state) => Dispatcher.BeginInvoke(Render);

        private void OnInstallChanged() => Dispatcher.BeginInvoke(Render);

        private async Task DetectAsync()
        {
            try
            {
                hardware = await PleyLocalHost.DetectAsync();
                advice = LocalLlmAdvisor.Recommend(hardware);
            }
            catch (Exception error)
            {
                AppLog.Write($"pley local: hardware not read ({error.GetType().Name})");
                note = "Le matériel de ce PC n’a pas pu être lu. Vous pouvez quand même choisir un modèle.";
            }
            Render();
        }

        private static string Folder => PleyLocalHost.ModelsFolder;

        private LocalLlmModel? Picked =>
            LocalLlmCatalog.Find(pickedModelId) ?? LocalLlmCatalog.Find(LocalLlmSettings.Current.Model) ?? advice?.Model ?? LocalLlmCatalog.Models.FirstOrDefault();

        /// <summary>
        /// Le moteur déjà choisi s’il y en a un, sinon celui que le conseiller recommande pour ce PC. Un modèle du profil
        /// Pro sur une carte NVIDIA prend toujours le paquet CUDA : un moteur Vulkan ou processeur installé en beta.6 ne
        /// garderait pas ses experts en mémoire vive.
        /// </summary>
        private LlamaCppPackage PackageFor(LocalLlmModel model)
        {
            if (model.Tier == LocalLlmTier.Pro && hardware?.DedicatedGpu is { Vendor: GpuVendor.Nvidia } gpu && hardware.Architecture == CpuArchitecture.X64
                && LocalLlmAdvisor.CudaPackage(gpu) is { } cuda)
                return cuda;
            return LlamaCppRelease.Find(LocalLlmSettings.Current.Package) ?? advice?.Package ?? LlamaCppRelease.ProcessorPackage(hardware?.Architecture ?? CpuArchitecture.X64);
        }

        private async void Install()
        {
            if (SharedInstall.Cancellation is not null || Picked is not { } model) return;
            var package = PackageFor(model);
            var cache = LocalLlmAdvisor.ExpertCacheMib(model, hardware);
            var bytes = (LlamaCppInstaller.IsInstalled(package, Folder) ? 0 : package.DownloadBytes) + (model.IsInstalledIn(Folder) ? 0 : model.DownloadBytes);
            var message = $"PleyCompanion va télécharger environ {LocalHardware.Gigabytes(bytes)} : le moteur llama.cpp ({package.Label}) depuis GitHub (ggml-org) "
                + $"et le modèle {model.DisplayName} ({model.License}) depuis Hugging Face"
                + (model.Weights.Mirror is null ? ". " : ", ou depuis sa copie officielle sur ModelScope si Hugging Face est refusé. ")
                + "Chaque fichier est vérifié avant usage. Ensuite l’assistant fonctionne sur ce PC, sans compte, sans clé et sans Internet."
                + (model.Experimental ? " Ce modèle est expérimental : il demande un SSD, le chargeur branché, et sa vitesse reste à mesurer sur ce PC." : "");
            if (!SheetWindow.Confirm(actions.OwnerWindow, services.Settings, "Installer votre assistant gratuit ?", message, "Installer")) return;
            if (SharedInstall.Cancellation is not null) return;

            using var cancellation = new CancellationTokenSource();
            SharedInstall.Cancellation = cancellation;
            SharedInstall.Progress = new PleyLocalProgress("Préparation", 0);
            SharedInstall.Note = null;
            note = null;
            SharedInstall.NoteChanged();
            var lastRender = 0L;
            string outcome;
            try
            {
                await Task.Run(() => PleyLocalSetup.InstallAsync(package, model, Folder, step =>
                {
                    SharedInstall.Progress = step;
                    // Au plus quatre rafraîchissements par seconde.
                    var now = Environment.TickCount64;
                    if (now - Interlocked.Read(ref lastRender) < 250 && step.Fraction < 1) return;
                    Interlocked.Exchange(ref lastRender, now);
                    SharedInstall.NoteChanged();
                }, cancellation.Token, moeCacheMib: cache));
                choosing = false;
                await PleyLocalHost.RefreshReadinessAsync();
                if (PleyLocalRuntime.Supervisor is { } supervisor) await supervisor.StopAsync();
                outcome = $"{model.DisplayName} est installé. Choisissez « Pley Local » comme fournisseur principal ci-dessus, ou laissez « Automatique » s’il n’y a pas d’autre fournisseur.";
                // Les voix ne sont plus installées ni choisies ici : le modèle de dictée et la voix choisis restent ceux de la
                // personne (revue Codex, PR #92). Elles se règlent dans Paramètres › Modèles vocaux.
                AppLog.Write($"pley local: installed {package.Id} + {model.Id}{(cache is { } mib ? $", expert cache {mib} MiB" : "")}");
            }
            catch (OperationCanceledException)
            {
                outcome = "Installation annulée. Elle reprendra où elle s’est arrêtée.";
            }
            catch (LlamaCppInstallException error)
            {
                outcome = error.Message;
                AppLog.Write($"pley local: install failed ({error.InnerException?.GetType().Name ?? "refused"})");
            }
            catch (Exception error)
            {
                outcome = "L’installation n’a pas pu se terminer. Réessayez : elle reprendra où elle s’est arrêtée.";
                AppLog.Write($"pley local: install failed ({error.GetType().Name})");
            }
            finally
            {
                SharedInstall.Cancellation = null;
                SharedInstall.Progress = null;
            }
            // Le résultat va à la carte affichée maintenant, qui n’est pas forcément celle qui a lancé l’installation.
            SharedInstall.Note = outcome;
            ShellSettingsRevision.NoteChanged();
            SharedInstall.NoteChanged();
        }

        private async void Remove()
        {
            if (LocalLlmCatalog.Find(LocalLlmSettings.Current.Model) is not { } model) return;
            if (!SheetWindow.Confirm(actions.OwnerWindow, services.Settings, $"Supprimer {model.DisplayName} ?",
                    $"Le modèle est supprimé du dossier des modèles ({LocalHardware.Gigabytes(model.DownloadBytes)} libérés). Le moteur reste installé pour un autre modèle.", "Supprimer")) return;
            try
            {
                if (PleyLocalRuntime.Supervisor is { } supervisor) await supervisor.StopAsync();
                var removed = await Task.Run(() => PleyLocalSetup.RemoveModel(model, Folder));
                note = removed ? $"{model.DisplayName} est supprimé." : "Le modèle n’a pas pu être supprimé. Réessayez dans un instant.";
                await PleyLocalHost.RefreshReadinessAsync();
            }
            catch (Exception error)
            {
                note = "Le modèle n’a pas pu être supprimé.";
                AppLog.Write($"pley local: remove failed ({error.GetType().Name})");
            }
            ShellSettingsRevision.NoteChanged();
            Render();
        }

        private async void StopNow()
        {
            try
            {
                if (PleyLocalRuntime.Supervisor is { } supervisor) await supervisor.StopAsync();
                note = "Mémoire libérée. L’assistant se rechargera à la prochaine question.";
            }
            catch (Exception error)
            {
                AppLog.Write($"pley local: stop failed ({error.GetType().Name})");
            }
            Render();
        }

        private async void Test()
        {
            isTesting = true;
            note = "Test en cours : chargement du modèle puis deux questions (image et action rapide). Sur le processeur, comptez jusqu’à une minute.";
            Render();
            var check = await RunProviderCheckAsync(AnswerSource.PleyLocal, ProviderCredentials.Current(), services.Companion.SelectedModel);
            isTesting = false;
            note = check is null ? "Le test n’a pas pu être lancé." : null;
            Render();
        }

        private void Render()
        {
            var settings = LocalLlmSettings.Current;
            var supervisor = PleyLocalRuntime.Supervisor;
            var readyModel = PleyLocalReadiness.IsReady ? LocalLlmCatalog.Find(settings.Model) : null;
            // « Changer de modèle » montre le choix sans rien supprimer : l’ancien modèle reste installé.
            var installedModel = choosing ? null : readyModel;
            var lines = new StackPanel();
            void Line(string? text, string brush = SettingsLook.TextSecondary)
            {
                if (string.IsNullOrEmpty(text)) return;
                var block = Ui.Text(text, SettingsLook.CaptionSize, brush);
                block.Margin = new Thickness(0, 2, 0, 0);
                lines.Children.Add(block);
            }

            var titleLine = new WrapPanel { Orientation = Orientation.Horizontal };
            titleLine.Children.Add(Ui.Highlighted(item.Title, query));
            var free = Ui.Tag("Gratuit, sans clé", isPositive: true);
            free.Margin = new Thickness(8, 1, 0, 0);
            titleLine.Children.Add(free);
            var stateTag = Ui.Tag(installedModel is null ? "Non installé" : supervisor?.State switch
            {
                LlamaServerState.Ready => "En mémoire",
                LlamaServerState.Starting => "Chargement…",
                LlamaServerState.Failed => "En panne",
                _ => "Installé",
            }, isPositive: installedModel is not null && supervisor?.State != LlamaServerState.Failed);
            stateTag.Margin = new Thickness(6, 1, 0, 0);
            titleLine.Children.Add(stateTag);
            if ((installedModel ?? Picked)?.Experimental == true)
            {
                var experimental = Ui.Tag("Expérimental", isPositive: false);
                experimental.Margin = new Thickness(6, 1, 0, 0);
                titleLine.Children.Add(experimental);
            }
            lines.Children.Add(titleLine);
            Line("Un modèle qui répond sur ce PC, sans abonnement ni Internet. PleyCompanion installe et démarre lui-même le moteur : ni Ollama, ni LM Studio, ni Python.");

            var controls = new List<UIElement?>();
            if (LocalLlmCatalog.Models.Count == 0)
            {
                Line("Les modèles locaux seront proposés dès que le banc Pley Local les aura mesurés : aucun modèle n’est conseillé sans mesure.", SettingsLook.Caution);
            }
            else if (SharedInstall.Cancellation is not null)
            {
                var progress = SharedInstall.Progress;
                Line($"{progress?.Step ?? "Préparation"} : {Math.Round((progress?.Fraction ?? 0) * 100):0} %", SettingsLook.TextPrimary);
                lines.Children.Add(new ProgressBar { Minimum = 0, Maximum = 1, Value = progress?.Fraction ?? 0, Height = 4, Margin = new Thickness(0, 8, 0, 2) });
                controls.Add(Ui.Button("Annuler", () => SharedInstall.Cancellation?.Cancel()));
            }
            else if (installedModel is null)
            {
                if (hardware is null) Line("Lecture du matériel de ce PC…");
                else foreach (var detected in hardware.DetectedLines()) Line(detected);
                if (advice is not null)
                    foreach (var line in advice.Lines)
                        Line(line.Text, line.Level switch { AdviceLevel.Blocking => SettingsLook.Danger, AdviceLevel.Warning => SettingsLook.Caution, _ => SettingsLook.TextSecondary });
                if (Picked is { } model)
                {
                    foreach (var measure in LocalLlmCatalog.MeasureLines(model)) Line(measure, SettingsLook.TextTertiary);
                    var picker = Ui.Picker(LocalLlmCatalog.Models.Select(candidate => (candidate.Id, ModelTitle(candidate))), model.Id, choice =>
                    {
                        pickedModelId = choice;
                        Render();
                    }, 240, maxWidth: 340);
                    Ui.AutomationProperties(picker, "Modèle local");
                    controls.Add(picker);
                    var canInstall = hardware is not null && (advice?.CanInstall == true || model != advice?.Model);
                    controls.Add(Ui.Button(model.IsInstalledIn(Folder) ? "Utiliser ce modèle" : "Installer mon assistant gratuit", Install, WpfUi.ControlAppearance.Primary, isEnabled: canInstall));
                    // Réseau qui refuse Hugging Face (et ModelScope) : les fichiers peuvent être placés à la main, ils sont vérifiés à l’installation.
                    controls.Add(Ui.Button("Ouvrir le dossier du modèle", () => OpenClicky.Windows.Onboarding.WindowsHardware.OpenFolder(model.FolderIn(Folder)),
                        toolTip: "Fichiers attendus : " + string.Join(", ", ModelFiles(model).Select(file => file.FileName))
                            + ". « Installer » vérifie leur taille et leur SHA-256 et ne retélécharge pas un fichier déjà en place."));
                    if (choosing)
                        controls.Add(Ui.Button("Annuler", () =>
                        {
                            choosing = false;
                            pickedModelId = null;
                            Render();
                        }));
                }
            }
            else
            {
                var package = LlamaCppRelease.Find(settings.Package);
                Line($"Modèle : {installedModel.DisplayName} · moteur : {package?.Label ?? "inconnu"} · libéré après {settings.IdleMinutes} min sans question");
                if (installedModel.MixtureOfExperts && package?.Backend != LlamaBackend.Cpu && settings.OffloadMode != GpuOffload.None)
                    Line(settings.MoeCacheMib is > 0 and var mib
                        ? $"Placement : experts en mémoire vive, cache de {LocalHardware.Gigabytes(mib * 1024L * 1024)} sur la carte graphique"
                        : "Placement : automatique (llama.cpp met sur la carte ce qui tient dans la mémoire vidéo)");
                if (supervisor?.LastLoadDuration is { } load) Line($"Dernier chargement : {load.TotalSeconds:0.#} s");
                if (supervisor?.FellBackToProcessor == true) Line("La carte graphique n’a pas pu démarrer le moteur : le processeur a pris le relais.", SettingsLook.Caution);
                if (supervisor?.FailureSentence is { } failure) Line(failure, SettingsLook.Danger);
                var fingerprint = ProviderConnectionTest.Fingerprint(AnswerSource.PleyLocal, ProviderCredentials.Current());
                var status = ProviderPage.Status(ProviderCheckStore.Live.Current(AnswerSource.PleyLocal, fingerprint, null), fingerprint, null);
                Line(status.Sentence, status.State == ProviderCheckState.Failed ? SettingsLook.Danger : SettingsLook.TextSecondary);
                Line(status.Capabilities);

                controls.Add(Ui.Button(isTesting ? "Test en cours…" : "Tester", Test, isEnabled: !isTesting,
                    toolTip: "Deux vraies questions au modèle local : une image à décrire, puis une action rapide."));
                controls.Add(Ui.Button("Libérer la mémoire", StopNow, isEnabled: supervisor?.State == LlamaServerState.Ready));
                var idle = Ui.Picker(IdleChoices, IdleChoices.Any(choice => choice.Value == settings.IdleMinutes) ? settings.IdleMinutes : 5, minutes =>
                {
                    LocalLlmSettings.Save(LocalLlmSettings.Current with { IdleMinutes = minutes });
                    PleyLocalHost.ApplyIdleMinutes(minutes);
                }, 130);
                Ui.AutomationProperties(idle, "Libérer la mémoire après");
                controls.Add(idle);
                controls.Add(Ui.Button("Changer de modèle", () =>
                {
                    choosing = true;
                    pickedModelId = null;
                    Render();
                }, toolTip: "Choisir un autre modèle local. Celui-ci reste installé : vous pourrez y revenir sans le retélécharger."));
                controls.Add(Ui.Button("Supprimer", Remove));
            }
            Line(note ?? SharedInstall.Note, SettingsLook.TextPrimary);

            if (controls.Count > 0)
            {
                var controlRow = Ui.HStack(8, [.. controls]);
                controlRow.Margin = new Thickness(0, 8, 0, 0);
                controlRow.HorizontalAlignment = HorizontalAlignment.Left;
                lines.Children.Add(controlRow);
            }

            var limitsTitle = Ui.Text("Ce que l’assistant local fait moins bien", SettingsLook.CaptionSize, SettingsLook.TextSecondary);
            limitsTitle.Margin = new Thickness(0, 10, 0, 0);
            lines.Children.Add(limitsTitle);
            foreach (var limit in LocalPrompt.Limits(installedModel ?? Picked)) Line("• " + limit, SettingsLook.TextTertiary);

            var privacy = Ui.Text("Tout reste sur ce PC : le moteur n’écoute que l’adresse locale 127.0.0.1, avec une clé changée à chaque démarrage, et n’est joignable par aucun autre appareil. Seuls le moteur et le modèle sont téléchargés, après votre accord.",
                SettingsLook.CaptionSize, SettingsLook.TextTertiary);
            privacy.Margin = new Thickness(0, 8, 0, 0);
            lines.Children.Add(privacy);
            Content = Ui.Card(lines);
        }

        private static IEnumerable<OpenClicky.Core.Speech.Transcribe.GgufFile> ModelFiles(LocalLlmModel model) =>
            new[] { model.Weights }.Concat(model.ExtraParts).Concat(model.Projector is { } projector
                ? new[] { projector }
                : Array.Empty<OpenClicky.Core.Speech.Transcribe.GgufFile>());

        private static string ModelTitle(LocalLlmModel model) =>
            $"{model.DisplayName} · {LocalLlmCatalog.TierLabel(model.Tier)} · {LocalHardware.Gigabytes(model.DownloadBytes)}"
            + (model.Measures is null ? " · non évalué" : "");
    }
}
