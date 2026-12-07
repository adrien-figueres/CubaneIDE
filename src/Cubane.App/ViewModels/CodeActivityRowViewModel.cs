using Cubane.Core.Agents;

namespace Cubane.App.ViewModels;

public sealed class CodeActivityRowViewModel
{
    public CodeActivityRowViewModel(CodeActivityRow row, string? root, IReadOnlyList<string> folders)
    {
        var target = row.Action.Path;
        try
        {
            if (target is not null && root is not null && !target.Contains(SecretRedactor.Mask))
            {
                var full = Path.GetFullPath(target, root);
                if (folders.Any(folder => full.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar,
                        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)))
                    FullPath = full;
                if (FullPath is not null && !Path.GetRelativePath(root, full).StartsWith("..", StringComparison.Ordinal)) target = Path.GetRelativePath(root, full);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { }
        Line = row.Action.Line;
        var operation = row.Action.Operation switch
        {
            CodeActionKind.Read => "Lecture", CodeActionKind.Create => "Création", CodeActionKind.Delete => "Suppression",
            CodeActionKind.Command => "Commande", CodeActionKind.Search => "Recherche", CodeActionKind.Change => "Changement", _ => "Écriture",
        };
        Title = SecretRedactor.Redact($"{operation} · {target ?? row.Action.Summary}");
        if (row.Source == "Concurrence") Title = SecretRedactor.Redact("Ciblage concurrent · " + target);
        else if (row.Source != "CLI" && row.Action.Operation == CodeActionKind.Write) Title = SecretRedactor.Redact("Modification · " + target);
        var state = row.State switch
        {
            CodeActionState.Running => "En cours selon la CLI", CodeActionState.Completed => "Terminée selon la CLI",
            CodeActionState.Failed => "Échec ou refus selon la CLI", CodeActionState.Observed => "Constaté par Cubane", _ => "Fin non confirmée",
        };
        Detail = SecretRedactor.Redact($"{row.Time.ToLocalTime():HH:mm:ss} · {row.Source} · {state}" +
            (row.ParentId is null ? "" : " · Sous-agent") + (row.Warning is null ? "" : " · " + row.Warning));
        CanOpen = FullPath is not null && row.Action.Operation != CodeActionKind.Delete;
        IsWarning = row.Source == "Concurrence" || row.State == CodeActionState.Failed;
        if (row.Source == "Concurrence") Detail = SecretRedactor.Redact($"{row.Time.ToLocalTime():HH:mm:ss} · Alerte de concurrence · {row.Warning}");
    }
    public string Title { get; }
    public string Detail { get; }
    public string? FullPath { get; }
    public int Line { get; }
    public bool CanOpen { get; }
    public bool IsWarning { get; }
}
