using Cubane.Core.Agents;

namespace Cubane.Core.Tests;

public class ThreadTextTests
{
    [Fact]
    public void JoinResponse_SeparatesFragmentsWithAParagraph()
    {
        Assert.Equal("Je regarde le fichier.\n\nC'est corrigé.", ThreadText.JoinResponse("Je regarde le fichier.\n", "\nC'est corrigé."));
    }

    [Fact]
    public void JoinResponse_IgnoresEmptyParts()
    {
        Assert.Equal("texte", ThreadText.JoinResponse("texte", "  "));
        Assert.Equal("suite", ThreadText.JoinResponse("", "suite"));
    }

    [Fact]
    public void JoinResponse_ClosesAnOpenCodeBlock()
    {
        var joined = ThreadText.JoinResponse("Voici :\n```cs\nvar x = 1;", "Ensuite…");
        Assert.Equal("Voici :\n```cs\nvar x = 1;\n```\n\nEnsuite…", joined);
        Assert.IsType<Cubane.Core.Text.MdParagraph>(Cubane.Core.Text.Markdown.Parse(joined)[^1]);
    }

    [Fact]
    public void JoinResponse_KeepsAClosedCodeBlockAsIs()
    {
        Assert.Equal("```\na\n```\n\nb", ThreadText.JoinResponse("```\na\n```", "b"));
    }

    [Fact]
    public void DescribeTurn_FitsOnOneLineWhenAllIsWell()
    {
        var turn = new TurnCompletedEvent(false, "ok", 0.01234, 12_300, 4, [], null);
        var text = ThreadText.DescribeTurn(turn);
        Assert.Equal("Tour terminé · 12 s · 4 étapes · coût estimé 0,0123 $", text);
        Assert.False(ThreadText.NeedsAttention(turn));
    }

    [Fact]
    public void DescribeTurn_KeepsFailureReasonAndDenialsVisible()
    {
        var turn = new TurnCompletedEvent(true, "Limite atteinte", null, 2_000, 1, [new PermissionDenial("Bash", "rm -rf build")], null);
        var lines = ThreadText.DescribeTurn(turn).Split(Environment.NewLine);
        Assert.Equal("Tour terminé avec une erreur · 2,0 s · 1 étape", lines[0]);
        Assert.Equal("Motif : Limite atteinte", lines[1]);
        Assert.Equal("1 action refusée par le mode d'autorisation :", lines[2]);
        Assert.Equal("  • Bash : rm -rf build", lines[3]);
        Assert.True(ThreadText.NeedsAttention(turn));
    }
}
