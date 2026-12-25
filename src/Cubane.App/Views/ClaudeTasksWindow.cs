using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Cubane.Core.Agents;
using Cubane.Core.Agents.ClaudeCode;

namespace Cubane.App.Views;

public sealed class ClaudeTasksWindow : ClaudeWindow
{
    private readonly TextBlock _empty = Hint("Aucune tâche planifiée. Créez une tâche pour choisir le projet, le modèle et la première échéance.");
    private readonly ClaudeScheduler _scheduler;
    private readonly string? _folder;
    private readonly Func<string, bool> _trusted;
    private readonly ListBox _list = Choices<ClaudeAgendaItem>("Agenda des tâches", i => i.Task.Name,
        i => i.Next is { } next ? $"Prévue le {next:dd/MM/yy à HH:mm}  ·  {i.History.FirstOrDefault()?.State ?? "Active"}"
            : $"Inactive  ·  {i.History.FirstOrDefault()?.State ?? "Sans historique"}");
    private readonly TextBlock _title = Heading("", 16);
    private readonly TextBlock _info = Hint("");
    private readonly SelectableTextBlock _prompt = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _history = Named(new ComboBox { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch }, "Historique des exécutions");
    private readonly SelectableTextBlock _output = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _run, _stop, _toggle, _edit, _remove;
    private readonly StackPanel _detail = new() { Spacing = 12 };
    private Guid? _selected;
    private ClaudeAgendaItem? Current => _list.SelectedItem as ClaudeAgendaItem;
    private static readonly string[] Frequencies = ["Une fois", "Tous les jours", "Du lundi au vendredi", "Chaque semaine"];

    public ClaudeTasksWindow(ClaudeScheduler scheduler, string? folder, Func<string, bool> trusted)
        : base("Tâches planifiées avec Claude")
    {
        _scheduler = scheduler;
        _trusted = trusted;
        _folder = folder;
        Header.Children.Add(Line(Heading("Agenda"), ActionButton("Nouvelle tâche…", () => EditAsync(null), true)));
        _run = ActionButton("Exécuter", async () =>
        {
            if (Current is { } item && await Dialogs.ConfirmAsync(Title!,
                $"Envoyer maintenant la consigne de « {item.Task.Name} » à Claude Code en mode Plan ? Ce tour consomme votre quota ou des crédits API.", "Exécuter"))
                await _scheduler.TickAsync(item.Task.Id);
        }, true);
        _stop = ActionButton("Arrêter", () => { if (Current != null) _scheduler.Stop(Current.Task.Id); return Task.CompletedTask; });
        _toggle = ActionButton("Suspendre", async () =>
        {
            if (Current is not { Task: var task }) return;
            if (!task.Enabled)
            {
                if (!_trusted(task.Folder)) throw new InvalidOperationException("Autorisez ce dossier dans une conversation Cubane.");
                if (task.Next(DateTimeOffset.UtcNow) == null) { await EditAsync(task with { Enabled = true }); return; }
                if (!await Dialogs.ConfirmAsync(Title!, "Autoriser les prochains envois automatiques à Claude Code en mode Plan ? Chaque tour consomme votre quota ou des crédits API.", "Activer")) return;
            }
            await _scheduler.SaveAsync(task with { Enabled = !task.Enabled });
        });
        _edit = ActionButton("Modifier…", () => EditAsync(Current?.Task));
        _remove = ActionButton("Supprimer…", async () =>
        {
            if (Current is { } item && await Dialogs.ConfirmAsync(Title!,
                $"Supprimer définitivement « {item.Task.Name} » et son historique ?", "Supprimer", destructive: true))
                await _scheduler.DeleteAsync(item.Task.Id);
        });
        _detail.Children.Add(_title);
        _detail.Children.Add(_info);
        _detail.Children.Add(Actions(_run, _stop, _toggle, _edit, _remove));
        _detail.Children.Add(Heading("Consigne", 14));
        _detail.Children.Add(_prompt);
        _detail.Children.Add(Heading("Historique", 14));
        _detail.Children.Add(_history);
        _detail.Children.Add(_output);
        Split(_list, new Grid { Children = { _empty, new ScrollViewer { Content = _detail } } });
        _history.SelectionChanged += (_, _) => ShowResult();
        _list.SelectionChanged += (_, _) => ShowItem();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Status.Text = "Cubane ouvert · Mode Plan · Pas de cumul ni de rattrapage après 2 min.";
        _scheduler.Changed += Refresh;
        _scheduler.Error += OnError;
        Closed += (_, _) => { _scheduler.Changed -= Refresh; _scheduler.Error -= OnError; };
        Refresh();
    }

    private void OnError(string message) => Status.Text = message;

    private void Refresh()
    {
        var items = _scheduler.Items.OrderBy(i => i.Next ?? DateTimeOffset.MaxValue).ToArray();
        _list.ItemsSource = items;
        _list.SelectedItem = items.FirstOrDefault(i => i.Task.Id == _selected) ?? items.FirstOrDefault();
        ShowItem();
    }

    private void ShowItem()
    {
        _detail.IsVisible = Current != null;
        if (Current is not { Task: var task } item)
        {
            _empty.IsVisible = true;
            return;
        }
        _empty.IsVisible = false;
        _selected = task.Id;
        _title.Text = task.Name;
        var model = AgentModelCatalog.Describe(AgentModelCatalog.ClaudeCode, task.Model);
        _info.Text = $"{Frequencies[(int)task.Frequency]} à {task.Time:HH:mm} · {task.Zone}\n{model} · Plan\n{task.Folder}";
        _prompt.Text = task.Prompt;
        _toggle.Content = task.Enabled ? "Suspendre" : "Activer";
        _stop.IsVisible = _scheduler.Running(task.Id);
        _run.IsVisible = !_stop.IsVisible;
        _toggle.IsEnabled = _edit.IsEnabled = _remove.IsEnabled = !_stop.IsVisible;
        _history.ItemsSource = item.History.Select(r =>
            $"{r.Due.ToLocalTime():dd/MM/yyyy HH:mm} · {(r.Manual ? "Manuelle" : "Planifiée")} · {r.State}").ToArray();
        _history.IsVisible = item.History.Length > 0;
        _history.SelectedIndex = _history.IsVisible ? 0 : -1;
        ShowResult();
    }

    private void ShowResult()
    {
        var index = _history.SelectedIndex;
        _output.Text = Current != null && index >= 0 && index < Current.History.Length
            ? Current.History[index].Output : "Aucune exécution pour cette tâche.";
    }

    private async Task EditAsync(ClaudeSchedule? task)
    {
        var editor = new TaskEditor(task, _folder, _trusted, _scheduler);
        if (await editor.ShowDialog<Guid?>(this) is { } id) { _selected = id; Refresh(); }
    }

    private sealed class TaskEditor : ClaudeWindow
    {
        public TaskEditor(ClaudeSchedule? task, string? folder, Func<string, bool> trusted, ClaudeScheduler scheduler)
            : base(task == null ? "Nouvelle tâche Claude" : "Modifier la tâche Claude")
        {
            Width = 680; Height = 730;
            var form = new StackPanel { Spacing = 10, Margin = new(0, 0, 12, 0) };
            Add(Body, new ScrollViewer { Content = form });
            Body.RowDefinitions = new("*,Auto,Auto");
            Grid.SetRow(Header, 1);
            var name = Named(new TextBox { Text = task?.Name, MaxLength = 120, Name = "TaskName" }, "Nom de la tâche");
            var directory = Named(new TextBox { Text = task?.Folder ?? folder, IsReadOnly = true }, "Dossier de travail");
            var prompt = Named(new TextBox { Text = task?.Prompt, Name = "TaskPrompt", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                MinHeight = 100, MaxHeight = 180, MaxLength = 16000 }, "Consigne à envoyer");
            var options = AgentModelCatalog.ClaudeCode.Where(c => !c.IsCustom).ToList();
            var model = Named(new ComboBox { ItemsSource = options.Select(c => c.Label).ToArray(), MinWidth = 190,
                SelectedIndex = Math.Max(0, options.FindIndex(c => c.Id == task?.Model)) }, "Modèle Claude");
            var frequency = Named(new ComboBox { ItemsSource = Frequencies, SelectedIndex = (int)(task?.Frequency ?? ClaudeFrequency.Daily) }, "Fréquence");
            var start = DateTime.Now.AddHours(1);
            var date = Named(new CalendarDatePicker { SelectedDate = task?.Start.ToDateTime(TimeOnly.MinValue) ?? start.Date,
                SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = "dd/MM/yyyy", Width = 150 }, "Première date");
            var time = Named(new TextBox { Text = task?.Time.ToString("HH:mm") ?? start.ToString("HH:mm"), Width = 85 }, "Heure au format HH:mm");
            var zones = TimeZoneInfo.GetSystemTimeZones().Select(z => z.Id).ToList();
            var zoneId = task?.Zone ?? TimeZoneInfo.Local.Id;
            if (!zones.Contains(zoneId)) zones.Insert(0, zoneId);
            var zone = Named(new ComboBox { ItemsSource = zones, SelectedItem = zoneId, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch }, "Fuseau horaire");
            var enabled = new CheckBox { Content = "Activer les envois automatiques", IsChecked = task?.Enabled ?? true };
            form.Children.Add(Heading("Nom de la tâche", 14));
            form.Children.Add(name);
            form.Children.Add(Heading("Projet", 14));
            form.Children.Add(Line(directory, ActionButton("Choisir…", async () =>
            {
                if (await Dialogs.PickFolderAsync("Dossier autorisé dans Cubane") is { } path) directory.Text = path;
            })));
            form.Children.Add(Heading("Consigne", 14));
            form.Children.Add(prompt);
            form.Children.Add(Heading("Modèle et fréquence", 14));
            form.Children.Add(Actions(model, frequency));
            form.Children.Add(Heading("Première date, heure et fuseau", 14));
            form.Children.Add(Line(zone, Actions(date, time)));
            form.Children.Add(enabled);
            form.Children.Add(Hint("Chaque exécution envoie cette consigne à Claude Code en mode Plan et consomme votre quota ou des crédits API. Délai maximal de 30 min. La consigne et les 20 derniers résultats sont conservés localement."));
            var save = ActionButton("Enregistrer", async () =>
            {
                if (date.SelectedDate is not { } day || !TimeOnly.TryParseExact(time.Text, "HH:mm", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var hour))
                    throw new InvalidOperationException("Indiquez une date et une heure au format HH:mm.");
                var next = new ClaudeSchedule(task?.Id ?? Guid.NewGuid(), name.Text?.Trim() ?? "", directory.Text ?? "",
                    prompt.Text?.Trim() ?? "", options[model.SelectedIndex].Id, DateOnly.FromDateTime(day), hour,
                    (ClaudeFrequency)frequency.SelectedIndex, (string)zone.SelectedItem!, enabled.IsChecked == true);
                next.Validate();
                if (next.Enabled && !trusted(next.Folder)) throw new InvalidOperationException("Autorisez d’abord ce dossier dans une conversation Cubane ou enregistrez la tâche désactivée.");
                if (next.Enabled && next.Next(DateTimeOffset.UtcNow) is { } due && !await Dialogs.ConfirmAsync(Title!,
                        $"Premier envoi le {due:dd/MM/yyyy à HH:mm} ({next.Zone}).\n{Frequencies[(int)next.Frequency]} · {options[model.SelectedIndex].Label} · Plan\n{next.Folder}\n\nAutoriser les envois automatiques à Claude Code ?", "Activer")) return;
                await scheduler.SaveAsync(next);
                Close(next.Id);
            }, true);
            Header.Children.Add(Line(Hint("Cubane doit rester ouvert."), Actions(ActionButton("Annuler", () => { Close(); return Task.CompletedTask; }), save)));
            Status.IsVisible = false;
        }
    }
}
