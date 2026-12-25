using Avalonia.Controls;
using Avalonia.Input;
using Cubane.App.Services;
using Cubane.Core.Cloud;

namespace Cubane.App.Views;

/// <summary>Connexion de ce PC à un serveur CubaneCloud, puis réglages de cette connexion (ADR 0036).</summary>
public sealed class CloudWindow : ClaudeWindow
{
    private const string CopyHint = "Désactivé, rien n'est conservé sur le serveur : vos conversations n'y sont visibles que lorsque Cubane est ouvert ici. " +
                                    "Activé, elles restent consultables PC éteint, et l'administrateur du serveur peut techniquement les lire.";
    private readonly CloudService _cloud;
    private readonly ScrollViewer _page = new();
    private bool _busy;

    /// <summary>Premier lancement : l'utilisateur a choisi de travailler sans serveur.</summary>
    public bool Skipped { get; private set; }

    public CloudWindow(CloudService cloud, bool firstRun) : base("CubaneCloud")
    {
        _cloud = cloud;
        Width = 580; Height = 640; MinWidth = 420; MinHeight = 420;
        Add(Body, _page, 1);
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !_busy) Close(); };
        _cloud.Changed += Refresh;
        Closed += (_, _) => _cloud.Changed -= Refresh;
        Show(firstRun);
    }

    private void Refresh()
    {
        if (_busy) return;
        Show(false);
    }

    private void Show(bool firstRun)
    {
        Header.Children.Clear();
        var connected = _cloud.Account is not null && !_cloud.IsRejected;
        Header.Children.Add(Heading(connected ? "Ce PC est relié à un serveur" : "Se connecter à un serveur CubaneCloud"));
        if (connected) ShowAccount(_cloud.Account!);
        // Un formulaire en cours de saisie n'est pas effacé par un changement d'état.
        else if (_page.Tag as string != "form") ShowForm(firstRun);
    }

    private void ShowAccount(CloudAccount account)
    {
        _page.Tag = "account";
        var copy = Copy(account.CopyConversations);
        copy.IsCheckedChanged += async (_, _) => await RunAsync(async () =>
        {
            await _cloud.SetCopyAsync(copy.IsChecked == true);
            return copy.IsChecked == true ? "Copie activée." : "Copie désactivée. Le serveur efface les copies existantes dès la connexion.";
        });
        _page.Content = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new SelectableTextBlock { Text = $"Serveur : {account.Server}\nCompte : {account.User}\nÉtat : {_cloud.StateText}" },
                Heading("Agents", 14),
                Hint("Les agents travaillent sur ce PC, avec vos comptes et vos autorisations de dossiers. Votre compte permet de leur envoyer des messages depuis un navigateur."),
                Heading("Utilisation", 14),
                Hint(_cloud.Quota is { } quota
                    ? $"{quota.Text}. Limite fixée par l'administrateur, commune à tous vos PC. Au-delà, les nouveaux messages sont bloqués ; un tour en cours se termine."
                    : "Aucune limite. L'administrateur du serveur voit le nombre de messages et de jetons utilisés depuis ce PC, pas leur contenu."),
                Heading("Conversations", 14), copy, Hint(CopyHint),
                Actions(ActionButton("Déconnecter ce PC…", async () =>
                {
                    if (!await Dialogs.ConfirmAsync(Title!, "Ce PC disparaîtra du serveur, avec ses copies. Vos conversations restent ici.", "Déconnecter", destructive: true)) return;
                    await RunAsync(async () => await _cloud.ForgetAsync() ? "PC déconnecté."
                        : "PC déconnecté, mais le serveur n'a pas répondu : révoquez aussi cet appareil depuis la page web.");
                }))
            }
        };
    }

    private void ShowForm(bool firstRun)
    {
        _page.Tag = "form";
        var previous = _cloud.Account;
        var server = Named(new TextBox { Text = previous?.Server, PlaceholderText = "cubane.exemple.fr ou 192.168.1.20:8765" }, "Adresse du serveur");
        var user = Named(new TextBox { Text = previous?.User }, "Nom d'utilisateur");
        var password = Named(new TextBox { PasswordChar = '●' }, "Mot de passe");
        var device = Named(new TextBox { Text = Environment.MachineName, MaxLength = 60 }, "Nom de ce PC");
        var copy = Copy(previous?.CopyConversations == true);
        var connect = ActionButton("Se connecter", () => RunAsync(async () =>
        {
            async Task PairAsync(string? fingerprint) =>
                await _cloud.PairAsync(server.Text ?? "", user.Text ?? "", password.Text ?? "", device.Text ?? "", copy.IsChecked == true, fingerprint);
            try { await PairAsync(null); }
            catch (CloudUntrustedCertificateException ex)
            {
                var fingerprint = string.Join(':', ex.Fingerprint.Chunk(2).Select(pair => new string(pair)));
                if (!await Dialogs.ConfirmAsync("Certificat non reconnu",
                        "Ce serveur utilise un certificat créé sur place. Comparez cette empreinte avec celle affichée à la fin de son installation :\n\n" +
                        fingerprint + "\n\nSi elle diffère, annulez : quelqu'un intercepte peut-être la connexion.", "L'empreinte est identique", destructive: true))
                    return "Connexion annulée. Votre mot de passe n'a pas été envoyé.";
                await PairAsync(ex.Fingerprint);
            }
            password.Text = "";
            return "Ce PC est appairé.";
        }), primary: true);
        connect.IsDefault = true;
        var later = ActionButton(firstRun ? "Continuer sans serveur" : "Fermer", () => { Skipped = firstRun; Close(); return Task.CompletedTask; });
        static StackPanel Field(string label, Control input) => new() { Spacing = 4, Children = { new TextBlock { Text = label }, input } };
        _page.Content = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Hint(_cloud.IsRejected ? "Le serveur a retiré l'accès de ce PC, ou suspendu votre compte. Reconnectez-vous."
                    : "Pilotez vos agents à distance depuis un navigateur, ou rejoignez le serveur de votre équipe ou de votre espace de coworking. " +
                      "L'administrateur du serveur crée votre compte." +
                      (firstRun ? "\n\nLe serveur est facultatif : Cubane fonctionne entièrement sans lui, même hors ligne. " +
                                  "Vous pourrez vous connecter plus tard depuis Agents > Réglages." : "")),
                Field("Adresse du serveur", server), Field("Nom d'utilisateur", user), Field("Mot de passe", password), Field("Nom de ce PC", device),
                copy, Hint(CopyHint), Actions(connect, later)
            }
        };
    }

    private static CheckBox Copy(bool value) => new() { Content = "Copier les conversations de ce PC sur le serveur", IsChecked = value };

    private async Task RunAsync(Func<Task<string>> work)
    {
        if (_busy) return;
        _busy = true;
        _page.IsEnabled = false;
        Status.Text = "Un instant…";
        try { Status.Text = await work(); }
        catch (CloudException ex) { Status.Text = ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status.Text = "Réglage non enregistré : " + ex.Message; }
        finally
        {
            _busy = false;
            _page.IsEnabled = true;
            Refresh();
        }
    }
}
