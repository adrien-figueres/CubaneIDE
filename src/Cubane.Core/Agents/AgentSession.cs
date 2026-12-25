using Cubane.Core.Workspace;
using Cubane.Core.Agents.ClaudeCode;

namespace Cubane.Core.Agents;

/// <summary>
/// Session de travail avec un agent : enchaîne les tours, conserve les événements et l'identifiant de reprise.
/// Les événements sont signalés sur le contexte de synchronisation de l'appelant de <see cref="RunTurnAsync"/>.
/// </summary>
public sealed class AgentSession
{
    private readonly AgentHistoryStore? _history;
    private CancellationTokenSource? _turnCts;
    private ClaudeSubAgentInbox? _inbox;
    public bool SupportsSubAgentInput => _inbox is not null;

    public bool SendToSubAgent(string id, string text)
    {
        if (_inbox is null || string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(id) ||
            !AgentWork.Build(Record.Events, IsBusy).SubAgents.Any(a => a.Id == id && a.IsActive)) return false;
        var input = new SubAgentInputEvent(id, text.Trim(), Guid.NewGuid());
        if (!_inbox.Enqueue(input)) return false;
        Add(input);
        return true;
    }

    private void DrainSubAgentInput()
    {
        if (_inbox is null) return;
        foreach (var message in _inbox.Drain())
        {
            var index = Record.Events.FindLastIndex(e => e is SubAgentInputEvent m && m.MessageId == message.MessageId);
            if (index < 0) continue;
            Record.Events[index] = message;
            EventAdded?.Invoke(message);
        }
    }
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private int _retainers;
    public bool IsRetained => Volatile.Read(ref _retainers) > 0;
    public event Action? RetentionReleased;
    public IDisposable Retain()
    {
        Interlocked.Increment(ref _retainers);
        return new SessionLease(this);
    }
    private sealed class SessionLease(AgentSession session) : IDisposable
    {
        private AgentSession? _session = session;
        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _session, null);
            if (owner is not null && Interlocked.Decrement(ref owner._retainers) == 0) owner.RetentionReleased?.Invoke();
        }
    }

    public AgentSession(IAgentProvider provider, AgentSessionRecord record, AgentHistoryStore? history,
        WorkspaceActivity? activity = null, bool trackFileChanges = false)
    {
        Provider = provider;
        Record = record;
        _history = history;
        _activity = activity;
        _trackFileChanges = trackFileChanges;
        RestorePoints = history?.RestorePoints ?? new ChangeRestoreStore(null);
    }

    private readonly WorkspaceActivity? _activity;
    private readonly bool _trackFileChanges;

    public IAgentProvider Provider { get; }
    public AgentSessionRecord Record { get; }
    public bool IsBusy => _turnCts is not null;
    public ChangeRestoreStore RestorePoints { get; }
    /// <summary>Limite d'utilisation d'un serveur CubaneCloud ; sans effet si ce PC n'y est pas relié.</summary>
    public Cloud.ITurnQuota? Quota { get; set; }

    /// <summary>
    /// Préfixe (déjà développé, voir <see cref="ConversationTitlePrefix"/>) ajouté au titre tiré du premier message.
    /// Sans effet sur une conversation qui a déjà des échanges.
    /// </summary>
    public string? TitlePrefix { get; set; }

    public event Action<AgentEvent>? EventAdded;
    public event Action? BusyChanged;

    /// <summary>L'historique de la session vient d'être enregistré.</summary>
    public event Action? Saved;

    public static AgentSession Create(IAgentProvider provider, string workingDirectory, AgentHistoryStore? history,
        WorkspaceActivity? activity = null, bool trackFileChanges = false) =>
        new(provider, new AgentSessionRecord { ProviderId = provider.Id, WorkingDirectory = workingDirectory }, history, activity, trackFileChanges);

    /// <summary>Exécute un tour. Ne lève pas d'exception pour les erreurs du fournisseur : elles deviennent des événements.</summary>
    public async Task RunTurnAsync(ProviderDetection detection, string prompt, string? permissionMode, string? model,
        IReadOnlyList<string> allowedTools, bool taskListHint = true, IReadOnlyList<string>? projectFolders = null,
        IReadOnlyList<string>? images = null, IReadOnlyList<AgentFileAttachment>? files = null)
    {
        if (IsBusy)
            throw new InvalidOperationException("Un tour est déjà en cours dans cette session.");
        images ??= [];
        files ??= [];
        if (string.IsNullOrWhiteSpace(prompt) && images.Count == 0 && files.Count == 0)
            return;

        _turnCts = new CancellationTokenSource();
        BusyChanged?.Invoke();
        WorkspaceActivity.TurnToken? activityToken = null;
        try
        {
            if (Record.Events.Count == 0)
                Record.Title = ConversationTitlePrefix.Apply(TitlePrefix,
                    string.IsNullOrWhiteSpace(prompt) ? (files.Count > 0 ? files[0].Name : images.Count > 1 ? "Images" : "Image") : MakeTitle(prompt));
            Add(new UserPromptEvent(prompt) { TurnId = Guid.NewGuid().ToString("N"), Images = images.Count > 0 ? images : null, Files = files.Count > 0 ? files : null });
            // Enregistré dès l'envoi : la session reste retrouvable si Cubane s'arrête pendant le tour.
            await SaveAsync();
            // Contrôlé ici aussi : la limite a pu être atteinte pendant que ce message attendait dans la file.
            if (Quota?.Refusal() is { } refusal)
            {
                Add(new AgentErrorEvent(refusal + " Votre message est conservé ici, mais n'a pas été envoyé à l'agent.", "quota"));
                await SaveAsync();
                return;
            }

            var (extraFolders, missingFolders) = ConversationFolders.ForTurn(Record, projectFolders);
            if (missingFolders.Count > 0)
                Add(new AgentNoticeEvent($"Dossier{(missingFolders.Count > 1 ? "s" : "")} associé{(missingFolders.Count > 1 ? "s" : "")} introuvable{(missingFolders.Count > 1 ? "s" : "")}, " +
                                         $"non transmis à la CLI : {string.Join(", ", missingFolders)}"));
            if (extraFolders.Count > 0 && !detection.Features.Contains(AgentFeatures.AdditionalDirectories))
                Add(new AgentNoticeEvent($"Cette version de {Provider.DisplayName} n'accepte pas de dossiers supplémentaires : " +
                                         "seul le dossier principal est transmis. Mentionnez les autres chemins dans votre message si besoin."));
            if (Record.IsStandalone)
            {
                // Dossier de travail propre, recréé s'il a été supprimé entre deux tours.
                try { Directory.CreateDirectory(Record.WorkingDirectory); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Add(new AgentErrorEvent($"Dossier de travail de la conversation impossible à créer : {ex.Message}", "working_directory"));
                }
            }
            IReadOnlyList<string> folders = [Record.WorkingDirectory, .. extraFolders];

            // Images : seulement si la version installée sait les recevoir ; une image disparue n'est pas transmise.
            var sentImages = new List<string>();
            if (images.Count > 0 && !detection.Features.Contains(AgentFeatures.Images))
                Add(new AgentNoticeEvent($"{Provider.DisplayName} (version installée) ne sait pas recevoir d'images : " +
                                         $"{(images.Count > 1 ? "les images jointes ne sont pas transmises" : "l'image jointe n'est pas transmise")}, seul le texte l'est."));
            else
            {
                foreach (var image in images)
                {
                    if (AgentImages.Validate(image) is { } imageError)
                        Add(new AgentNoticeEvent($"Image non transmise ({Path.GetFileName(image)}) : {imageError}."));
                    else
                        sentImages.Add(image);
                }
            }
            // Le texte est transmis directement ; les formats binaires sont lus par les outils de la CLI.
            var fileContext = new System.Text.StringBuilder();
            var attachmentFolders = new List<string>();
            foreach (var file in files)
            {
                try
                {
                    if (new FileInfo(file.Path).Length > AgentFiles.MaxBytes)
                        throw new InvalidOperationException("fichier trop volumineux");
                    var content = await AgentFiles.ReadTextAsync(file.Path);
                    if (content is not null)
                    {
                        fileContext.AppendLine($"[Fichier joint : {file.Name} — début du contenu]").AppendLine(content)
                            .AppendLine("[Fin du fichier joint]");
                    }
                    else if (detection.Features.Contains(AgentFeatures.AdditionalDirectories))
                    {
                        attachmentFolders.Add(Path.GetDirectoryName(file.Path)!);
                        fileContext.AppendLine($"[Fichier joint à lire avec vos outils : {file.Path}]");
                        Add(new AgentNoticeEvent($"{file.Name} : copie accessible à l'agent ; lecture selon ses outils et autorisations."));
                    }
                    else Add(new AgentNoticeEvent($"Fichier non transmis ({file.Name}) : format binaire ou texte de plus de 256 Kio ; cette CLI ne permet pas l'accès au dossier de la copie."));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    Add(new AgentNoticeEvent($"Fichier non transmis ({file.Name}) : {ex.Message}"));
                }
            }
            var transmittedPrompt = fileContext.Length > 0 ? $"{prompt}\n\n{fileContext}" : prompt;
            if (string.IsNullOrWhiteSpace(transmittedPrompt) && sentImages.Count == 0)
            {
                Add(new AgentErrorEvent("Rien à transmettre : aucune pièce jointe n'a pu être envoyée et le message est vide.", "empty_prompt"));
                await SaveAsync();
                return;
            }

            activityToken = _activity?.Begin(Record.Id, Record.Title, folders);
            ProjectSnapshot?[]? before = null;
            if (_trackFileChanges)
            {
                // Relevé borné et interruptible : un très gros dossier ne doit ni retarder indéfiniment l'agent,
                // ni rendre le bouton d'arrêt inopérant.
                try { before = await CaptureAsync(folders, CaptureBudget, _turnCts.Token); }
                catch (OperationCanceledException) when (_turnCts.IsCancellationRequested)
                {
                    Add(new AgentNoticeEvent("Tour interrompu à votre demande."));
                    await SaveAsync();
                    return;
                }
                catch (OperationCanceledException)
                {
                    Add(new AgentNoticeEvent($"Suivi des fichiers désactivé pour ce tour : le relevé du dossier dépasse {CaptureBudget.TotalSeconds:0} s " +
                                             "(dossier très volumineux). Les modifications ne seront ni listées ni restaurables ; ouvrez plutôt le sous-dossier du projet."));
                }
            }
            using var liveFiles = before is not null ? new LiveFileMonitor(folders, before) : null;
            var reportedConflicts = new HashSet<string>(StringComparer.Ordinal);

            var uiContext = SynchronizationContext.Current;
            if (Provider is ClaudeCodeProvider && detection.Features.Contains(ClaudeCodeProvider.FeatureSubAgentInput))
                _inbox = ClaudeSubAgentInbox.Start(() => uiContext?.Post(_ => DrainSubAgentInput(), null));
            var request = new AgentTurnRequest
            {
                SubAgentInbox = _inbox,
                WorkingDirectory = Record.WorkingDirectory,
                AdditionalDirectories = extraFolders.Concat(attachmentFolders).Distinct().ToList(),
                Prompt = transmittedPrompt,
                ResumeSessionId = Record.ProviderSessionId,
                PermissionMode = permissionMode,
                Model = model,
                AllowedTools = allowedTools,
                TaskListHint = taskListHint,
                Images = sentImages,
            };

            if (Quota?.Started() is { } nearLimit) Add(new AgentNoticeEvent(nearLimit));
            try
            {
                long? contextTokens = null;
                await foreach (var raw in WithLiveActivityAsync(WarnIfSilentAsync(Provider.RunTurnAsync(detection, request, _turnCts.Token), _turnCts.Token),
                    liveFiles, reportedConflicts, _turnCts.Token))
                {
                    var e = raw;
                    DrainSubAgentInput();
                    if (e is SubAgentRunEvent) { Add(e); continue; }
                    RegisterCodeTargets(e, folders);
                    if (e is WorkspaceObservedEvent or ConcurrentFileEvent or CodeActionProgressEvent) { Add(e); continue; }
                    if (e is ContextUsageEvent context)
                    {
                        // Transitoire : seule la dernière taille de contexte du tour est conservée, dans sa fin de tour.
                        contextTokens = context.ContextTokens;
                        continue;
                    }
                    if (e is UsageLimitEvent)
                    {
                        // Transitoire : l'état des limites est conservé à part, pas dans la conversation.
                        EventAdded?.Invoke(e);
                        continue;
                    }
                    if (e is TurnCompletedEvent { ContextTokens: null } completed && contextTokens is not null)
                        e = completed with { ContextTokens = contextTokens };
                    if (e is SubAgentDeltaEvent fragment)
                    {
                        if (!_subAgentText.TryGetValue(fragment.ParentToolUseId, out var buffer))
                            _subAgentText[fragment.ParentToolUseId] = buffer = new();
                        buffer.Append(fragment.Text);
                        EventAdded?.Invoke(e);
                        continue;
                    }
                    if (e is SubAgentTextEvent child)
                    {
                        if (child.IsRequest || child.Error is not null) FlushSubAgentText(child.ParentToolUseId);
                        else if (!child.IsThinking) _subAgentText.Remove(child.ParentToolUseId);
                        Add(e);
                        continue;
                    }
                    if (e is ToolCallEvent { ParentToolUseId: { } owner })
                        FlushSubAgentText(owner);
                    if (e is ToolResultEvent result)
                        FlushSubAgentText(result.ToolCallId);
                    if (e is ToolCallEvent { ParentToolUseId: not null } or ToolResultEvent { ParentToolUseId: not null })
                    {
                        Add(e);
                        continue;
                    }
                    if (e is AssistantTextDeltaEvent delta)
                    {
                        // Affichage progressif : signalé sans être enregistré, le texte complet suivra.
                        _partialText.Append(delta.Text);
                        EventAdded?.Invoke(e);
                        continue;
                    }
                    if (e is AssistantTextEvent)
                        _partialText.Clear();
                    else
                        FlushPartialText();
                    if (e is SessionStartedEvent started)
                    {
                        // Si la reprise échoue, la CLI ouvre une nouvelle conversation : on le signale.
                        if (Record.ProviderSessionId is not null && Record.ProviderSessionId != started.SessionId)
                            Add(new AgentNoticeEvent("La CLI a ouvert une nouvelle conversation : le contexte des messages précédents peut ne pas avoir été repris."));
                        Record.ProviderSessionId = started.SessionId;
                    }
                    Add(e);
                    if (e is TurnCompletedEvent done && Quota?.Completed(done) is { } nearing) Add(new AgentNoticeEvent(nearing));
                }
            }
            catch (OperationCanceledException)
            {
                FlushPartialText();
                Add(new AgentNoticeEvent("Tour interrompu à votre demande."));
            }
            catch (Exception ex)
            {
                FlushPartialText();
                Add(new AgentErrorEvent($"Erreur inattendue : {ex.Message}", "unexpected"));
            }
            FlushPartialText();

            _inbox?.Dispose();
            DrainSubAgentInput();
            _inbox = null;
            foreach (var id in _subAgentText.Keys.ToArray()) FlushSubAgentText(id);
            liveFiles?.Stop();
            if (liveFiles is not null) foreach (var observed in await liveFiles.DrainAsync(_activity, Record.Id)) Add(observed);
            foreach (var conflict in NewFileConflicts(reportedConflicts)) Add(conflict);

            var concurrent = activityToken?.Complete() ?? [];
            ProjectSnapshot?[]? after = null;
            if (before is not null)
            {
                try { after = await CaptureAsync(folders, AfterCaptureBudget, CancellationToken.None); }
                catch (OperationCanceledException)
                {
                    Add(new AgentNoticeEvent($"Liste des fichiers modifiés indisponible : le relevé final du dossier dépasse {AfterCaptureBudget.TotalSeconds:0} s."));
                }
            }
            if (before is not null && after is not null)
            {
                var changes = new List<FileChange>();
                var truncated = false;
                for (var i = 0; i < folders.Count; i++)
                {
                    if (before[i] is not { } b || after[i] is not { } a)
                    {
                        truncated = true;
                        continue;
                    }
                    truncated |= b.Truncated || a.Truncated;
                    // Dossier principal : chemins relatifs ; dossiers associés : chemins complets, sans ambiguïté.
                    foreach (var change in ProjectSnapshot.Diff(b, a))
                    {
                        var tracked = change;
                        byte[]? oldBytes = null, newBytes = null;
                        if ((change.Kind == FileChangeKind.Created || b.TryGetRestorableBytes(change.RelativePath, out oldBytes)) &&
                            (change.Kind == FileChangeKind.Deleted || a.TryGetRestorableBytes(change.RelativePath, out newBytes)))
                        {
                            try
                            {
                                var id = await RestorePoints.CaptureAsync(Record.Id, folders[i],
                                    Path.GetFullPath(Path.Combine(folders[i], change.RelativePath)), oldBytes, newBytes);
                                tracked = tracked with { RestorePointId = id };
                            }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                            { tracked = tracked with { RestorationNote = "Point de restauration non enregistré : " + ex.Message }; }
                        }
                        else tracked = tracked with { RestorationNote = "Retour arrière indisponible : contenu non capturé ou secrets reconnus. Une comparaison masquée ne peut pas servir à restaurer un fichier." };
                        changes.Add(i == 0 ? tracked : tracked with { RelativePath = Path.Combine(folders[i], tracked.RelativePath) });
                    }
                }
                if (changes.Count > 0 || concurrent.Count > 0 || truncated || liveFiles?.HasObservations == true)
                    Add(new FilesChangedEvent(changes, truncated, concurrent));
            }

            await SaveAsync();
        }
        finally
        {
            activityToken?.Dispose();
            _inbox?.Dispose();
            _inbox = null;
            _turnCts.Dispose();
            _turnCts = null;
            BusyChanged?.Invoke();
        }
    }

    /// <summary>Délai après lequel une CLI qui n'a encore rien transmis pendant le tour est signalée.</summary>
    public TimeSpan SilenceWarningDelay { get; set; } = TurnActivity.SilenceWarningDelay;

    private void RegisterCodeTargets(AgentEvent e, IReadOnlyList<string> folders)
    {
        var actions = e is ToolCallEvent call ? AgentCodeActions.Describe(call) : e is ToolResultEvent result ? result.CodeActions :
            e is CodeActionProgressEvent progress ? progress.Actions : null;
        if (actions is null || _activity is null) return;
        foreach (var action in actions.Where(a => a.Path is not null))
            try
            {
                var path = Path.GetFullPath(action.Path!, Record.WorkingDirectory);
                if (folders.Any(root => Cubane.Core.Files.FileSystemOperations.IsSameOrChild(path, root)))
                    _activity.TargetFile(Record.Id, path, action.Operation is CodeActionKind.Write or CodeActionKind.Create or CodeActionKind.Delete);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { }
    }

    private IEnumerable<ConcurrentFileEvent> NewFileConflicts(HashSet<string> reported)
    {
        foreach (var conflict in _activity?.FileConflicts(Record.Id) ?? [])
            if (reported.Add(conflict.Path + "\n" + string.Join("\n", conflict.Sessions))) yield return conflict;
    }

    private async IAsyncEnumerable<AgentEvent> WithLiveActivityAsync(IAsyncEnumerable<AgentEvent> source, LiveFileMonitor? monitor,
        HashSet<string> conflicts, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await using var iterator = source.GetAsyncEnumerator(ct);
        var next = iterator.MoveNextAsync().AsTask();
        using var timerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var tick = Task.Delay(500, timerCts.Token);
        try
        {
            while (true)
            {
                await Task.WhenAny(next, tick);
                if (ct.IsCancellationRequested) { await next; ct.ThrowIfCancellationRequested(); }
                if (tick.IsCompleted)
                {
                    if (monitor is not null) foreach (var observation in await monitor.DrainAsync(_activity, Record.Id)) yield return observation;
                    foreach (var conflict in NewFileConflicts(conflicts)) yield return conflict;
                    tick = Task.Delay(500, timerCts.Token);
                }
                if (!next.IsCompleted) continue;
                if (!await next) break;
                yield return iterator.Current;
                next = iterator.MoveNextAsync().AsTask();
            }
        }
        finally { timerCts.Cancel(); }
    }

    /// <summary>
    /// Relaie les événements du fournisseur ; si le premier tarde plus que <see cref="SilenceWarningDelay"/>, ajoute
    /// une seule fois un avis (sinon le tour reste « En réflexion… » sans aucune indication). Seul le premier événement
    /// est surveillé : ensuite, un long silence est normal (compilation, outil lent).
    /// </summary>
    private async IAsyncEnumerable<AgentEvent> WarnIfSilentAsync(IAsyncEnumerable<AgentEvent> events,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        await using var enumerator = events.GetAsyncEnumerator(ct);
        var first = enumerator.MoveNextAsync().AsTask();
        if (SilenceWarningDelay > TimeSpan.Zero)
        {
            using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var delay = Task.Delay(SilenceWarningDelay, delayCts.Token);
            if (await Task.WhenAny(first, delay) == delay && !delay.IsCanceled)
                yield return new AgentNoticeEvent(TurnActivity.SilenceNotice(Provider.DisplayName, SilenceWarningDelay));
            delayCts.Cancel();
        }
        if (!await first)
            yield break;
        yield return enumerator.Current;
        while (await enumerator.MoveNextAsync())
            yield return enumerator.Current;
    }

    /// <summary>Relevé de chaque dossier (null pour un dossier illisible), dans l'ordre fourni.</summary>
    /// <summary>Durée maximale du relevé des fichiers avant le lancement de l'agent.</summary>
    public TimeSpan CaptureBudget { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Durée maximale du relevé final (après le tour), plus large : il conditionne la liste des modifications.</summary>
    public TimeSpan AfterCaptureBudget { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Relevé des dossiers du tour. Lève <see cref="OperationCanceledException"/> si <paramref name="ct"/> est annulé
    /// ou si <paramref name="budget"/> est dépassé.
    /// </summary>
    internal static async Task<ProjectSnapshot?[]> CaptureAsync(IReadOnlyList<string> folders, TimeSpan budget, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // CancelAfter(0) passe par un minuteur : le relevé d'un petit dossier pourrait finir avant l'annulation.
        if (budget == TimeSpan.Zero) limit.Cancel();
        else limit.CancelAfter(budget);
        var token = limit.Token;
        return await Task.Run(() => folders.Select(folder =>
        {
            try
            {
                return ProjectSnapshot.Capture(folder, captureContent: true, ct: token);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }).ToArray(), token).ConfigureAwait(true);
    }

    /// <summary>Interrompt le tour en cours (arrêt du processus de la CLI) et vide la file d'attente, qui ne sera pas envoyée.</summary>
    public void Cancel()
    {
        _turnCts?.Cancel();
        if (_queue.Count > 0)
        {
            _queue.Clear();
            QueueChanged?.Invoke();
        }
    }

    // ───────────── File d'attente ─────────────

    private readonly List<QueuedTurn> _queue = [];

    /// <summary>Messages écrits pendant un tour, envoyés à sa fin (dans l'ordre).</summary>
    public IReadOnlyList<QueuedTurn> Queue => _queue;

    public event Action? QueueChanged;

    public void Enqueue(QueuedTurn turn)
    {
        if (!turn.HasContent)
            return;
        _queue.Add(turn);
        QueueChanged?.Invoke();
    }

    /// <summary>Retire un message de la file (avant son envoi).</summary>
    public bool RemoveQueued(QueuedTurn turn)
    {
        if (!_queue.Remove(turn))
            return false;
        QueueChanged?.Invoke();
        return true;
    }

    /// <summary>Vide la file et rend les messages qu'elle contenait, dans l'ordre.</summary>
    public IReadOnlyList<QueuedTurn> TakeQueue()
    {
        var taken = _queue.ToList();
        if (taken.Count > 0)
        {
            _queue.Clear();
            QueueChanged?.Invoke();
        }
        return taken;
    }

    /// <summary>
    /// Vide la file et la réunit en un seul tour : messages joints dans l'ordre, réglages (modèle, autorisations…)
    /// du dernier message. Null si la file est vide.
    /// </summary>
    public QueuedTurn? TakeQueuedTurn() => QueuedTurn.Merge(TakeQueue());

    /// <summary>
    /// Envoie les messages en file tant qu'il y en a, un tour après l'autre (les messages ajoutés pendant un tour
    /// partent au tour suivant). Ne fait rien si un tour est déjà en cours : il videra la file à sa fin.
    /// <paramref name="beforeTurn"/> est appelé juste avant chaque tour avec le message envoyé.
    /// </summary>
    public async Task RunQueueAsync(Action<QueuedTurn>? beforeTurn = null)
    {
        while (!IsBusy && TakeQueuedTurn() is { } turn)
        {
            beforeTurn?.Invoke(turn);
            await RunTurnAsync(turn.Detection, turn.Prompt, turn.PermissionMode, turn.Model, turn.AllowedTools,
                turn.TaskListHint, turn.ProjectFolders, turn.Images, turn.Files);
        }
    }

    public void AddNotice(string message) => Add(new AgentNoticeEvent(message));

    public async Task RecordVerificationAsync(string turnId, Cubane.Core.Projects.VerificationResult result)
    {
        if (!Record.Events.OfType<UserPromptEvent>().Any(p => TurnVerification.Key(Record, p) == turnId))
            throw new ArgumentException("Tour de conversation introuvable.", nameof(turnId));
        Add(new TurnVerificationEvent(turnId, result));
        await SaveAsync();
    }

    /// <summary>Texte reçu par morceaux dont la version complète n'est pas encore arrivée.</summary>
    private readonly System.Text.StringBuilder _partialText = new();
    private readonly Dictionary<string, System.Text.StringBuilder> _subAgentText = new();
    public string? SubAgentPartialText(string id) => _subAgentText.GetValueOrDefault(id)?.ToString();

    private void FlushSubAgentText(string id)
    {
        if (_subAgentText.Remove(id, out var buffer) && buffer.Length > 0)
            Add(new SubAgentTextEvent(id, buffer.ToString()));
    }

    /// <summary>Texte de la réponse reçu par morceaux depuis le dernier texte complet (vide hors rédaction).</summary>
    public string PartialText => _partialText.ToString();

    /// <summary>
    /// Tour arrêté ou poursuivi sans le texte complet (interruption, erreur) : le texte déjà affiché est conservé
    /// dans l'historique plutôt que perdu.
    /// </summary>
    private void FlushPartialText()
    {
        if (_partialText.Length == 0)
            return;
        var text = _partialText.ToString();
        _partialText.Clear();
        if (!string.IsNullOrWhiteSpace(text))
            Add(new AssistantTextEvent(text));
    }

    private void Add(AgentEvent e)
    {
        Record.Events.Add(e);
        EventAdded?.Invoke(e);
    }

    public async Task SaveAsync()
    {
        if (_history is null)
            return;
        await _saveGate.WaitAsync();
        try
        {
            await _history.SaveAsync(Record);
            Saved?.Invoke();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Add(new AgentErrorEvent($"Historique non enregistré : {ex.Message}", "history"));
        }
        finally { _saveGate.Release(); }
    }

    private static string MakeTitle(string prompt)
    {
        var line = prompt.ReplaceLineEndings(" ").Trim();
        return line.Length <= 60 ? line : line[..57] + "…";
    }
}
