using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Cubane.App.Views;

namespace Cubane.App.Services;

public sealed class DialogService(Window owner) : IDialogService
{
    public async Task ShowMessageAsync(string title, string message) =>
        await DialogWindow.ShowAsync(owner, title, message, ["OK"], defaultIndex: 0);

    public async Task ShowTextPreviewAsync(string title, string text)
    {
        var dialog = new Window
        {
            Title = title, Width = 760, Height = 560, MinWidth = 320, MinHeight = 240,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var layout = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Avalonia.Thickness(16) };
        var content = new TextBox
        {
            Text = text, IsReadOnly = true, AcceptsReturn = true,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        };
        AutomationPropertiesHelper.SetName(content, "Contenu du fichier joint en lecture seule");
        ScrollViewer.SetVerticalScrollBarVisibility(content, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        layout.Children.Add(content);
        var close = new Button
        {
            Content = "Fermer", Margin = new Avalonia.Thickness(0,12,0,0),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
        };
        close.Click += (_, _) => dialog.Close();
        Grid.SetRow(close, 1);
        layout.Children.Add(close);
        var titleBar = new CubaneTitleBar { ShowMinimizeButton = false };
        DockPanel.SetDock(titleBar, Avalonia.Controls.Dock.Top);
        var host = new DockPanel();
        host.Children.Add(titleBar);
        host.Children.Add(layout);
        dialog.Content = host;
        dialog.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) dialog.Close(); };
        await dialog.ShowDialog(owner);
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", bool destructive = false)
    {
        var result = await DialogWindow.ShowAsync(owner, title, message, [confirmText, "Annuler"],
            defaultIndex: destructive ? 1 : 0, destructiveIndex: destructive ? 0 : null);
        return result.Index == 0;
    }

    public async Task<int> ChooseAsync(string title, string message, params string[] buttons) =>
        (await DialogWindow.ShowAsync(owner, title, message, buttons, defaultIndex: 0)).Index;

    public async Task<string?> PromptAsync(string title, string message, string initialValue = "", Func<string, string?>? validate = null,
        IReadOnlyList<string>? emojis = null)
    {
        var result = await DialogWindow.ShowAsync(owner, title, message, ["OK", "Annuler"], defaultIndex: 0,
            input: initialValue, validate: validate, emojis: emojis);
        return result.Index == 0 ? result.Input : null;
    }

    public Task<int> PickAsync(string title, string message, IReadOnlyList<string> items, string confirmText = "OK") =>
        DialogWindow.ShowListAsync(owner, title, message, items, confirmText);

    public Task<string?> PickIconAsync(string title, string message, string? current, string defaultPathData) =>
        DialogWindow.ShowIconPickerAsync(owner, title, message, current, defaultPathData);

    public async Task<string?> PickFolderAsync(string title)
    {
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
        });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public async Task<IReadOnlyList<string>> PickFilesAsync(string title)
    {
        // Aucun filtre d'extension : tout format peut être ouvert.
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = true,
        });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }

    public async Task<string?> PickSaveFileAsync(string title, string? suggestedName, string? startFolder,
        IReadOnlyList<(string Name, string Extension)>? fileTypes = null)
    {
        var options = new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            ShowOverwritePrompt = true,
        };
        if (fileTypes is { Count: > 0 })
        {
            options.FileTypeChoices = fileTypes.Select(t => new FilePickerFileType(t.Name) { Patterns = ["*" + t.Extension] }).ToList();
            options.DefaultExtension = fileTypes[0].Extension.TrimStart('.');
        }
        if (startFolder is not null)
            options.SuggestedStartLocation = await owner.StorageProvider.TryGetFolderFromPathAsync(startFolder);

        var file = await owner.StorageProvider.SaveFilePickerAsync(options);
        return file?.TryGetLocalPath();
    }
}
