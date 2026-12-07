using Cubane.Core.Lsp;

namespace Cubane.Core.Tests;

public class LspEditingTests
{
    private static LspTextEdit Edit(int l1, int c1, int l2, int c2, string text) =>
        new(new LspRange(new LspPosition(l1, c1), new LspPosition(l2, c2)), text);

    [Fact]
    public void LineStarts_HandlesAllLineEndings()
    {
        Assert.Equal([0, 2, 5, 7], LspEditing.LineStarts("a\nb\r\nc\rd"));
        Assert.Equal([0], LspEditing.LineStarts(""));
    }

    [Fact]
    public void ToOffset_ClampsColumnToLineEnd_AndLineToText()
    {
        var text = "abc\r\nde";
        var starts = LspEditing.LineStarts(text);
        Assert.Equal(1, LspEditing.ToOffset(text, starts, new LspPosition(0, 1)));
        Assert.Equal(3, LspEditing.ToOffset(text, starts, new LspPosition(0, 99))); // avant le \r\n
        Assert.Equal(6, LspEditing.ToOffset(text, starts, new LspPosition(1, 1)));
        Assert.Equal(text.Length, LspEditing.ToOffset(text, starts, new LspPosition(9, 0)));
    }

    [Fact]
    public void Apply_UsesOriginalPositions_WhateverTheOrder()
    {
        var text = "int  x=1;\nint y =2;\n";
        var edits = new[]
        {
            Edit(0, 3, 0, 5, " "),   // double espace
            Edit(0, 6, 0, 7, " = "), // « = » de la ligne 1
            Edit(1, 5, 1, 7, " = "), // « =» de la ligne 2 → « = »
        };
        Assert.Equal("int x = 1;\nint y = 2;\n", LspEditing.Apply(text, edits));
        Assert.Equal("int x = 1;\nint y = 2;\n", LspEditing.Apply(text, edits.Reverse()));
    }

    [Fact]
    public void Apply_KeepsOrderOfInsertionsAtSamePosition()
    {
        Assert.Equal("abc!", LspEditing.Apply("!", [Edit(0, 0, 0, 0, "a"), Edit(0, 0, 0, 0, "b"), Edit(0, 0, 0, 0, "c")]));
    }

    [Fact]
    public void Apply_FullDocumentReplacement()
    {
        Assert.Equal("neuf", LspEditing.Apply("ancien\ntexte", [Edit(0, 0, 100, 0, "neuf")]));
    }

    [Fact]
    public void WordStart_FindsTypedPrefix()
    {
        Assert.Equal(8, LspEditing.WordStart("Console.Wri", 11));
        Assert.Equal(8, LspEditing.WordStart("Console.", 8));
        Assert.Equal(0, LspEditing.WordStart("$foo_1", 6));
        Assert.Equal(4, LspEditing.WordStart("a + bc", 99));
    }
}
