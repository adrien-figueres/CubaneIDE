using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Cubane.Core.Agents;

namespace Cubane.App.Views;

/// <summary>
/// Récapitulatif des développements faits avec les agents, jour par jour ou semaine par semaine (voir
/// <see cref="DevelopmentRecap"/>) : lecture, copie dans le presse-papiers et enregistrement en Markdown.
/// </summary>
public sealed class RecapWindow : Window
{
    private readonly Func<RecapPeriod, CancellationToken, Task<string>> _build;
    private readonly Func<string, Task> _copy;
    private readonly Func<RecapPeriod, string, Task> _save;
    private readonly ComboBox _kind = new() { Name = "RecapPeriodKind", MinWidth = 150 };
    private readonly TextBlock _periodLabel = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly MarkdownView _view = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly Button _next = new() { Content = new VectorIcon { Symbol = "▶" } };
    private readonly Button _copyButton = new() { Content = "Copier" };
    private readonly Button _saveButton = new() { Content = "Enregistrer…" };
    private DateOnly _anchor = RecapPeriod.Today(DateTimeOffset.Now);
    private RecapPeriod _period;
    private string _markdown = string.Empty;
    private CancellationTokenSource? _cts;

    /// <param name="scope">Projet concerné, ou null pour tous les projets.</param>
    public RecapWindow(string? scope, Func<RecapPeriod, CancellationToken, Task<string>> build, Func<string, Task> copy,
        Func<RecapPeriod, string, Task> save, RecapPeriodKind initialKind = RecapPeriodKind.Day)
    {
        _build = build;
        _copy = copy;
        _save = save;
        Title = scope is null ? "Récapitulatif des développements — Cubane" : $"Récapitulatif — {scope} — Cubane";
        Width = 900; Height = 760; MinWidth = 520; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        this.Bind(BackgroundProperty, this.GetResourceObservable("CubaneEditorBrush"));

        _kind.ItemsSource = new[] { "Journée", "Semaine" };
        _kind.SelectedIndex = initialKind == RecapPeriodKind.Week ? 1 : 0;
        AutomationProperties.SetName(_kind, "Période du récapitulatif");
        var previous = new Button { Content = new VectorIcon { Symbol = "◀" } };
        var today = new Button { Content = "Aujourd'hui" };
        ToolTip.SetTip(previous, "Période précédente (Alt+Gauche)");
        ToolTip.SetTip(_next, "Période suivante (Alt+Droite)");
        ToolTip.SetTip(today, "Revenir à la période en cours");
        AutomationProperties.SetName(previous, "Période précédente");
        AutomationProperties.SetName(_next, "Période suivante");
        ToolTip.SetTip(_copyButton, "Copier le récapitulatif (Markdown) dans le presse-papiers, pour un point d'équipe ou un ticket");
        ToolTip.SetTip(_saveButton, "Enregistrer le récapitulatif dans un fichier Markdown ou texte");

        var toolbar = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var control in new Control[] { _kind, previous, today, _next, _copyButton, _saveButton })
        {
            control.Margin = new Thickness(0, 0, 8, 6);
            toolbar.Children.Add(control);
        }
        _copyButton.Margin = new Thickness(16, 0, 8, 6);

        var hint = new TextBlock
        {
            Text = "D'après l'historique local de Cubane : demandes envoyées aux agents, résultat, fichiers relevés après chaque tour. " +
                   "Le travail fait hors de Cubane, ou dans des conversations supprimées, n'y figure pas. Les secrets reconnus sont masqués.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.75,
        };
        var scroll = new ScrollViewer { Content = _view, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        AutomationProperties.SetName(_view, "Contenu du récapitulatif");

        var body = new Grid { Margin = new Thickness(16), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto") };
        Add(toolbar, 0); Add(_periodLabel, 1); Add(hint, 2); Add(scroll, 3); Add(_status, 4);
        _periodLabel.FontWeight = FontWeight.SemiBold;
        void Add(Control control, int row)
        {
            Grid.SetRow(control, row);
            control.Margin = new Thickness(0, 4, 0, 4);
            body.Children.Add(control);
        }
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        layout.Children.Add(new CubaneTitleBar());
        Grid.SetRow(body, 1);
        layout.Children.Add(body);
        Content = layout;

        _period = Current();
        _kind.SelectionChanged += (_, _) => _ = RefreshAsync();
        previous.Click += (_, _) => Step(-1);
        _next.Click += (_, _) => Step(1);
        today.Click += (_, _) => { _anchor = RecapPeriod.Today(DateTimeOffset.Now); _ = RefreshAsync(); };
        _copyButton.Click += async (_, _) =>
        {
            await _copy(_markdown);
            _status.Text = "Récapitulatif copié dans le presse-papiers.";
        };
        _saveButton.Click += async (_, _) => await _save(_period, _markdown);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.KeyModifiers == KeyModifiers.Alt && e.Key == Key.Left) { Step(-1); e.Handled = true; }
            else if (e.KeyModifiers == KeyModifiers.Alt && e.Key == Key.Right) { Step(1); e.Handled = true; }
        };
        Opened += (_, _) => _ = RefreshAsync();
        Closed += (_, _) => _cts?.Cancel();
    }

    private RecapPeriodKind Kind => _kind.SelectedIndex == 1 ? RecapPeriodKind.Week : RecapPeriodKind.Day;

    private RecapPeriod Current() => Kind == RecapPeriodKind.Week ? RecapPeriod.Week(_anchor) : RecapPeriod.Day(_anchor);

    private void Step(int direction)
    {
        var target = _anchor.AddDays(direction * (Kind == RecapPeriodKind.Week ? 7 : 1));
        if (target > RecapPeriod.Today(DateTimeOffset.Now))
            return; // pas de récapitulatif de l'avenir
        _anchor = target;
        _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _period = Current();
        var label = _period.Label;
        _periodLabel.Text = char.ToUpper(label[0], System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) + label[1..];
        _next.IsEnabled = _period.LastDay < RecapPeriod.Today(DateTimeOffset.Now);
        _copyButton.IsEnabled = _saveButton.IsEnabled = false;
        _status.Text = "Lecture de l'historique…";
        try
        {
            var markdown = await _build(_period, cts.Token);
            if (cts.IsCancellationRequested)
                return;
            _markdown = markdown;
            _view.Markdown = markdown;
            _copyButton.IsEnabled = _saveButton.IsEnabled = true;
            _status.Text = string.Empty;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!cts.IsCancellationRequested)
                _status.Text = "Historique illisible : " + ex.Message;
        }
    }
}
