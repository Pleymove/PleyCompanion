// Réseau d'entreprise (7 December 2026), in the « Fournisseurs avancés » fold of the Fournisseurs IA page: the AI gateway
// (the person's own server relaying the online AI providers' requests) and the proxy. The rules and the words are in Core
// (Network/NetworkSettings, AiGateway, AiGatewayCheck); NetworkRouting puts a saved change in force when shell.json
// reloads. The proxy password and the gateway token are sealed for this Windows session (DPAPI) before they are written,
// and a password box never shows a saved secret back: left empty, it keeps the one saved.
// « Se connecter à mon serveur » (8 December 2026): the server's own sign-in page in the browser, the token coming back by
// itself (Network/GatewaySession). It saves the address and the session together, only when the sign-in succeeds.

using System.Windows;
using System.Windows.Controls;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Network;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Settings;
using WpfUi = Wpf.Ui.Controls;

namespace OpenClicky.Windows.AppWindow;

internal sealed partial class SettingsRowFactory
{
    /// <summary>What the network rows remember between redraws: the last sentence of each, and a test under way.</summary>
    private sealed class NetworkState
    {
        public string? GatewayStatus;
        public string? ProxyStatus;
        public bool TestingGateway;
        /// <summary>The proxy mode picked but not saved yet (Personnalisé shows its fields before they are filled).</summary>
        public NetworkProxyMode? PendingMode;
        /// <summary>The sign-in under way (« Annuler » cancels it); null when none.</summary>
        public CancellationTokenSource? SigningIn;
        public bool SigningOut;
    }

    private readonly NetworkState networkState = new();

    private UIElement? NetworkRow(SettingsItem item, string query)
    {
        switch (item.Id)
        {
            case "network.gateway":
            {
                LiveContent? row = null;
                row = new LiveContent(() => Ui.Card(GatewayContent(item, query, () => row?.Rebuild())), Changes.Shell);
                return row;
            }
            case "network.proxy":
            {
                LiveContent? row = null;
                row = new LiveContent(() => Ui.Card(ProxyContent(item, query, () => row?.Rebuild())), Changes.Shell);
                return row;
            }
            default:
                return null;
        }
    }

    private UIElement GatewayContent(SettingsItem item, string query, Action redraw)
    {
        var shell = OpenClickyConfiguration.Settings;
        var saved = AiGateway.BaseAddress(shell.AiGatewayUrl, out _);
        var hasToken = !string.IsNullOrEmpty(shell.AiGatewayToken);

        var urlField = new WpfUi.TextBox
        {
            Width = 240, Text = saved?.AbsoluteUri.TrimEnd('/') ?? "", PlaceholderText = "https://votre-serveur/pley",
            VerticalAlignment = VerticalAlignment.Center,
        };
        Ui.AutomationProperties(urlField, "Adresse de la passerelle IA");
        var tokenField = new WpfUi.PasswordBox
        {
            Width = 170, PlaceholderText = hasToken ? "jeton enregistré" : "jeton (facultatif)", VerticalAlignment = VerticalAlignment.Center,
        };
        Ui.AutomationProperties(tokenField, "Jeton d’accès de la passerelle");

        void Save()
        {
            var typed = urlField.Text.Trim();
            if (AiGateway.BaseAddress(typed, out var problem) is not { } gateway)
            {
                networkState.GatewayStatus = problem ?? "Indiquez l’adresse de votre passerelle, par exemple https://votre-serveur/pley.";
                redraw();
                return;
            }
            try
            {
                var token = tokenField.Password.Trim();
                var sealedToken = token.Length > 0 ? NetworkSecrets.Seal(token, NetworkRouting.Protector) : null;
                OpenClickyConfiguration.Update(stored =>
                {
                    stored.AiGatewayUrl = gateway.AbsoluteUri.TrimEnd('/');
                    if (sealedToken is not null) stored.AiGatewayToken = sealedToken;
                    // A session opened for another address is of no use here: its tokens never go to this one.
                    GatewaySession.ForgetOtherGateway(stored, gateway);
                });
                ShellSettingsRevision.NoteChanged();
                networkState.GatewayStatus = "Enregistrée. Les fournisseurs d’IA en ligne passent maintenant par votre passerelle.";
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                AppLog.Write($"settings: saving the AI gateway failed ({failure.GetType().Name})");
                networkState.GatewayStatus = "Enregistrement impossible. Réessayez.";
            }
            redraw();
        }

        async void Test()
        {
            var settings = NetworkRouting.Current;
            if (settings.GatewayBase is not { } gateway)
            {
                networkState.GatewayStatus = "Enregistrez d’abord l’adresse de la passerelle.";
                redraw();
                return;
            }
            networkState.TestingGateway = true;
            networkState.GatewayStatus = "Test de la passerelle…";
            redraw();
            try
            {
                networkState.GatewayStatus = await AiGatewayCheck.CheckAsync(gateway, settings.GatewayToken, HttpClients.Shared);
            }
            // From a click (async void): a failure is shown on the row, never ends the app.
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                AppLog.Write($"settings: testing the AI gateway failed ({failure.GetType().Name})");
                networkState.GatewayStatus = "Le test n’a pas pu se faire. Réessayez.";
            }
            finally
            {
                networkState.TestingGateway = false;
                redraw();
            }
        }

        async void TurnOff()
        {
            // From a click (async void): the session is revoked first when there is one, then everything is cleared.
            try
            {
                networkState.SigningIn?.Cancel();
                if (NetworkRouting.Current.GatewaySignedIn)
                {
                    networkState.SigningOut = true;
                    networkState.GatewayStatus = "Déconnexion…";
                    redraw();
                    await GatewaySession.Shared.SignOutAsync();
                }
                OpenClickyConfiguration.Update(stored =>
                {
                    stored.AiGatewayUrl = null;
                    stored.AiGatewayToken = null;
                    GatewaySession.ForgetOtherGateway(stored, null);
                });
                ShellSettingsRevision.NoteChanged();
                networkState.GatewayStatus = "Passerelle désactivée : chaque fournisseur est joint directement.";
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                AppLog.Write($"settings: turning the AI gateway off failed ({failure.GetType().Name})");
                networkState.GatewayStatus = "Désactivation impossible. Réessayez.";
            }
            finally
            {
                networkState.SigningOut = false;
                redraw();
            }
        }

        async void SignIn()
        {
            if (networkState.SigningIn is not null) return;
            if (AiGateway.BaseAddress(urlField.Text.Trim(), out var problem) is not { } gateway)
            {
                networkState.GatewayStatus = problem ?? "Indiquez d’abord l’adresse de votre serveur, par exemple https://votre-serveur/pley.";
                redraw();
                return;
            }
            using var cancel = new CancellationTokenSource();
            networkState.SigningIn = cancel;
            networkState.GatewayStatus = "Connexion dans votre navigateur… Terminez-la puis revenez ici.";
            redraw();
            try
            {
                var result = await GatewaySession.Shared.SignInAsync(gateway, OpenInBrowser, cancel.Token);
                if (result.Succeeded) ShellSettingsRevision.NoteChanged();
                networkState.GatewayStatus = result.Message;
            }
            // From a click (async void): a failure is shown on the row, never ends the app.
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                AppLog.Write($"settings: gateway sign-in failed ({failure.GetType().Name})");
                networkState.GatewayStatus = "La connexion n’a pas pu se faire. Réessayez.";
            }
            finally
            {
                networkState.SigningIn = null;
                redraw();
            }
        }

        async void SignOut()
        {
            networkState.SigningOut = true;
            networkState.GatewayStatus = "Déconnexion…";
            redraw();
            try
            {
                var result = await GatewaySession.Shared.SignOutAsync();
                ShellSettingsRevision.NoteChanged();
                networkState.GatewayStatus = result.Message;
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                AppLog.Write($"settings: gateway sign-out failed ({failure.GetType().Name})");
                networkState.GatewayStatus = "Déconnexion impossible. Réessayez.";
            }
            finally
            {
                networkState.SigningOut = false;
                redraw();
            }
        }

        urlField.KeyDown += (_, arguments) => { if (arguments.Key == System.Windows.Input.Key.Enter) Save(); };
        var saveButton = Ui.Button(saved is null ? "Activer" : "Enregistrer", Save,
            saved is null ? WpfUi.ControlAppearance.Primary : WpfUi.ControlAppearance.Secondary);
        var testButton = saved is null ? null : Ui.Button(networkState.TestingGateway ? "Test…" : "Tester", Test, isEnabled: !networkState.TestingGateway,
            toolTip: "Vérifier que ce PC joint la passerelle et que le jeton est accepté");
        var offButton = saved is null ? null : Ui.Button("Désactiver", TurnOff);

        var detail = networkState.GatewayStatus
            ?? (saved is null ? item.Detail : "Active. Les demandes aux fournisseurs d’IA en ligne passent par votre serveur, joint sans proxy.");
        var stack = new StackPanel();
        stack.Children.Add(Ui.Row(item.Title, detail, query, null));
        var fields = Ui.HStack(8, urlField, tokenField, saveButton, testButton, offButton);
        fields.Margin = new Thickness(0, 10, 0, 0);
        stack.Children.Add(fields);
        stack.Children.Add(Ui.Divider());
        stack.Children.Add(SignInRow(query, SignIn, SignOut));
        var help = Ui.Text("Dictée et voix locales ne passent jamais par la passerelle. Guide de mise en place : windows/docs/reseau-entreprise.md dans le dépôt.",
            SettingsLook.CaptionSize, SettingsLook.TextSecondary);
        help.Margin = new Thickness(0, 8, 0, 0);
        stack.Children.Add(help);
        return stack;
    }

    /// <summary>
    /// « Se connecter à mon serveur »: the person signs in with their server's own account, in the browser. Offered for
    /// any gateway address; a server that does not offer it says so when the button is pressed.
    /// </summary>
    private UIElement SignInRow(string query, Action signIn, Action signOut)
    {
        var settings = NetworkRouting.Current;
        var busy = networkState.SigningIn is not null || networkState.SigningOut;
        string detail;
        UIElement trailing;
        if (networkState.SigningIn is { } cancel)
        {
            detail = "Connexion en cours dans votre navigateur.";
            trailing = Ui.Button("Annuler", () => cancel.Cancel());
        }
        else if (settings.GatewaySignedIn)
        {
            detail = "Connecté avec votre compte. La session se renouvelle toute seule ; le mot de passe n’est jamais passé par PleyCompanion.";
            trailing = Ui.Button("Se déconnecter", signOut, isEnabled: !busy);
        }
        else
        {
            detail = settings.GatewaySessionLost
                ? "Votre session a expiré. Reconnectez-vous pour continuer à utiliser votre serveur."
                : "Facultatif. Connectez-vous avec le compte de votre serveur, dans votre navigateur. Le mot de passe ne passe jamais par PleyCompanion et remplace le jeton à saisir.";
            trailing = Ui.Button("Se connecter à mon serveur", signIn,
                settings.GatewaySessionLost ? WpfUi.ControlAppearance.Primary : WpfUi.ControlAppearance.Secondary,
                isEnabled: !busy, toolTip: "Ouvre la page de connexion de votre serveur dans votre navigateur");
        }
        Ui.AutomationProperties(trailing, "Connexion à votre serveur");
        return Ui.Row("Compte de votre serveur", detail, query, trailing);
    }

    /// <summary>Opens the server's sign-in page in the default browser. Only an https (or private http) address, checked in Core.</summary>
    private static bool OpenInBrowser(Uri page)
    {
        if (!GatewaySignIn.IsAcceptableEndpoint(page)) return false;
        try
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Exception failure) when (failure is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLog.Write($"settings: opening the browser failed ({failure.GetType().Name})");
            return false;
        }
    }

    private UIElement ProxyContent(SettingsItem item, string query, Action redraw)
    {
        var shell = OpenClickyConfiguration.Settings;
        var savedMode = NetworkSettings.ModeFrom(shell.NetworkProxyMode);
        var mode = networkState.PendingMode ?? savedMode;

        var picker = Ui.Picker(new (NetworkProxyMode, string)[]
        {
            (NetworkProxyMode.System, "Proxy de Windows"),
            (NetworkProxyMode.None, "Aucun proxy"),
            (NetworkProxyMode.Manual, "Personnalisé"),
        }, mode, choice =>
        {
            networkState.ProxyStatus = null;
            if (choice == NetworkProxyMode.Manual)
            {
                // Its address is typed first: nothing changes until Enregistrer.
                networkState.PendingMode = NetworkProxyMode.Manual;
                redraw();
                return;
            }
            networkState.PendingMode = null;
            OpenClickyConfiguration.Update(stored => stored.NetworkProxyMode = NetworkSettings.StoredMode(choice));
            ShellSettingsRevision.NoteChanged();
            networkState.ProxyStatus = choice == NetworkProxyMode.None ? "Aucun proxy : les adresses sont jointes directement." : "Proxy de Windows, comme avant.";
            redraw();
        }, 190);
        Ui.AutomationProperties(picker, "Proxy");

        var windowsIdentity = Ui.Toggle(shell.NetworkProxyWindowsCredentials == true, on =>
        {
            OpenClickyConfiguration.Update(stored => stored.NetworkProxyWindowsCredentials = on ? true : null);
            ShellSettingsRevision.NoteChanged();
        }, isEnabled: mode != NetworkProxyMode.None);
        Ui.AutomationProperties(windowsIdentity, "Utiliser ma session Windows pour le proxy");

        var stack = new StackPanel();
        var detail = networkState.ProxyStatus ?? item.Detail;
        stack.Children.Add(Ui.Row(item.Title, detail, query, picker));
        stack.Children.Add(Ui.Divider());
        stack.Children.Add(Ui.Row("Utiliser ma session Windows", "Envoie votre identité Windows au proxy (NTLM, Kerberos), comme le font les navigateurs de l’entreprise.",
            query, windowsIdentity));

        if (mode == NetworkProxyMode.Manual)
        {
            var addressField = new WpfUi.TextBox { Width = 200, Text = shell.NetworkProxyUrl ?? "", PlaceholderText = "http://proxy:3128" };
            Ui.AutomationProperties(addressField, "Adresse du proxy");
            var bypassField = new WpfUi.TextBox { Width = 200, Text = shell.NetworkProxyBypass ?? "", PlaceholderText = "*.interne; 10.0.0.5" };
            Ui.AutomationProperties(bypassField, "Adresses jointes sans proxy");
            var userField = new WpfUi.TextBox { Width = 150, Text = shell.NetworkProxyUser ?? "", PlaceholderText = "identifiant (facultatif)" };
            Ui.AutomationProperties(userField, "Identifiant du proxy");
            var passwordField = new WpfUi.PasswordBox
            {
                Width = 150, PlaceholderText = string.IsNullOrEmpty(shell.NetworkProxyPassword) ? "mot de passe" : "mot de passe enregistré",
            };
            Ui.AutomationProperties(passwordField, "Mot de passe du proxy");

            void Save()
            {
                if (NetworkSettings.ProxyAddress(addressField.Text, out var problem) is not { } address)
                {
                    networkState.ProxyStatus = problem;
                    redraw();
                    return;
                }
                try
                {
                    var user = userField.Text.Trim();
                    var password = passwordField.Password;
                    var sealedPassword = password.Length > 0 ? NetworkSecrets.Seal(password, NetworkRouting.Protector) : null;
                    OpenClickyConfiguration.Update(stored =>
                    {
                        stored.NetworkProxyMode = NetworkSettings.StoredMode(NetworkProxyMode.Manual);
                        stored.NetworkProxyUrl = address.AbsoluteUri.TrimEnd('/');
                        stored.NetworkProxyBypass = string.Join("; ", NetworkSettings.BypassList(bypassField.Text)) is { Length: > 0 } list ? list : null;
                        stored.NetworkProxyUser = user.Length > 0 ? user : null;
                        // No user, no password; a new password replaces the saved one; an empty box keeps it.
                        if (user.Length == 0) stored.NetworkProxyPassword = null;
                        else if (sealedPassword is not null) stored.NetworkProxyPassword = sealedPassword;
                    });
                    ShellSettingsRevision.NoteChanged();
                    networkState.PendingMode = null;
                    networkState.ProxyStatus = "Proxy enregistré. Il s’applique aux nouvelles demandes.";
                }
                catch (Exception failure) when (failure is not OutOfMemoryException)
                {
                    AppLog.Write($"settings: saving the proxy failed ({failure.GetType().Name})");
                    networkState.ProxyStatus = "Enregistrement impossible. Réessayez.";
                }
                redraw();
            }

            addressField.KeyDown += (_, arguments) => { if (arguments.Key == System.Windows.Input.Key.Enter) Save(); };
            stack.Children.Add(Ui.Divider());
            stack.Children.Add(Ui.Row("Adresse", "L’hôte et le port, par exemple http://proxy:3128.", query, addressField));
            stack.Children.Add(Ui.Row("Sans proxy pour", "Facultatif. Les noms sans point et ce PC sont toujours joints directement.", query, bypassField));
            stack.Children.Add(Ui.Row("Identifiant", "Facultatif. Le mot de passe est chiffré pour votre session Windows.", query, Ui.HStack(8, userField, passwordField)));
            var saveButton = Ui.Button("Enregistrer", Save, WpfUi.ControlAppearance.Primary);
            saveButton.HorizontalAlignment = HorizontalAlignment.Right;
            saveButton.Margin = new Thickness(0, 8, 0, 0);
            stack.Children.Add(saveButton);
        }

        var summary = Ui.Text(NetworkRouting.Current.Summary(), SettingsLook.CaptionSize, SettingsLook.TextSecondary);
        summary.Margin = new Thickness(0, 8, 0, 0);
        stack.Children.Add(summary);
        return stack;
    }
}
