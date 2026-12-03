// La voix de l’accueil, toujours en français (Mission 6) : Estelle (Pocket TTS) quand elle est installée, sinon une
// voix française installée sur ce PC, sinon rien du tout : le texte reste à l’écran. Jamais d’enregistrement anglais,
// jamais la voix par défaut du PC quand elle n’est pas française (elle lirait le français avec un accent anglais).

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Onboarding;

public enum OnboardingVoiceKind
{
    Estelle,
    FrenchSystemVoice,
    TextOnly,
}

/// <summary>Les voix que l’accueil peut utiliser, branchées par l’application (Estelle et la synthèse de Windows).</summary>
public interface IOnboardingVoices
{
    bool IsEstelleInstalled { get; }

    /// <summary>Une voix Windows dont la langue est le français (fr-FR, fr-CA…).</summary>
    bool HasFrenchSystemVoice { get; }

    Task<byte[]> EstelleAsync(string text, CancellationToken cancellationToken);

    /// <summary>Le texte dit par une voix Windows française (WAV).</summary>
    Task<byte[]> FrenchSystemVoiceAsync(string text, CancellationToken cancellationToken);
}

public sealed class OnboardingNarrator(IAudioPlayer player, IOnboardingVoices voices)
{
    private readonly object stateLock = new();
    private CancellationTokenSource? current;

    /// <summary>La voix qui parlera, sans rien jouer.</summary>
    public static OnboardingVoiceKind Choose(bool voiceWanted, bool estelleInstalled, bool hasFrenchSystemVoice) =>
        !voiceWanted ? OnboardingVoiceKind.TextOnly
        : estelleInstalled ? OnboardingVoiceKind.Estelle
        : hasFrenchSystemVoice ? OnboardingVoiceKind.FrenchSystemVoice
        : OnboardingVoiceKind.TextOnly;

    public OnboardingVoiceKind CurrentVoice(bool voiceWanted) => Choose(voiceWanted, voices.IsEstelleInstalled, voices.HasFrenchSystemVoice);

    /// <summary>Ce que la fenêtre écrit sous le bouton de la voix.</summary>
    public static string Describe(OnboardingVoiceKind kind) => kind switch
    {
        OnboardingVoiceKind.Estelle => "Voix : Estelle",
        OnboardingVoiceKind.FrenchSystemVoice => "Voix : voix française de Windows",
        _ => "Texte seul",
    };

    /// <summary>
    /// Dit <paramref name="text"/> en coupant la phrase précédente, et rend la voix réellement utilisée : TextOnly quand
    /// rien n’a été dit (pas de voix française, voix coupée, échec). Estelle en échec passe la main à une voix française
    /// de Windows s’il y en a une, jamais à une autre.
    /// </summary>
    public async Task<OnboardingVoiceKind> SayAsync(string text, bool voiceWanted, CancellationToken cancellationToken = default)
    {
        Stop();
        var kind = CurrentVoice(voiceWanted);
        if (kind == OnboardingVoiceKind.TextOnly || string.IsNullOrWhiteSpace(text)) return OnboardingVoiceKind.TextOnly;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (stateLock) current = cancellation;
        try
        {
            byte[]? audio = null;
            if (kind == OnboardingVoiceKind.Estelle)
            {
                try { audio = await voices.EstelleAsync(text, cancellation.Token).ConfigureAwait(false); }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    AppLog.Write($"onboarding: Estelle failed ({error.GetType().Name})");
                    kind = voices.HasFrenchSystemVoice ? OnboardingVoiceKind.FrenchSystemVoice : OnboardingVoiceKind.TextOnly;
                }
            }
            if (kind == OnboardingVoiceKind.FrenchSystemVoice)
            {
                audio = await voices.FrenchSystemVoiceAsync(text, cancellation.Token).ConfigureAwait(false);
            }
            if (audio is not { Length: > 0 }) return OnboardingVoiceKind.TextOnly;
            await player.PlayToCompletionAsync(audio, cancellation.Token).ConfigureAwait(false);
            return kind;
        }
        catch (OperationCanceledException)
        {
            return kind;
        }
        catch (Exception error)
        {
            AppLog.Write($"onboarding: narration failed ({error.GetType().Name})");
            return OnboardingVoiceKind.TextOnly;
        }
        finally
        {
            lock (stateLock)
            {
                if (ReferenceEquals(current, cancellation)) current = null;
            }
            cancellation.Dispose();
        }
    }

    public void Stop()
    {
        CancellationTokenSource? playing;
        lock (stateLock)
        {
            playing = current;
            current = null;
        }
        try { playing?.Cancel(); }
        catch (ObjectDisposedException) { }
    }
}
