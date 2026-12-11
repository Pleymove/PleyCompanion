using OpenClicky.Core.TaskAssistant;
using Xunit;

namespace OpenClicky.Core.Tests.TaskAssistant;

public sealed class TaskWhenTests
{
    // Thursday 3 December 2026, 10:00.
    private static readonly DateTime Now = new(2026, 12, 3, 10, 0, 0);

    [Theory]
    [InlineData("demain", "2026-12-04", null)]
    [InlineData("à demain", "2026-12-04", null)]
    [InlineData("après-demain", "2026-12-05", null)]
    [InlineData("aujourd'hui", "2026-12-03", null)]
    [InlineData("ce soir", "2026-12-03", "19:00")]
    [InlineData("demain matin", "2026-12-04", "09:00")]
    [InlineData("demain après-midi", "2026-12-04", "14:00")]
    [InlineData("demain à 14h", "2026-12-04", "14:00")]
    [InlineData("demain matin à 8h30", "2026-12-04", "08:30")]
    [InlineData("lundi", "2026-12-07", null)]
    [InlineData("jeudi", "2026-12-10", null)]
    [InlineData("ce jeudi", "2026-12-03", null)]
    [InlineData("vendredi prochain", "2026-12-04", null)]
    [InlineData("la semaine prochaine", "2026-12-07", null)]
    [InlineData("à la semaine prochaine", "2026-12-07", null)]
    [InlineData("ce week-end", "2026-12-05", null)]
    [InlineData("en fin de semaine", "2026-12-04", null)]
    [InlineData("fin du mois", "2026-12-31", null)]
    [InlineData("le 12 décembre", "2026-12-12", null)]
    [InlineData("12 décembre à 9h", "2026-12-12", "09:00")]
    [InlineData("le 1er janvier", "2027-01-01", null)]
    [InlineData("le 2 décembre", "2027-12-02", null)]
    [InlineData("le 15 mars 2028", "2028-03-15", null)]
    [InlineData("le 24/12", "2026-12-24", null)]
    [InlineData("24/12/2027", "2027-12-24", null)]
    [InlineData("le 20", "2026-12-20", null)]
    [InlineData("le 2", "2027-01-02", null)]
    [InlineData("dans 3 jours", "2026-12-06", null)]
    [InlineData("dans deux semaines", "2026-12-17", null)]
    [InlineData("dans un mois", "2027-01-03", null)]
    [InlineData("dans 2 heures", "2026-12-03", "12:00")]
    [InlineData("dans 45 minutes", "2026-12-03", "10:45")]
    [InlineData("dans une demi-heure", "2026-12-03", "10:30")]
    [InlineData("à 15h", "2026-12-03", "15:00")]
    [InlineData("à 9h", "2026-12-04", "09:00")]
    [InlineData("à 14 h 30", "2026-12-03", "14:30")]
    [InlineData("18:45", "2026-12-03", "18:45")]
    [InlineData("à midi", "2026-12-03", "12:00")]
    [InlineData("à midi et demie", "2026-12-03", "12:30")]
    [InlineData("vers trois heures et quart", "2026-12-04", "03:15")]
    [InlineData("lundi à 9 heures", "2026-12-07", "09:00")]
    public void ReadsAWholeMoment(string text, string date, string? time)
    {
        var moment = TaskWhen.ParseWhole(text, Now);
        Assert.NotNull(moment);
        Assert.Equal(DateOnly.Parse(date), moment!.Date);
        Assert.Equal(time is null ? null : TimeOnly.Parse(time), moment.Time);
    }

    [Theory]
    [InlineData("Appeler Marc demain à 14h", "Appeler Marc", "2026-12-04", "14:00")]
    [InlineData("Envoyer le devis pour lundi", "Envoyer le devis", "2026-12-07", null)]
    [InlineData("Payer le loyer le 5 janvier", "Payer le loyer", "2027-01-05", null)]
    [InlineData("Réserver le restaurant, ce soir", "Réserver le restaurant", "2026-12-03", "19:00")]
    [InlineData("À 16h appeler le garage", "appeler le garage", "2026-12-03", "16:00")]
    public void TakesTheMomentOutOfTheText(string text, string rest, string date, string? time)
    {
        var split = TaskWhen.Split(text, Now);
        Assert.Equal(rest, split.Rest);
        Assert.NotNull(split.Moment);
        Assert.Equal(DateOnly.Parse(date), split.Moment!.Date);
        Assert.Equal(time is null ? null : TimeOnly.Parse(time), split.Moment.Time);
    }

    [Theory]
    [InlineData("Acheter du pain")]
    [InlineData("Lire le chapitre 12")]
    [InlineData("Préparer la réunion du matin")]
    [InlineData("le 45")]
    [InlineData("")]
    public void LeavesTextWithoutAMomentAlone(string text)
    {
        var split = TaskWhen.Split(text, Now);
        Assert.Null(split.Moment);
        Assert.Equal(text.Trim(), split.Rest);
    }

    [Fact]
    public void AnImpossibleDateIsNotGuessed()
    {
        Assert.Null(TaskWhen.ParseWhole("le 31 février", Now));
        Assert.Null(TaskWhen.ParseWhole("à 25h", Now));
    }

    [Fact]
    public void AMomentInTwoHoursIsNotReadAsAnHourToo()
    {
        var moment = TaskWhen.ParseWhole("dans 2 heures", new DateTime(2026, 12, 3, 23, 30, 0));
        Assert.Equal(new DateOnly(2026, 12, 4), moment!.Date);
        Assert.Equal(new TimeOnly(1, 30), moment.Time);
    }

    [Theory]
    [InlineData("2026-12-03", "14:00", "aujourd’hui à 14 h")]
    [InlineData("2026-12-04", null, "demain")]
    [InlineData("2026-12-05", "09:30", "après-demain à 9 h 30")]
    [InlineData("2026-12-07", null, "lundi 7 décembre")]
    [InlineData("2026-12-24", null, "le 24 décembre")]
    [InlineData("2027-01-15", null, "le 15 janvier 2027")]
    public void DescribesAMomentInFrench(string date, string? time, string expected) =>
        Assert.Equal(expected, TaskWhen.Describe(DateOnly.Parse(date), time is null ? null : TimeOnly.Parse(time), Now));
}
