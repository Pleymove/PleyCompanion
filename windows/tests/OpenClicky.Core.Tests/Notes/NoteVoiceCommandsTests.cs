using OpenClicky.Core.Notes;

namespace OpenClicky.Core.Tests.Notes;

public sealed class NoteVoiceCommandsTests
{
    [Theory]
    [InlineData("Crée une note : acheter du pain.", "", "Acheter du pain")]
    [InlineData("crée une note intitulée Courses : du pain et des œufs", "Courses", "Du pain et des œufs")]
    [InlineData("Pley, crée-moi une nouvelle note qui dit rappeler Julie", "", "Rappeler Julie")]
    [InlineData("Peux-tu créer une note", "", "")]
    [InlineData("Nouvelle note : idée de cadeau", "", "Idée de cadeau")]
    [InlineData("Prends note que la réunion est à 15 h", "", "La réunion est à 15 h")]
    [InlineData("Note que le code Wi-Fi est au dos", "", "Le code Wi-Fi est au dos")]
    public void CreatesNotes(string transcript, string title, string content)
    {
        var command = Assert.IsType<NoteVoiceCommand.Create>(NoteVoiceCommands.Parse(transcript));
        Assert.Equal(title, command.Title);
        Assert.Equal(content, command.Content);
    }

    [Theory]
    [InlineData("Ajoute à la note Courses : des œufs", "Courses", "Des œufs")]
    [InlineData("ajoute dans ma note réunion, appeler le client", "réunion", "Appeler le client")]
    [InlineData("Complète la note Idées avec un vélo cargo", "Idées", "Un vélo cargo")]
    public void AppendsToNotes(string transcript, string title, string content)
    {
        var command = Assert.IsType<NoteVoiceCommand.Append>(NoteVoiceCommands.Parse(transcript));
        Assert.Equal(title, command.NoteTitle);
        Assert.Equal(content, command.Content);
    }

    [Theory]
    [InlineData("Garde ta réponse en note")]
    [InlineData("enregistre cette réponse dans une note")]
    [InlineData("Transforme ta dernière réponse en note.")]
    public void KeepsTheLastAnswer(string transcript) =>
        Assert.IsType<NoteVoiceCommand.KeepLastAnswer>(NoteVoiceCommands.Parse(transcript));

    [Fact]
    public void OpensANote() =>
        Assert.Equal("Courses", Assert.IsType<NoteVoiceCommand.Open>(NoteVoiceCommands.Parse("Ouvre la note Courses")).NoteTitle);

    [Theory]
    [InlineData("Quelle est la note de ce film ?")]
    [InlineData("Comment créer une note dans OneNote, et où est le bouton ?")]
    [InlineData("Combien font deux plus deux")]
    [InlineData("")]
    [InlineData("Explique-moi cette notification")]
    public void LeavesQuestionsAlone(string transcript) => Assert.Null(NoteVoiceCommands.Parse(transcript));
}
