using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Threading;
using Cubane.App;
using Cubane.App.Services;
using Cubane.App.ViewModels;
using Cubane.App.Views;
using Cubane.Core.Agents;
using Cubane.Core.Cloud;
using Cubane.Core.Settings;

// Essai de bout en bout : vrai IDE, vrai serveur CubaneCloud, faux agent et profil temporaire.
// Usage : RemoteSmoke <Cubane.Remote.dll> [port] [serve|reel]. « reel » envoie deux courts messages au vrai Claude Code (compte de l'utilisateur).
// Avec « serve », reste ouvert jusqu'à la création du fichier « stop » du profil.
internal static class Program
{
    private const string Answer = """
        Le projet existe, mais il n'est **pas encore dans le jeu**.

        ## Où en est la création

        - Le projet `tb_vallespir` est dans `C:\Exemple\projects\`
        - L'import a réussi :
          - 2 474 rues, *9 épingles*
          - relief ~~ancien~~ LiDAR
        - [x] Sauvegardé

        ```text
        zone 449 km of roads, 149 areas — estimated: worker heap 10.7 GB, process 19.8 GB, une ligne volontairement longue
        <script>document.title = 'injection'</script>
        ```

        1. Réduire la zone.
        2. Voir la [documentation](https://example.com/), pas [ceci](javascript:alert(1)).

        > Gardez une copie avant de relancer.

        | Fichier | Taille |
        |---|---|
        | `.dem` | 152 Mo |
        | `.sat` | 44 Mo |

        ---

        <img src=x onerror="document.title='injection'">
        """;

    private sealed class FakeProvider : IAgentProvider
    {
        public List<string> Prompts { get; } = [];
        public TimeSpan Delay { get; set; } = TimeSpan.FromSeconds(7);
        public string Id => "claude-code";
        public string DisplayName => "Claude Code";
        public bool IsIntegrated => true;
        public AgentCapabilities Capabilities => AgentCapabilities.Resume;
        public string InstallHint => "";
        public string UsageNotice => "";
        public Task<ProviderDetection> DetectAsync(CancellationToken ct = default) => Task.FromResult(new ProviderDetection { Installed = true });
        public (string Executable, IReadOnlyList<string> Arguments)? GetLoginCommand(ProviderDetection detection) => null;
        public async IAsyncEnumerable<AgentEvent> RunTurnAsync(ProviderDetection detection, AgentTurnRequest request,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            Prompts.Add(request.Prompt);
            await Task.Delay(Delay, ct);
            yield return new AssistantTextEvent($"Réponse à **{request.Prompt}**");
            yield return new TurnCompletedEvent(false, "ok", null, 1, 1, [], null);
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        var root = Directory.CreateTempSubdirectory("cubane-remote-smoke-").FullName;
        Environment.SetEnvironmentVariable("CUBANE_CONFIG_DIR", root);
        var port = args.Length > 1 ? int.Parse(args[1]) : 8799;
        // Lancé depuis un agent, l'essai ne doit pas passer pour une session enfant de celui-ci.
        foreach (var name in Environment.GetEnvironmentVariables().Keys.Cast<string>().Where(n => n.StartsWith("CLAUDE", StringComparison.Ordinal)).ToList())
            if (name != "CLAUDE_CONFIG_DIR") Environment.SetEnvironmentVariable(name, null);
        Process? server = null;
        var code = 1;
        try
        {
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            App.ApplyTheme("Dark");
            using var end = new CancellationTokenSource();
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    server = Process.Start(new ProcessStartInfo("dotnet", [args[0], $"--Remote:Port={port}"]) { UseShellExecute = false, CreateNoWindow = true });
                    if (args.Contains("reel")) await RunRealAsync(root, port);
                    else await RunAsync(root, port, args.Contains("serve"));
                    code = 0;
                }
                catch (Exception ex) { Console.Error.WriteLine(ex); }
                finally { end.Cancel(); }
            });
            Dispatcher.UIThread.MainLoop(end.Token);
        }
        finally
        {
            if (server is not null) { server.Kill(true); server.WaitForExit(); }
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
        return code;
    }

    private static async Task RunAsync(string root, int port, bool serve)
    {
        var project = Directory.CreateDirectory(Path.Combine(root, "Vallespir")).FullName;
        var locked = Directory.CreateDirectory(Path.Combine(root, "NonAutorise")).FullName;
        var store = new AgentHistoryStore(AgentHistoryStore.DefaultDirectory(root));
        AgentSessionRecord Record(string title, string folder) => new()
        {
            Title = title, WorkingDirectory = folder, ProviderId = "claude-code",
            Events = [new UserPromptEvent("Où en est la carte ?\nEt le **plantage** ?"), new AssistantTextEvent(Answer)]
        };
        var first = Record("Création de la carte Vallespir", project);
        var second = Record("Relecture des logs", project);
        var third = Record("Dossier jamais autorisé", locked);
        foreach (var record in new[] { first, second, third }) await store.SaveAsync(record);

        var window = new MainWindow { Width = 1000, Height = 700 };
        var settings = new AppSettings { TrustedAgentFolders = [project], AgentTrackFileChanges = false };
        var vm = new MainWindowViewModel(new SettingsStore(root), settings, new DialogService(window));
        var provider = new FakeProvider();
        vm.Agents.Providers[0] = new ProviderItemViewModel(provider);
        vm.Agents.SelectedProvider = vm.Agents.Providers[0];

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var origin = $"http://127.0.0.1:{port}";
        await Until(async () => { try { return (await http.GetAsync("/health")).IsSuccessStatusCode; } catch (HttpRequestException) { return false; } }, "Démarrage du serveur");

        const string password = "mot de passe d'essai";
        async Task<HttpStatusCode> Act(HttpClient client, HttpMethod method, string path, object? body = null)
        {
            var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
            request.Headers.Add("Origin", origin);
            return (await client.SendAsync(request)).StatusCode;
        }
        Check((await http.GetFromJsonAsync<JsonElement>("/api/session")).GetProperty("canSetup").GetBoolean(), "Premier compte à créer");
        Check((await http.GetAsync("/api/devices")).StatusCode == HttpStatusCode.Unauthorized, "Accès refusé sans compte");
        Check(await Act(http, HttpMethod.Post, "/api/setup", new { user = "admin", password = "court" }) == HttpStatusCode.BadRequest, "Mot de passe court refusé");
        Check(await Act(http, HttpMethod.Post, "/api/setup", new { user = "admin", password }) == HttpStatusCode.NoContent, "Administrateur créé");
        Check(await Act(http, HttpMethod.Post, "/api/setup", new { user = "intrus", password }) == HttpStatusCode.Conflict, "Second premier compte refusé");
        Check(await Act(http, HttpMethod.Post, "/api/admin/users", new { name = "lea", password }) == HttpStatusCode.OK, "Utilisateur créé");
        using var lea = new HttpClient { BaseAddress = http.BaseAddress };
        Check(await Act(lea, HttpMethod.Post, "/api/login", new { user = "lea", password }) == HttpStatusCode.NoContent, "Connexion de l'utilisateur");
        Check((await lea.GetAsync("/api/admin/overview")).StatusCode == HttpStatusCode.Forbidden, "Backoffice réservé à l'administrateur");

        await using var cloud = new CloudService(root, vm.Agents.Quota);
        try { await cloud.PairAsync(origin, "admin", "un mauvais mot de passe", "PC", false, null); Check(false, "Appairage à refuser"); }
        catch (CloudException) { }
        await cloud.PairAsync(origin, "admin", password, "PC d'essai", false, null);
        var device = "/api/devices/" + cloud.Account!.Device;
        async Task<JsonElement> Device() => (await http.GetFromJsonAsync<JsonElement>("/api/devices"))[0];
        await Until(async () => (await Device()).GetProperty("online").GetBoolean(), "PC connecté");
        Check((await lea.GetFromJsonAsync<JsonElement>("/api/devices")).GetArrayLength() == 0, "Appareil invisible pour un autre utilisateur");
        Check((await lea.GetAsync(device + "/tree")).StatusCode == HttpStatusCode.NotFound, "Conversations inaccessibles à un autre utilisateur");

        async Task<JsonElement> State(string? id = null) => await http.GetFromJsonAsync<JsonElement>(device + "/state" + (id is null ? "" : "?conversation=" + id));
        async Task<HttpResponseMessage> Post(string id, string text, bool confirmed = false, string? from = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"{device}/conversations/{id}/messages") { Content = JsonContent.Create(new { text, confirmed }) };
            if (from != "") request.Headers.Add("Origin", from ?? origin);
            return await http.SendAsync(request);
        }
        async Task<(string State, string? Detail)> Send(string id, string text, bool confirmed = false)
        {
            var response = await Post(id, text, confirmed);
            Check(response.StatusCode == HttpStatusCode.Accepted, $"Dépôt accepté ({response.StatusCode})");
            var message = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
            (string, string?) result = default;
            await Until(async () =>
            {
                foreach (var receipt in (await State()).GetProperty("receipts").EnumerateArray())
                    if (receipt.GetProperty("id").GetString() == message)
                    {
                        result = (receipt.GetProperty("state").GetString()!, receipt.GetProperty("detail").GetString());
                        return true;
                    }
                return false;
            }, "Accusé de réception");
            return result;
        }
        async Task<string[]> Running() => (await State()).GetProperty("running").EnumerateArray().Select(r => r.GetProperty("id").GetString()!).ToArray();

        Check(!(await State()).GetProperty("online").GetBoolean(), "Cubane fermé avant son démarrage");
        Check((await Post(first.Id, "Trop tôt")).StatusCode == HttpStatusCode.BadRequest, "Envoi refusé quand Cubane est fermé");

        await vm.Agents.InitializeAsync();
        await Until(async () => (await State()).GetProperty("online").GetBoolean(), "Cubane ouvert");
        Check((await Post(first.Id, "Autre site", from: "https://example.com")).StatusCode == HttpStatusCode.Forbidden, "Origine étrangère refusée");
        Check((await Post(first.Id, "Sans origine", from: "")).StatusCode == HttpStatusCode.Forbidden, "Origine absente refusée");
        Check((await Post(Guid.NewGuid().ToString("N"), "Inconnue")).StatusCode == HttpStatusCode.BadRequest, "Conversation inconnue refusée");

        var revision = (await State(first.Id)).GetProperty("revision").GetString();
        var shown = vm.Agents.CurrentSession;
        Check((await Send(first.Id, "Continue")).State == RemoteReceipt.Sent, "Message envoyé");
        await Until(async () => (await Running()).SequenceEqual([first.Id]), "Conversation signalée en cours");
        async Task Limit(object limit)
        {
            var me = (await http.GetFromJsonAsync<JsonElement>("/api/admin/overview")).GetProperty("users").EnumerateArray().First(u => u.GetProperty("name").GetString() == "admin");
            Check(await Act(http, HttpMethod.Post, $"/api/admin/users/{me.GetProperty("id").GetString()}/limit", limit) == HttpStatusCode.NoContent, "Limite enregistrée");
        }
        async Task<JsonElement> Usage() => await http.GetFromJsonAsync<JsonElement>("/api/usage");
        await Until(async () => (await Usage()).GetProperty("today").GetProperty("messages").GetInt32() == 1, "Message compté par le serveur");
        await Limit(new { max = 1, unit = "messages", period = "day" });
        await Until(() => Task.FromResult(vm.Agents.Quota.Status?.IsReached == true), "Limite reçue par l'IDE");
        var blocked = await Send(first.Id, "Au-delà de la limite");
        Check(blocked.State == RemoteReceipt.Refused && blocked.Detail!.Contains("Limite d'utilisation"), "Message refusé à la limite : " + blocked);
        Check(vm.Agents.Activity.Overlapping([project]).Count == 1, "Tour en cours non interrompu");
        await Limit(new { max = (int?)null });
        await Until(() => Task.FromResult(vm.Agents.Quota.Status is null), "Limite levée");
        Check(vm.Agents.CurrentSession == shown, "Conversation affichée dans l'IDE inchangée");
        Check((await Send(first.Id, "Puis ceci")).State == RemoteReceipt.Queued, "Message mis en file");
        var warning = await Send(second.Id, "En parallèle");
        Check(warning.State == RemoteReceipt.Confirm && warning.Detail!.Contains(first.Title), "Travail concurrent à confirmer");
        Check((await Send(second.Id, "En parallèle", confirmed: true)).State == RemoteReceipt.Sent, "Envoi confirmé");
        await Until(async () => (await Running()).Length == 2, "Deux conversations en cours");
        Check((await Send(third.Id, "Interdit")).State == RemoteReceipt.Refused, "Dossier non autorisé refusé");
        // Ouvrir pendant un tour doit retrouver la même session, pas en charger une seconde copie.
        vm.Agents.OpenSession(first.Id);
        await Until(() => Task.FromResult(vm.Agents.CurrentSession?.Record.Id == first.Id), "Ouverture dans l'IDE");
        Check(vm.Agents.IsBusy, "Tour visible dans l'IDE");
        await Until(async () => (await Running()).Length == 0, "Fin des tours", 30);
        Check(provider.Prompts.SequenceEqual(["Continue", "En parallèle", "Puis ceci"]), "Chaque message lancé une fois : " + string.Join(" | ", provider.Prompts));
        Check((await State(first.Id)).GetProperty("revision").GetString() != revision, "Révision modifiée");
        var page = await http.GetFromJsonAsync<JsonElement>($"{device}/conversations/{first.Id}");
        Check(page.GetProperty("count").GetInt32() == 6, "Échanges enregistrés dans la conversation");
        Console.WriteLine("OK : état, envoi, file, confirmation, refus, origine et historique.");

        if (serve)
        {
            provider.Delay = TimeSpan.FromSeconds(10); // laisse le temps de manipuler la page pendant un tour
            await using var unpaired = new CloudService(Path.Combine(root, "vierge"));
            await CaptureAsync(new CloudWindow(unpaired, firstRun: true), "cloud-desktop-connexion");
            await CaptureAsync(new CloudWindow(cloud, firstRun: false), "cloud-desktop-relie");
            await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, "serve.txt"), root);
            await Until(() => Task.FromResult(File.Exists(Path.Combine(root, "stop"))), "Fin de la démonstration", 300);
        }
        vm.Agents.StopRemote();
        await Until(async () => !(await State()).GetProperty("online").GetBoolean(), "Fermeture signalée");

        var copyFolder = Path.Combine(root, "cloud-server", "keys", "copies");
        Check(!Directory.Exists(copyFolder), "Aucune copie sur le serveur par défaut");
        await cloud.SetCopyAsync(true);
        await Until(async () => (await Device()).GetProperty("copied").GetBoolean(), "Copie demandée");
        await cloud.DisposeAsync();
        await Until(async () => !(await Device()).GetProperty("online").GetBoolean(), "PC hors ligne");
        Check((await http.GetFromJsonAsync<JsonElement>($"{device}/conversations/{first.Id}")).GetProperty("count").GetInt32() == 6, "Copie consultable PC éteint");
        await cloud.StartAsync();
        await cloud.SetCopyAsync(false);
        await Until(async () => !(await Device()).GetProperty("copied").GetBoolean(), "Copie effacée");
        Check(await cloud.ForgetAsync(), "Serveur prévenu du retrait");
        Check((await http.GetFromJsonAsync<JsonElement>("/api/devices")).GetArrayLength() == 0, "PC retiré du serveur");
        Console.WriteLine("OK : comptes, cloisonnement, appairage, limites, copie facultative et retrait.");
    }

    private static async Task CaptureAsync(Avalonia.Controls.Window window, string name)
    {
        window.Show();
        await Task.Delay(800);
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
        bitmap.Render(window);
        bitmap.Save(Path.Combine(Directory.CreateDirectory("artifacts").FullName, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        window.Close();
    }

    /// <summary>Vrai CLI : un message, sa réponse, puis un second qui prouve la reprise de la même conversation.</summary>
    private static async Task RunRealAsync(string root, int port)
    {
        var project = Directory.CreateDirectory(Path.Combine(root, "Projet")).FullName;
        var store = new AgentHistoryStore(AgentHistoryStore.DefaultDirectory(root));
        var record = new AgentSessionRecord { Title = "Essai réel", WorkingDirectory = project, ProviderId = "claude-code" };
        record.Events.Add(new UserPromptEvent("Conversation d'essai"));
        await store.SaveAsync(record);
        var window = new MainWindow { Width = 1000, Height = 700 };
        var settings = new AppSettings { TrustedAgentFolders = [project], AgentTrackFileChanges = false, AgentModel = "haiku", AgentPermissionMode = "plan" };
        var vm = new MainWindowViewModel(new SettingsStore(root), settings, new DialogService(window));
        await vm.Agents.InitializeAsync();

        var origin = $"http://127.0.0.1:{port}";
        using var http = new HttpClient { BaseAddress = new Uri(origin) };
        await Until(async () => { try { return (await http.GetAsync("/health")).IsSuccessStatusCode; } catch (HttpRequestException) { return false; } }, "Démarrage du serveur");
        var setup = new HttpRequestMessage(HttpMethod.Post, "/api/setup") { Content = JsonContent.Create(new { user = "admin", password = "mot de passe d'essai" }) };
        setup.Headers.Add("Origin", origin);
        (await http.SendAsync(setup)).EnsureSuccessStatusCode();
        await using var cloud = new CloudService(root);
        await cloud.PairAsync(origin, "admin", "mot de passe d'essai", "PC", false, null);
        var device = "/api/devices/" + cloud.Account!.Device;
        async Task<JsonElement> State() => await http.GetFromJsonAsync<JsonElement>(device + "/state?conversation=" + record.Id);
        await Until(async () => { try { return (await State()).GetProperty("online").GetBoolean(); } catch (HttpRequestException) { return false; } }, "Cubane ouvert", 60);

        async Task<string> Ask(string text)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"{device}/conversations/{record.Id}/messages") { Content = JsonContent.Create(new { text }) };
            request.Headers.Add("Origin", origin);
            var response = await http.SendAsync(request);
            Check(response.StatusCode == HttpStatusCode.Accepted, $"Dépôt accepté ({response.StatusCode})");
            var message = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
            JsonElement receipt = default;
            await Until(async () =>
            {
                receipt = (await State()).GetProperty("receipts").EnumerateArray().FirstOrDefault(r => r.GetProperty("id").GetString() == message);
                return receipt.ValueKind == JsonValueKind.Object;
            }, "Accusé de réception", 60);
            Check(receipt.GetProperty("state").GetString() == RemoteReceipt.Sent, "Message envoyé : " + receipt);
            await Until(async () => (await State()).GetProperty("running").GetArrayLength() > 0, "Tour signalé en cours");
            await Until(async () => (await State()).GetProperty("running").GetArrayLength() == 0, "Fin du tour", 180);
            var last = (await http.GetFromJsonAsync<JsonElement>($"{device}/conversations/{record.Id}")).GetProperty("messages").EnumerateArray().Last();
            Console.WriteLine($"{text}\n  -> [{last.GetProperty("role").GetString()}] {last.GetProperty("text").GetString()}");
            Check(last.GetProperty("role").GetString() == "assistant", "Réponse enregistrée. " + string.Join(" | ",
                store.Load(record.Id)!.Events.OfType<AgentErrorEvent>().Select(e => e.Message)));
            return last.GetProperty("text").GetString()!;
        }

        Check((await Ask("Réponds uniquement par le mot PAMPLEMOUSSE.")).Contains("PAMPLEMOUSSE"), "Première réponse");
        Check((await Ask("Quel mot viens-tu d'écrire ? Réponds par ce seul mot.")).Contains("PAMPLEMOUSSE", StringComparison.OrdinalIgnoreCase), "Reprise de la conversation");
        Console.WriteLine("OK : vrai Claude Code, réponse affichée et conversation reprise.");
        vm.Agents.StopRemote();
    }

    private static async Task Until(Func<Task<bool>> condition, string label, int seconds = 15)
    {
        var watch = Stopwatch.StartNew();
        while (!await condition())
        {
            Check(watch.Elapsed < TimeSpan.FromSeconds(seconds), label);
            await Task.Delay(100);
        }
    }

    private static void Check(bool success, string message) { if (!success) throw new InvalidOperationException(message); }
}
