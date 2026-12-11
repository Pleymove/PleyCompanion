//
//  AiGatewayCheck.cs
//  PleyCompanion (Réseau d'entreprise)
//
//  « Tester » next to the AI gateway: asks the gateway's health address (« /pley-sante », one line of nginx in
//  windows/docs/reseau-entreprise.md) with its token, and says in French what came back. It checks that the PC reaches
//  the server and that the token is accepted; a real question through the gateway is the provider's own Tester.
//

using System.Net;

namespace OpenClicky.Core.Network;

public static class AiGatewayCheck
{
    public const string HealthPath = "pley-sante";

    public static Uri HealthUrl(Uri gateway) => new($"{gateway.AbsoluteUri.TrimEnd('/')}/{HealthPath}");

    /// <summary>The sentence to show. Never throws, never names the token.</summary>
    public static async Task<string> CheckAsync(Uri gateway, string? token, HttpMessageInvoker client, TimeSpan? timeout = null,
                                                CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout ?? TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get, HealthUrl(gateway));
        if (!string.IsNullOrEmpty(token)) request.Headers.TryAddWithoutValidation(AiGateway.TokenHeader, token);
        try
        {
            using var response = await client.SendAsync(request, limit.Token).ConfigureAwait(false);
            return Sentence(response.StatusCode);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return "La passerelle ne répond pas (15 s). Vérifiez l’adresse, le tunnel (Tailscale, WireGuard) et que le serveur est démarré.";
        }
        catch (HttpRequestException error)
        {
            return error.InnerException is System.Security.Authentication.AuthenticationException
                ? "Connexion sécurisée refusée : le certificat https de la passerelle n’est pas reconnu par Windows."
                : "Impossible de joindre la passerelle. Vérifiez l’adresse, le tunnel (Tailscale, WireGuard) et le pare-feu du serveur.";
        }
    }

    public static string Sentence(HttpStatusCode status) => (int)status switch
    {
        >= 200 and < 300 => "La passerelle répond et accepte ce PC. Testez ensuite un fournisseur dans « Vos fournisseurs ».",
        401 or 403 => "La passerelle répond, mais refuse le jeton d’accès. Vérifiez-le.",
        404 => $"Le serveur répond, mais n’a pas d’adresse /{HealthPath}. Ajoutez-la (voir le guide de mise en place) ou testez directement un fournisseur.",
        407 => "Le proxy demande un identifiant. Renseignez-le dans « Proxy », ou utilisez votre session Windows.",
        _ => $"La passerelle a répondu {(int)status}. Vérifiez sa configuration.",
    };
}
