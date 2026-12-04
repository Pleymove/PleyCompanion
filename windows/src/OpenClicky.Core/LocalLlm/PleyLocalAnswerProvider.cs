// Pley Local : la source de réponses « Pley Local », servie par llama-server sur ce PC. Elle démarre le serveur à la
// première question (LlamaServerSupervisor), lui parle comme à un serveur compatible OpenAI (streaming, images, outils),
// puis le rend : il s’arrêtera seul après l’inactivité choisie. Aucun repli vers un service en ligne ici : seul le
// secours choisi par la personne dans Fournisseurs IA peut prendre le relais (ProviderRouter).

using OpenClicky.Core.Answers;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.LocalLlm;

public sealed class PleyLocalAnswerProvider(LlamaServerSupervisor supervisor, AnswerHttpTransport? transport = null) : IAnswerProvider
{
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
            var adapted = LocalPrompt.Adapt(request);
            var endpoint = lease.Endpoint;
            var provider = new OpenAIChatAnswerProvider(AnswerSource.PleyLocal, endpoint.ApiKey, endpoint.ModelId, transport, endpoint.ChatCompletionsUrl);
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
