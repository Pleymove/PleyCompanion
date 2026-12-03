using OpenClicky.Core.PleyMemory;
using Xunit;

namespace OpenClicky.Core.Tests.PleyMemory;

public sealed class MemoryVoiceCommandsTests
{
    [Theory]
    [InlineData("Souviens-toi que je préfère les réponses courtes.", "Je préfère les réponses courtes.")]
    [InlineData("souviens toi que mon chat s'appelle Pixel", "Mon chat s'appelle Pixel.")]
    [InlineData("Retiens que j’habite à Lyon !", "J’habite à Lyon.")]
    [InlineData("Pley, n’oublie pas que ma fille s’appelle Léa", "Ma fille s’appelle Léa.")]
    [InlineData("Garde en mémoire que je travaille sur le projet Atlas, s'il te plaît", "Je travaille sur le projet Atlas.")]
    [InlineData("Est-ce que tu peux retenir que je bois mon café sans sucre ?", "Je bois mon café sans sucre.")]
    [InlineData("Mémorise : réunion d’équipe le lundi", "Réunion d’équipe le lundi.")]
    [InlineData("Rappelle-toi qu'on se tutoie", "On se tutoie.")]
    public void RecognisesWhatToRemember(string transcript, string expected)
    {
        var command = Assert.IsType<MemoryVoiceCommand.Remember>(MemoryVoiceCommands.Parse(transcript));
        Assert.Equal(expected, command.Text);
    }

    [Theory]
    [InlineData("Oublie que j’habite à Lyon", "j’habite à Lyon")]
    [InlineData("oublie ce que je t'ai dit sur mon chat", "mon chat")]
    [InlineData("Efface tout ce qui concerne le projet Atlas", "le projet Atlas")]
    public void RecognisesWhatToForget(string transcript, string expected)
    {
        var command = Assert.IsType<MemoryVoiceCommand.Forget>(MemoryVoiceCommands.Parse(transcript));
        Assert.Equal(expected, command.About);
    }

    [Theory]
    [InlineData("Oublie ça")]
    [InlineData("oublie ce que je viens de dire")]
    public void ForgetsTheLastOne(string transcript) =>
        Assert.IsType<MemoryVoiceCommand.ForgetLast>(MemoryVoiceCommands.Parse(transcript));

    [Theory]
    [InlineData("Oublie tout ce que tu sais sur moi")]
    [InlineData("vide ta mémoire")]
    public void ForgettingEverythingIsRecognisedSoItIsNeverSent(string transcript) =>
        Assert.IsType<MemoryVoiceCommand.ForgetEverything>(MemoryVoiceCommands.Parse(transcript));

    [Theory]
    [InlineData("Qu’est-ce que tu sais sur moi ?")]
    [InlineData("Ouvre ma mémoire")]
    [InlineData("montre-moi tes souvenirs")]
    [InlineData("Qu'as-tu retenu ?")]
    public void ShowsTheMemory(string transcript) =>
        Assert.IsType<MemoryVoiceCommand.Show>(MemoryVoiceCommands.Parse(transcript));

    [Theory]
    [InlineData("Comment retenir une poésie rapidement ?")]
    [InlineData("Rappelle-moi de sortir le chien à 18 h")]
    [InlineData("N’oublie pas de m’expliquer la photosynthèse")]
    [InlineData("Je me souviens que tu m'avais parlé de ça")]
    [InlineData("Qu'est-ce que la mémoire vive ?")]
    [InlineData("Retiens ton souffle pendant combien de temps ?")]
    [InlineData("")]
    public void AQuestionStaysAQuestion(string transcript) => Assert.Null(MemoryVoiceCommands.Parse(transcript));
}
