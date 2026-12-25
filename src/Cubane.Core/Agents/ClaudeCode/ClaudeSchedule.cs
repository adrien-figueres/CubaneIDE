using Cubane.Core.Agents.Configuration;

namespace Cubane.Core.Agents.ClaudeCode;

public enum ClaudeFrequency { Once, Daily, Weekdays, Weekly }

public sealed record ClaudeSchedule(Guid Id, string Name, string Folder, string Prompt, string? Model,
    DateOnly Start, TimeOnly Time, ClaudeFrequency Frequency, string Zone, bool Enabled)
{
    public void Validate()
    {
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(Name) || Name.Length > 120)
            throw new InvalidOperationException("Indiquez un nom de 1 à 120 caractères.");
        if (string.IsNullOrWhiteSpace(Prompt) || Prompt.Length > 16000)
            throw new InvalidOperationException("Saisissez une consigne de 1 à 16 000 caractères.");
        if (!Path.IsPathFullyQualified(Folder)) throw new InvalidOperationException("Choisissez un dossier de projet.");
        if (AgentModelCatalog.Validate(Model) is { } error) throw new InvalidOperationException(error);
        if (!Enum.IsDefined(Frequency) || string.IsNullOrWhiteSpace(Zone) || Start.Year is < 1900 or > 9998)
            throw new InvalidOperationException("Vérifiez la date, la fréquence et le fuseau.");
    }

    // Conserver l'heure civile du projet, même après un changement de fuseau de la machine.
    public DateTimeOffset? Next(DateTimeOffset after)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(Zone);
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(after, zone).DateTime);
        if (date < Start) date = Start;
        for (var i = 0; i <= 8; i++, date = date.AddDays(1))
        {
            if (Frequency == ClaudeFrequency.Once && date != Start) return null;
            if (Frequency == ClaudeFrequency.Weekly && date.DayOfWeek != Start.DayOfWeek) continue;
            if (Frequency == ClaudeFrequency.Weekdays && date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;
            var local = date.ToDateTime(Time);
            while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
            var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
            var due = new DateTimeOffset(local, offset);
            if (due > after) return due;
        }
        return null;
    }
}

public static class ClaudeScheduledTurn
{
    public static async Task<string> RunAsync(IAgentProvider provider, ClaudeSchedule task,
        Func<string, bool> trusted, CancellationToken ct, Cloud.ITurnQuota? quota = null)
    {
        task.Validate();
        void CheckFolder()
        {
            if (!trusted(task.Folder))
                throw new InvalidOperationException("Dossier non autorisé. Autorisez ce dossier dans une conversation Cubane.");
            if (!Directory.Exists(task.Folder)) throw new DirectoryNotFoundException("Dossier du projet introuvable.");
            AgentConfigurationEditor.EnsureNoLinks(task.Folder, allowDirectory: true);
        }
        CheckFolder();
        var detection = await provider.DetectAsync(ct);
        if (!detection.IsUsable) throw new InvalidOperationException(detection.Error ?? "Claude Code introuvable.");
        if (detection.Auth != AuthState.LoggedIn)
            throw new InvalidOperationException("Connexion à Claude Code non confirmée. Vérifiez le compte dans les paramètres des agents.");
        if (!detection.PermissionModes.Any(mode => mode.Id == "plan"))
            throw new InvalidOperationException("Mode Plan indisponible sur cette version de Claude Code.");
        CheckFolder();
        ct.ThrowIfCancellationRequested();
        var request = new AgentTurnRequest
        {
            WorkingDirectory = task.Folder, Prompt = task.Prompt, Model = task.Model, PermissionMode = "plan", TaskListHint = false
        };
        if (quota?.Refusal() is { } refusal) throw new InvalidOperationException(refusal);
        quota?.Started();
        TurnCompletedEvent? result = null;
        string? lastText = null;
        string? failure = null;
        await foreach (var e in provider.RunTurnAsync(detection, request, ct))
        {
            switch (e)
            {
                case AssistantTextEvent text: lastText = text.Text; break;
                case AgentErrorEvent error: failure = error.Message; break;
                case TurnCompletedEvent completed: result = completed; quota?.Completed(completed); break;
            }
        }
        ct.ThrowIfCancellationRequested();
        if (failure != null) throw new InvalidOperationException(failure);
        if (result == null) throw new InvalidOperationException("Claude Code n’a pas confirmé la fin du tour.");
        var answer = string.IsNullOrWhiteSpace(result.ResultText) ? lastText : result.ResultText;
        if (result.Denials.Count > 0)
            throw new InvalidOperationException($"Actions refusées · {string.Join(", ", result.Denials.Select(d => d.ToolName))}\n{answer}");
        if (result.IsError) throw new InvalidOperationException(answer ?? result.Reason ?? "Échec de Claude Code.");
        return answer ?? "Tour terminé sans réponse textuelle.";
    }
}
