using System.Globalization;
using System.Text.Json;
using Cubane.Core.Agents;
using Cubane.Core.Files;

namespace Cubane.Core.Cloud;

/// <summary>Plafond fixé par l'administrateur (ADR 0036).</summary>
public sealed record CloudLimit(string Period, string Unit, long Max)
{
    public const string Day = "day", Month = "month", Messages = "messages", Tokens = "tokens";
    public bool IsValid => Period is Day or Month && Unit is Messages or Tokens && Max is > 0 and <= 1_000_000_000_000;
}

/// <summary>Consommation d'une journée. Le coût est indicatif : tous les agents ne le fournissent pas.</summary>
public sealed record CloudUsageDay(long Messages, long Tokens, double Cost)
{
    public static readonly CloudUsageDay Zero = new(0, 0, 0);
    public static CloudUsageDay operator +(CloudUsageDay a, CloudUsageDay b) => new(a.Messages + b.Messages, a.Tokens + b.Tokens, a.Cost + b.Cost);
    public CloudUsageDay Max(CloudUsageDay other) => new(Math.Max(Messages, other.Messages), Math.Max(Tokens, other.Tokens), Math.Max(Cost, other.Cost));
}

/// <summary>Envoyé au PC : la limite et la consommation des autres PC du même utilisateur, par jour.</summary>
public sealed record CloudQuota(CloudLimit? Limit, Dictionary<string, CloudUsageDay> Others);

/// <summary>Situation au regard de la limite pour la période en cours.</summary>
public sealed record CloudQuotaStatus(CloudLimit Limit, CloudUsageDay Usage)
{
    public long Used => Limit.Unit == CloudLimit.Messages ? Usage.Messages : Usage.Tokens;
    public double Fraction => (double)Used / Limit.Max;
    public bool IsReached => Used >= Limit.Max;
    public bool IsWarning => Fraction >= 0.8;
    public string Text => string.Create(CultureInfo.GetCultureInfo("fr-FR"),
        $"{Used:N0} / {Limit.Max:N0} {(Limit.Unit == CloudLimit.Messages ? "messages" : "jetons")} {(Limit.Period == CloudLimit.Day ? "aujourd'hui" : "ce mois-ci")}");
}

/// <summary>Règles communes au serveur et au PC. Les jours sont ceux du calendrier local, au format aaaa-MM-jj.</summary>
public static class CloudUsage
{
    /// <summary>Le mois en cours et le précédent.</summary>
    public const int RetentionDays = 62;

    public static string Key(DateTimeOffset local) => local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static bool IsKey(string text) => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    public static CloudUsageDay Sum(IEnumerable<KeyValuePair<string, CloudUsageDay>> days, string period, DateTimeOffset local)
    {
        var prefix = period == CloudLimit.Day ? Key(local) : Key(local)[..7];
        return days.Where(d => d.Key.StartsWith(prefix, StringComparison.Ordinal)).Aggregate(CloudUsageDay.Zero, (sum, d) => sum + d.Value);
    }

    public static void Prune(Dictionary<string, CloudUsageDay> days, DateTimeOffset local)
    {
        var oldest = Key(local.AddDays(-RetentionDays));
        foreach (var key in days.Keys.Where(k => string.CompareOrdinal(k, oldest) < 0).ToArray()) days.Remove(key);
    }
}

/// <summary>Contrôle appliqué avant chaque tour d'agent.</summary>
public interface ITurnQuota
{
    /// <returns>Motif du refus, ou null.</returns>
    string? Refusal();
    /// <summary>Compte un tour qui démarre.</summary>
    /// <returns>Avertissement à montrer une fois par période, ou null.</returns>
    string? Started();
    /// <summary>Compte les jetons d'un tour terminé.</summary>
    /// <returns>Avertissement à montrer une fois par période, ou null.</returns>
    string? Completed(TurnCompletedEvent turn);
}

/// <summary>
/// Côté PC : consommation depuis l'appairage et dernière limite connue, conservées dans le profil pour rester applicables
/// hors ligne. Sans appairage, rien n'est compté ni limité.
/// </summary>
public sealed class CloudQuotaBook : ITurnQuota
{
    private sealed record Book(string? Device, Dictionary<string, CloudUsageDay> Days, CloudQuota? Quota, string? Warned);

    private readonly Lock _gate = new();
    private readonly string _path;
    private readonly TimeProvider _clock;
    private Book _book;

    public CloudQuotaBook(string profile, TimeProvider? clock = null)
    {
        _path = Path.Combine(profile, "cloud-usage.json");
        _clock = clock ?? TimeProvider.System;
        _book = Read() ?? new(null, [], null, null);
    }

    private DateTimeOffset Now => _clock.GetLocalNow();

    /// <summary>Limite ou consommation modifiée. Peut venir d'un autre fil.</summary>
    public event Action? Changed;
    /// <summary>Consommation de ce PC modifiée, à transmettre au serveur.</summary>
    public event Action? Recorded;

    public CloudQuotaStatus? Status { get { lock (_gate) return StatusOf(_book); } }
    public Dictionary<string, CloudUsageDay> Days { get { lock (_gate) return new(_book.Days); } }

    private CloudQuotaStatus? StatusOf(Book book) => book is { Device: not null, Quota: { Limit: { IsValid: true } limit } quota }
        ? new(limit, CloudUsage.Sum(book.Days.Concat(quota.Others), limit.Period, Now)) : null;

    /// <summary>Rattache le relevé à un appairage. Un autre appareil, ou aucun, repart de zéro : le serveur garde l'ancien relevé.</summary>
    public void Attach(string? device)
    {
        lock (_gate)
        {
            if (_book.Device == device) return;
            _book = new(device, [], null, null);
            Write();
        }
        Changed?.Invoke();
    }

    public void SetQuota(CloudQuota quota)
    {
        lock (_gate)
        {
            if (_book.Device is null) return;
            Reload();
            _book = _book with { Quota = quota };
            Write();
        }
        Changed?.Invoke();
    }

    public string? Refusal() => Status is { IsReached: true } status
        ? $"Limite d'utilisation atteinte : {status.Text}. Elle est fixée par l'administrateur de votre serveur CubaneCloud." : null;

    public string? Started() => Record(new(1, 0, 0));

    public string? Completed(TurnCompletedEvent turn) => turn.Usage is null && turn.CostUsd is null ? null
        : Record(new(0, turn.Usage?.Total ?? 0, turn.CostUsd ?? 0));

    private string? Record(CloudUsageDay added)
    {
        string? warning = null;
        lock (_gate)
        {
            if (_book.Device is null) return null;
            Reload();
            var key = CloudUsage.Key(Now);
            _book.Days[key] = _book.Days.GetValueOrDefault(key, CloudUsageDay.Zero) + added;
            CloudUsage.Prune(_book.Days, Now);
            if (StatusOf(_book) is { IsWarning: true } status)
            {
                var period = $"{status.Limit.Period}/{status.Limit.Unit}/{status.Limit.Max}/{(status.Limit.Period == CloudLimit.Day ? key : key[..7])}";
                if (_book.Warned != period)
                {
                    _book = _book with { Warned = period };
                    warning = $"Vous approchez de votre limite d'utilisation : {status.Text}.";
                }
            }
            Write();
        }
        Changed?.Invoke();
        Recorded?.Invoke();
        return warning;
    }

    /// <summary>Une autre fenêtre de Cubane a pu compter des tours sur le même profil.</summary>
    private void Reload()
    {
        if (Read() is { } saved && saved.Device == _book.Device) _book = saved;
    }

    private Book? Read()
    {
        try { return JsonSerializer.Deserialize<Book>(File.ReadAllBytes(_path)) is { Days: not null } book && book.Quota is null or { Others: not null } ? book : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private void Write()
    {
        try { AtomicFile.WriteAllBytesAsync(_path, JsonSerializer.SerializeToUtf8Bytes(_book)).GetAwaiter().GetResult(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Le relevé reste en mémoire : un disque plein ne doit pas empêcher de travailler.
            System.Diagnostics.Trace.WriteLine($"Consommation non enregistrée : {ex.Message}");
        }
    }
}

/// <summary>Côté serveur : consommation par utilisateur et par appareil. Celle d'un appareil révoqué continue de compter.</summary>
public sealed class CloudUsageStore
{
    private readonly Lock _gate = new();
    private readonly string _path;
    private readonly TimeProvider _clock;
    private readonly Dictionary<string, Dictionary<string, Dictionary<string, CloudUsageDay>>> _users;

    public CloudUsageStore(string directory, TimeProvider? clock = null)
    {
        _path = Path.Combine(directory, "usage.json");
        _clock = clock ?? TimeProvider.System;
        try { _users = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Dictionary<string, CloudUsageDay>>>>(File.ReadAllBytes(_path)) ?? []; }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { _users = []; }
        catch (JsonException ex) { throw new InvalidDataException($"{_path} est illisible.", ex); }
    }

    /// <summary>
    /// Reprend le relevé d'un PC. Le relevé est complet, donc le recevoir deux fois ne change rien, et une valeur ne baisse
    /// jamais : effacer le fichier du PC ne remet pas le compteur à zéro.
    /// </summary>
    public void Merge(string userId, string deviceId, Dictionary<string, CloudUsageDay> days)
    {
        lock (_gate)
        {
            var now = _clock.GetLocalNow();
            var oldest = CloudUsage.Key(now.AddDays(-CloudUsage.RetentionDays));
            var newest = CloudUsage.Key(now.AddDays(1)); // PC situé dans un fuseau en avance
            if (!_users.TryGetValue(userId, out var devices)) _users[userId] = devices = [];
            if (!devices.TryGetValue(deviceId, out var known)) devices[deviceId] = known = [];
            foreach (var (key, day) in days)
                if (day is { Messages: >= 0, Tokens: >= 0, Cost: >= 0 } && CloudUsage.IsKey(key) &&
                    string.CompareOrdinal(key, oldest) >= 0 && string.CompareOrdinal(key, newest) <= 0)
                    known[key] = known.GetValueOrDefault(key, CloudUsageDay.Zero).Max(day);
            foreach (var (id, device) in devices.ToArray())
            {
                CloudUsage.Prune(device, now);
                if (device.Count == 0) devices.Remove(id);
            }
            Write();
        }
    }

    /// <summary>Par jour, tous appareils réunis sauf celui indiqué.</summary>
    public Dictionary<string, CloudUsageDay> DaysOf(string userId, string? exceptDevice = null)
    {
        var total = new Dictionary<string, CloudUsageDay>();
        lock (_gate)
            foreach (var (_, days) in _users.GetValueOrDefault(userId, []).Where(d => d.Key != exceptDevice))
                foreach (var (key, day) in days) total[key] = total.GetValueOrDefault(key, CloudUsageDay.Zero) + day;
        return total;
    }

    public CloudUsageDay Of(string userId, string period) => CloudUsage.Sum(DaysOf(userId), period, _clock.GetLocalNow());

    public void Delete(string userId)
    {
        lock (_gate)
            if (_users.Remove(userId)) Write();
    }

    private void Write() => AtomicFile.WriteAllBytesAsync(_path, JsonSerializer.SerializeToUtf8Bytes(_users)).GetAwaiter().GetResult();
}
