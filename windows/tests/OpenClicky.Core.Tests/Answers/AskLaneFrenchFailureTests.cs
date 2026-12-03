// French replies hear why a question failed in French, naming what failed (0.13.0).

using System.Net.Http;
using OpenClicky.Core.Answers;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Tests.Answers;

public class AskLaneFrenchFailureTests
{
    private static BackendHttpException Refused(int status) => new(BackendHttpException.ServiceKind.Answers, status, []);

    [Fact]
    public void EachFailureHasItsFrenchSentence()
    {
        Assert.Contains("connexion", AskLaneFailures.FrenchAskFailureSentence(new HttpRequestException(HttpRequestError.ConnectionError, "reset")));
        Assert.Contains("surchargé", AskLaneFailures.FrenchAskFailureSentence(Refused(529)));
        Assert.Contains("surchargé", AskLaneFailures.FrenchAskFailureSentence(Refused(503)));
        Assert.Contains("clé", AskLaneFailures.FrenchAskFailureSentence(Refused(401)));
        Assert.Contains("écran", AskLaneFailures.FrenchAskFailureSentence(new AskScreenCaptureException(new IOException())));
        Assert.Contains("interrompue", AskLaneFailures.FrenchAskFailureSentence(new ClaudeApiException(ClaudeAPI.MidStreamErrorCode, "x")));
        Assert.Equal("Quelque chose s’est mal passé. Reposez votre question.", AskLaneFailures.FrenchAskFailureSentence(new InvalidOperationException()));
    }

    [Fact]
    public void NoFrenchSentenceNamesOpenClicky()
    {
        Exception[] errors = [new HttpRequestException(HttpRequestError.ConnectionError, "x"), Refused(529), Refused(401), new InvalidOperationException()];
        Assert.All(errors, error => Assert.DoesNotContain("openclicky", AskLaneFailures.FrenchAskFailureSentence(error), StringComparison.OrdinalIgnoreCase));
    }
}
