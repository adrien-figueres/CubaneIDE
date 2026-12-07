using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Cubane.Core.Workspace;

namespace Cubane.App.Views;

/// <summary>Résultat concret à approuver avant toute écriture ou suppression.</summary>
public sealed class RestorePreviewWindow : Window
{
    public RestorePreviewWindow(RestorePlan plan)
    {
        Title = "Confirmer le retour arrière — Cubane";
        Width = 900; Height = 650; MinWidth = 600; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        this.Bind(BackgroundProperty, this.GetResourceObservable("CubaneEditorBrush"));
        var diff = new CodeDiffView(); diff.SetComparison(LineComparison.Compare(plan.CurrentText, plan.TargetText));
        var tabs = new TabControl { Items =
        {
            new TabItem { Header = "Différences proposées", Content = diff },
            new TabItem { Header = "Actuel", Content = Editor(plan.CurrentText) },
            new TabItem { Header = "Résultat proposé", Content = Editor(plan.TargetText) },
        }, SelectedIndex = 0 };
        var confirm = new Button { Content = plan.DeletesFile ? "Confirmer la suppression" : "Confirmer la restauration", Name = "ConfirmRestoration" };
        var cancel = new Button { Content = "Annuler", Name = "CancelRestoration" };
        confirm.Click += (_, _) => Close(true); cancel.Click += (_, _) => Close(false);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8, Children = { cancel, confirm } };
        var body = new Grid { Margin = new Thickness(16), RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        body.Children.Add(new TextBlock { Text = plan.Description + "\n" + plan.Path +
            "\nL’état actuel sera sauvegardé avant l’opération. Le fichier sera revérifié après votre confirmation.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        Grid.SetRow(tabs, 1); body.Children.Add(tabs); Grid.SetRow(actions, 2); actions.Margin = new Thickness(0, 12, 0, 0); body.Children.Add(actions);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { new CubaneTitleBar() } };
        Grid.SetRow(body, 1); layout.Children.Add(body); Content = layout;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(false); e.Handled = true; } };
    }

    private static AvaloniaEdit.TextEditor Editor(string text)
    {
        var editor = new AvaloniaEdit.TextEditor
        {
            Text = text, IsReadOnly = true, ShowLineNumbers = true,
            FontFamily = new FontFamily(OperatingSystem.IsWindows() ? "Consolas" : "DejaVu Sans Mono"), FontSize = 14,
        };
        editor.Bind(BackgroundProperty, editor.GetResourceObservable("CubaneEditorBrush"));
        editor.Bind(ForegroundProperty, editor.GetResourceObservable("CubaneTextBrush"));
        return editor;
    }
}
