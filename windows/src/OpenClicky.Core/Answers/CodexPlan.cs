// The ChatGPT plan card of the « Fournisseurs IA » page, through Codex App Server only (OpenAI's documented interface,
// https://learn.chatgpt.com/docs/app-server): whether Codex is installed, how it is signed in (account/read), the
// models it offers (model/list), the plan's usage (account/rateLimits/read), and OpenAI's own ChatGPT sign-in
// (account/login/start, then the account/login/completed notification). The sign-in page opens in the person's browser
// and Codex keeps the tokens: PleyCompanion never sees, reads or stores a ChatGPT cookie or token.

using System.Text.Json.Nodes;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Answers;

/// <summary>What Codex says about itself. Problem: it is installed but could not be asked (too old, broken).</summary>
public sealed record CodexPlanState(bool Installed, CodexAccount? Account, IReadOnlyList<CodexModel> Models, CodexUsage? Usage, string? Problem)
{
    public static CodexPlanState NotInstalled { get; } = new(false, null, [], null, null);

    public bool SignedInWithChatGpt => Account?.SignIn == CodexSignIn.ChatGpt;
}

/// <param name="SignedIn">Codex now says it is signed in with ChatGPT.</param>
public sealed record CodexSignInOutcome(bool SignedIn, string Sentence);

public sealed class CodexPlan(Func<Task<string?>> locate, Func<string, CodexAppServerSessions> sessionsFor)
{
    public static CodexPlan Live { get; } = new(PlanCLIs.CodexPathAsync,
        path => CodexAppServerSessions.ForExecutable(path, AnswerProviderFactory.AppVersion));

    /// <summary>How long the browser sign-in may take before it is given up (Codex's own login server stops too).</summary>
    public static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(10);

    public const string NotInstalledSentence = "Codex n’est pas installé sur ce PC. Installez-le, puis revenez ici pour vous connecter avec votre compte ChatGPT.";
    public const string SignedOutSentence = "Codex est installé mais n’est pas connecté à ChatGPT.";
    public const string ApiKeySentence = "Codex est connecté avec une clé API OpenAI, facturée à l’usage : PleyCompanion ne s’en sert pas comme abonnement. Reconnectez-le avec ChatGPT.";

    /// <summary>Reads Codex's state. Never throws for Codex's own failures: they become `Problem`.</summary>
    public async Task<CodexPlanState> ReadAsync(CancellationToken cancellationToken = default)
    {
        var path = await locate().ConfigureAwait(false);
        if (path is null) return CodexPlanState.NotInstalled;
        var workingDirectory = PlanCLIs.MakeScratchWorkingDirectory();
        try
        {
            using var client = await sessionsFor(path).OpenAsync(workingDirectory, cancellationToken).ConfigureAwait(false);
            var account = await client.ReadAccountAsync(cancellationToken).ConfigureAwait(false);
            IReadOnlyList<CodexModel> models = [];
            try { models = await client.ListModelsAsync(cancellationToken).ConfigureAwait(false); }
            catch (CodexAppServerException error) { AppLog.Write($"codex: model/list failed ({error.Code})"); }
            CodexUsage? usage = null;
            if (account.SignIn == CodexSignIn.ChatGpt)
            {
                try { usage = await client.ReadUsageAsync(cancellationToken).ConfigureAwait(false); }
                catch (CodexAppServerException error) { AppLog.Write($"codex: rateLimits/read failed ({error.Code})"); }
            }
            return new CodexPlanState(true, account, models, usage, null);
        }
        catch (CodexAppServerException error)
        {
            AppLog.Write($"codex: app-server unavailable ({error.Code})");
            return new CodexPlanState(true, null, [], null,
                $"Codex ne répond pas à PleyCompanion : {CodexAnswerProvider.HumanSentence(error.Message)} Mettez Codex à jour, puis réessayez.");
        }
        finally
        {
            TryDelete(workingDirectory);
        }
    }

    /// <summary>
    /// OpenAI's ChatGPT sign-in through Codex: `openBrowser` receives OpenAI's sign-in page (checked to be on openai.com
    /// or chatgpt.com), and the call waits until Codex says the sign-in finished, failed or timed out.
    /// </summary>
    public async Task<CodexSignInOutcome> SignInAsync(Action<string> openBrowser, CancellationToken cancellationToken = default, TimeSpan? timeout = null)
    {
        var path = await locate().ConfigureAwait(false);
        if (path is null) return new CodexSignInOutcome(false, NotInstalledSentence);
        var workingDirectory = PlanCLIs.MakeScratchWorkingDirectory();
        try
        {
            using var client = await sessionsFor(path).OpenAsync(workingDirectory, cancellationToken).ConfigureAwait(false);
            var finished = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            client.Notification += (method, parameters) =>
            {
                if (method == "account/login/completed") finished.TrySetResult(parameters);
                else if (method == "pley/closed") finished.TrySetException(new CodexAppServerException("Codex s’est arrêté pendant la connexion."));
            };
            var login = await client.StartChatGptLoginAsync(cancellationToken).ConfigureAwait(false);
            openBrowser(login.AuthUrl);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(timeout ?? SignInTimeout);
            JsonObject completed;
            try
            {
                completed = await finished.Task.WaitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { await client.CancelLoginAsync(login.LoginId, CancellationToken.None).ConfigureAwait(false); }
                catch (CodexAppServerException) { }
                if (cancellationToken.IsCancellationRequested) return new CodexSignInOutcome(false, "Connexion annulée.");
                return new CodexSignInOutcome(false, "La connexion n’a pas été terminée à temps dans le navigateur. Réessayez.");
            }
            if (JsonHelpers.Bool(completed["success"]) != true)
            {
                var reason = JsonHelpers.String(completed["error"]);
                return new CodexSignInOutcome(false, reason is { Length: > 0 } ? $"La connexion n’a pas abouti : {reason}" : "La connexion n’a pas abouti.");
            }
            var account = await client.ReadAccountAsync(cancellationToken).ConfigureAwait(false);
            return account.SignIn == CodexSignIn.ChatGpt
                ? new CodexSignInOutcome(true, account.PlanName is { } plan ? $"Connecté avec ChatGPT ({plan})." : "Connecté avec ChatGPT.")
                : new CodexSignInOutcome(false, ApiKeySentence);
        }
        catch (CodexAppServerException error)
        {
            return new CodexSignInOutcome(false, $"Codex n’a pas pu ouvrir la connexion ChatGPT : {CodexAnswerProvider.HumanSentence(error.Message)}");
        }
        finally
        {
            TryDelete(workingDirectory);
        }
    }

    private static void TryDelete(string directory)
    {
        try { Directory.Delete(directory, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The card's line on how Codex is signed in. Signed in is not « works »: only a test says that.</summary>
    public static string StateSentence(CodexPlanState state) => state switch
    {
        { Installed: false } => NotInstalledSentence,
        { Problem: { } problem } => problem,
        { Account.SignIn: CodexSignIn.ChatGpt } => state.Account.PlanName is { } plan
            ? $"Compte ChatGPT {plan} connecté dans Codex."
            : "Compte ChatGPT connecté dans Codex.",
        { Account.SignIn: CodexSignIn.ApiKey or CodexSignIn.Other } => ApiKeySentence,
        _ => SignedOutSentence,
    };

    /// <summary>« Abonnement utilisé à 35 % sur la période en cours, remise à zéro à 14:20. » or the limit reached.</summary>
    public static string? UsageSentence(CodexUsage? usage)
    {
        if (usage is null) return null;
        string? reset = null;
        if (usage.ResetsAt is { } at)
        {
            var local = at.ToLocalTime();
            reset = local.Date == DateTimeOffset.Now.ToLocalTime().Date ? $"à {local.Hour:00}:{local.Minute:00}" : Providers.ProviderPage.When(at);
        }
        if (usage.LimitReached)
        {
            return reset is null ? "Limite de l’abonnement atteinte pour la période en cours." : $"Limite de l’abonnement atteinte : de nouveau disponible {reset}.";
        }
        return reset is null
            ? $"Abonnement utilisé à {usage.UsedPercent} % sur la période en cours."
            : $"Abonnement utilisé à {usage.UsedPercent} % sur la période en cours, remise à zéro {reset}.";
    }

    /// <summary>The model picker: Codex's own default first, then every model Codex lists (its default marked).</summary>
    public static IReadOnlyList<(string Id, string Title)> ModelChoices(IReadOnlyList<CodexModel> models, string? picked)
    {
        var options = new List<(string Id, string Title)> { ("", "Celui de Codex par défaut") };
        foreach (var model in models)
        {
            var title = model.DisplayName;
            if (!model.SeesImages) title += " (ne voit pas les images)";
            if (model.IsDefault) title += " · par défaut";
            options.Add((model.Id, title));
        }
        if (picked is { Length: > 0 } && options.All(option => option.Id != picked)) options.Add((picked, $"{picked} (n’est plus proposé)"));
        return options;
    }
}
