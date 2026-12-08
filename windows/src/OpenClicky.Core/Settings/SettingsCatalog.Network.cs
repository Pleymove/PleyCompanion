// Réseau d'entreprise (Network/NetworkSettings): the proxy and the AI gateway, in the « Fournisseurs avancés » fold of
// the Fournisseurs IA page. The window draws these rows in SettingsNetworkPage.cs. Both are off by default: a profile
// that sets nothing keeps the proxy Windows uses and reaches each provider directly.

namespace OpenClicky.Core.Settings;

public sealed partial class SettingsCatalog
{
    public IReadOnlyList<SettingsItem> NetworkItems() =>
    [
        new()
        {
            Id = "network.gateway", Title = "Passerelle IA",
            Detail = "Facultatif. Les demandes envoyées à Claude, OpenAI, Gemini et aux autres fournisseurs en ligne passent par votre serveur, qui peut garder les clés. Utile derrière un réseau d’entreprise.",
            Keywords = ["passerelle", "gateway", "serveur", "relais", "entreprise", "dsi", "nginx", "litellm", "tailscale", "wireguard", "tunnel", "réseau", "bloqué", "connexion", "se connecter", "compte", "navigateur", "oauth", "authentification", "déconnexion"],
        },
        new()
        {
            Id = "network.proxy", Title = "Proxy",
            Detail = "Par défaut, le proxy de Windows. Vous pouvez en indiquer un autre, avec un identifiant, ou n’en utiliser aucun. S’applique aussi aux téléchargements de modèles et aux mises à jour.",
            Keywords = ["proxy", "réseau", "entreprise", "dsi", "squid", "pare-feu", "firewall", "ntlm", "identifiant", "contournement", "bypass", "connexion"],
        },
    ];
}
