// Pley Local : préparer la réponse pendant que la personne parle. Dès qu’elle appuie sur la touche pour parler, le serveur
// local démarre s’il dort, puis lit une fois le prompt système et les outils (une demande d’un seul jeton) : llama-server
// les garde en cache, et la vraie question ne paie plus leur lecture. Le banc Pley Local a mesuré ce coût sur un
// processeur à 4 cœurs : de 14 s à plus de 2 min selon le modèle, pour moins de 5 s une fois en cache.
//
// Rien de ce que la personne a dit ou montré n’est envoyé : seulement le prompt système et la liste des outils.

using OpenClicky.Core.Answers;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.LocalLlm;

public static class PleyLocalWarmup
{
    /// <summary>La question factice de la préparation (aucune donnée de la personne).</summary>
    public const string WarmupUserPrompt = "Bonjour";

    private static readonly object Gate = new();
    private static (string SystemPrompt, IReadOnlyList<AnswerRequest.Tool> Tools)? lastShape;
    private static LocalLlmEndpoint? preparedEndpoint;
    private static Task? running;

    /// <summary>
    /// Retient la forme de la dernière question locale (prompt système et outils, sans la question ni les images) : la
    /// prochaine préparation lit la même, et ce serveur l’a déjà en cache.
    /// </summary>
    public static void Remember(AnswerRequest adapted, LocalLlmEndpoint endpoint)
    {
        lock (Gate)
        {
            lastShape = (adapted.SystemPrompt, adapted.Tools.ToList());
            preparedEndpoint = endpoint;
        }
    }

    /// <summary>
    /// Démarre le serveur au besoin et lui fait lire le prompt système et les outils, en arrière-plan. Ne fait rien quand ce
    /// serveur-là les a déjà lus. <paramref name="firstShape"/> sert tant qu’aucune question locale n’a été posée depuis
    /// le lancement de l’application. Les erreurs sont seulement notées dans le journal : la vraie question décidera.
    /// </summary>
    public static Task PrepareAsync(LlamaServerSupervisor supervisor, AnswerRequest firstShape, AnswerHttpTransport? transport = null,
                                    Action<string>? log = null)
    {
        lock (Gate)
        {
            if (running is { IsCompleted: false }) return running;
            running = Task.Run(() => WarmAsync(supervisor, firstShape, transport, log));
            return running;
        }
    }

    private static async Task WarmAsync(LlamaServerSupervisor supervisor, AnswerRequest firstShape, AnswerHttpTransport? transport, Action<string>? log)
    {
        try
        {
            using var lease = await supervisor.AcquireAsync().ConfigureAwait(false);
            (string SystemPrompt, IReadOnlyList<AnswerRequest.Tool> Tools) shape;
            lock (Gate)
            {
                if (preparedEndpoint == lease.Endpoint) return;
                shape = lastShape ?? (firstShape.SystemPrompt, firstShape.Tools.ToList());
            }
            var endpoint = lease.Endpoint;
            var request = new AnswerRequest([], shape.SystemPrompt, [], WarmupUserPrompt, shape.Tools, maxTokens: 1);
            var provider = new OpenAIChatAnswerProvider(AnswerSource.PleyLocal, endpoint.ApiKey, endpoint.ModelId,
                transport ?? PleyLocalAnswerProvider.LocalTransport, endpoint.ChatCompletionsUrl);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await provider.AnswerAsync(request, _ => { }).ConfigureAwait(false);
            lock (Gate) preparedEndpoint = endpoint;
            log?.Invoke($"pley local: prompt prepared in {watch.Elapsed.TotalSeconds:0.0} s ({shape.Tools.Count} tools)");
        }
        catch (Exception error)
        {
            log?.Invoke($"pley local: prompt not prepared ({error.GetType().Name})");
        }
    }

    /// <summary>Oublie la forme retenue (tests).</summary>
    internal static void Reset()
    {
        lock (Gate)
        {
            lastShape = null;
            preparedEndpoint = null;
            running = null;
        }
    }
}
