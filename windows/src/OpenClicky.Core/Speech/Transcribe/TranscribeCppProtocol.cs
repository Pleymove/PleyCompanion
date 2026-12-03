// The transcribe.cpp helper's protocol (0.14, Mission 2). The engine (transcribe.dll, MIT, handy-computer/transcribe.cpp)
// runs in a helper process, PleyCompanion.exe started with --pley-transcribe-helper (OpenClicky.Windows/Speech/Transcribe):
// a 3 to 15 GB model and a GPU driver stay out of the app's process, and ending the helper is how the weights leave memory.
//
// One JSON line each way per request, answered in order. The one exception is "abort", which the helper reads at once on
// its input thread and never answers: it stops the computation in progress (transcribe.cpp's abort callback), which then
// answers its own request with an error.

using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenClicky.Core.Speech.Transcribe;

public static class TranscribeCppOps
{
    /// <summary>The engine's version, its backends and the devices it can run on. Loads no model.</summary>
    public const string Info = "info";
    /// <summary>Loads <see cref="TranscribeCppRequest.ModelPath"/> (a no-op when it is the loaded one).</summary>
    public const string Load = "load";
    /// <summary>Starts a streaming take on the loaded model.</summary>
    public const string Begin = "begin";
    /// <summary>Hands the stream the audio heard since the last feed; answers the text so far.</summary>
    public const string Feed = "feed";
    /// <summary>Hands the last audio and ends the stream; answers the final text.</summary>
    public const string Finalize = "finalize";
    /// <summary>Drops the stream in progress without a final text.</summary>
    public const string Reset = "reset";
    /// <summary>Reads a whole take at once (offline models, the microphone test).</summary>
    public const string Run = "run";
    /// <summary>Stops the computation in progress. Never answered.</summary>
    public const string Abort = "abort";
}

/// <param name="Op">One of <see cref="TranscribeCppOps"/>.</param>
/// <param name="ModelPath">The GGUF file (load).</param>
/// <param name="Backend">"auto" (the first GPU, else the processor), "gpu" or "cpu" (load).</param>
/// <param name="ContextTokens">Caps the decoder context of an offline audio LLM (Voxtral 2507), which bounds its memory; 0: the model's own.</param>
/// <param name="Pcm16Base64">16 kHz mono 16-bit little-endian PCM, base64 (feed, finalize, run).</param>
/// <param name="Language">ISO 639-1 hint for the models that take one (run); null: the model detects it.</param>
/// <param name="DelayTokens">Voxtral Realtime's delay in 80 ms steps (begin); null: the model's default (6, 480 ms).</param>
public sealed record TranscribeCppRequest(
    [property: JsonPropertyName("op")] string Op,
    [property: JsonPropertyName("modelPath")] string? ModelPath = null,
    [property: JsonPropertyName("backend")] string? Backend = null,
    [property: JsonPropertyName("contextTokens")] int ContextTokens = 0,
    [property: JsonPropertyName("pcm16Base64")] string? Pcm16Base64 = null,
    [property: JsonPropertyName("language")] string? Language = null,
    [property: JsonPropertyName("delayTokens")] int? DelayTokens = null);

/// <summary>A compute device the engine registered (the processor, a Vulkan GPU…).</summary>
public sealed record TranscribeCppDevice(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("isGpu")] bool IsGpu,
    [property: JsonPropertyName("isIntegrated")] bool IsIntegrated,
    [property: JsonPropertyName("memoryTotal")] long MemoryTotal,
    [property: JsonPropertyName("memoryFree")] long MemoryFree);

/// <summary>Every reply; the fields a request does not concern stay at their defaults.</summary>
public sealed record TranscribeCppReply
{
    [JsonPropertyName("error")] public string? Error { get; init; }

    // info
    [JsonPropertyName("version")] public string? Version { get; init; }
    [JsonPropertyName("commit")] public string? Commit { get; init; }
    [JsonPropertyName("devices")] public IReadOnlyList<TranscribeCppDevice>? Devices { get; init; }

    // load
    /// <summary>The device the model runs on (its description, e.g. "NVIDIA GeForce RTX 4090 Laptop GPU").</summary>
    [JsonPropertyName("device")] public string? Device { get; init; }
    /// <summary>"cpu", "vulkan"…</summary>
    [JsonPropertyName("deviceKind")] public string? DeviceKind { get; init; }
    [JsonPropertyName("loadMs")] public double LoadMs { get; init; }
    [JsonPropertyName("streams")] public bool Streams { get; init; }
    /// <summary>Whether this load reused the model already in memory.</summary>
    [JsonPropertyName("reused")] public bool Reused { get; init; }
    /// <summary>Why the model runs on the processor though a GPU was asked for (null: it runs where it was asked).</summary>
    [JsonPropertyName("note")] public string? Note { get; init; }

    // feed, finalize, run
    /// <summary>The model's whole current hypothesis (the final text after finalize or run).</summary>
    [JsonPropertyName("text")] public string Text { get; init; } = "";
    /// <summary>The settled start: never rewritten for the rest of the take.</summary>
    [JsonPropertyName("committed")] public string Committed { get; init; } = "";
    /// <summary>The words after it, which the next feed may still change.</summary>
    [JsonPropertyName("tentative")] public string Tentative { get; init; } = "";
    [JsonPropertyName("revision")] public int Revision { get; init; }
    /// <summary>Audio the stream received since begin, in milliseconds.</summary>
    [JsonPropertyName("receivedMs")] public long ReceivedMs { get; init; }
    /// <summary>How long this request computed in the helper, in milliseconds.</summary>
    [JsonPropertyName("computeMs")] public double ComputeMs { get; init; }
    /// <summary>The stream reached the model's length limit: the text stops there.</summary>
    [JsonPropertyName("truncated")] public bool Truncated { get; init; }
}

public static class TranscribeCppProtocol
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public const int SampleRate = 16_000;

    public static string Serialize(TranscribeCppRequest request) => JsonSerializer.Serialize(request, JsonOptions);

    public static string Serialize(TranscribeCppReply reply) => JsonSerializer.Serialize(reply, JsonOptions);

    /// <summary>A request line, or null when it is not one.</summary>
    public static TranscribeCppRequest? ReadRequest(string line)
    {
        try { return JsonSerializer.Deserialize<TranscribeCppRequest>(line, JsonOptions); }
        catch (JsonException) { return null; }
    }

    /// <summary>A reply line; a line that cannot be read becomes an error reply.</summary>
    public static TranscribeCppReply ReadReply(string line)
    {
        try { return JsonSerializer.Deserialize<TranscribeCppReply>(line, JsonOptions) ?? new() { Error = "réponse vide" }; }
        catch (JsonException) { return new() { Error = "réponse illisible" }; }
    }

    /// <summary>PCM16 little-endian → float samples in [-1, 1).</summary>
    public static float[] FloatSamples(ReadOnlySpan<byte> pcm16)
    {
        var samples = new float[pcm16.Length / 2];
        for (var index = 0; index < samples.Length; index++)
            samples[index] = BinaryPrimitives.ReadInt16LittleEndian(pcm16.Slice(index * 2, 2)) / 32768f;
        return samples;
    }

    /// <summary>Milliseconds of 16 kHz mono PCM16.</summary>
    public static long DurationMs(long pcm16Bytes) => pcm16Bytes * 1000 / (SampleRate * 2);
}
