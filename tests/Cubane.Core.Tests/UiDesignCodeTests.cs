using Cubane.Core.Design;

namespace Cubane.Core.Tests;

public class UiDesignCodeTests
{
    [Theory]
    [InlineData(UiTechnology.Compose)]
    [InlineData(UiTechnology.Wpf)]
    [InlineData(UiTechnology.Avalonia)]
    [InlineData(UiTechnology.WinForms)]
    [InlineData(UiTechnology.Html)]
    public void GeneratedCodeCanBeEditedWithoutLoss(UiTechnology technology)
    {
        foreach (var horizontal in new[] { false, true })
        {
            var design = new UiDesign(technology, horizontal, Enum.GetValues<UiComponentKind>()
                .Select(kind => new UiComponent(kind, "Été <&> \"test\" \\ chemin\n$variable ${appel()}\t😀", 123, 57)).ToArray());
            var code = UiDesignCode.Generate(design);
            Assert.True(UiDesignCode.TryParse(code, out var parsed), code);
            Assert.Equal(code, UiDesignCode.Generate(parsed!));
            Assert.Equal(design.Components, parsed!.Components);
            Assert.Equal(horizontal, parsed.Horizontal);
            Assert.Equal(technology, parsed.Technology);
            // Le générateur XML peut déjà produire du CRLF sous Windows.
            Assert.True(UiDesignCode.TryParse(code.ReplaceLineEndings("\r\n"), out _));
            Assert.False(UiDesignCode.TryParse(code + "// logique ajoutée", out _));
        }
    }

    [Theory]
    [InlineData(UiTechnology.Compose)]
    [InlineData(UiTechnology.Wpf)]
    [InlineData(UiTechnology.Avalonia)]
    [InlineData(UiTechnology.WinForms)]
    [InlineData(UiTechnology.Html)]
    public void EmptyDesignRoundTrips(UiTechnology technology)
    {
        var source = UiDesignCode.Generate(new(technology, false, []));
        Assert.True(UiDesignCode.TryParse(source, out var parsed));
        Assert.Empty(parsed!.Components);
    }

    [Theory]
    [InlineData("<UserControl><Unknown /></UserControl>")]
    [InlineData("<!DOCTYPE x [<!ENTITY file SYSTEM 'file:///etc/passwd'>]><x>&file;</x>")]
    [InlineData("@Composable fun Custom() { ArbitraryCode() }")]
    [InlineData("<invalid")]
    public void UnrecognizedCodeCannotBeRegenerated(string source) => Assert.False(UiDesignCode.TryParse(source, out _));

    [Fact]
    public void DimensionsAndSizeAreBounded()
    {
        Assert.Throws<ArgumentException>(() => UiDesignCode.Generate(new(UiTechnology.Wpf, false, [new(UiComponentKind.Text, "x", 0, 40)])));
        Assert.False(UiDesignCode.TryParse(new string('x', 1_000_001), out _));
    }

    [Theory]
    [InlineData(UiTechnology.Wpf)]
    [InlineData(UiTechnology.Avalonia)]
    public void XamlTextIsLiteralAndCustomLogicIsPreserved(UiTechnology technology)
    {
        var source = UiDesignCode.Generate(new(technology, false, [new(UiComponentKind.Button, "{Binding Secret}")]));
        Assert.Contains("{}{Binding Secret}", source);
        Assert.True(UiDesignCode.TryParse(source, out var parsed));
        Assert.Equal("{Binding Secret}", parsed!.Components[0].Text);
        Assert.False(UiDesignCode.TryParse(source.Replace("<Button ", "<Button Click=\"Handle\" "), out _));
    }

    [Fact]
    public void ComposeEscapesInterpolationAndFormFeed()
    {
        var source = UiDesignCode.Generate(new(UiTechnology.Compose, false, [new(UiComponentKind.Text, "${action()}\f")]));
        Assert.Contains("\\${action()}\\u000C", source);
        Assert.True(UiDesignCode.TryParse(source, out _));
    }
}
