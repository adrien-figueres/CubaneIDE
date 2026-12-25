using System.Text.Json;
using Cubane.Core.Files;

namespace Cubane.Core.Agents.ClaudeCode;

public sealed record ClaudeRun(DateTimeOffset Due, bool Manual, string State, string Output);
public sealed record ClaudeAgendaItem(ClaudeSchedule Task, DateTimeOffset? Next, ClaudeRun[] History);

/// <summary>Une seule instance par profil. L'échéance est acquittée sur disque avant de lancer Claude.</summary>
public sealed class ClaudeScheduler(string profile, Func<ClaudeSchedule, CancellationToken, Task<string>> execute,
    TimeProvider? clock = null) : IAsyncDisposable
{
    private sealed record Journal(int Version, ClaudeAgendaItem[] Items);
    private sealed record Active(CancellationTokenSource Stop, TaskCompletionSource Finished);
    private readonly Dictionary<Guid, Active> _active = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _file = Path.Combine(profile, "agents", "claude-tasks.json");
    private FileStream? _lease;
    private bool _closing;
    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();
    public IReadOnlyList<ClaudeAgendaItem> Items { get; private set; } = [];
    public event Action? Changed;
    public event Action<string>? Error;
    public bool Running(Guid id) => _active.ContainsKey(id);
    public bool HasRunning => _active.Count != 0;

    // Appels sérialisés sur le contexte de l'application. Les E/S libèrent le fil d'interface.
    public async Task InitializeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_lease != null || _closing) return;
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            _lease = new FileStream(_file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            if (File.Exists(_file))
            {
                var journal = JsonSerializer.Deserialize<Journal>(await File.ReadAllBytesAsync(_file));
                if (journal is not { Version: 1, Items: not null } || journal.Items.Any(i =>
                    i?.Task == null || i.History == null || i.History.Any(r => r == null) ||
                    i.Task.Enabled != i.Next.HasValue) ||
                    journal.Items.Select(i => i.Task.Id).Distinct().Count() != journal.Items.Length)
                    throw new InvalidDataException("Journal des tâches invalide ou incompatible.");
                foreach (var item in journal.Items) item.Task.Validate();
                var recovered = journal.Items.Select(i => i with { History = i.History.Select(r =>
                    r.State == "En cours" ? r with { State = "Interrompue", Output = "Arrêt de Cubane pendant l’exécution." } : r).ToArray() }).ToArray();
                if (journal.Items.Any(i => i.History.Any(r => r.State == "En cours"))) await CommitAsync(recovered);
                else Items = recovered;
            }
        }
        catch
        {
            _lease?.Dispose();
            _lease = null;
            throw;
        }
        finally { _gate.Release(); }
    }

    private async Task CommitAsync(ClaudeAgendaItem[] items)
    {
        await AtomicFile.WriteAllBytesAsync(_file, JsonSerializer.SerializeToUtf8Bytes(new Journal(1, items)));
        Items = items;
        Changed?.Invoke();
    }

    private void Ready()
    {
        if (_closing || _lease == null) throw new InvalidOperationException("Planificateur indisponible.");
    }

    public async Task SaveAsync(ClaudeSchedule task)
    {
        await _gate.WaitAsync();
        try
        {
            Ready();
            task.Validate();
            if (Running(task.Id)) throw new InvalidOperationException("Arrêtez la tâche avant de la modifier.");
            var next = task.Enabled ? task.Next(Now) : null;
            if (task.Enabled && next == null) throw new InvalidOperationException("Choisissez une date et une heure futures.");
            var before = Items.FirstOrDefault(i => i.Task.Id == task.Id);
            var item = new ClaudeAgendaItem(task, next, before?.History ?? []);
            await CommitAsync([.. Items.Where(i => i.Task.Id != task.Id), item]);
        }
        finally { _gate.Release(); }
    }

    public async Task DeleteAsync(Guid id)
    {
        await _gate.WaitAsync();
        try
        {
            Ready();
            if (Running(id)) throw new InvalidOperationException("Arrêtez la tâche avant de la supprimer.");
            await CommitAsync(Items.Where(i => i.Task.Id != id).ToArray());
        }
        finally { _gate.Release(); }
    }

    public void Stop(Guid id)
    {
        if (_active.TryGetValue(id, out var active)) active.Stop.Cancel();
    }

    public async Task TickAsync(Guid? manual = null)
    {
        await _gate.WaitAsync();
        try
        {
            Ready();
            var now = Now;
            var items = Items.ToArray();
            var pending = new List<ClaudeSchedule>();
            bool changed = false;
            for (int index = 0; index < items.Length; index++)
            {
                var item = items[index];
                var task = item.Task;
                if (manual != null ? task.Id != manual : !(item.Next <= now)) continue;
                if (manual != null && Running(task.Id)) throw new InvalidOperationException("Tâche déjà en cours.");
                var due = manual != null ? now : item.Next!.Value;
                var next = item.Next;
                string state = "En cours", detail = "";
                if (manual == null)
                {
                    try { next = task.Next(now); }
                    catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
                    {
                        next = null;
                        state = "Échec";
                        detail = "Fuseau indisponible. Modifiez la tâche pour la réactiver.";
                    }
                    if (state == "En cours" && (Running(task.Id) || now - due >= TimeSpan.FromMinutes(2)))
                    {
                        state = "Ignorée";
                        detail = Running(task.Id) ? "Exécution précédente en cours." : "Échéance dépassée. Aucun rattrapage.";
                    }
                }
                if (state == "En cours") pending.Add(task);
                items[index] = new(task with { Enabled = next != null }, next,
                    [new(due, manual != null, state, detail), .. item.History.Take(19)]);
                changed = true;
            }
            if (!changed) return;
            await CommitAsync(items);
            foreach (var task in pending)
            {
                var active = new Active(new(TimeSpan.FromMinutes(30)), new(TaskCreationOptions.RunContinuationsAsynchronously));
                _active.Add(task.Id, active);
                _ = FinishAsync(task, active);
            }
            if (pending.Count > 0) Changed?.Invoke();
        }
        finally { _gate.Release(); }
    }

    private async Task FinishAsync(ClaudeSchedule task, Active active)
    {
        try
        {
            string state, text;
            try
            {
                text = await execute(task, active.Stop.Token);
                active.Stop.Token.ThrowIfCancellationRequested();
                state = "Terminée";
            }
            catch (Exception ex)
            {
                state = active.Stop.IsCancellationRequested ? "Interrompue" : "Échec";
                text = active.Stop.IsCancellationRequested ? "Arrêt demandé ou délai de 30 minutes atteint." : ex.Message;
            }
            text = SecretRedactor.Redact(text);
            if (text.Length > 16000) text = text[..16000] + "\n… Résultat tronqué";
            await _gate.WaitAsync();
            try
            {
                await CommitAsync(Items.Select(i => i.Task.Id != task.Id ? i : i with
                {
                    History = i.History.Select(r => r.State == "En cours" ? r with { State = state, Output = text } : r).ToArray()
                }).ToArray());
            }
            finally { _gate.Release(); }
        }
        catch (Exception ex) { Error?.Invoke($"Résultat non enregistré · {ex.Message}"); }
        finally
        {
            _active.Remove(task.Id);
            active.Stop.Dispose();
            active.Finished.TrySetResult();
            Changed?.Invoke();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        _closing = true;
        var active = _active.Values.ToArray();
        _gate.Release();
        foreach (var run in active) run.Stop.Cancel();
        await Task.WhenAll(active.Select(a => a.Finished.Task));
        _lease?.Dispose();
    }
}
