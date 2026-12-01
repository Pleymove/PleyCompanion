using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Tests.Launcher;

public sealed class LauncherActionsTests
{
    private static LauncherAction Action(string hint, LauncherShortcut shortcut = LauncherShortcut.None, bool destructive = false) =>
        new(hint, _ => { }) { Shortcut = shortcut, IsDestructive = destructive };

    private static LauncherItem Item(LauncherAction? secondary, params LauncherAction[] actions) =>
        new("test:1", "Facture de mars", "", "", "Test", 50, Action("Ouvrir"), secondary) { Actions = actions };

    [Fact]
    public void PrimaryAndSecondaryKeepEnterAndCtrlEnterAndDestructiveActionsComeLast()
    {
        var menu = LauncherActions.Menu(Item(Action("Copier"),
            Action("Supprimer", LauncherShortcut.Delete), Action("Modifier", LauncherShortcut.Edit), Action("Favori", LauncherShortcut.Favorite)));
        Assert.Equal(["Ouvrir", "Copier", "Modifier", "Favori", "Supprimer"], menu.Select(entry => entry.Title));
        Assert.Equal(["↵", "Ctrl + ↵", "Ctrl + E", "Ctrl + D", "Ctrl + Maj + Suppr"], menu.Select(entry => entry.ShortcutLabel));
        Assert.Equal("Ctrl + Y", LauncherActions.Label(LauncherShortcut.Preview));
        Assert.All(menu, entry => Assert.False(string.IsNullOrEmpty(entry.Glyph)));
    }

    [Fact]
    public void AKeyUsedTwiceKeepsItsFirstActionAndPrimaryKeysCannotBeTaken()
    {
        var menu = LauncherActions.Menu(Item(null,
            Action("Modifier", LauncherShortcut.Edit), Action("Modifier ailleurs", LauncherShortcut.Edit), Action("Voler Entrée", LauncherShortcut.Primary)));
        Assert.Equal(LauncherShortcut.Edit, menu[1].Shortcut);
        Assert.Equal(LauncherShortcut.None, menu[2].Shortcut);
        Assert.Equal("", menu[2].ShortcutLabel);
        Assert.Equal(LauncherShortcut.None, menu[3].Shortcut);
        Assert.Same(menu[0], LauncherActions.Find(menu, LauncherShortcut.Primary));
        Assert.Null(LauncherActions.Find(menu, LauncherShortcut.Secondary));
        Assert.Null(LauncherActions.Find(menu, LauncherShortcut.None));
    }

    [Fact]
    public void EveryDeletionIsConfirmedEvenWhenTheModuleForgotTheQuestion()
    {
        var menu = LauncherActions.Menu(Item(null,
            Action("Effacer", LauncherShortcut.Delete), Action("Vider", destructive: true), Action("Modifier", LauncherShortcut.Edit)));
        var erase = menu.Single(entry => entry.Title == "Effacer");
        Assert.True(erase.IsDestructive);
        Assert.Equal("Supprimer « Facture de mars » ?", erase.Confirm!.Question);
        Assert.Equal("Supprimer", erase.Confirm.Accept);
        Assert.True(menu.Single(entry => entry.Title == "Vider").IsDestructive);
        Assert.NotNull(menu.Single(entry => entry.Title == "Vider").Confirm);
        Assert.False(menu.Single(entry => entry.Title == "Modifier").IsDestructive);
        Assert.Null(menu.Single(entry => entry.Title == "Modifier").Confirm);

        var asked = LauncherActions.Menu(Item(null, Action("Supprimer", LauncherShortcut.Delete) with { Confirm = new("Vraiment ?", "Définitif.", "Oui") }));
        Assert.Equal("Vraiment ?", asked[1].Confirm!.Question);
        Assert.StartsWith("Supprimer « " + new string('a', 57), LauncherActions.DefaultConfirmation(new string('a', 90)).Question);
    }

    [Theory]
    [InlineData(LauncherActions.KeyEnter, false, false, LauncherKeyCommand.Shortcut, LauncherShortcut.Primary)]
    [InlineData(LauncherActions.KeyEnter, true, false, LauncherKeyCommand.Shortcut, LauncherShortcut.Secondary)]
    [InlineData(LauncherActions.KeyK, true, false, LauncherKeyCommand.ToggleMenu, LauncherShortcut.None)]
    [InlineData(LauncherActions.KeyE, true, false, LauncherKeyCommand.Shortcut, LauncherShortcut.Edit)]
    [InlineData(LauncherActions.KeyC, true, true, LauncherKeyCommand.Shortcut, LauncherShortcut.CopyMore)]
    [InlineData(LauncherActions.KeyD, true, false, LauncherKeyCommand.Shortcut, LauncherShortcut.Favorite)]
    [InlineData(LauncherActions.KeyP, true, false, LauncherKeyCommand.Shortcut, LauncherShortcut.Pin)]
    [InlineData(LauncherActions.KeyDelete, true, true, LauncherKeyCommand.Shortcut, LauncherShortcut.Delete)]
    [InlineData(LauncherActions.KeyY, true, false, LauncherKeyCommand.Shortcut, LauncherShortcut.Preview)]
    [InlineData(LauncherActions.KeyY, true, true, LauncherKeyCommand.None, LauncherShortcut.None)]
    // Text editing keys stay with the search field: plain Delete, Ctrl + Delete (word), Shift + Delete (cut), Ctrl + C, letters.
    [InlineData(LauncherActions.KeyDelete, false, false, LauncherKeyCommand.None, LauncherShortcut.None)]
    [InlineData(LauncherActions.KeyDelete, true, false, LauncherKeyCommand.None, LauncherShortcut.None)]
    [InlineData(LauncherActions.KeyDelete, false, true, LauncherKeyCommand.None, LauncherShortcut.None)]
    [InlineData(LauncherActions.KeyC, true, false, LauncherKeyCommand.None, LauncherShortcut.None)]
    [InlineData(LauncherActions.KeyE, false, false, LauncherKeyCommand.None, LauncherShortcut.None)]
    [InlineData(LauncherActions.KeyK, false, true, LauncherKeyCommand.None, LauncherShortcut.None)]
    [InlineData(LauncherActions.KeyEnter, false, true, LauncherKeyCommand.None, LauncherShortcut.None)]
    public void KeysMapToTheLauncherShortcuts(int key, bool control, bool shift, LauncherKeyCommand command, LauncherShortcut shortcut)
    {
        Assert.Equal((command, shortcut), LauncherActions.Resolve(key, control, shift, alt: false));
    }

    [Fact]
    public void AltAndSelectedTextAreNeverTakenForADeletion()
    {
        Assert.Equal(LauncherKeyCommand.None, LauncherActions.Resolve(LauncherActions.KeyDelete, true, true, alt: false, textSelected: true).Command);
        Assert.Equal(LauncherKeyCommand.None, LauncherActions.Resolve(LauncherActions.KeyDelete, true, true, alt: true).Command);
        Assert.Equal(LauncherKeyCommand.None, LauncherActions.Resolve(LauncherActions.KeyE, true, false, alt: true).Command);
        // Selected text does not block the other shortcuts.
        Assert.Equal(LauncherShortcut.Edit, LauncherActions.Resolve(LauncherActions.KeyE, true, false, alt: false, textSelected: true).Shortcut);
    }

    [Fact]
    public void TheMenuFilterIgnoresAccentsAndCaseAndKeepsTheOrder()
    {
        var menu = LauncherActions.Menu(Item(Action("Copier"), Action("Épingler au premier plan", LauncherShortcut.Pin), Action("Supprimer", LauncherShortcut.Delete)));
        Assert.Same(menu, LauncherActions.Filter(menu, "  "));
        Assert.Equal(["Épingler au premier plan"], LauncherActions.Filter(menu, "epingl").Select(entry => entry.Title));
        Assert.Equal(["Supprimer"], LauncherActions.Filter(menu, "SUPPR").Select(entry => entry.Title));
        Assert.Empty(LauncherActions.Filter(menu, "zzz"));
    }

    [Fact]
    public void AConfirmationIgnoresADoublePressOrAHeldEnter()
    {
        Assert.False(LauncherActions.AcceptsConfirmationKey(TimeSpan.FromMilliseconds(80), isRepeat: false));
        Assert.False(LauncherActions.AcceptsConfirmationKey(TimeSpan.FromSeconds(2), isRepeat: true));
        Assert.True(LauncherActions.AcceptsConfirmationKey(LauncherActions.ConfirmationKeyDelay, isRepeat: false));
    }

    [Fact]
    public void InvocationsCopyThroughTheLauncherAndDoNothingWithoutIt()
    {
        var copied = new List<string>();
        new LauncherInvocation(0, new LauncherQuery("")).CopyText("ignoré");
        new LauncherInvocation(0, new LauncherQuery("")) { CopyText = copied.Add }.CopyText("texte");
        Assert.Equal(["texte"], copied);
    }
}
