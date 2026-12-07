using System.Diagnostics;
using System.Text.Json.Nodes;
using Cubane.Core.Agents;

namespace Cubane.Core.Debugging;

public sealed record DebugBreakpoint(string Path, int Line, bool Verified = false, string? Message = null, int? Id = null, int? RequestedLine = null)
{ public override string ToString() => $"{(Verified ? "● Vérifié" : "○ Non vérifié")} · {Path}:{Line}" + (Message is null ? "" : " · " + Message); }
public sealed record DebugThread(int Id, string Name) { public override string ToString() => $"{Id} · {Name}"; }
public sealed record DebugFrame(int Id, string Name, string? Path, int Line, int Column) { public override string ToString() => $"{Name} · {Path}:{Line}"; }
public sealed record DebugScope(string Name, int Reference) { public override string ToString() => Name; }
public sealed record DebugVariable(string Name, string Value, string? Type, int Reference) { public override string ToString() => $"{Name} = {Value}" + (Type is null ? "" : " · " + Type) + (Reference > 0 ? " ›" : ""); }

public sealed class DebugSession : IAsyncDisposable
{
    private DapConnection? _connection;
    private Process? _process;
    private string _request = "launch";
    private readonly TaskCompletionSource _initialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _stateVersion;
    public JsonNode? Capabilities { get; private set; }
    public bool IsStopped { get; private set; }
    public bool IsTerminated { get; private set; }
    public int? ThreadId { get; private set; }
    public string State { get; private set; } = "Non démarré";
    public event Action? StateChanged;
    public event Action<string>? Output;
    public event Action<DebugBreakpoint>? BreakpointChanged;

    private void Attach(DapConnection connection)
    {
        _connection = connection;
        connection.EventReceived += (name, body) =>
        {
            switch (name)
            {
                case "initialized": _initialized.TrySetResult(); break;
                case "stopped": Interlocked.Increment(ref _stateVersion); IsStopped = true; ThreadId = body?["threadId"]?.GetValue<int>(); State = "En pause · " + Reason(body?["reason"]?.GetValue<string>()); StateChanged?.Invoke(); break;
                case "continued": Interlocked.Increment(ref _stateVersion); IsStopped = false; State = "En cours"; StateChanged?.Invoke(); break;
                case "terminated": Interlocked.Increment(ref _stateVersion); IsTerminated = true; IsStopped = false; State = "Terminé"; StateChanged?.Invoke(); break;
                case "output": Output?.Invoke(body?["output"]?.GetValue<string>() ?? ""); break;
                case "breakpoint":
                    var point = body?["breakpoint"];
                    if (point is not null) BreakpointChanged?.Invoke(new(point["source"]?["path"]?.GetValue<string>() ?? "", point["line"]?.GetValue<int>() ?? 1,
                        point["verified"]?.GetValue<bool>() == true, point["message"]?.GetValue<string>(), point["id"]?.GetValue<int>()));
                    break;
            }
        };
        connection.Closed += error => { IsTerminated = true; IsStopped = false; State = error is null ? "Connexion fermée" : "Adaptateur arrêté : " + error.Message; StateChanged?.Invoke(); };
        connection.Start();
    }
    private static string Reason(string? reason) => reason switch
    {
        "breakpoint" => "point d’arrêt", "step" => "pas à pas", "entry" => "entrée du programme", "pause" => "pause demandée", "exception" => "exception",
        "function breakpoint" => "point d’arrêt de fonction", "data breakpoint" => "point d’arrêt sur données", _ => reason ?? "motif non fourni",
    };
    public async Task StartAsync(DebugConfiguration config, string root, IReadOnlyList<DebugBreakpoint> breakpoints, CancellationToken ct = default)
    {
        var psi = CliProcess.CreateStartInfo(config.Adapter, config.Arguments, root);
        psi.StandardOutputEncoding = null; psi.StandardInputEncoding = null;
        _process = Process.Start(psi) ?? throw new IOException("Impossible de démarrer l’adaptateur DAP.");
        var process = _process;
        _ = Task.Run(async () => { try { string? line; while ((line = await process.StandardError.ReadLineAsync()) is not null) Output?.Invoke(line + "\n"); } catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { } });
        Attach(new(_process.StandardOutput.BaseStream, _process.StandardInput.BaseStream));
        await InitializeAsync(config, root, breakpoints, ct);
    }
    public async Task ConnectAsync(Stream input, Stream output, DebugConfiguration config, string root, IReadOnlyList<DebugBreakpoint> points, CancellationToken ct = default)
    { Attach(new(input, output)); await InitializeAsync(config, root, points, ct); }
    private async Task InitializeAsync(DebugConfiguration config, string root, IReadOnlyList<DebugBreakpoint> points, CancellationToken ct)
    {
        State = "Connexion à l’adaptateur…"; StateChanged?.Invoke(); _request = config.Request;
        Capabilities = await RequestAsync("initialize", new() { ["clientID"] = "cubane", ["clientName"] = "Cubane", ["adapterID"] = config.Name,
            ["pathFormat"] = "path", ["linesStartAt1"] = true, ["columnsStartAt1"] = true, ["locale"] = "fr",
            ["supportsVariableType"] = true, ["supportsRunInTerminalRequest"] = false }, ct);
        var launch = RequestAsync(config.Request, DebugConfigurations.Expand(config.Configuration, root), ct);
        var initialized = _initialized.Task.WaitAsync(TimeSpan.FromSeconds(40), ct);
        if (await Task.WhenAny(launch, initialized) == launch) await launch; // propager un échec précoce avant d'attendre l'initialisation
        await initialized;
        foreach (var group in points.GroupBy(p => p.Path)) await SetBreakpointsAsync(group.Key, group.Select(p => p.Line).ToList(), ct);
        if (Capabilities?["supportsConfigurationDoneRequest"]?.GetValue<bool>() == true) await RequestAsync("configurationDone", new(), ct);
        await launch;
        if (!IsStopped && !IsTerminated) State = "En cours";
        StateChanged?.Invoke();
    }
    private Task<JsonNode?> RequestAsync(string command, JsonObject? parameters, CancellationToken ct) =>
        (_connection ?? throw new IOException("Débogueur non connecté.")).RequestAsync(command, parameters, ct);
    public async Task<IReadOnlyList<DebugBreakpoint>> SetBreakpointsAsync(string path, IReadOnlyList<int> lines, CancellationToken ct = default)
    {
        var result = await RequestAsync("setBreakpoints", new() { ["source"] = new JsonObject { ["path"] = path },
            ["breakpoints"] = new JsonArray(lines.Select(l => (JsonNode)new JsonObject { ["line"] = l }).ToArray()) }, ct);
        var points = (result?["breakpoints"] as JsonArray ?? []).Select((p, i) => new DebugBreakpoint(path, p?["line"]?.GetValue<int>() ?? lines.ElementAtOrDefault(i),
            p?["verified"]?.GetValue<bool>() == true, p?["message"]?.GetValue<string>(), p?["id"]?.GetValue<int>(), lines.ElementAtOrDefault(i))).ToList();
        foreach (var point in points) BreakpointChanged?.Invoke(point);
        return points;
    }
    public async Task<IReadOnlyList<DebugThread>> ThreadsAsync(CancellationToken ct = default) =>
        ((await RequestAsync("threads", new(), ct))?["threads"] as JsonArray ?? []).Take(200).Select(t => new DebugThread(t!["id"]!.GetValue<int>(), t["name"]?.GetValue<string>() ?? "Thread")).ToList();
    public async Task<IReadOnlyList<DebugFrame>> StackAsync(int thread, CancellationToken ct = default) =>
        ((await RequestAsync("stackTrace", new() { ["threadId"] = thread, ["startFrame"] = 0, ["levels"] = 100 }, ct))?["stackFrames"] as JsonArray ?? []).Take(100)
            .Select(f => new DebugFrame(f!["id"]!.GetValue<int>(), f["name"]?.GetValue<string>() ?? "?", f["source"]?["path"]?.GetValue<string>(), f["line"]?.GetValue<int>() ?? 1, f["column"]?.GetValue<int>() ?? 1)).ToList();
    public async Task<IReadOnlyList<DebugScope>> ScopesAsync(int frame, CancellationToken ct = default) =>
        ((await RequestAsync("scopes", new() { ["frameId"] = frame }, ct))?["scopes"] as JsonArray ?? []).Take(100).Select(s => new DebugScope(s!["name"]?.GetValue<string>() ?? "?", s["variablesReference"]?.GetValue<int>() ?? 0)).ToList();
    public async Task<IReadOnlyList<DebugVariable>> VariablesAsync(int reference, CancellationToken ct = default) =>
        ((await RequestAsync("variables", new() { ["variablesReference"] = reference }, ct))?["variables"] as JsonArray ?? []).Take(500)
            .Select(v => new DebugVariable(v!["name"]?.GetValue<string>() ?? "?", v["value"]?.GetValue<string>() ?? "", v["type"]?.GetValue<string>(), v["variablesReference"]?.GetValue<int>() ?? 0)).ToList();
    public async Task ExecuteAsync(string command, int thread, CancellationToken ct = default)
    {
        if (command is not ("continue" or "pause" or "next" or "stepIn" or "stepOut")) throw new ArgumentException("Commande de débogage inconnue.");
        var version = _stateVersion; var stopped = IsStopped; var state = State;
        if (command != "pause") { IsStopped = false; State = "En cours"; StateChanged?.Invoke(); }
        try { await RequestAsync(command, new() { ["threadId"] = thread }, ct); }
        catch { if (_stateVersion == version) { IsStopped = stopped; State = state; StateChanged?.Invoke(); } throw; }
    }
    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                var args = new JsonObject { ["restart"] = false };
                if (Capabilities?["supportTerminateDebuggee"]?.GetValue<bool>() == true) args["terminateDebuggee"] = _request == "launch";
                await RequestAsync("disconnect", args, timeout.Token);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException) { }
            await _connection.DisposeAsync(); _connection = null;
        }
        if (_process is not null)
        {
            try { if (!_process.HasExited) _process.Kill(true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            _process.Dispose(); _process = null;
        }
    }
}
