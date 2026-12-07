using Cubane.Core.Text;

namespace Cubane.Core.Tests;

public class MarkdownTests
{
    private static string Plain(MdBlock block) => block switch
    {
        MdParagraph p => Markdown.ToPlainText(p.Inlines),
        MdHeading h => Markdown.ToPlainText(h.Inlines),
        _ => throw new InvalidOperationException(block.GetType().Name),
    };

    [Fact]
    public void Headings_Paragraphs_AndLineBreaksArePreserved()
    {
        var blocks = Markdown.Parse("# Titre\n\nLigne un\nLigne deux\n\n## Sous-titre ##");
        Assert.Equal(3, blocks.Count);
        var h1 = Assert.IsType<MdHeading>(blocks[0]);
        Assert.Equal(1, h1.Level);
        Assert.Equal("Titre", Plain(h1));
        var p = Assert.IsType<MdParagraph>(blocks[1]);
        Assert.Equal("Ligne un\nLigne deux", Plain(p));
        Assert.Equal("Sous-titre", Plain(blocks[2]));
    }

    [Fact]
    public void InlineStyles_BoldItalicCodeStrike()
    {
        var inlines = Markdown.ParseInlines("Du **gras**, de l'*italique*, du `code **brut**`, ~~barré~~ et ***les deux***.");
        Assert.Contains(inlines, i => i.Text == "gras" && i.Style == MdStyle.Bold);
        Assert.Contains(inlines, i => i.Text == "italique" && i.Style == MdStyle.Italic);
        Assert.Contains(inlines, i => i.Text == "code **brut**" && i.Style == MdStyle.Code);
        Assert.Contains(inlines, i => i.Text == "barré" && i.Style == MdStyle.Strike);
        Assert.Contains(inlines, i => i.Text == "les deux" && i.Style == (MdStyle.Bold | MdStyle.Italic));
    }

    [Fact]
    public void Underscores_InsideWords_AreNotEmphasis()
    {
        var inlines = Markdown.ParseInlines("la variable snake_case_name et _ceci_");
        Assert.Contains(inlines, i => i.Text.Contains("snake_case_name") && i.Style == MdStyle.None);
        Assert.Contains(inlines, i => i.Text == "ceci" && i.Style == MdStyle.Italic);
    }

    [Fact]
    public void UnclosedDelimiters_StayAsText()
    {
        var inlines = Markdown.ParseInlines("2 * 3 = 6 et **pas fermé");
        Assert.Equal("2 * 3 = 6 et **pas fermé", Markdown.ToPlainText(inlines));
        Assert.All(inlines, i => Assert.Equal(MdStyle.None, i.Style));
    }

    [Fact]
    public void Links_OnlySafeSchemesAreClickable()
    {
        var inlines = Markdown.ParseInlines("[doc](https://example.org/a \"titre\"), [x](javascript:alert(1)), <https://b.example> et https://c.example/p.");
        Assert.Contains(inlines, i => i.Text == "doc" && i.Url == "https://example.org/a");
        Assert.DoesNotContain(inlines, i => i.Url is { } u && u.StartsWith("javascript", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(", x", Markdown.ToPlainText(inlines)); // le texte du lien refusé reste lisible
        Assert.Contains(inlines, i => i.Url == "https://b.example");
        Assert.Contains(inlines, i => i.Url == "https://c.example/p"); // le point final n'appartient pas au lien
        Assert.False(Markdown.IsSafeUrl("file:///C:/Windows/system32/calc.exe"));
    }

    [Fact]
    public void FencedCode_KeepsIndentationAndLanguage_EvenWhenUnclosed()
    {
        var blocks = Markdown.Parse("Avant\n```csharp\nif (x)\n    y();\n```\nAprès\n```\nnon fermé\n  suite");
        var code = Assert.IsType<MdCodeBlock>(blocks[1]);
        Assert.Equal("csharp", code.Language);
        Assert.Equal("if (x)\n    y();", code.Code);
        Assert.Equal("Après", Plain(blocks[2]));
        var open = Assert.IsType<MdCodeBlock>(blocks[3]);
        Assert.Equal("non fermé\n  suite", open.Code);
    }

    [Fact]
    public void Lists_OrderedNestedAndTasks()
    {
        var blocks = Markdown.Parse("3. trois\n4. quatre\n   - sous a\n   - sous b\n\n- [x] fait\n- [ ] à faire");
        var ordered = Assert.IsType<MdList>(blocks[0]);
        Assert.True(ordered.Ordered);
        Assert.Equal(3, ordered.Start);
        Assert.Equal(2, ordered.Items.Count);
        var nested = Assert.IsType<MdList>(ordered.Items[1].Blocks[1]);
        Assert.Equal(2, nested.Items.Count);
        Assert.Equal("sous b", Plain(nested.Items[1].Blocks[0]));

        var tasks = Assert.IsType<MdList>(blocks[1]);
        Assert.True(tasks.Items[0].Checked);
        Assert.False(tasks.Items[1].Checked);
        Assert.Equal("à faire", Plain(tasks.Items[1].Blocks[0]));
    }

    [Fact]
    public void Quote_Rule_AndTable()
    {
        var blocks = Markdown.Parse("> cité **fort**\n> suite\n\n---\n\n| Nom | Rôle |\n|---|:--|\n| `a\\|b` | x |\n| seul |");
        var quote = Assert.IsType<MdQuote>(blocks[0]);
        Assert.Equal("cité fort\nsuite", Plain(quote.Blocks[0]));
        Assert.IsType<MdRule>(blocks[1]);
        var table = Assert.IsType<MdTable>(blocks[2]);
        Assert.Equal(["Nom", "Rôle"], table.Header.Select(Markdown.ToPlainText));
        Assert.Equal("a|b", Markdown.ToPlainText(table.Rows[0][0]));
        Assert.Equal(2, table.Rows[1].Count); // ligne incomplète complétée
    }

    [Fact]
    public void PlainText_AndPathologicalInput_DoNotThrow()
    {
        Assert.Empty(Markdown.Parse(""));
        var deep = new string('>', 500) + " x\n" + string.Concat(Enumerable.Repeat("- ", 300)) + "y\n" + new string('*', 5000);
        var blocks = Markdown.Parse(deep);
        Assert.NotEmpty(blocks);
        var text = "Réponse simple sans mise en forme : C:\\dossier\\fichier.txt";
        Assert.Equal(text, Plain(Assert.Single(Markdown.Parse(text))));
    }
}
