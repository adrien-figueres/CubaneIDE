using Avalonia.Threading;
using Cubane.Core.Agents;
using Cubane.Core.Settings;

namespace Cubane.App.ViewModels;

/// <summary>Liaison avec Cubane Remote : état des tours publié, messages reçus envoyés comme depuis la saisie (ADR 0034).</summary>
public partial class AgentPanelViewModel
{
    private RemoteHost? _remote;
    private DispatcherTimer? _remoteTimer;
    private bool _remoteBusy;

    private void StartRemote()
    {
        if (_remote is not null) return;
        _remote = new RemoteHost(_configDirectory);
        _remoteTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, async (_, _) => await CheckRemoteAsync());
        _remoteTimer.Start();
    }

    public void StopRemote()
    {
        _remoteTimer?.Stop();
        _remote?.Dispose();
    }

    private async Task CheckRemoteAsync()
    {
        if (_remoteBusy || _remote is not { } host) return;
        _remoteBusy = true;
        try
        {
            foreach (var message in await Task.Run(host.Take))
            {
                RemoteReceipt receipt;
                try { receipt = await SendRemoteAsync(message); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    receipt = new(message.Id, RemoteReceipt.Refused, $"Envoi impossible : {ex.Message}");
                }
                host.Acknowledge(receipt);
            }
            await host.PublishAsync(_live.Values.Where(s => s.IsBusy).Select(s => new RemoteRunning(s.Record.Id, s.Queue.Count))
                .OrderBy(r => r.Id, StringComparer.Ordinal).ToList());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine($"État Cubane Remote non publié : {ex.Message}");
        }
        finally { _remoteBusy = false; }
    }

    /// <summary>
    /// Envoie un message reçu avec les réglages du fournisseur de la conversation, sans changer celle qui est affichée.
    /// Aucune fenêtre ne s'ouvre sur le poste : ce qui demanderait un accord est refusé ou renvoyé à Remote pour confirmation.
    /// </summary>
    private async Task<RemoteReceipt> SendRemoteAsync(RemoteMessage message)
    {
        RemoteReceipt Refuse(string reason) => new(message.Id, RemoteReceipt.Refused, reason);

        if (!_settings.AgentHistoryEnabled)
            return Refuse("L'historique est désactivé dans Cubane.");
        if (Quota.Refusal() is { } refusal) return Refuse(refusal);
        var record = _live.TryGetValue(message.ConversationId, out var session)
            ? session.Record : await Task.Run(() => _historyStore.Load(message.ConversationId));
        if (record is null || Providers.FirstOrDefault(p => p.Provider.Id == record.ProviderId) is not { } item)
            return Refuse("Conversation introuvable ou illisible.");
        if (item.Detection is null)
            await DetectAsync(item);
        if (!item.IsReady || item.Detection is not { } detection)
            return Refuse($"{item.Provider.DisplayName} n'est pas disponible sur ce poste.");

        var projectFolders = ProjectFoldersOf(record);
        IReadOnlyList<string> folders = [record.WorkingDirectory, .. ConversationFolders.ForTurn(record, projectFolders).Existing];
        if (folders.Any(f => !_settings.IsAgentFolderTrusted(f) && !ConversationFolders.IsStandaloneDirectory(_configDirectory, f)))
            return Refuse("Un dossier de cette conversation n'est pas encore autorisé. Envoyez un premier message depuis Cubane.");

        var stored = StoredPermissionMode(item.Provider.Id);
        var mode = detection.PermissionModes.FirstOrDefault(m => m.Id == stored) ?? detection.PermissionModes.FirstOrDefault();
        if (!message.Confirmed)
        {
            var warnings = new List<string>();
            var others = Activity.Overlapping(folders, record.Id);
            if (others.Count > 0)
                warnings.Add($"Un autre agent travaille déjà dans ce dossier ({string.Join(", ", others.Select(o => $"« {o.SessionTitle} »"))}). " +
                             "Ils peuvent modifier les mêmes fichiers.");
            if (mode is { IsDangerous: true } && !(_dangerousModeConfirmed && item == SelectedProvider))
                warnings.Add($"Mode d'autorisation « {mode.Label} » : {mode.Description}");
            if (warnings.Count > 0)
                return new(message.Id, RemoteReceipt.Confirm, string.Join("\n", warnings));
        }

        // La conversation a pu être ouverte dans Cubane pendant les attentes ci-dessus : une seule session par identifiant.
        if (!_live.TryGetValue(record.Id, out session))
        {
            session = NewSession(item.Provider, record);
            TrackSession(session);
        }
        if (session.Record.Events.Count == 0)
            session.TitlePrefix = TitlePrefixFor(session.Record);
        var tools = (AllowedTools ?? string.Empty)
            .Split([',', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var queued = session.IsBusy;
        session.Enqueue(new QueuedTurn(message.Text, message.Text, detection, mode?.Id, StoredModel(item.Provider.Id), tools,
            _settings.AgentTaskListHint, projectFolders));
        _ = RunRemoteQueueAsync(session, item);
        return new(message.Id, queued ? RemoteReceipt.Queued : RemoteReceipt.Sent);
    }

    private async Task RunRemoteQueueAsync(AgentSession session, ProviderItemViewModel item)
    {
        try
        {
            await session.RunQueueAsync(turn =>
            {
                var choices = AgentModelCatalog.For(item.Provider, item.Detection);
                if (_lastModels.TryGetValue(session.Record.Id, out var previous) && !string.Equals(previous, turn.Model, StringComparison.Ordinal))
                    session.AddNotice($"Modèle changé : {AgentModelCatalog.Describe(choices, previous)} → " +
                                      $"{AgentModelCatalog.Describe(choices, turn.Model)}, à partir de ce message.");
                _lastModels[session.Record.Id] = turn.Model;
            });
            if (session.Record.Events.LastOrDefault(e => e is AgentErrorEvent) is AgentErrorEvent { Code: "authentication_failed" })
                await DetectAsync(item);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            session.AddNotice($"Message envoyé depuis Cubane Remote interrompu : {ex.Message}");
        }
    }
}
