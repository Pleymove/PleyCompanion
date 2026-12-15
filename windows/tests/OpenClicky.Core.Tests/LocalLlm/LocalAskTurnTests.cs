// Pley Local : la question telle qu’un petit modèle la reçoit (prompt compact mesuré par le banc, liste des éléments de
// l’écran, consignes variables dans la question) et la préparation du prompt pendant que la personne parle.

using System.Net;
using System.Text.Json.Nodes;
using OpenClicky.Core.Answers;
using OpenClicky.Core.LocalLlm;
using OpenClicky.Core.Pointing;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Tests.LocalLlm;

public sealed class LocalAskTurnTests
{
    [Fact]
    public void ThePromptIsTheOneTheBenchMeasuredWordForWord()
    {
        // Le dépôt peut être extrait avec des fins de ligne Windows (CRLF) : elles ne font pas partie du prompt.
        var bench = File.ReadAllText(Path.Combine(RepositoryRoot(), "docs", "etudes", "pley-local", "banc", "banc.py")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = bench.IndexOf("COMPACT_PROMPT = (", StringComparison.Ordinal);
        var end = bench.IndexOf("\n)\n", start, StringComparison.Ordinal);
        var pieces = System.Text.RegularExpressions.Regex.Matches(bench[start..end], "\"((?:[^\"\\\\]|\\\\.)*)\"")
            .Select(match => match.Groups[1].Value.Replace("\\n", "\n", StringComparison.Ordinal));
        Assert.True(start >= 0 && end > start, "COMPACT_PROMPT introuvable dans banc.py");
        Assert.Equal(LocalAskTurn.BenchPrompt, string.Concat(pieces));
        // Le prompt envoyé garde celui du banc tel quel, puis ajoute seulement la suite de la conversation.
        Assert.Equal(LocalAskTurn.BenchPrompt + LocalAskTurn.ConversationLines, LocalAskTurn.SystemPrompt);
    }

    [Fact]
    public void TheLocalModelIsToldToFollowTheConversationAndToDevelopWhenAsked()
    {
        Assert.Contains("suite de cette conversation", LocalAskTurn.SystemPrompt, StringComparison.Ordinal);
        Assert.Contains("développe en plusieurs phrases", LocalAskTurn.SystemPrompt, StringComparison.Ordinal);
        Assert.StartsWith("\n", LocalAskTurn.ConversationLines, StringComparison.Ordinal);
        // En mode écrit, la consigne va dans la question : le prompt système reste le même (cache du serveur).
        var question = LocalAskTurn.UserPrompt("Explique-moi la photosynthèse.", null, LocalAskTurn.WrittenAnswerInstruction);
        Assert.Contains("[Consignes pour cette question : Cette réponse s'affiche à l'écran", question, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLocalAnswerPointsInTheOneScreenshotItSaw()
    {
        static OpenClicky.Core.Platform.CompanionScreenCapture Screen(string label, bool cursor, int x) =>
            new([], "image/png", label, cursor, 1920, 1080, new OpenClicky.Core.Platform.PixelRect(x, 0, 1920, 1080), 1, label, 1920, 1080);
        var left = Screen("screen 1", cursor: false, 0);
        var right = Screen("screen 2", cursor: true, 1920);

        // A zone marked on the left screen, the pointer now on the right one: « [POINT:x,y] » belongs to the left capture.
        var captures = LocalAskTurn.AnswerCaptures([left, right], left, sentAnImage: true);
        var only = Assert.Single(captures);
        Assert.Equal("screen 1", only.Label);
        Assert.True(only.IsCursorScreen);
        // No screenshot sent (screen withheld): the usual screens.
        Assert.Equal(2, LocalAskTurn.AnswerCaptures([left, right], left, sentAnImage: false).Count);
    }

    [Fact]
    public void OnlyPleyLocalGetsTheLocalTurn()
    {
        Assert.True(LocalAskTurn.AnswersLocally(AnswerSource.PleyLocal));
        Assert.False(LocalAskTurn.AnswersLocally(AnswerSource.Ollama));
        Assert.False(LocalAskTurn.AnswersLocally(null));
    }

    [Fact]
    public void TheElementListFollowsTheBenchFormatInReadingOrder()
    {
        AccessibleElementCandidate[] controls =
        [
            new("Button", "Enregistrer", [], new ScreenPoint(900, 40), new ScreenRect(860, 25, 80, 30)),
            new("Hyperlink", "Accueil", [], new ScreenPoint(60, 40), new ScreenRect(30, 30, 60, 20)),
            new("Button", "", [], new ScreenPoint(10, 10)),
        ];
        ScreenTextLine[] text =
        [
            new("Rapport annuel 2026", new ScreenRect(100, 200, 300, 20)),
            new("Enregistrer", new ScreenRect(870, 30, 60, 20)),
            new("x", new ScreenRect(5, 700, 5, 5)),
        ];

        var block = LocalAskTurn.ElementsBlock(controls, text, 1280, 800);

        Assert.Equal(
            "[Éléments de l'écran lus par l'accessibilité Windows et l'OCR, coordonnées en pixels de la capture 1280x800 :\n"
            + "1. lien « Accueil » centre (60,40)\n"
            + "2. bouton « Enregistrer » centre (900,40)\n"
            + "3. texte « Rapport annuel 2026 » centre (250,210)]",
            block);
    }

    [Fact]
    public void TheListIsBoundedAndNamesAreCut()
    {
        var controls = Enumerable.Range(0, 200)
            .Select(index => new AccessibleElementCandidate("ListItem", "Élément " + index + new string('a', 100), [], new ScreenPoint(10, index * 3)))
            .ToList();

        var block = LocalAskTurn.ElementsBlock(controls, [], 1280, 800)!;

        Assert.Equal(LocalAskTurn.MaximumElements, block.Split('\n').Length - 1);
        Assert.DoesNotContain(new string('a', 60), block, StringComparison.Ordinal);
        Assert.Contains("élément de liste « Élément 0", block, StringComparison.Ordinal);
        Assert.Null(LocalAskTurn.ElementsBlock([], [], 1280, 800));
    }

    [Fact]
    public void WhatChangesGoesInTheQuestionAndThePromptStaysTheSame()
    {
        var prompt = LocalAskTurn.UserPrompt("Où est le bouton ?", "[Éléments…]", "\n\nmemories: Pierre préfère le tutoiement.");
        Assert.Equal("Où est le bouton ?\n\n[Éléments…]\n\n[Consignes pour cette question : memories: Pierre préfère le tutoiement.]", prompt);
        Assert.Equal("Bonjour", LocalAskTurn.UserPrompt("Bonjour", null, ""));
    }

    [Fact]
    public async Task ASlowOrFailingReadingNeverHoldsTheQuestion()
    {
        var never = new TaskCompletionSource<IReadOnlyList<AccessibleElementCandidate>>();
        var block = await LocalAskTurn.ReadElementsAsync(
            _ => never.Task,
            _ => Task.FromResult<IReadOnlyList<ScreenTextLine>>([new("Valider", new ScreenRect(10, 10, 50, 20))]),
            1280, 800, TimeSpan.FromMilliseconds(100));
        Assert.Equal("[Éléments de l'écran lus par l'accessibilité Windows et l'OCR, coordonnées en pixels de la capture 1280x800 :\n1. texte « Valider » centre (35,20)]", block);

        var failed = await LocalAskTurn.ReadElementsAsync(
            _ => throw new InvalidOperationException("uia"),
            _ => Task.FromException<IReadOnlyList<ScreenTextLine>>(new IOException("ocr")),
            1280, 800, TimeSpan.FromSeconds(1));
        Assert.Null(failed);
    }

    [Fact]
    public async Task TheServerReadsThePromptOnceWhileThePersonSpeaksAndNothingTheySaidIsSent()
    {
        PleyLocalWarmup.Reset();
        var folder = Path.Combine(Path.GetTempPath(), "pley-local-warmup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            foreach (var file in new[] { "llama-server.exe", "model.gguf" }) File.WriteAllText(Path.Combine(folder, file), "x");
            var plan = new LlamaServerPlan(Path.Combine(folder, "llama-server.exe"), Path.Combine(folder, "model.gguf"), null, "qwen3.5-4b", 16384, 4, GpuOffload.None);
            var runner = new LlamaServerTests.FakeLlamaRunner();
            await using var supervisor = new LlamaServerSupervisor(runner, () => plan, new HttpClient(new LlamaServerTests.Health(HttpStatusCode.OK)), _ => { },
                freePort: () => 41000);
            var bodies = new List<JsonObject>();
            AnswerHttpTransport transport = async (request, _) =>
            {
                bodies.Add((JsonNode.Parse(await request.Content!.ReadAsStringAsync()) as JsonObject)!);
                return new AnswerHttpResponseLines(200, Lines("data: [DONE]"));
            };
            var tool = new AnswerRequest.Tool("open_url", "Ouvrir un site", """{"type":"object","properties":{}}""");
            var first = new AnswerRequest([], LocalAskTurn.SystemPrompt, [], "", [tool]);
            var log = new List<string>();

            await PleyLocalWarmup.PrepareAsync(supervisor, first, transport, log.Add);
            await PleyLocalWarmup.PrepareAsync(supervisor, first, transport, log.Add);

            var body = Assert.Single(bodies);
            Assert.Single(runner.Requests);
            var messages = body["messages"]!.AsArray();
            Assert.Equal(LocalAskTurn.SystemPrompt, messages[0]!["content"]!.GetValue<string>());
            Assert.Equal(PleyLocalWarmup.WarmupUserPrompt, messages[^1]!["content"]!.AsArray()[^1]!["text"]!.GetValue<string>());
            Assert.DoesNotContain("image_url", body.ToJsonString(), StringComparison.Ordinal);
            Assert.Equal(1, body["max_tokens"]!.GetValue<int>());
            Assert.Equal("open_url", body["tools"]![0]!["function"]!["name"]!.GetValue<string>());
            Assert.Contains(log, line => line.StartsWith("pley local: prompt prepared", StringComparison.Ordinal));
        }
        finally
        {
            PleyLocalWarmup.Reset();
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    private static async IAsyncEnumerable<string> Lines(params string[] lines)
    {
        foreach (var line in lines)
        {
            await Task.Yield();
            yield return line;
        }
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "docs", "etudes"))) directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("racine du dépôt introuvable");
    }
}
