using Avalonia.Threading;
using Cubane.Core.Cloud;

namespace Cubane.App.Services;

/// <summary>Appairage de ce PC avec CubaneCloud et suivi de sa connexion. À utiliser depuis le fil d'interface.</summary>
public sealed class CloudService(string profile, CloudQuotaBook? quota = null) : IAsyncDisposable
{
    private readonly CloudAccountStore _store = new(profile);
    private readonly CloudQuotaBook _quota = quota ?? new(profile);
    private CloudLink? _link;
    private bool _listening;

    public CloudAccount? Account { get; private set; }
    public event Action? Changed;

    public string StateText => _link?.State switch
    {
        CloudLinkState.Connected => "connecté",
        CloudLinkState.Connecting => "connexion…",
        CloudLinkState.OtherWindow => "géré par une autre fenêtre de Cubane",
        CloudLinkState.Rejected => "accès retiré, reconnectez-vous",
        _ => "serveur injoignable, nouvel essai en cours"
    };

    public CloudQuotaStatus? Quota => _quota.Status;
    public bool IsRejected => _link?.State == CloudLinkState.Rejected;

    public async Task StartAsync()
    {
        Account = await Task.Run(_store.Load);
        await RestartAsync();
    }

    /// <exception cref="CloudUntrustedCertificateException">Empreinte à faire vérifier, puis à repasser.</exception>
    public async Task PairAsync(string server, string user, string password, string device, bool copy, string? fingerprint)
    {
        var account = await CloudClient.PairAsync(server, user, password, device, fingerprint) with { CopyConversations = copy };
        await UseAsync(account);
    }

    public Task SetCopyAsync(bool copy) => Account is { } account ? UseAsync(account with { CopyConversations = copy }) : Task.CompletedTask;

    private async Task UseAsync(CloudAccount account)
    {
        await _store.SaveAsync(account);
        Account = account;
        await RestartAsync();
    }

    /// <returns>Faux si le serveur n'a pas pu être prévenu : l'appareil y figure encore.</returns>
    public async Task<bool> ForgetAsync()
    {
        if (Account is not { } account) return true;
        var told = await CloudClient.UnpairAsync(account);
        _store.Delete();
        Account = null;
        await RestartAsync();
        return told;
    }

    private async Task RestartAsync()
    {
        if (!_listening)
        {
            _listening = true;
            _quota.Changed += OnQuotaChanged;
        }
        _quota.Attach(Account?.Device);
        if (_link is { } old)
        {
            _link = null;
            await old.DisposeAsync();
        }
        if (Account is { } account)
        {
            var link = new CloudLink(profile, account, _quota);
            link.StateChanged += _ => Dispatcher.UIThread.Post(() => { if (_link == link) Changed?.Invoke(); });
            _link = link;
            link.Start();
        }
        Changed?.Invoke();
    }

    private void OnQuotaChanged() => Dispatcher.UIThread.Post(() => Changed?.Invoke());

    public async ValueTask DisposeAsync()
    {
        _quota.Changed -= OnQuotaChanged;
        _listening = false;
        if (_link is { } link) await link.DisposeAsync();
        _link = null;
    }
}
