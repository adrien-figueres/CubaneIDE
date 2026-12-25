using Cubane.Core.Cloud;
using Cubane.Core.Updates;
using Cubane.Core.Versioning;

namespace Cubane.Cloud;

/// <summary>
/// Cherche une nouvelle version au démarrage puis toutes les six heures, pour en informer l'administrateur. Le serveur n'installe
/// rien lui-même : son compte n'a pas le droit de modifier ses fichiers (voir <see cref="CloudUpdater"/>).
/// </summary>
internal sealed class UpdateNotice(CloudServerConfig settings, string? data, ILogger<UpdateNotice> log) : BackgroundService
{
    private volatile Release? _latest;

    public bool IsAvailable => _latest is not null;

    public object? Describe()
    {
        if (_latest is not { } latest) return null;
        var version = latest.Version.ToString();
        var report = data is null ? null : CloudUpdateReport.Read(Path.Combine(data, CloudUpdateReport.FileName));
        return new
        {
            Version = version, Page = latest.Page.AbsoluteUri, Automatic = settings.AutoUpdate,
            Error = report?.Version == version ? report.Error : null,
            // Après une installation ratée, le passage de nuit n'insiste pas.
            Blocked = report is { Installing: true, Error: not null } && report.Version == version
        };
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var feed = new ReleaseFeed();
        using var timer = new PeriodicTimer(TimeSpan.FromHours(6));
        do
        {
            try { _latest = await feed.FindUpdateAsync(ReleaseVersion.Current, stoppingToken); }
            // Un serveur sans accès à Internet est un cas normal.
            catch (UpdateException ex) { log.LogInformation("Nouvelle version non vérifiée : {Message}", ex.Message); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
