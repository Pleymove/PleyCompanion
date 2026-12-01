// A finished drawing played again and kept: its timeline (when each line starts and ends in a video or an exported
// animation), the page's recording of it (only what the player reads), the HTML page that plays it in a browser (built
// from the shipped assets, no network, no program, no inline code but its import map) and its project file (.pleydessin).
// Also the frame-by-frame messages to the page and the spoken requests that export the animation.

using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Plugins.DrawStage;

namespace OpenClicky.Core.Tests.Plugins;

public partial class DrawingExportTests
{
    private static readonly byte[] Wav = [.. "RIFF"u8.ToArray(), 36, 0, 0, 0, .. "WAVEfmt "u8.ToArray(), 16, 0, 0, 0];

    private static readonly DrawnAnswer Rocket = new(
        ["comment vole une fusée ?"],
        "step(1); say(\"Une fusée, c'est un tube.\")\ncard(100, 40, 600, 500, {title: 'Comment vole une fusée'})\nstep(2); say(\"Les gaz poussent.\")\n",
        new PixelRect(0, 0, 1920, 1080), 1.5, 1280, 720,
        [new DrawnLine("Une fusée, c'est un tube.", 2.5, 3, Wav), new DrawnLine("Les gaz poussent.", 1.5, 0.4, null)]);

    private const string RecordingJson = """
        {"version":1,"w":1280,"h":720,"box":{"x":90,"y":30,"w":620,"h":520},"extra":"dropped",
         "results":[{"marks":[{"do":"card","at":[100,40],"w":600,"h":500,"title":"Comment vole une fusée"}],"says":[{"text":"Une fusée, c'est un tube.","step":1,"at":0}],"program":"fetch(1)"},
                    {"marks":[{"do":"text","at":[120,80],"text":"</script><script>alert(1)</script>"}],"says":[{"text":"Les gaz poussent.","step":2,"at":1}]}],
         "photos":[{"query":"fusée","text":"une fusée","data":"data:image/png;base64,iVBORw0KGgo=","credit":"Wikimedia"},
                   {"query":"lien","text":"x","data":"https://example.com/leak.png"}],
         "pieces":[{"id":"part3","kind":"glb","data":"data:model/gltf-binary;base64,AQID","madeBy":"m"},{"id":"part4","kind":"glb","data":"https://example.com/x.glb"}]}
        """;

    // MARK: - timeline

    [Fact]
    public void TheTimelineSaysEachLineInTurnAfterALead()
    {
        var timeline = DrawingTimeline.Of(Rocket.Lines);
        // The first pause is cut to a second; the second line comes after its own pause.
        Assert.Equal(1.6, timeline.Lines[0].Start, 6);
        Assert.Equal(4.1, timeline.Lines[0].End, 6);
        Assert.Equal(4.5, timeline.Lines[1].Start, 6);
        Assert.Equal(6.0, timeline.Lines[1].End, 6);
        Assert.Equal(7.5, timeline.End, 6);
        Assert.Equal([true, false, true, false], timeline.Cues.Select(cue => cue.Starts));
        Assert.Equal([0, 0, 1, 1], timeline.Cues.Select(cue => cue.Line));
        // 30 frames a second, the last one at or just past the end.
        Assert.Equal(226, timeline.FrameCount(30));
        Assert.Equal(451, timeline.FrameCount(60));
    }

    [Fact]
    public void ABrokenLineLengthStillGivesAUsableTimeline()
    {
        var timeline = DrawingTimeline.Of([new DrawnLine("a", double.NaN, -3, null), new DrawnLine("b", 1e9, double.PositiveInfinity, null)]);
        Assert.All(timeline.Lines, line => Assert.True(line.End > line.Start && double.IsFinite(line.End)));
        Assert.True(timeline.End <= DrawingTimeline.Longest);
        Assert.Equal(DrawingTimeline.Lead + DrawingTimeline.Tail, DrawingTimeline.Of([]).End, 6);
    }

    // MARK: - frame by frame

    [Fact]
    public void TheVideoReplayTellsThePageItsClock()
    {
        Assert.True((bool)JsonNode.Parse(DrawStageMessages.BeginStream(800, 600, DrawStagePace.Speech, frames: true))!["frames"]!);
        Assert.Null(JsonNode.Parse(DrawStageMessages.BeginStream(800, 600, DrawStagePace.Speech))!["frames"]);
        var frame = JsonNode.Parse(DrawStageMessages.FrameAt(1.23456, 7))!;
        Assert.Equal(1.2346, (double)frame["t"]!, 6);
        Assert.Equal(7, (int)frame["seq"]!);
        Assert.Null(JsonNode.Parse(DrawStageMessages.FrameAt(null))!["t"]);
        Assert.Equal(2.5, (double)JsonNode.Parse(DrawStageMessages.Line("lineStarted", 1, 2.5))!["at"]!);
        Assert.Null(JsonNode.Parse(DrawStageMessages.Line("lineEnded", 1))!["at"]);
    }

    private sealed class Page : IDrawStageSurface
    {
        public readonly List<string> Posted = [];
        public Action<string>? MessageReceived { get; set; }
        public void Present(PixelRect frame, double scale) { }
        public void Hide() { }
        public void Prepare() { }
        public void Post(string json)
        {
            Posted.Add(json);
            var message = JsonNode.Parse(json)!;
            switch ((string)message["type"]!)
            {
                case "frameAt" when message["seq"] is { } seq:
                    MessageReceived?.Invoke($$"""{"type":"frameReady","seq":{{(int)seq}},"t":{{(double)message["t"]!}}}""");
                    break;
                case "exportRecording":
                    MessageReceived?.Invoke($$"""{"type":"recordingData","data":{{RecordingJson}}}""");
                    break;
            }
        }
    }

    [Fact]
    public async Task AFrameIsReadyOnceThePageSaysSo()
    {
        var page = new Page();
        var stage = new DrawStageController { Surface = page };
        page.MessageReceived!("""{"type":"ready"}""");
        Assert.True(await stage.FrameAtAsync(0.5, TimeSpan.FromSeconds(2)));
        // An answer for another frame is not this one's.
        var quiet = new DrawStageController { Surface = new Page() };
        Assert.False(await quiet.FrameAtAsync(0.5, TimeSpan.FromMilliseconds(50)));
        var recording = await stage.ExportRecordingAsync(TimeSpan.FromSeconds(2));
        Assert.Contains("\"results\"", recording);
        Assert.True(stage.PlayRecording(new PixelRect(0, 0, 10, 10), 1, recording!, Rocket.Program, keepPlace: true, frames: true));
        var play = JsonNode.Parse(page.Posted[^1])!;
        Assert.Equal("playRecording", (string)play["type"]!);
        Assert.True((bool)play["frames"]! && (bool)play["keepPlace"]!);
        Assert.Equal(Rocket.Program, (string)play["program"]!);
        Assert.Null(play["data"]!["extra"]);
        Assert.False(stage.PlayRecording(new PixelRect(0, 0, 10, 10), 1, "not json", null));
    }

    [Fact]
    public void TheStageCountsWhatItShowsSoAStoppedSaveLeavesTheNextDrawingAlone()
    {
        var stage = new DrawStageController { Surface = new Page() };
        var frame = new PixelRect(0, 0, 10, 10);
        var before = stage.Showing;
        // A save's replay starts: the number it keeps.
        Assert.True(stage.PlayRecording(frame, 1, RecordingJson, Rocket.Program, keepPlace: true, frames: true));
        var replay = stage.Showing;
        Assert.NotEqual(before, replay);
        // A drawing opened (or a question drawn, or a follow-up) meanwhile is another one, and so is a cleared stage.
        stage.Clear("a saved drawing was opened");
        Assert.NotEqual(replay, stage.Showing);
        Assert.True(stage.PlayRecording(frame, 1, RecordingJson, null));
        Assert.NotEqual(replay, stage.Showing);
        var opened = stage.Showing;
        stage.Continue(frame, 1);
        Assert.NotEqual(opened, stage.Showing);
        stage.Begin(frame, 1, 100, 100);
        Assert.NotEqual(opened + 1, stage.Showing);
        // A recording that isn't one shows nothing, and changes nothing.
        var shown = stage.Showing;
        Assert.False(stage.PlayRecording(frame, 1, "not json", null));
        Assert.Equal(shown, stage.Showing);
    }

    // MARK: - the recording

    [Fact]
    public void TheRecordingKeepsOnlyWhatThePlayerReads()
    {
        var clean = DrawingRecording.Clean(RecordingJson)!;
        Assert.Null(clean["extra"]);
        Assert.Null(clean["results"]![0]!["program"]);
        Assert.Equal(2, clean["results"]!.AsArray().Count);
        // A photo or a piece is an image or a model inline, never a link.
        Assert.Equal("data:image/png;base64,iVBORw0KGgo=", (string)clean["photos"]![0]!["data"]!);
        Assert.Null(clean["photos"]![1]!["data"]);
        Assert.True((bool)clean["photos"]![1]!["failed"]!);
        Assert.Equal("glb", (string)clean["pieces"]![0]!["kind"]!);
        Assert.True((bool)clean["pieces"]![1]!["failed"]!);
        Assert.Null(clean["pieces"]![1]!["data"]);
        Assert.Equal(620, (double)clean["box"]!["w"]!);
        Assert.Null(DrawingRecording.Clean("{\"marks\":[]}"));
        Assert.Null(DrawingRecording.Clean("[1,2]"));
        Assert.Null(DrawingRecording.Clean(""));
    }

    // MARK: - the HTML animation

    private static string DrawStageFolder()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "OpenClicky.Windows.sln"))) directory = directory.Parent;
        Assert.NotNull(directory);
        return Path.Combine(directory!.FullName, "src", "OpenClicky.Windows", "Assets", "DrawStage");
    }

    private static DrawingExportAssets ShippedAssets() =>
        DrawingExportAssets.Load(file => File.ReadAllText(Path.Combine(DrawStageFolder(), file.Replace('/', Path.DirectorySeparatorChar))));

    [Fact]
    public void TheAnimationIsOnePageWithNoNetworkAndNoProgram()
    {
        var html = DrawingAnimationExport.Build(ShippedAssets(), Rocket.Title, RecordingJson, Rocket.Lines, withVoice: true);
        // For the browser check (windows/scripts/drawstage-probe.mjs export): PLEY_EXPORT_OUT=<file.html>.
        if (Environment.GetEnvironmentVariable("PLEY_EXPORT_OUT") is { Length: > 0 } output)
        {
            var recording = Environment.GetEnvironmentVariable("PLEY_EXPORT_RECORDING") is { Length: > 0 } file ? File.ReadAllText(file) : RecordingJson;
            // PLEY_EXPORT_VOICE=<file.wav>: every line says it (to check the voice plays with its line).
            var voice = Environment.GetEnvironmentVariable("PLEY_EXPORT_VOICE") is { Length: > 0 } wav ? File.ReadAllBytes(wav) : null;
            File.WriteAllText(output, DrawingAnimationExport.Build(ShippedAssets(), "Comment vole une fusée", recording,
                [.. SampleLines().Select(line => line with { Audio = voice })], withVoice: true));
        }

        Assert.StartsWith("<!doctype html>", html);
        Assert.DoesNotContain("{{", html);
        Assert.Contains("<title>Comment vole une fusée</title>", html);
        var policy = Policy().Match(html).Groups[1].Value;
        Assert.Contains("default-src 'none'", policy);
        Assert.Contains("connect-src 'none'", policy);
        Assert.Contains("worker-src 'none'", policy);
        Assert.DoesNotContain("unsafe-inline", policy);
        Assert.DoesNotContain("unsafe-eval", policy);
        Assert.DoesNotContain("http", policy);
        // The import map is the one inline script, allowed by its hash.
        var importMap = ImportMap().Match(html).Groups[1].Value;
        var hash = "sha256-" + Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(importMap)));
        Assert.Contains($"'{hash}'", policy);
        Assert.Equal(["three", "three/core", "three/room-environment"], JsonNode.Parse(importMap)!["imports"]!.AsObject().Select(p => p.Key));
        // Every other script is the app's own, inline as data: (no address to fetch).
        var sources = ScriptSource().Matches(html).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(3, sources.Count);
        Assert.All(sources, source => Assert.StartsWith("data:text/javascript;base64,", source));
        var figure3d = Encoding.UTF8.GetString(Convert.FromBase64String(sources[1]["data:text/javascript;base64,".Length..]));
        Assert.Contains("from 'three'", figure3d);
        Assert.DoesNotContain("./vendor/", figure3d);

        // The drawing's data can't end its script element, and holds no program.
        var data = DataBlock().Match(html).Groups[1].Value;
        Assert.DoesNotContain("<", data);
        Assert.DoesNotContain("step(", data);
        Assert.DoesNotContain("fetch(1)", data);
        var parsed = JsonNode.Parse(data)!;
        Assert.Equal(DrawingAnimationExport.Format, (string)parsed["format"]!);
        Assert.Equal("</script><script>alert(1)</script>", (string)parsed["recording"]!["results"]![1]!["marks"]![0]!["text"]!);
        Assert.Equal(7.5, (double)parsed["timeline"]!["end"]!, 6);
        Assert.StartsWith("data:audio/wav;base64,", (string)parsed["voice"]![0]!);
        Assert.Null(parsed["voice"]![1]);
        Assert.Null(parsed["questions"]);
        Assert.DoesNotContain("comment vole une fusée ?", html);
    }

    [Fact]
    public void TheAnimationCanLeaveTheVoiceOut()
    {
        var html = DrawingAnimationExport.Build(ShippedAssets(), "x", RecordingJson, Rocket.Lines, withVoice: false);
        Assert.Null(JsonNode.Parse(DataBlock().Match(html).Groups[1].Value)!["voice"]);
        Assert.Throws<InvalidDataException>(() => DrawingAnimationExport.Build(ShippedAssets(), "x", "{}", Rocket.Lines, withVoice: false));
    }

    [Fact]
    public void ATemplateWithAPlaceholderTwiceOrMissingIsRefused()
    {
        var assets = ShippedAssets();
        Assert.Throws<InvalidDataException>(() => DrawingAnimationExport.Build(assets with { Template = assets.Template + "{{data}}" }, "x", RecordingJson, Rocket.Lines, false));
        Assert.Throws<InvalidDataException>(() => DrawingAnimationExport.Build(assets with { Template = assets.Template.Replace("{{csp}}", "") }, "x", RecordingJson, Rocket.Lines, false));
        // A title or a text that looks like a placeholder is only text.
        var html = DrawingAnimationExport.Build(assets, "{{csp}}", RecordingJson.Replace("Les gaz poussent.", "{{player}}"), Rocket.Lines, false);
        Assert.Contains("<title>{{csp}}</title>", html);
    }

    [Theory]
    [InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x41, 0x56, 0x45, 0, 0, 0 }, "audio/wav")]
    [InlineData(new byte[] { 0x49, 0x44, 0x33, 4, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, "audio/mpeg")]
    [InlineData(new byte[] { 0xFF, 0xFB, 0x90, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, "audio/mpeg")]
    [InlineData(new byte[] { 0x4F, 0x67, 0x67, 0x53, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, "audio/ogg")]
    [InlineData(new byte[] { 0x3C, 0x68, 0x74, 0x6D, 0x6C, 0x3E, 0, 0, 0, 0, 0, 0, 0 }, null)]
    public void OnlyAudioBecomesVoice(byte[] audio, string? type) => Assert.Equal(type, DrawingAnimationExport.AudioMediaType(audio));

    // MARK: - the project file

    [Fact]
    public void AProjectReadsBackAsItWasSaved()
    {
        var project = DrawingProject.Of(Rocket, RecordingJson);
        var json = project.ToJson("PleyCompanion 0.13.0", new DateTimeOffset(2026, 12, 1, 14, 0, 0, TimeSpan.FromHours(1)));
        var file = JsonNode.Parse(json)!;
        Assert.Equal("pleycompanion.drawing", (string)file["format"]!);
        Assert.Equal("2026-12-01T13:00:00Z", (string)file["saved"]!);
        Assert.Equal("audio/wav", (string)file["lines"]![0]!["audio"]!["type"]!);
        Assert.Null(file["lines"]![1]!["audio"]);
        // Never the question, the screen or where the drawing was on it.
        Assert.Null(file["questions"]);
        Assert.DoesNotContain("comment vole une fusée ?", json);
        Assert.Null(file["frame"]);

        var read = DrawingProject.Read(json, out var problem)!;
        Assert.Null(problem);
        Assert.Equal("Comment vole une fusée", read.Title);
        Assert.Equal(Rocket.Program, read.Program);
        Assert.Equal((1280, 720), (read.CanvasWidth, read.CanvasHeight));
        Assert.Equal(Rocket.Lines.Select(line => (line.Text, line.Seconds, line.PauseBefore)), read.Lines.Select(line => (line.Text, line.Seconds, line.PauseBefore)));
        Assert.Equal(Wav, read.Lines[0].Audio);
        Assert.Equal(2, read.Recording!["results"]!.AsArray().Count);
        var again = read.ToDrawnAnswer(new PixelRect(0, 0, 2560, 1440), 2);
        Assert.Equal(Rocket.Lines.Count, again.Lines.Count);
        Assert.Equal("Comment vole une fusée", again.Title);
    }

    [Theory]
    [InlineData("not json", "pas un dessin")]
    [InlineData("""{"format":"something.else","version":1}""", "pas un dessin")]
    [InlineData("""{"format":"pleycompanion.drawing","version":9,"program":"step(1)"}""", "plus récente")]
    [InlineData("""{"format":"pleycompanion.drawing","version":1,"program":"  "}""", "vide")]
    public void AFileThatIsNotAProjectSaysWhy(string json, string because)
    {
        Assert.Null(DrawingProject.Read(json, out var problem));
        Assert.Contains(because, problem);
    }

    [Fact]
    public void AProjectFromAnywhereIsReadWithinLimits()
    {
        var line = "{\"text\":\"" + new string('a', 5000) + "\",\"seconds\":1e9,\"pauseBefore\":-4,\"audio\":{\"type\":\"audio/wav\",\"base64\":\"PGh0bWw+\"}}";
        var lines = string.Join(",", Enumerable.Repeat(line, 500));
        var read = DrawingProject.Read("{\"format\":\"pleycompanion.drawing\",\"version\":1,\"title\":\"t\",\"canvas\":{\"w\":-5,\"h\":1e12},\"program\":\"step(1)\",\"lines\":[" + lines + "]}", out _)!;
        Assert.Equal(DrawingProject.MostLines, read.Lines.Count);
        Assert.All(read.Lines, each =>
        {
            Assert.Equal(DrawingProject.LongestLine, each.Text.Length);
            Assert.Equal(120, each.Seconds);
            Assert.Equal(0, each.PauseBefore);
            Assert.Null(each.Audio); // "<html>" is no audio
        });
        Assert.Equal((1280, 720), (read.CanvasWidth, read.CanvasHeight));
    }

    // MARK: - asking for it

    [Theory]
    [InlineData("Exporte l'animation", DrawingSaveKind.Animation)]
    [InlineData("Enregistre-le en HTML", DrawingSaveKind.Animation)]
    [InlineData("Sauvegarde le projet", DrawingSaveKind.Animation)]
    [InlineData("Exporte-le pour le navigateur", DrawingSaveKind.Animation)]
    [InlineData("Télécharge la vidéo", DrawingSaveKind.Video)]
    [InlineData("export it as html", DrawingSaveKind.Animation)]
    [InlineData("save the animation", DrawingSaveKind.Animation)]
    [InlineData("save the video", DrawingSaveKind.Video)]
    public void TheAnimationCanBeAskedFor(string request, DrawingSaveKind what) => Assert.Equal(what, DrawStageLesson.SaveRequestKind(request));

    [Fact]
    public void ThePagesAnimationButtonSavesTheAnimation()
    {
        var page = new Page();
        var stage = new DrawStageController { Surface = page };
        DrawingSaveKind? asked = null;
        stage.SaveRequested += what => asked = what;
        page.MessageReceived!("""{"type":"save","text":"animation"}""");
        Assert.Equal(DrawingSaveKind.Animation, asked);
    }

    /// <summary>The French sample's lines (samples/fusee-fr-reply.md), for the browser check.</summary>
    private static IReadOnlyList<DrawnLine> SampleLines() =>
    [
        new("Une fusée, c'est un long tube rempli de carburant, avec un moteur tout en bas.", 5.4, 0, null),
        new("Le moteur brûle ce carburant et rejette des gaz très chauds vers le bas, à grande vitesse.", 6.2, 0.25, null),
        new("Chaque poussée a une poussée en retour : les gaz poussent la fusée vers le haut. C'est la poussée.", 6.6, 0.25, null),
        new("Retenez ceci : la fusée avance parce qu'elle pousse les gaz dans l'autre sens.", 5.4, 0.25, null),
    ];

    [GeneratedRegex("http-equiv=\"Content-Security-Policy\" content=\"([^\"]*)\"")]
    private static partial Regex Policy();

    [GeneratedRegex("<script type=\"importmap\">(.*?)</script>", RegexOptions.Singleline)]
    private static partial Regex ImportMap();

    [GeneratedRegex("<script (?:type=\"module\" )?src=\"([^\"]*)\"></script>")]
    private static partial Regex ScriptSource();

    [GeneratedRegex("<script type=\"application/json\" id=\"pley-drawing\">(.*?)</script>", RegexOptions.Singleline)]
    private static partial Regex DataBlock();
}
