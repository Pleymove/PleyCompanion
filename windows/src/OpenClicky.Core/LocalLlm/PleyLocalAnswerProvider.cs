// Pley Local : la source de réponses « Pley Local », servie par llama-server sur ce PC. Elle démarre le serveur à la
// première question (LlamaServerSupervisor), lui parle comme à un serveur compatible OpenAI (streaming, images, outils),
// puis le rend : il s’arrêtera seul après l’inactivité choisie. Aucun repli vers un service en ligne ici : seul le
// secours choisi par la personne dans Fournisseurs IA peut prendre le relais (ProviderRouter).

using OpenClicky.Core.Answers;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.LocalLlm;

public sealed class PleyLocalAnswerProvider(LlamaServerSupervisor supervisor, AnswerHttpTransport? transport = null) : IAnswerProvider
{
    /// <summary>
    /// Le silence toléré dans une réponse locale. Sur un processeur, la lecture d’une capture ou d’un long prompt peut
    /// durer plus de deux minutes avant le premier mot (banc Pley Local) : le délai des services en ligne (120 s) ferait
    /// échouer une réponse qui arrive.
    /// </summary>
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(6);

    /// <summary>Le transport des réponses locales : le client HTTP commun, avec le silence toléré ci-dessus.</summary>
    public static AnswerHttpTransport LocalTransport { get; } = async (request, cancellationToken) =>
    {
        var response = await HttpClients.Shared.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        return new AnswerHttpResponseLines((int)response.StatusCode, ResponseLines(response, cancellationToken));
    };

    private static async IAsyncEnumerable<string> ResponseLines(HttpResponseMessage response,
                                                                [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using (response)
        {
            var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await foreach (var line in AnswerHttpTransports.ReadLinesAsync(stream, IdleTimeout, cancellationToken).ConfigureAwait(false))
            {
                yield return line;
            }
        }
    }

    public async Task<AnswerResult> AnswerAsync(AnswerRequest request, Action<string> onTextChunk, CancellationToken cancellationToken = default)
    {
        LocalLlmLease lease;
        try
        {
            lease = await supervisor.AcquireAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (LocalLlmUnavailableException unavailable)
        {
            throw new AnswerProviderException(AnswerSource.PleyLocal, 0, unavailable.Message);
        }
        using (lease)
        {
            var adapted = LocalPrompt.Adapt(request, lease.Endpoint.SeesImages);
            PleyLocalWarmup.Remember(adapted, lease.Endpoint);
            var endpoint = lease.Endpoint;
            var provider = new OpenAIChatAnswerProvider(AnswerSource.PleyLocal, endpoint.ApiKey, endpoint.ModelId, transport ?? LocalTransport, endpoint.ChatCompletionsUrl);
            return await provider.AnswerAsync(adapted, onTextChunk, cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>Le serveur local de l’application, posé par la composition Windows au démarrage (null dans les tests et sur
/// une plateforme sans moteur).</summary>
public static class PleyLocalRuntime
{
    public static LlamaServerSupervisor? Supervisor { get; set; }
}
