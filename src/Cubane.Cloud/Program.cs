using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Cubane.Core.Agents;
using Cubane.Core.Cloud;
using Cubane.Core.Settings;
using Cubane.Core.Text;
using Cubane.Cloud;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;

if (SetupConsole.Handles(args))
    return await SetupConsole.RunAsync(args);

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});
if (OperatingSystem.IsWindows())
    builder.Services.AddWindowsService(options => options.ServiceName = "CubaneRemote");

// Dossier préparé par l'installeur : configuration, certificat et clés de session.
var data = builder.Configuration["data"] ?? Environment.GetEnvironmentVariable("CUBANE_CLOUD_DATA");
if (data is not null)
{
    data = Path.GetFullPath(data);
    builder.Configuration.AddJsonFile(Path.Combine(data, CloudServerConfig.FileName), optional: false, reloadOnChange: false);
}
// La page interroge le serveur toutes les deux secondes : une ligne par requête noierait les vraies erreurs.
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
var settings = builder.Configuration.GetSection("Remote").Get<CloudServerConfig>() ?? new CloudServerConfig();
if (settings.Network && (data is null || string.IsNullOrEmpty(settings.Certificate)))
    throw new InvalidOperationException("L'accès par le réseau exige un certificat. Relancez l'installeur.");

// Seul dossier où le serveur installé peut écrire. Lancé à la main, il range tout à côté du profil Cubane.
var writable = Path.Combine(data ?? Path.Combine(SettingsStore.DefaultDirectory(), "cloud-server"), "keys");
Directory.CreateDirectory(writable);
var store = new CloudStore(writable);
if (!string.IsNullOrEmpty(settings.AdminUser) && !string.IsNullOrEmpty(settings.AdminPasswordHash))
    store.ApplyInstalledAdmin(settings.AdminUser, settings.AdminPasswordHash);
var copies = new CloudCopies(Path.Combine(writable, "copies"));
var usage = new CloudUsageStore(writable);
var relay = new CloudRelay(copies);
relay.UsageReceived = async (deviceId, days) =>
{
    if (store.Devices.FirstOrDefault(d => d.Id == deviceId) is not { } device) return;
    usage.Merge(device.UserId, deviceId, days);
    await SendQuotaAsync(device.UserId);
};

builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
    void Https(Microsoft.AspNetCore.Server.Kestrel.Core.ListenOptions listen)
    {
        if (data is null || string.IsNullOrEmpty(settings.Certificate)) return;
        var (server, chain) = CloudCertificates.Load(Path.Combine(data, settings.Certificate));
        listen.UseHttps(https =>
        {
            https.ServerCertificate = server;
            https.ServerCertificateChain = chain;
        });
    }
    if (settings.Network) options.ListenAnyIP(settings.Port, Https);
    else options.Listen(settings.Container ? IPAddress.Any : IPAddress.Loopback, settings.Port, Https);
});

builder.Services.AddDataProtection().SetApplicationName("CubaneRemote").PersistKeysToFileSystem(new DirectoryInfo(writable));
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "cubane-remote";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromDays(7);
    options.SlidingExpiration = true;
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnValidatePrincipal = context =>
    {
        // Une suspension ou un nouveau mot de passe ferme aussitôt les sessions ouvertes.
        if (UserOf(context.Principal) is null) context.RejectPrincipal();
        return Task.CompletedTask;
    };
});
builder.Services.AddAuthorization();
builder.Services.AddSingleton(services => new UpdateNotice(settings, data, services.GetRequiredService<ILogger<UpdateNotice>>()));
builder.Services.AddHostedService(services => services.GetRequiredService<UpdateNotice>());
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();
var updates = app.Services.GetRequiredService<UpdateNotice>();
app.Use(async (context, next) =>
{
    var request = context.Request;
    if (!settings.AcceptsHost(request.Host.Host))
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }
    context.Response.Headers.CacheControl = "no-store";
    context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";

    // Ces demandes agissent avec le cookie de la page : un autre site ouvert dans le navigateur ne doit pas pouvoir les faire.
    // L'appairage et son retrait viennent de Cubane Desktop, sans cookie ni origine.
    if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) && request.Path != "/api/pair" && request.Path != "/api/link" &&
        !string.Equals(request.Headers.Origin, $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase))
    {
        await Error(403, "Origine de la demande refusée.").ExecuteAsync(context);
        return;
    }
    try { await next(); }
    catch (CloudException ex) when (!context.Response.HasStarted) { await Error(400, ex.Message).ExecuteAsync(context); }
    catch (CloudOfflineException ex) when (!context.Response.HasStarted) { await Error(503, ex.Message).ExecuteAsync(context); }
});
app.UseWebSockets();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// --- Session
app.MapGet("/api/session", (HttpContext context) =>
{
    var user = UserOf(context.User);
    return new
    {
        SignedIn = user is not null, user?.Name, IsAdmin = user?.IsAdmin == true,
        // Un visiteur n'a pas à savoir que ce serveur est en retard d'une version.
        UpdateAvailable = user?.IsAdmin == true && updates.IsAvailable,
        NeedsSetup = store.NeedsFirstAdmin, CanSetup = store.NeedsFirstAdmin && IsLocal(context), MinPassword = CloudPassword.MinimumLength
    };
});
app.MapPost("/api/setup", async (HttpContext context, Login login) =>
{
    if (!store.NeedsFirstAdmin) return Error(409, "Le premier administrateur existe déjà.");
    if (!IsLocal(context)) return Error(403, "Créez ce compte depuis la machine qui héberge le serveur.");
    if (!login.IsValid) return Results.BadRequest();
    await SignInAsync(context, store.CreateFirstAdmin(login.User!, login.Password!), login.Remember);
    return Results.NoContent();
}).RequireRateLimiting("login");
app.MapPost("/api/login", async (HttpContext context, Login login) =>
{
    if (!login.IsValid) return Results.BadRequest();
    if (store.SignIn(login.User!, login.Password!) is not { } user) return Error(403, "Identifiants incorrects.");
    await SignInAsync(context, user, login.Remember);
    return Results.NoContent();
}).RequireRateLimiting("login");
app.MapPost("/api/logout", async (HttpContext context) =>
{
    await context.SignOutAsync();
    return Results.NoContent();
});
app.MapPost("/api/password", async (HttpContext context, PasswordChange change) =>
{
    if (change.Current is not { Length: <= 1000 } || change.Password is not { Length: <= 1000 }) return Results.BadRequest();
    if (store.SignIn(UserOf(context.User)!.Name, change.Current) is not { } user) return Error(403, "Le mot de passe actuel est incorrect.");
    store.SetPassword(user.Id, change.Password);
    await SignInAsync(context, store.FindUser(user.Id)!, false);
    return Results.NoContent();
}).RequireAuthorization().RequireRateLimiting("login");

// --- Cubane Desktop
app.MapPost("/api/pair", (PairRequest request) =>
{
    if (!new Login(request.User, request.Password, false).IsValid || request.Device is null) return Results.BadRequest();
    if (store.SignIn(request.User!, request.Password!) is not { } user) return Error(403, "Identifiants incorrects.");
    var (device, token) = store.AddDevice(user.Id, request.Device);
    return Results.Ok(new { User = user.Name, Device = device.Id, Token = token });
}).RequireRateLimiting("login");
app.MapDelete("/api/link", (HttpContext context) =>
{
    if (store.FindByToken(TokenOf(context)) is not { } device) return Results.Unauthorized();
    RemoveDevice(device.Id);
    return Results.NoContent();
});
app.MapGet("/api/link", async (HttpContext context) =>
{
    var token = TokenOf(context);
    if (store.FindByToken(token) is not { } device) { context.Response.StatusCode = StatusCodes.Status401Unauthorized; return; }
    if (!context.WebSockets.IsWebSocketRequest) { context.Response.StatusCode = StatusCodes.Status400BadRequest; return; }
    using var socket = await context.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext
    {
        KeepAliveInterval = TimeSpan.FromSeconds(20), KeepAliveTimeout = TimeSpan.FromSeconds(20)
    });
    store.Seen(device.Id);
    using var life = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, app.Lifetime.ApplicationStopping);
    await relay.ServeAsync(device.Id, socket, () => store.FindByToken(token) is not null, life.Token);
    store.Seen(device.Id);
});

app.MapGet("/api/usage", (ClaimsPrincipal user) => UsageOf(UserOf(user)!)).RequireAuthorization();

// --- Espace de chaque utilisateur : ses appareils, et eux seuls
var api = app.MapGroup("/api/devices").RequireAuthorization();
api.MapGet("", (ClaimsPrincipal user) => store.DevicesOf(UserOf(user)!.Id).Select(Describe).ToArray());
api.MapDelete("/{deviceId}", (string deviceId, ClaimsPrincipal user) =>
{
    if (!Owns(user, deviceId)) return Error(404, "Appareil introuvable.");
    RemoveDevice(deviceId);
    return Results.NoContent();
});
api.MapGet("/{deviceId}/tree", async (string deviceId, ClaimsPrincipal user, CancellationToken ct) =>
{
    if (!Owns(user, deviceId)) return Error(404, "Appareil introuvable.");
    return Results.Ok(await FromPcAsync<IReadOnlyList<ConversationNode>>(deviceId,
        async () => await relay.RequestAsync<ConversationNode[]>(deviceId, CloudOps.Tree, null, ct) ?? [], () => copies.ReadTree(deviceId)));
});
api.MapGet("/{deviceId}/conversations/{id}", async (string deviceId, string id, int? before, ClaimsPrincipal user, CancellationToken ct) =>
{
    if (!Owns(user, deviceId) || !RemoteChannel.IsId(id) || before < 0) return Error(404, "Conversation introuvable.");
    var found = await FromPcAsync(deviceId,
        () => relay.RequestAsync<CloudPage>(deviceId, CloudOps.Page, new CloudPageRequest(id, before ?? 0, 40), ct),
        () => copies.Read(deviceId, id, before ?? 0, 40));
    if (found is not { Page: { } page }) return Error(404, "Conversation introuvable.");
    return Results.Ok(new
    {
        page.Title, page.Agent, page.Count, found.Revision,
        Messages = page.Messages.Select(message => new
        {
            message.Role, message.Text, message.Time,
            Blocks = message.Role == "assistant" ? Blocks(Markdown.Parse(message.Text)) : null
        })
    });
});
api.MapGet("/{deviceId}/state", async (string deviceId, string? conversation, ClaimsPrincipal user, CancellationToken ct) =>
{
    if (!Owns(user, deviceId)) return Error(404, "Appareil introuvable.");
    CloudState? state = null;
    if (relay.IsOnline(deviceId))
        try { state = await relay.RequestAsync<CloudState>(deviceId, CloudOps.State, new CloudStateRequest(conversation), ct); }
        catch (CloudOfflineException) { /* affiché comme non connecté */ }
    return Results.Ok(new
    {
        Online = state?.State is not null, Running = state?.State?.Running ?? [], Receipts = state?.State?.Receipts ?? [], state?.Revision
    });
});
api.MapPost("/{deviceId}/conversations/{id}/messages", async (string deviceId, string id, MessageRequest message, ClaimsPrincipal user, CancellationToken ct) =>
{
    if (!Owns(user, deviceId) || !RemoteChannel.IsId(id)) return Error(404, "Conversation introuvable.");
    var text = message.Text?.Trim() ?? "";
    if (text.Length is 0 or > RemoteChannel.MaxTextLength)
        return Error(400, $"Le message doit contenir entre 1 et {RemoteChannel.MaxTextLength} caractères.");
    return Results.Accepted(value: new { Id = await relay.RequestAsync<string>(deviceId, CloudOps.Submit, new CloudSubmit(id, text, message.Confirmed), ct) });
});

// --- Backoffice : comptes et parc, jamais le contenu des conversations
var admin = app.MapGroup("/api/admin").RequireAuthorization().AddEndpointFilter(async (context, next) =>
    UserOf(context.HttpContext.User) is { IsAdmin: true } ? await next(context) : Error(403, "Réservé aux administrateurs."));
admin.MapGet("/overview", (ClaimsPrincipal current) => new
{
    CloudInstaller.Version, Update = updates.Describe(), settings.AutoUpdate, settings.Network, settings.Port, settings.Hosts, Https = settings.Certificate is not null,
    Users = store.Users.OrderBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase).Select(user => new
    {
        user.Id, user.Name, user.IsAdmin, user.Suspended, user.Created, IsSelf = user.Id == UserOf(current)!.Id, Usage = UsageOf(user),
        Devices = store.DevicesOf(user.Id).Select(Describe)
    })
});
admin.MapPost("/users", (NewUser user) => new Login(user.Name, user.Password, false).IsValid
    ? Results.Ok(new { store.CreateUser(user.Name!, user.Password!, user.IsAdmin).Id }) : Results.BadRequest());
admin.MapPost("/users/{id}/password", (string id, PasswordChange change) =>
{
    if (change.Password is not { Length: <= 1000 }) return Results.BadRequest();
    store.SetPassword(id, change.Password);
    return Results.NoContent();
});
admin.MapPost("/users/{id}/suspended", (string id, Switch change) =>
{
    store.SetSuspended(id, change.Value);
    if (change.Value) foreach (var device in store.DevicesOf(id)) relay.Disconnect(device.Id);
    return Results.NoContent();
});
admin.MapPost("/users/{id}/limit", async (string id, LimitChange change) =>
{
    store.SetLimit(id, change.Max is { } max ? new(change.Period ?? "", change.Unit ?? "", max) : null);
    await SendQuotaAsync(id);
    return Results.NoContent();
});
admin.MapPost("/users/{id}/admin", (string id, Switch change) =>
{
    store.SetAdmin(id, change.Value);
    return Results.NoContent();
});
admin.MapDelete("/users/{id}", (string id) =>
{
    var owned = store.DevicesOf(id);
    store.DeleteUser(id);
    usage.Delete(id);
    foreach (var device in owned) { relay.Disconnect(device.Id); copies.Delete(device.Id); }
    return Results.NoContent();
});
admin.MapDelete("/devices/{id}", (string id) => { RemoveDevice(id); return Results.NoContent(); });

app.Run();
return 0;

IResult Error(int status, string message) => Results.Json(new { message }, statusCode: status);

string TokenOf(HttpContext context) =>
    context.Request.Headers.Authorization.ToString() is var header && header.StartsWith("Bearer ", StringComparison.Ordinal) ? header[7..] : "";

CloudUser? UserOf(ClaimsPrincipal? principal) =>
    principal?.FindFirstValue(ClaimTypes.NameIdentifier) is { } id && store.FindUser(id) is { Suspended: false } user
    && principal.FindFirstValue("stamp") == user.Stamp ? user : null;

bool Owns(ClaimsPrincipal user, string deviceId) => store.DevicesOf(UserOf(user)!.Id).Any(d => d.Id == deviceId);

object UsageOf(CloudUser user) => new
{
    user.Limit, Today = usage.Of(user.Id, CloudLimit.Day), Month = usage.Of(user.Id, CloudLimit.Month),
    Text = StatusOf(user)?.Text, IsWarning = StatusOf(user)?.IsWarning == true, IsReached = StatusOf(user)?.IsReached == true
};

CloudQuotaStatus? StatusOf(CloudUser user) => user.Limit is { } limit ? new(limit, usage.Of(user.Id, limit.Period)) : null;

// Chaque PC reçoit la consommation des autres : il peut ainsi appliquer la limite commune même hors ligne.
Task SendQuotaAsync(string userId) => Task.WhenAll(store.DevicesOf(userId).Select(device => relay.NotifyAsync(device.Id,
    new(CloudFrame.Quota, Body: CloudFrame.ToBody(new CloudQuota(store.FindUser(userId)?.Limit, usage.DaysOf(userId, device.Id)))))));

object Describe(CloudDevice device) => new
{
    device.Id, device.Name, device.LastSeen, Online = relay.IsOnline(device.Id), Copied = copies.Has(device.Id)
};

void RemoveDevice(string id)
{
    store.RemoveDevice(id);
    relay.Disconnect(id);
    copies.Delete(id);
}

// Dans un conteneur, tout semble venir du réseau de Docker : le compte y vient toujours de l'installeur.
bool IsLocal(HttpContext context) => !settings.Container && context.Connection.RemoteIpAddress is { } address && IPAddress.IsLoopback(address);

Task SignInAsync(HttpContext context, CloudUser user, bool remember) => context.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(
    [new(ClaimTypes.NameIdentifier, user.Id), new("stamp", user.Stamp)], CookieAuthenticationDefaults.AuthenticationScheme)),
    new AuthenticationProperties { IsPersistent = remember });

// Le PC d'abord : sa version est la plus récente. Sa copie, s'il en a une, prend le relais quand il est absent.
async Task<T> FromPcAsync<T>(string deviceId, Func<Task<T>> live, Func<T> copy)
{
    try { return await live(); }
    catch (CloudOfflineException) when (copies.Has(deviceId)) { return copy(); }
}

// Structure du Markdown, sans HTML : la page crée elle-même ses éléments.
static object[] Blocks(IEnumerable<MdBlock> blocks) => blocks.Select(block => (object)(block switch
{
    MdParagraph p => new { Type = "paragraph", Inlines = Inlines(p.Inlines) },
    MdHeading h => new { Type = "heading", h.Level, Inlines = Inlines(h.Inlines) },
    MdCodeBlock c => new { Type = "code", c.Language, c.Code },
    MdList l => new { Type = "list", l.Ordered, l.Start, Items = l.Items.Select(i => new { i.Checked, Blocks = Blocks(i.Blocks) }) },
    MdQuote q => new { Type = "quote", Blocks = Blocks(q.Blocks) },
    MdTable t => new { Type = "table", Header = t.Header.Select(Inlines), Rows = t.Rows.Select(row => row.Select(Inlines)) },
    _ => new { Type = "rule" }
})).ToArray();

static object[] Inlines(IReadOnlyList<MdInline> inlines) => inlines.Select(inline => (object)new
{
    inline.Text, inline.Url,
    Bold = inline.Style.HasFlag(MdStyle.Bold), Italic = inline.Style.HasFlag(MdStyle.Italic),
    Code = inline.Style.HasFlag(MdStyle.Code), Strike = inline.Style.HasFlag(MdStyle.Strike)
}).ToArray();

record Login(string? User, string? Password, bool Remember)
{
    public bool IsValid => User is { Length: <= 200 } && Password is { Length: <= 1000 };
}
record PasswordChange(string? Current, string? Password);
record PairRequest(string? User, string? Password, string? Device);
record NewUser(string? Name, string? Password, bool IsAdmin);
record Switch(bool Value);
record LimitChange(string? Period, string? Unit, long? Max);
record MessageRequest(string? Text, bool Confirmed = false);
