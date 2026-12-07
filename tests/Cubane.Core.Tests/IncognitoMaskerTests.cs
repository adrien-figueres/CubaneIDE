using Cubane.Core.Privacy;
using Cubane.Core.Settings;

namespace Cubane.Core.Tests;

public class IncognitoMaskerTests
{
    [Fact]
    public void Mask_IsTwentyLettersOnly()
    {
        var mask = new IncognitoMasker().Mask("Boutique en ligne");
        Assert.Equal(IncognitoMasker.MaskLength, mask.Length);
        Assert.All(mask, c => Assert.True(char.IsAsciiLetter(c), $"caractère inattendu « {c} »"));
    }

    [Fact]
    public void Mask_SameNameSameMask_DifferentNamesDifferentMasks()
    {
        var masker = new IncognitoMasker();
        var a = masker.Mask("Front");
        Assert.Equal(a, masker.Mask("Front"));
        Assert.Equal(a, masker.Mask("  Front "));
        Assert.NotEqual(a, masker.Mask("Back"));
        Assert.NotEqual("Front", a);
    }

    [Fact]
    public void Mask_IsDrawnAgainForEachInstance()
    {
        Assert.NotEqual(new IncognitoMasker().Mask("Front"), new IncognitoMasker().Mask("Front"));
    }

    [Fact]
    public void Mask_RedrawsOnCollision()
    {
        var draws = new Queue<string>(["AAAAAAAAAAAAAAAAAAAA", "AAAAAAAAAAAAAAAAAAAA", "BBBBBBBBBBBBBBBBBBBB"]);
        var masker = new IncognitoMasker(draw: draws.Dequeue);
        Assert.Equal("AAAAAAAAAAAAAAAAAAAA", masker.Mask("un"));
        Assert.Equal("BBBBBBBBBBBBBBBBBBBB", masker.Mask("deux"));
    }

    [Fact]
    public void Mask_KeepsEmptyAndPreservedLabels()
    {
        var masker = new IncognitoMasker(["Hors projet"]);
        Assert.Equal(string.Empty, masker.Mask(null));
        Assert.Equal("  ", masker.Mask("  "));
        Assert.Equal("Hors projet", masker.Mask("Hors projet"));
    }

    [Fact]
    public void MaskWithin_ReplacesEveryOccurrence_LongestFirst()
    {
        var masker = new IncognitoMasker();
        var text = "Section « Front › Bugs » · Front · 3 conversation(s)";
        var result = masker.MaskWithin(text, ["Front", "Front › Bugs", null, ""]);
        Assert.Equal($"Section « {masker.Mask("Front › Bugs")} » · {masker.Mask("Front")} · 3 conversation(s)", result);
        Assert.DoesNotContain("Bugs", result);
    }

    [Fact]
    public void MaskWithin_WithoutNames_LeavesTextUnchanged()
    {
        var masker = new IncognitoMasker(["Hors projet"]);
        Assert.Equal("Claude Code · 5 h", masker.MaskWithin("Claude Code · 5 h", []));
        Assert.Equal("Hors projet · Codex", masker.MaskWithin("Hors projet · Codex", ["Hors projet"]));
    }

    [Fact]
    public void MaskPath_MasksEverySegment_KeepsRootAndSeparators()
    {
        var masker = new IncognitoMasker();
        var result = masker.MaskPath(@"C:\Projets\Boutique\src\Panier.cs");
        Assert.Equal($@"C:\{masker.Mask("Projets")}\{masker.Mask("Boutique")}\{masker.Mask("src")}\{masker.Mask("Panier.cs")}", result);
        Assert.Equal($"/{masker.Mask("home")}/../{masker.Mask("Boutique")}", masker.MaskPath("/home/../Boutique"));
        Assert.Equal(masker.Mask("Boutique"), masker.MaskPath("Boutique"));
        Assert.Equal("…", masker.MaskPath("…"));
        Assert.Equal(string.Empty, masker.MaskPath(null));
    }

    [Fact]
    public void Settings_IncognitoIsOffByDefault()
    {
        Assert.False(new AppSettings().IncognitoMode);
    }
}
