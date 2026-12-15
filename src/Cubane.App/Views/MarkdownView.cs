using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Cubane.Core.Text;
using Cubane.Core.Text.Syntax;

namespace Cubane.App.Views;

/// <summary>
/// Affiche un texte Markdown (réponses d'agent) avec des contrôles Avalonia : jamais de HTML ni d'exécution.
/// Les blocs de code ont un bouton « Copier » et défilent horizontalement ; seuls les liens web et mail sont cliquables.
/// </summary>
public sealed class MarkdownView : UserControl
{
    public static readonly StyledProperty<string?> MarkdownProperty =
        AvaloniaProperty.Register<MarkdownView, string?>(nameof(Markdown));

    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, DejaVu Sans Mono, Menlo, monospace");
    private readonly StackPanel _root = new() { Spacing = 14 };
    private string? _rendered;

    public MarkdownView()
    {
        Content = _root;
    }

    public string? Markdown
    {
        get => GetValue(MarkdownProperty);
        set => SetValue(MarkdownProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MarkdownProperty)
            Render();
    }

    private void Render()
    {
        var text = Markdown ?? string.Empty;
        if (text == _rendered)
            return;
        _rendered = text;
        _root.Children.Clear();
        IReadOnlyList<MdBlock> blocks;
        try
        {
            blocks = Cubane.Core.Text.Markdown.Parse(text);
        }
        catch (Exception)
        {
            // Repli : texte brut lisible si l'analyse échoue.
            _root.Children.Add(Paragraph([new MdInline(text)]));
            return;
        }
        foreach (var block in blocks)
            _root.Children.Add(BuildBlock(block));
    }

    private Control BuildBlock(MdBlock block) => block switch
    {
        MdParagraph p => Paragraph(p.Inlines),
        MdHeading h => Heading(h),
        MdCodeBlock c => CodeBlock(c),
        MdList l => List(l),
        MdQuote q => Quote(q),
        MdRule => Rule(),
        MdTable t => Table(t),
        _ => new TextBlock(),
    };

    private Border Rule()
    {
        var rule = new Border { Height = 1, Margin = new Thickness(0, 4) };
        rule.Bind(Border.BackgroundProperty, this.GetResourceObservable("CubaneBorderBrush"));
        return rule;
    }

    private SelectableTextBlock Paragraph(IReadOnlyList<MdInline> inlines, double fontSize = 15, FontWeight weight = FontWeight.Normal)
    {
        var block = new SelectableTextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = fontSize,
            FontWeight = weight,
        };
        // Interligne aéré, sauf si un lien (contrôle incrusté) est présent : il fixerait une hauteur trop faible.
        if (!inlines.Any(i => i.Url is not null))
            block.LineHeight = fontSize * 1.6;
        block.Inlines = BuildInlines(inlines, fontSize);
        AutomationProperties.SetName(block, Cubane.Core.Text.Markdown.ToPlainText(inlines));
        return block;
    }

    private InlineCollection BuildInlines(IReadOnlyList<MdInline> inlines, double fontSize)
    {
        var collection = new InlineCollection();
        foreach (var inline in inlines)
        {
            if (inline.IsLineBreak)
            {
                collection.Add(new LineBreak());
                continue;
            }
            if (inline.Url is { } url)
            {
                // Lien : bouton hypertexte (ouvre le navigateur par défaut), seulement pour http(s) et mailto.
                var link = new HyperlinkButton
                {
                    Content = inline.Text,
                    NavigateUri = new Uri(url),
                    Padding = new Thickness(0),
                    Margin = new Thickness(0),
                    MinHeight = 0,
                    FontSize = fontSize,
                };
                ToolTip.SetTip(link, url);
                AutomationProperties.SetName(link, $"Lien : {inline.Text}");
                collection.Add(new InlineUIContainer { Child = link, BaselineAlignment = BaselineAlignment.Baseline });
                continue;
            }
            var run = new Run(inline.Text);
            if (inline.Style.HasFlag(MdStyle.Bold))
                run.FontWeight = FontWeight.SemiBold;
            if (inline.Style.HasFlag(MdStyle.Italic))
                run.FontStyle = FontStyle.Italic;
            if (inline.Style.HasFlag(MdStyle.Strike))
                run.TextDecorations = TextDecorations.Strikethrough;
            if (inline.Style.HasFlag(MdStyle.Code))
            {
                run.FontFamily = Mono;
                run.FontSize = 13.5;
                run.Bind(TextElement.ForegroundProperty, this.GetResourceObservable("CubaneCodeNameBrush"));
                run.Bind(TextElement.BackgroundProperty, this.GetResourceObservable("CubaneStatusBrush"));
            }
            collection.Add(run);
        }
        return collection;
    }

    private Control Heading(MdHeading heading)
    {
        var size = heading.Level switch { 1 => 24, 2 => 20, 3 => 17, _ => 15 };
        var block = Paragraph(heading.Inlines, size, heading.Level <= 2 ? FontWeight.SemiBold : FontWeight.Bold);
        block.Margin = new Thickness(0, heading.Level <= 2 ? 10 : 5, 0, 0);
        return block;
    }

    private Control CodeBlock(MdCodeBlock code)
    {
        var copy = new Button
        {
            Content = "Copier",
            FontSize = 11.5,
            Padding = new Thickness(8, 1),
            Classes = { "tabclose" },
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        ToolTip.SetTip(copy, "Copier le code dans le presse-papiers");
        AutomationProperties.SetName(copy, "Copier le bloc de code");
        copy.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(code.Code);
                copy.Content = VectorIcon.Label("✓", "Copié");
                await Task.Delay(1500);
                copy.Content = "Copier";
            }
        };

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(10, 4, 4, 0) };
        var language = new TextBlock { Text = code.Language ?? "Code", FontWeight = FontWeight.SemiBold, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        language.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("CubaneMutedBrush"));
        header.Children.Add(language);
        Grid.SetColumn(copy, 1);
        header.Children.Add(copy);

        var text = new SelectableTextBlock
        {
            Text = code.Code,
            FontFamily = Mono,
            FontSize = 13.5,
            LineHeight = 22,
            TextWrapping = TextWrapping.NoWrap,
            Margin = new Thickness(12, 4, 12, 16), // place pour la barre de défilement horizontale
        };
        CancellationTokenSource? analysis = null;
        text.AttachedToVisualTree += async (_, _) =>
        {
            if (text.Inlines?.Count > 0) return;
            analysis = new CancellationTokenSource();
            var token = analysis.Token;
            try
            {
                var spans = await CodePreview.AnalyzeAsync(code.Code, code.Language, token);
                if (token.IsCancellationRequested || spans.Count == 0) return;
                var runs = new InlineCollection();
                int start = 0;
                foreach (var span in spans)
                {
                    if (span.Start > start) runs.Add(new Run(code.Code[start..span.Start]));
                    var run = new Run(code.Code.Substring(span.Start, span.Length));
                    run.Bind(TextElement.ForegroundProperty, this.GetResourceObservable($"CubaneCode{span.Role}Brush"));
                    runs.Add(run);
                    start = span.Start + span.Length;
                }
                if (start < code.Code.Length) runs.Add(new Run(code.Code[start..]));
                text.Text = null;
                text.Inlines = runs;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"Coloration indisponible : {ex.Message}"); }
        };
        text.DetachedFromVisualTree += (_, _) => { analysis?.Cancel(); analysis?.Dispose(); analysis = null; };
        AutomationProperties.SetName(text, "Bloc de code " + (code.Language ?? string.Empty));
        var scroll = new ScrollViewer
        {
            Content = text,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };

        var panel = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);
        panel.Children.Add(scroll);
        var border = new Border
        {
            Child = panel,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 2),
        };
        border.Bind(Border.BackgroundProperty, this.GetResourceObservable("CubaneRailBrush"));
        border.Bind(Border.BorderBrushProperty, this.GetResourceObservable("CubaneBorderBrush"));
        return border;
    }

    private Control List(MdList list)
    {
        var panel = new StackPanel { Spacing = 4 };
        var number = list.Start;
        foreach (var item in list.Items)
        {
            var marker = item.Checked switch
            {
                true => "☑",
                false => "☐",
                null => list.Ordered ? $"{number}." : "•",
            };
            number++;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            var bullet = new TextBlock
            {
                Text = marker,
                FontSize = 14,
                MinWidth = list.Ordered ? 22 : 14,
                Margin = new Thickness(4, 0, 6, 0),
                TextAlignment = list.Ordered ? TextAlignment.Right : TextAlignment.Center,
            };
            bullet.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("CubaneMutedBrush"));
            row.Children.Add(bullet);
            var content = new StackPanel { Spacing = 4 };
            foreach (var block in item.Blocks)
                content.Children.Add(BuildBlock(block));
            Grid.SetColumn(content, 1);
            row.Children.Add(content);
            panel.Children.Add(row);
        }
        return panel;
    }

    private Control Quote(MdQuote quote)
    {
        var content = new StackPanel { Spacing = 6 };
        foreach (var block in quote.Blocks)
            content.Children.Add(BuildBlock(block));
        var border = new Border
        {
            Child = content,
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(12, 2, 0, 2),
            Opacity = 0.9,
        };
        border.Bind(Border.BorderBrushProperty, this.GetResourceObservable("CubaneAccentBrush"));
        return border;
    }

    private Control Table(MdTable table)
    {
        var columns = table.Header.Count;
        var grid = new Grid();
        for (var c = 0; c < columns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        var rows = new List<IReadOnlyList<IReadOnlyList<MdInline>>> { table.Header };
        rows.AddRange(table.Rows);
        for (var r = 0; r < rows.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var c = 0; c < columns && c < rows[r].Count; c++)
            {
                var cell = Paragraph(rows[r][c], 14, r == 0 ? FontWeight.SemiBold : FontWeight.Normal);
                cell.MaxWidth = 360;
                var border = new Border
                {
                    Child = cell,
                    Padding = new Thickness(12, 8),
                    BorderThickness = new Thickness(0, 0, 1, 1),
                };
                border.Bind(Border.BorderBrushProperty, this.GetResourceObservable("CubaneBorderBrush"));
                if (r == 0)
                    border.Bind(Border.BackgroundProperty, this.GetResourceObservable("CubaneStatusBrush"));
                else if (r % 2 == 0)
                    border.Bind(Border.BackgroundProperty, this.GetResourceObservable("CubaneRailBrush"));
                Grid.SetRow(border, r);
                Grid.SetColumn(border, c);
                grid.Children.Add(border);
            }
        }
        var frame = new Border { Child = grid, BorderThickness = new Thickness(1, 1, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        frame.Bind(Border.BorderBrushProperty, this.GetResourceObservable("CubaneBorderBrush"));
        return new ScrollViewer
        {
            Content = frame,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
    }
}
