using OpenClicky.Core.Markdown;

namespace OpenClicky.Core.Tests.Markdown;

/// <summary>The light formatting bar of Pley Notes: Markdown signs written into the raw text.</summary>
public sealed class MarkdownEditingTests
{
    [Fact]
    public void BoldWrapsTheSelectionAndUnwrapsIt()
    {
        var bold = MarkdownEditing.ToggleInline("acheter du pain", 11, 4, "**");
        Assert.Equal(new MarkdownEdit("acheter du **pain**", 13, 4), bold);
        Assert.Equal(new MarkdownEdit("acheter du pain", 11, 4), MarkdownEditing.ToggleInline(bold.Text, bold.SelectionStart, bold.SelectionLength, "**"));
        // The signs selected too.
        Assert.Equal("acheter du pain", MarkdownEditing.ToggleInline("acheter du **pain**", 11, 8, "**").Text);
        // Spaces stay outside.
        Assert.Equal("un **mot** ici", MarkdownEditing.ToggleInline("un mot ici", 2, 5, "**").Text);
    }

    [Fact]
    public void WithoutSelectionTheWordAtTheCaretIsUsedOrTheSignsInserted()
    {
        Assert.Equal("du *pain* frais", MarkdownEditing.ToggleInline("du pain frais", 5, 0, "*").Text);
        var empty = MarkdownEditing.ToggleInline("du  frais", 3, 0, "`");
        Assert.Equal(new MarkdownEdit("du `` frais", 4, 0), empty);
        // Italic inside bold is not mistaken for bold's edge.
        Assert.Equal("***pain***", MarkdownEditing.ToggleInline("**pain**", 2, 4, "*").Text);
        // Italic back and forth with the selection the first call returns (Codex review).
        var italic = MarkdownEditing.ToggleInline("du pain frais", 3, 4, "*");
        Assert.Equal(new MarkdownEdit("du *pain* frais", 4, 4), italic);
        Assert.Equal(new MarkdownEdit("du pain frais", 3, 4), MarkdownEditing.ToggleInline(italic.Text, italic.SelectionStart, italic.SelectionLength, "*"));
        var atStart = MarkdownEditing.ToggleInline("pain", 0, 4, "*");
        Assert.Equal("pain", MarkdownEditing.ToggleInline(atStart.Text, atStart.SelectionStart, atStart.SelectionLength, "*").Text);
    }

    [Fact]
    public void LinesBecomeAListATaskListOrAHeadingAndBack()
    {
        var text = "pain\nlait\n\nœufs";
        Assert.Equal("- pain\n- lait\n\n- œufs", MarkdownEditing.ToggleLines(text, 0, text.Length, MarkdownLineStyle.Bullet).Text);
        Assert.Equal("1. pain\n2. lait\n\n3. œufs", MarkdownEditing.ToggleLines(text, 0, text.Length, MarkdownLineStyle.Numbered).Text);
        var tasks = MarkdownEditing.ToggleLines("- pain\n- lait", 0, 13, MarkdownLineStyle.Task).Text;
        Assert.Equal("- [ ] pain\n- [ ] lait", tasks);
        Assert.Equal("pain\nlait", MarkdownEditing.ToggleLines(tasks, 0, tasks.Length, MarkdownLineStyle.Task).Text);
        var heading = MarkdownEditing.ToggleLines("intro\nTitre\nfin", 8, 0, MarkdownLineStyle.Heading);
        Assert.Equal("intro\n## Titre\nfin", heading.Text);
        Assert.Equal(11, heading.SelectionStart);
        Assert.Equal("intro\nTitre\nfin", MarkdownEditing.ToggleLines(heading.Text, 9, 0, MarkdownLineStyle.Heading).Text);
        Assert.Equal("> cité", MarkdownEditing.ToggleLines("cité", 0, 0, MarkdownLineStyle.Quote).Text);
    }

    [Fact]
    public void ATaskIsCheckedOnTheCaretLine()
    {
        Assert.Equal("- [x] pain\n- [ ] lait", MarkdownEditing.ToggleTaskAt("- [ ] pain\n- [ ] lait", 4).Text);
        Assert.Equal("- [ ] pain", MarkdownEditing.ToggleTaskAt("- [X] pain", 9).Text);
        Assert.Equal("  - [x] sous-tâche", MarkdownEditing.ToggleTaskAt("  - [ ] sous-tâche", 0).Text);
        Assert.Equal("- [ ] pain", MarkdownEditing.ToggleTaskAt("pain", 2).Text);
    }

    [Fact]
    public void ALinkSelectsTheAddressToType()
    {
        var link = MarkdownEditing.InsertLink("voir le site", 8, 4);
        Assert.Equal("voir le [site](https://)", link.Text);
        Assert.Equal("https://", link.Text.Substring(link.SelectionStart, link.SelectionLength));
    }

    [Fact]
    public void EnterContinuesAListAndEndsItOnAnEmptyItem()
    {
        var bullet = MarkdownEditing.ContinueList("- pain", 6)!.Value;
        Assert.Equal(new MarkdownEdit("- pain\n- ", 9, 0), bullet);
        Assert.Equal("1. un\n2. ", MarkdownEditing.ContinueList("1. un", 5)!.Value.Text);
        Assert.Equal("- [x] fait\n- [ ] ", MarkdownEditing.ContinueList("- [x] fait", 10)!.Value.Text);
        Assert.Equal("  - sous\n  - ", MarkdownEditing.ContinueList("  - sous", 8)!.Value.Text);
        Assert.Equal(new MarkdownEdit("- pain\n", 7, 0), MarkdownEditing.ContinueList("- pain\n- ", 9)!.Value);
        Assert.Null(MarkdownEditing.ContinueList("texte", 5));
        Assert.Null(MarkdownEditing.ContinueList("## Titre", 8));
        Assert.Null(MarkdownEditing.ContinueList("- pain frais", 6));
    }
}
