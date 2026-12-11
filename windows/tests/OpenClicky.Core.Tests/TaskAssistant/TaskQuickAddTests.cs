using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.TaskAssistant;
using Xunit;

namespace OpenClicky.Core.Tests.TaskAssistant;

public sealed class TaskQuickAddTests
{
    // Thursday 3 December 2026, 10:00, Paris in winter.
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 0, 0, TimeSpan.FromHours(1));

    [Fact]
    public void ReadsDateHourTagAndPriority()
    {
        var draft = TaskQuickAdd.Parse("Appeler Marc demain 14h #perso !haute", Now)!;
        Assert.Equal("Appeler Marc", draft.Title);
        Assert.Equal(new DateOnly(2026, 12, 4), draft.Due);
        Assert.Equal(new TimeOnly(14, 0), draft.DueTime);
        Assert.Equal(["perso"], draft.Tags);
        Assert.Equal(PleyTaskPriority.High, draft.Priority);
        Assert.Null(draft.Reminder);
    }

    [Fact]
    public void ReadsProjectAndRepeatRule()
    {
        var draft = TaskQuickAdd.Parse("Payer le loyer le 5 chaque mois +Maison", Now)!;
        Assert.Equal("Payer le loyer", draft.Title);
        Assert.Equal(new DateOnly(2026, 12, 5), draft.Due);
        Assert.Equal("Maison", draft.Project);
        Assert.NotNull(draft.Recurrence);
        Assert.True(draft.Recurrence!.IsUnderstood);
        Assert.Equal(PleyTaskFrequency.Monthly, draft.Recurrence.Frequency);
    }

    [Fact]
    public void AWeekdayRuleIsNotReadAsTheDueDay()
    {
        var draft = TaskQuickAdd.Parse("Sortir les poubelles tous les lundis", Now)!;
        Assert.Equal("Sortir les poubelles", draft.Title);
        Assert.Null(draft.Due);
        Assert.Equal(PleyTaskFrequency.Weekly, draft.Recurrence!.Frequency);
        Assert.Equal([DayOfWeek.Monday], draft.Recurrence.Days);
    }

    [Fact]
    public void ReadsAReminderApartFromTheDueDay()
    {
        var draft = TaskQuickAdd.Parse("Envoyer le devis vendredi rappel jeudi 9h", Now)!;
        Assert.Equal("Envoyer le devis", draft.Title);
        Assert.Equal(new DateOnly(2026, 12, 4), draft.Due);
        Assert.Null(draft.DueTime);
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.FromHours(1)), draft.Reminder);
    }

    [Fact]
    public void AReminderAfterDaylightSavingTimeHasThatOffset()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(1), "Test", "Test", "Test",
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday)),
        ]);
        var draft = TaskQuickAdd.Parse("Déclarer les impôts le 15 mai 2027 rappel le 14 mai 2027 à 9h", Now, zone)!;
        Assert.Equal(TimeSpan.FromHours(2), draft.Reminder!.Value.Offset);
        Assert.Equal(new DateOnly(2027, 5, 15), draft.Due);
    }

    [Theory]
    [InlineData("Réviser !!!", PleyTaskPriority.Highest)]
    [InlineData("Réviser !urgent", PleyTaskPriority.Highest)]
    [InlineData("Réviser priorité basse", PleyTaskPriority.Low)]
    [InlineData("Réviser !moyenne", PleyTaskPriority.Medium)]
    [InlineData("Réviser", PleyTaskPriority.Normal)]
    public void ReadsPriorities(string text, PleyTaskPriority expected)
    {
        var draft = TaskQuickAdd.Parse(text, Now)!;
        Assert.Equal("Réviser", draft.Title);
        Assert.Equal(expected, draft.Priority);
    }

    [Fact]
    public void KeepsWordsItDoesNotKnow()
    {
        var draft = TaskQuickAdd.Parse("Apprendre le C# et lire le chapitre 12", Now)!;
        Assert.Equal("Apprendre le C# et lire le chapitre 12", draft.Title);
        Assert.Empty(draft.Tags);
        Assert.Null(draft.Due);
    }

    [Fact]
    public void ReadsANamedProjectAndSeveralTags()
    {
        var draft = TaskQuickAdd.Parse("préparer la démo projet: Site web #client #urgent-demo lundi", Now)!;
        Assert.Equal("Préparer la démo", draft.Title);
        Assert.Equal("Site web", draft.Project);
        Assert.Equal(["client", "urgent-demo"], draft.Tags);
        Assert.Equal(new DateOnly(2026, 12, 7), draft.Due);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("demain 14h #perso")]
    public void NothingLeftForATitleIsNoTask(string text) => Assert.Null(TaskQuickAdd.Parse(text, Now));

    [Fact]
    public void AVeryLongTitleIsCutIntoTheDescription()
    {
        var text = string.Join(' ', Enumerable.Repeat("mot", 120));
        var draft = TaskQuickAdd.Parse(text, Now)!;
        Assert.True(draft.Title.Length <= TaskQuickAdd.MaximumTitleLength + 1);
        Assert.NotEmpty(draft.Description);
    }
}
