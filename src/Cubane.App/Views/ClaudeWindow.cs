using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Cubane.App.Services;

namespace Cubane.App.Views;

public abstract class ClaudeWindow : Window
{
    protected readonly DialogService Dialogs;
    protected readonly TextBlock Status = Hint("");
    protected readonly StackPanel Header = new() { Spacing = 10 };
    protected readonly Grid Body = new() { Margin = new(20, 16), RowDefinitions = new("Auto,*,Auto"), RowSpacing = 12 };

    protected ClaudeWindow(string title)
    {
        Dialogs = new(this);
        Title = title;
        Width = 960; Height = 670; MinWidth = 580; MinHeight = 510;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        this.Bind(BackgroundProperty, this.GetResourceObservable("CubaneEditorBrush"));
        var layout = new Grid { RowDefinitions = new("Auto,*"), Children = { new CubaneTitleBar { ShowMinimizeButton = false } } };
        Add(layout, Body, 1);
        Content = layout;
        Add(Body, Header);
        Add(Body, Status, 2);
    }

    protected static void Add(Grid grid, Control control, int row = 0, int col = 0)
    {
        Grid.SetRow(control, row); Grid.SetColumn(control, col); grid.Children.Add(control);
    }

    protected static TextBlock Heading(string text, int size = 17) => new()
        { Text = text, FontSize = size, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    protected static TextBlock Hint(string text) => new()
        { Text = text, Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    protected static T Named<T>(T control, string label) where T : Control
    {
        AutomationProperties.SetName(control, label);
        return control;
    }

    protected static Grid Line(Control leading, Control end)
    {
        var grid = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10 };
        Add(grid, leading); Add(grid, end, 0, 1);
        return grid;
    }

    protected static WrapPanel Actions(params Control[] controls)
    {
        var panel = new WrapPanel();
        foreach (var control in controls) { control.Margin = new(0, 0, 8, 6); panel.Children.Add(control); }
        return panel;
    }

    protected Button ActionButton(string text, Func<Task> onClick, bool primary = false)
    {
        var button = new Button { Content = text };
        if (primary) button.Classes.Add("accent");
        button.Click += async (_, _) =>
        {
            try { await onClick(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { if (IsVisible) await Dialogs.ShowMessageAsync(Title!, ex.Message); }
        };
        return button;
    }

    protected static ListBox Choices<T>(string name, Func<T, string> label, Func<T, string> detail) =>
        Named(new ListBox
        {
            ItemTemplate = new FuncDataTemplate<T>((entry, _) =>
            {
                if (entry == null) return null;
                var title = Heading(label(entry), 14);
                var hint = Hint(detail(entry));
                title.TextWrapping = hint.TextWrapping = TextWrapping.NoWrap;
                title.TextTrimming = hint.TextTrimming = TextTrimming.CharacterEllipsis;
                var row = new StackPanel { Spacing = 4, Margin = new(3, 5), Children = { title, hint } };
                ToolTip.SetTip(row, detail(entry));
                return row;
            })
        }, name);

    protected void Split(Control list, Control detail)
    {
        var grid = new Grid { ColumnSpacing = 18, RowSpacing = 12, Children = { list, detail } };
        void ArrangePanes(bool narrow)
        {
            grid.ColumnDefinitions = new(narrow ? "*" : "2*,3*");
            grid.RowDefinitions = new(narrow ? "2*,3*" : "*");
            Grid.SetRow(detail, narrow ? 1 : 0);
            Grid.SetColumn(detail, narrow ? 0 : 1);
        }
        ArrangePanes(false);
        SizeChanged += (_, e) =>
        {
            if ((e.NewSize.Width < 790) != (grid.RowDefinitions.Count == 2)) ArrangePanes(e.NewSize.Width < 790);
        };
        Add(Body, grid, 1);
    }
}
