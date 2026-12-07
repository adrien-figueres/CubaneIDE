using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Cubane.Core.Appearance;

namespace Cubane.App.Views;

/// <summary>Boîte de dialogue générique (message, choix, saisie). Entrée valide, Échap annule.</summary>
public sealed class DialogWindow : Window
{
    public readonly record struct Result(int Index, string? Input);

    private Result _result = new(-1, null);

    private DialogWindow() { }

    public static async Task<Result> ShowAsync(Window owner, string title, string message, string[] buttons,
        int defaultIndex, int? destructiveIndex = null, string? input = null, Func<string, string?>? validate = null,
        IReadOnlyList<string>? emojis = null)
    {
        var dialog = new DialogWindow
        {
            Title = title,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };

        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 14 };
        panel.Children.Add(new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap });

        TextBox? textBox = null;
        TextBlock? error = null;
        if (input is not null)
        {
            textBox = new TextBox { Text = input };
            AutomationPropertiesHelper.SetName(textBox, message);
            error = new TextBlock { IsVisible = false, TextWrapping = TextWrapping.Wrap };
            error.Bind(TextBlock.ForegroundProperty, error.GetResourceObservable("CubaneErrorBrush"));
            panel.Children.Add(textBox);
            if (emojis is { Count: > 0 })
                panel.Children.Add(EmojiPalette(textBox, emojis));
            panel.Children.Add(error);
        }

        var buttonRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        for (var i = 0; i < buttons.Length; i++)
        {
            var index = i;
            var button = new Button { Content = buttons[i], MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (i == defaultIndex)
                button.Classes.Add("accent");
            if (i == destructiveIndex)
                button.Bind(Button.ForegroundProperty, button.GetResourceObservable("CubaneErrorBrush"));
            button.Click += (_, _) => dialog.Complete(index, textBox, error, validate, isCancel: index == buttons.Length - 1 && buttons.Length > 1 && input is not null);
            buttonRow.Children.Add(button);
        }
        panel.Children.Add(buttonRow);
        dialog.SetBody(panel);

        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                dialog.Close();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                dialog.Complete(defaultIndex, textBox, error, validate, isCancel: false);
                e.Handled = true;
            }
        };

        dialog.Opened += (_, _) =>
        {
            if (textBox is not null)
            {
                textBox.Focus();
                // Sélectionne le nom sans l'extension, comme dans les explorateurs de fichiers.
                var dot = textBox.Text?.LastIndexOf('.') ?? -1;
                textBox.SelectionStart = 0;
                textBox.SelectionEnd = dot > 0 ? dot : textBox.Text?.Length ?? 0;
            }
            else if (buttonRow.Children[defaultIndex] is Button b)
            {
                b.Focus();
            }
        };

        await dialog.ShowDialog(owner);
        return dialog._result;
    }

    /// <summary>Palette d'émojis sous la saisie : un clic insère l'émoji à la position du curseur (ou remplace la sélection).</summary>
    private static Control EmojiPalette(TextBox textBox, IReadOnlyList<string> emojis)
    {
        var wrap = new WrapPanel();
        foreach (var emoji in emojis)
        {
            var button = new Button
            {
                Content = emoji,
                FontSize = 16,
                Padding = new Thickness(4, 1),
                Margin = new Thickness(0, 0, 2, 2),
                MinWidth = 32,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Focusable = false,
            };
            ToolTip.SetTip(button, $"Insérer {emoji}");
            AutomationPropertiesHelper.SetName(button, $"Insérer l'émoji {emoji}");
            button.Click += (_, _) =>
            {
                var text = textBox.Text ?? string.Empty;
                var start = Math.Clamp(Math.Min(textBox.SelectionStart, textBox.SelectionEnd), 0, text.Length);
                var end = Math.Clamp(Math.Max(textBox.SelectionStart, textBox.SelectionEnd), 0, text.Length);
                // Séparé du texte voisin par une espace (« 🚀 Site » plutôt que « 🚀Site »).
                var inserted = (start > 0 && !char.IsWhiteSpace(text[start - 1]) ? " " : string.Empty) + emoji
                    + (end < text.Length && !char.IsWhiteSpace(text[end]) ? " " : string.Empty);
                textBox.Text = text[..start] + inserted + text[end..];
                textBox.SelectionStart = textBox.SelectionEnd = textBox.CaretIndex = start + inserted.Length;
                textBox.Focus();
            };
            wrap.Children.Add(button);
        }
        var hint = OperatingSystem.IsWindows() ? "touche Windows + point pour en choisir d'autres" : "vous pouvez aussi en coller d'autres";
        var label = new TextBlock { Text = $"Émojis ({hint}) :", FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
        label.Bind(TextBlock.ForegroundProperty, label.GetResourceObservable("CubaneMutedBrush"));
        return new StackPanel { Children = { label, wrap } };
    }

    /// <summary>
    /// Sélecteur d'icône : un clic sur une icône au trait ou un émoji la choisit ; un autre émoji peut être saisi.
    /// Renvoie la valeur (<see cref="ItemIcons"/>), une chaîne vide pour l'icône par défaut, ou null si annulé.
    /// </summary>
    public static async Task<string?> ShowIconPickerAsync(Window owner, string title, string message, string? current, string defaultPathData)
    {
        var dialog = new DialogWindow
        {
            Title = title,
            Width = 520,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        string? chosen = null;
        void Choose(string value)
        {
            chosen = value;
            dialog.Close();
        }
        var currentValue = ItemIcons.Normalize(current);

        Button IconButton(Control content, string tip, string value)
        {
            var button = new Button
            {
                Content = content,
                Width = 36,
                Height = 34,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 3, 3),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            if (value == (currentValue ?? string.Empty))
                button.Classes.Add("accent");
            ToolTip.SetTip(button, tip);
            AutomationPropertiesHelper.SetName(button, tip);
            button.Click += (_, _) => Choose(value);
            return button;
        }
        static Control GlyphContent(string pathData)
        {
            var path = new Avalonia.Controls.Shapes.Path
            {
                Data = Cubane.App.ViewModels.ItemIconPresenter.Parse(pathData),
                Width = 16,
                Height = 16,
                Stretch = Stretch.Uniform,
            };
            path.Classes.Add("icon");
            path.Classes.Add("small");
            return path;
        }
        TextBlock Label(string text)
        {
            var label = new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(0, 4, 0, 4) };
            label.Bind(TextBlock.ForegroundProperty, label.GetResourceObservable("CubaneMutedBrush"));
            return label;
        }

        var glyphs = new WrapPanel();
        foreach (var glyph in ItemIcons.Glyphs)
            glyphs.Children.Add(IconButton(GlyphContent(glyph.PathData), glyph.Label, ItemIcons.GlyphValue(glyph.Id)));
        var emojis = new WrapPanel();
        foreach (var emoji in ItemIcons.SuggestedEmojis)
            emojis.Children.Add(IconButton(new TextBlock { Text = emoji, FontSize = 16 }, $"Émoji {emoji}", emoji));

        var custom = new TextBox { Text = ItemIcons.EmojiOf(currentValue) ?? string.Empty, Width = 90, PlaceholderText = "Émoji" };
        AutomationPropertiesHelper.SetName(custom, "Autre émoji");
        var error = new TextBlock { IsVisible = false, TextWrapping = TextWrapping.Wrap };
        error.Bind(TextBlock.ForegroundProperty, error.GetResourceObservable("CubaneErrorBrush"));
        void AcceptCustom()
        {
            var text = custom.Text ?? string.Empty;
            if (ItemIcons.Normalize(text) is null)
            {
                error.Text = "Saisissez un émoji, ou choisissez une icône ci-dessus.";
                error.IsVisible = true;
                return;
            }
            if (ItemIcons.Validate(text) is { } message2)
            {
                error.Text = message2;
                error.IsVisible = true;
                return;
            }
            Choose(ItemIcons.Normalize(text)!);
        }
        var useCustom = new Button { Content = "Utiliser" };
        useCustom.Click += (_, _) => AcceptCustom();
        custom.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                AcceptCustom();
                e.Handled = true;
            }
        };
        var hint = OperatingSystem.IsWindows() ? "touche Windows + point pour ouvrir le panneau des émojis" : "collez un émoji";
        var customRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { custom, useCustom } };

        var reset = new Button { Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { GlyphContent(defaultPathData), new TextBlock { Text = "Icône par défaut", VerticalAlignment = VerticalAlignment.Center } } } };
        if (currentValue is null)
            reset.Classes.Add("accent");
        reset.Click += (_, _) => Choose(string.Empty);
        var cancel = new Button { Content = "Annuler", MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        cancel.Click += (_, _) => dialog.Close();
        var buttonRow = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(reset, Dock.Left);
        DockPanel.SetDock(cancel, Dock.Right);
        buttonRow.Children.Add(reset);
        buttonRow.Children.Add(cancel);

        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 6 };
        panel.Children.Add(new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(Label("Icônes"));
        panel.Children.Add(glyphs);
        panel.Children.Add(Label("Émojis"));
        panel.Children.Add(emojis);
        panel.Children.Add(Label($"Autre émoji ({hint}) :"));
        panel.Children.Add(customRow);
        panel.Children.Add(error);
        buttonRow.Margin = new Thickness(0, 10, 0, 0);
        panel.Children.Add(buttonRow);
        dialog.SetBody(panel);
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                dialog.Close();
                e.Handled = true;
            }
        };
        dialog.Opened += (_, _) => (glyphs.Children.OfType<Button>().FirstOrDefault(b => b.Classes.Contains("accent")) ?? glyphs.Children.OfType<Button>().FirstOrDefault())?.Focus();

        await dialog.ShowDialog(owner);
        return chosen;
    }

    /// <summary>Liste à choix unique : double-clic ou Entrée valide, Échap annule.</summary>
    public static async Task<int> ShowListAsync(Window owner, string title, string message, IReadOnlyList<string> items, string confirmText)
    {
        var dialog = new DialogWindow
        {
            Title = title,
            Width = 560,
            Height = 460,
            CanResize = true,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var list = new ListBox { ItemsSource = items, SelectedIndex = items.Count > 0 ? 0 : -1 };
        AutomationPropertiesHelper.SetName(list, title);
        var ok = new Button { Content = confirmText, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Classes.Add("accent");
        var cancel = new Button { Content = "Annuler", MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };

        void Accept()
        {
            if (list.SelectedIndex < 0)
                return;
            dialog._result = new Result(list.SelectedIndex, null);
            dialog.Close();
        }
        ok.Click += (_, _) => Accept();
        cancel.Click += (_, _) => dialog.Close();
        list.DoubleTapped += (_, _) => Accept();
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                dialog.Close();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                Accept();
                e.Handled = true;
            }
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var header = new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap };
        var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        header.Margin = new Thickness(0, 0, 0, 12);
        buttons.Margin = new Thickness(0, 12, 0, 0);
        root.Children.Add(header);
        root.Children.Add(buttons);
        root.Children.Add(list);
        dialog.SetBody(root);
        dialog.Opened += (_, _) => list.Focus();

        await dialog.ShowDialog(owner);
        return dialog._result.Index;
    }

    /// <summary>Place le contenu sous la barre de titre Cubane (sans bouton réduire, comme une boîte de dialogue).</summary>
    private void SetBody(Control body)
    {
        var titleBar = new CubaneTitleBar { ShowMinimizeButton = false };
        DockPanel.SetDock(titleBar, Dock.Top);
        var host = new DockPanel();
        host.Children.Add(titleBar);
        host.Children.Add(body);
        Content = host;
    }

    private void Complete(int index, TextBox? textBox, TextBlock? error, Func<string, string?>? validate, bool isCancel)
    {
        var text = textBox?.Text ?? string.Empty;
        if (textBox is not null && !isCancel && validate is not null)
        {
            var message = validate(text);
            if (message is not null)
            {
                error!.Text = message;
                error.IsVisible = true;
                return;
            }
        }
        _result = new Result(index, textBox is null ? null : text);
        Close();
    }
}

internal static class AutomationPropertiesHelper
{
    public static void SetName(Control control, string name) =>
        Avalonia.Automation.AutomationProperties.SetName(control, name);
}
