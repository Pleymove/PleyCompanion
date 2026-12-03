// The Parakeet helper's request and reply (ParakeetEngine.Request/Reply in ParakeetEngine.swift).
// The engine itself runs in the helper process (OpenClicky.Windows/Speech/SherpaHelperMain.cs).

using System.Buffers.Binary;
using System.Text.Json.Serialization;

namespace OpenClicky.Core.Speech;

/// <param name="Pcm16Base64">16 kHz mono 16-bit little-endian PCM, base64. Empty: only load the model.</param>
/// <param name="ModelId">The catalog id of the recognition model (VoiceModelCatalog.Recognition); absent: Parakeet's transducer.</param>
/// <param name="Language">The language for Whisper or Canary (ISO 639-1); absent: Whisper detects it.</param>
/// <param name="Engine">For a model from the downloaded catalog the helper does not know: its LocalSttEngine name.</param>
/// <param name="Files">For such a model: its file names in the folder, in LocalSttFiles order.</param>
public sealed record ParakeetEngineRequest(
    [property: JsonPropertyName("pcm16Base64")] string Pcm16Base64,
    [property: JsonPropertyName("modelFolder")] string ModelFolder,
    [property: JsonPropertyName("modelId")] string? ModelId = null,
    [property: JsonPropertyName("language")] string? Language = null,
    [property: JsonPropertyName("engine")] string? Engine = null,
    [property: JsonPropertyName("files")] IReadOnlyList<string>? Files = null);

public sealed record ParakeetEngineReply([property: JsonPropertyName("text")] string Text);

public static class ParakeetEngine
{
    public const int SampleRate = 16_000;

    /// <summary>PCM16 little-endian → float samples (÷ 32768).</summary>
    public static float[] FloatSamples(ReadOnlySpan<byte> pcm16)
    {
        var samples = new float[pcm16.Length / 2];
        for (var index = 0; index < samples.Length; index++)
            samples[index] = BinaryPrimitives.ReadInt16LittleEndian(pcm16.Slice(index * 2, 2)) / 32768f;
        return samples;
    }
}

public sealed class ParakeetException(string message) : Exception(message)
{
    public const string NotInstalledMessage = "Le modèle vocal local n’est pas encore téléchargé.";
    public const string ModelNotLoadedMessage = "Le modèle vocal local n’a pas pu se charger.";
    public const string UnreadableAudioMessage = "L’audio n’a pas pu être lu.";
}
