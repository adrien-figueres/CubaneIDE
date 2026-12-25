using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cubane.Core.Cloud;

namespace Cubane.Cloud.Setup;

public sealed partial class StepItem(int number, string title, string subtitle, bool isLast) : ObservableObject
{
    public string Number { get; } = number.ToString(CultureInfo.InvariantCulture);
    public string Title { get; } = title;
    public string Subtitle { get; } = subtitle;
    public bool HasNext { get; } = !isLast;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Description))] private bool _isDone;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Description))] private bool _isCurrent;
    /// <summary>Lu par les lecteurs d'écran : la couleur seule ne suffit pas.</summary>
    public string Description => $"Étape {Number}, {Title}, {(IsDone ? "terminée" : IsCurrent ? "en cours" : "à venir")}";
}

public sealed partial class SetupViewModel : ObservableObject
{
    private const int Welcome = 0, Mode = 1, Access = 2, Port = 3, Security = 4, Admin = 5, Install = 6, Done = 7;
    private readonly CloudInstaller _installer;
    private readonly CloudInstallation? _current;
    private readonly CloudSetupPlan _plan;
    private CancellationTokenSource? _cancel;

    public SetupViewModel(CloudInstaller installer, bool uninstall = false)
    {
        _installer = installer;
        string? unreadable = null;
        try { _current = installer.Current(); }
        catch (Exception ex) when (ex is CloudSetupException or IOException or UnauthorizedAccessException) { unreadable = ex.Message; }
        _plan = _current?.ToPlan() ?? new CloudSetupPlan();

        (string Title, string Subtitle)[] steps =
        [
            ("Bienvenue", "Avant de commencer"), ("Mode", "Service ou Docker"),
            ("Accès", "Ce PC ou le réseau"), ("Réseau", "Le port du serveur"), ("Sécurité", "Certificat et chiffrement"),
            ("Administrateur", "Le premier compte"), ("Installation", "Vérifier et installer"), ("Terminé", "Ouvrir CubaneCloud")
        ];
        Steps = [.. steps.Select((s, i) => new StepItem(i + 1, s.Title, s.Subtitle, i == steps.Length - 1))];
        _useDocker = _plan.Kind == CloudHostKind.Docker;
        _network = _current is null || _plan.Network;
        _domain = _plan.Domain ?? "";
        _portText = _plan.Port.ToString(CultureInfo.InvariantCulture);
        _keepCertificate = CanKeepCertificate;
        _adminUser = _plan.AdminUser;
        _autoUpdate = _plan.AutoUpdate;
        _isUninstalling = uninstall && _current is not null;
        _error = unreadable;
        Show(Welcome);
    }

    public ObservableCollection<StepItem> Steps { get; }
    public ObservableCollection<string> Progress { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWelcome), nameof(IsMode), nameof(IsAccess), nameof(IsPort), nameof(IsSecurity),
        nameof(IsAdmin), nameof(IsInstall), nameof(IsDone), nameof(CanGoBack), nameof(ContinueText), nameof(Title))]
    private int _step;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasError))] private string? _error;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoBack), nameof(CanClose))]
    [NotifyCanExecuteChangedFor(nameof(ContinueCommand), nameof(UninstallCommand))]
    private bool _isBusy;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWelcome), nameof(CanGoBack), nameof(ShowContinue), nameof(Title), nameof(ShowUninstallChoice))]
    private bool _isUninstalling;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowContinue), nameof(ShowUninstallChoice), nameof(Title), nameof(CanGoBack))]
    private bool _isUninstalled;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanAutoUpdate))] private bool _useDocker;
    [ObservableProperty] private bool _autoUpdate;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLocal))] private bool _network;
    [ObservableProperty] private string _domain;
    [ObservableProperty] private string _portText;
    [ObservableProperty] private bool _keepCertificate;
    [ObservableProperty] private bool _ownCertificate;
    [ObservableProperty] private string _certificatePath = "";
    [ObservableProperty] private string _certificateKeyPath = "";
    [ObservableProperty] private string _certificatePassword = "";
    [ObservableProperty] private string _adminUser;
    [ObservableProperty] private string _adminPassword = "";
    [ObservableProperty] private string _adminPasswordAgain = "";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _logLine = "";
    [ObservableProperty] private bool _deleteData;
    [ObservableProperty] private IReadOnlyList<string> _urls = [];
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasFingerprint))] private string? _fingerprint;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasWarning))] private string? _warning;

    public bool IsWelcome => Step == Welcome && !IsUninstalling;
    public bool IsMode => Step == Mode;
    public bool IsAccess => Step == Access;
    public bool IsPort => Step == Port;
    public bool IsSecurity => Step == Security;
    public bool IsAdmin => Step == Admin;
    public bool IsInstall => Step == Install;
    public bool IsDone => Step == Done;
    public bool IsLocal => !Network;
    /// <summary>Une tâche de Windows ne peut pas joindre Docker Desktop.</summary>
    public bool CanAutoUpdate => _installer.CanAutoUpdate(UseDocker ? CloudHostKind.Docker : CloudHostKind.WindowsService);
    public bool HasError => !string.IsNullOrEmpty(Error);
    public bool HasFingerprint => Fingerprint is not null;
    public bool HasWarning => Warning is not null;
    public bool IsUpdate => _current is not null;
    public bool IsNew => _current is null;
    /// <summary>Le mode ne change pas pendant une mise à jour.</summary>
    public bool CanChooseMode => _current is null;
    public bool CanKeepCertificate => _current is { Network: true };
    public bool CanClose => !IsBusy;
    public bool CanGoBack => !IsBusy && !IsUninstalled && (IsUninstalling || Step is > Welcome and < Done);
    public bool ShowContinue => !IsUninstalling && !IsUninstalled;
    public bool ShowUninstallChoice => IsUninstalling && !IsUninstalled;
    public string InstalledText => _current is null ? "" : $"CubaneCloud {_current.Version} est installé sur ce PC. Cet assistant installe la version {CloudInstaller.Version} et permet de changer les réglages.";
    public string PasswordHint => _current is null ? $"{CloudPassword.MinimumLength} caractères au moins." : "Laissez vide pour conserver le mot de passe actuel.";
    public string KeptData => $"Sinon, ils restent dans {_installer.DataDirectory} pour une prochaine installation.";
    public string ContinueText => Step switch { Install => IsUpdate ? "Mettre à jour" : "Installer", Done => "Terminer", _ => "Continuer" };
    public string Title => IsUninstalled ? "C'est désinstallé" : IsUninstalling ? "Désinstaller CubaneCloud" : Step switch
    {
        Welcome => IsUpdate ? "Mettre à jour CubaneCloud" : "Le serveur de Cubane",
        Mode => "Le mode d'installation", Access => "L'accès", Port => "Le réseau", Security => "La sécurité",
        Admin => "Le compte administrateur", Install => IsUpdate ? "Prêt à mettre à jour" : "Prêt à installer", _ => "C'est prêt"
    };

    /// <summary>Demande de fermeture, traitée par la fenêtre.</summary>
    public event Action? CloseRequested;

    partial void OnPortTextChanged(string value) => Error = Apply(Port);

    private void Show(int step)
    {
        Step = step;
        for (var i = 0; i < Steps.Count; i++)
        {
            Steps[i].IsDone = i < step || step == Done;
            Steps[i].IsCurrent = i == step && step != Done;
        }
        if (step == Install) Summary = Describe();
        // Un port occupé se voit dès l'arrivée sur l'étape.
        if (step == Port) Error = Apply(Port);
    }

    /// <summary>Reporte la saisie de l'étape dans le plan et rend l'erreur éventuelle.</summary>
    private string? Apply(int step)
    {
        switch (step)
        {
            case Mode:
                _plan.Kind = UseDocker ? CloudHostKind.Docker : _current?.Kind ?? new CloudSetupPlan().Kind;
                return null;
            case Access:
                (_plan.Network, _plan.Domain) = (Network, Domain);
                return _plan.CheckAccess();
            case Port:
                _plan.Port = int.TryParse(PortText, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ? port : 0;
                return _plan.CheckPort(_current?.Port);
            case Security:
                _plan.Certificate = OwnCertificate ? CloudCertificateSource.Provided
                    : KeepCertificate && CanKeepCertificate ? CloudCertificateSource.Keep : CloudCertificateSource.Generated;
                (_plan.CertificatePath, _plan.CertificateKeyPath, _plan.CertificatePassword) = (CertificatePath, CertificateKeyPath, CertificatePassword);
                return _plan.CheckCertificate();
            case Admin:
                (_plan.AdminUser, _plan.AdminPassword) = (AdminUser ?? "", AdminPassword ?? "");
                return _plan.CheckAdmin(_current is not null)
                       ?? (_plan.AdminPassword != (AdminPasswordAgain ?? "") ? "Les deux mots de passe sont différents." : null);
            default: return null;
        }
    }

    private string Describe() => string.Join(Environment.NewLine,
    [
        "Mode : " + (UseDocker ? "conteneur Docker" : "service Windows, démarré avec le PC"),
        "Accès : " + (Network ? "autres appareils, en HTTPS" : "ce PC seulement"),
        "Port : " + _plan.Port,
        "Administrateur : " + _plan.AdminUser
    ]);

    [RelayCommand]
    private void Back()
    {
        Error = null;
        if (IsUninstalling) IsUninstalling = false;
        else Show(Step - 1);
    }

    private bool IsIdle => !IsBusy;

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task ContinueAsync()
    {
        if (Step == Done) { CloseRequested?.Invoke(); return; }
        Error = Apply(Step);
        if (HasError) return;
        if (Step != Install) { Show(Step + 1); return; }
        _plan.AutoUpdate = AutoUpdate;

        await RunAsync(async token =>
        {
            var result = await _installer.InstallAsync(_plan, Report(), line => Post(() => LogLine = line), token);
            if (OperatingSystem.IsWindows())
                try { await Task.Run(WindowsRegistration.Add); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    result = result with { Warning = result.Warning ?? "CubaneCloud n'a pas pu être ajouté aux Applications installées. Gardez cet installeur pour le désinstaller." };
                }
            (Urls, Fingerprint, Warning) = (result.Urls, result.Fingerprint, result.Warning);
            (AdminPassword, AdminPasswordAgain, CertificatePassword) = ("", "", "");
            Show(Done);
        });
    }

    [RelayCommand] private void AskUninstall() { Error = null; IsUninstalling = true; }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task UninstallAsync() => RunAsync(async token =>
    {
        await _installer.UninstallAsync(DeleteData, Report(), token);
        if (OperatingSystem.IsWindows()) await Task.Run(WindowsRegistration.Remove);
        IsUninstalled = true;
    });

    private async Task RunAsync(Func<CancellationToken, Task> work)
    {
        Error = null;
        Progress.Clear();
        LogLine = "";
        IsBusy = true;
        _cancel = new CancellationTokenSource();
        try { await work(_cancel.Token); }
        catch (OperationCanceledException) { Error = "Annulé. L'état précédent est rétabli."; }
        catch (Exception ex) { Error = ex.Message; }
        finally { _cancel.Dispose(); _cancel = null; IsBusy = false; LogLine = ""; }
    }

    private Progress<string> Report() => new(Progress.Add);
    private static void Post(Action action) => Avalonia.Threading.Dispatcher.UIThread.Post(action);

    [RelayCommand] private void Cancel() => _cancel?.Cancel();
}
