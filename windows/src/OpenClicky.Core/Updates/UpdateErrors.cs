// Turns what the engine raised into a short French explanation and a kind: a network problem (try
// again), a package that failed its integrity check (it is deleted, nothing was installed), or
// something else (the log has the detail).

using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace OpenClicky.Core.Updates;

public static class UpdateErrors
{
    public const string NoConnection = "Impossible de joindre le serveur des mises à jour. Vérifiez votre connexion Internet, puis réessayez.";
    public const string Interrupted = "Le téléchargement a été interrompu. Vérifiez votre connexion Internet, puis réessayez.";
    public const string TimedOut = "Le serveur des mises à jour met trop de temps à répondre. Réessayez dans un instant.";
    public const string RateLimited = "GitHub limite temporairement les vérifications. Réessayez dans une heure.";
    public const string InvalidPackage = "Le fichier téléchargé ne correspond pas à l’empreinte SHA-256 publiée. Il a été supprimé et rien n’a été installé. Réessayez plus tard.";
    public const string InvalidFeed = "La liste des versions publiées est illisible. Réessayez plus tard.";

    public static UpdateFailure Classify(Exception error, UpdateStage during)
    {
        foreach (var exception in Chain(error))
        {
            switch (exception)
            {
                case UpdateIntegrityException:
                    return new(UpdateFailureKind.Integrity, InvalidPackage, during);
                case HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests }:
                    return new(UpdateFailureKind.Network, RateLimited, during);
                case HttpRequestException { StatusCode: { } status }:
                    return new(UpdateFailureKind.Network, $"Le serveur des mises à jour a répondu par une erreur {(int)status}. Réessayez plus tard.", during);
                case HttpIOException:
                    return new(UpdateFailureKind.Network, Interrupted, during);
                case IOException io when io.Message.Contains("ended prematurely", StringComparison.OrdinalIgnoreCase):
                    return new(UpdateFailureKind.Network, Interrupted, during);
                case TimeoutException or TaskCanceledException:
                    return new(UpdateFailureKind.Network, TimedOut, during);
                case System.Text.Json.JsonException:
                    return new(UpdateFailureKind.Other, InvalidFeed, during);
            }
        }
        foreach (var exception in Chain(error))
        {
            if (exception is HttpRequestException or SocketException or WebException)
            {
                return new(UpdateFailureKind.Network, during == UpdateStage.Downloading ? Interrupted : NoConnection, during);
            }
        }
        return new(UpdateFailureKind.Other, $"La mise à jour n’a pas pu aboutir ({error.GetType().Name}). Le journal contient le détail.", during);
    }

    private static IEnumerable<Exception> Chain(Exception error)
    {
        var pending = new Stack<Exception>();
        pending.Push(error);
        var seen = 0;
        while (pending.Count > 0 && seen++ < 32)
        {
            var exception = pending.Pop();
            yield return exception;
            if (exception is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions.Reverse()) pending.Push(inner);
            }
            else if (exception.InnerException is { } inner)
            {
                pending.Push(inner);
            }
        }
    }
}
