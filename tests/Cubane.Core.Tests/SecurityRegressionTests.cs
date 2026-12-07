using System.Text;
using System.Text.Json;
using Cubane.Core.Agents;
using Cubane.Core.Lsp;
using Cubane.Core.Projects;
using Cubane.Core.Terminal;
using Cubane.Core.Versioning;

namespace Cubane.Core.Tests;

public class SecurityRegressionTests
{
    [Theory]
    [InlineData("dev & echo injecte")]
    [InlineData("dev; echo injecte")]
    [InlineData("$(echo injecte)")]
    [InlineData("%COMSPEC%")]
    [InlineData("--help")]
    [InlineData("dev\necho injecte")]
    public void ManifestKeysCannotInjectShellCommandsOrRunnerOptions(string key)
    {
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File("package.json"), JsonSerializer.Serialize(new { scripts = new Dictionary<string, string> { [key] = "echo x", ["test:unit"] = "echo ok" } }));
        var commands = ProjectCommands.Detect(dir.Path);
        Assert.DoesNotContain(commands, c => c.Name.Contains(key, StringComparison.Ordinal));
        Assert.Contains(commands, c => c.CommandLine == "npm run test:unit");
    }

    [Fact]
    public async Task ProjectFilenameIsPassedLiterallyToShell()
    {
        if (OperatingSystem.IsWindows()) return; // Windows ne permet pas ces noms de fichiers.
        using var dir = new TempDirectory();
        const string name = "$(touch INJECTION)`touch INJECTION2`\".csproj";
        File.WriteAllText(dir.File(name), "<Project><OutputType>Exe</OutputType></Project>");
        var command = Assert.Single(ProjectCommands.Detect(dir.Path), c => c.Group == CommandGroup.Run);
        var output = new StringBuilder();
        // Remplacer uniquement le compilateur par une fonction affichant ses arguments.
        command = command with { CommandLine = "dotnet() { printf '%s\\n' \"$@\"; }; " + command.CommandLine };
        using var run = CommandRun.Start(command, dir.Path, (line, _) => output.AppendLine(line));
        Assert.Equal(0, await run.Completion.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Contains(name, output.ToString());
        Assert.False(File.Exists(dir.File("INJECTION")));
        Assert.False(File.Exists(dir.File("INJECTION2")));
    }

    [Theory]
    [InlineData("%COMSPEC%.csproj")]
    [InlineData("!VARIABLE!.csproj")]
    public void WindowsDetectionOmitsPathsExpandedByCmd(string name)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File(name), "<Project><OutputType>Exe</OutputType></Project>");
        Assert.DoesNotContain(ProjectCommands.Detect(dir.Path), c => c.Group == CommandGroup.Run);
    }

    [Theory]
    [InlineData("../fichier")]
    [InlineData("png/../../cible")]
    [InlineData("png\\cible")]
    [InlineData("png:flux")]
    public void AttachmentExtensionsCannotEscapeStore(string extension)
    {
        using var dir = new TempDirectory();
        var store = new AgentAttachmentStore(dir.File("attachments"));
        Assert.Throws<ArgumentException>(() => store.NewPath(extension));
        Assert.False(Directory.Exists(store.Directory));
    }

    [Fact]
    public void AttachmentDeletionDoesNotFollowDirectoryLinks()
    {
        if (OperatingSystem.IsWindows()) return; // Création de liens soumise aux privilèges Windows.
        using var dir = new TempDirectory();
        var store = new AgentAttachmentStore(dir.File("attachments"));
        Directory.CreateDirectory(store.Directory);
        var outside = dir.File("originals"); Directory.CreateDirectory(outside);
        var original = Path.Combine(outside, "preuve.txt"); File.WriteAllText(original, "à conserver");
        var link = Path.Combine(store.Directory, "detour.files"); Directory.CreateSymbolicLink(link, outside);
        try
        {
            var target = Path.Combine(link, "preuve.txt");
            Assert.False(store.Owns(target)); store.Delete([target]);
            Assert.Equal("à conserver", File.ReadAllText(original));
        }
        finally { Directory.Delete(link); }
    }

    [Theory]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("file:///tmp/test.exe", false)]
    [InlineData("ms-msdt:/id/test", false)]
    [InlineData("https://example.invalid/", true)]
    [InlineData("http://localhost:3000/", true)]
    public void PreviewCannotInvokeArbitraryProtocolHandlers(string uri, bool allowed) =>
        Assert.Equal(allowed, PreviewAddress.CanOpenExternal(new Uri(uri)));

    [Theory]
    [InlineData("ms-msdt:/id/test", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("about:blank", true)]
    [InlineData("file:///tmp/index.html", true)]
    [InlineData("https://example.invalid/", true)]
    public void EmbeddedPreviewRejectsExternalProtocols(string uri, bool allowed) =>
        Assert.Equal(allowed, PreviewAddress.CanNavigate(new Uri(uri)));

    [Theory]
    [InlineData("%COMSPEC%")]
    [InlineData("bonjour\" & echo injecte")]
    [InlineData("!VARIABLE!")]
    [InlineData("a\nb")]
    public void WindowsBatchLaunchRejectsSecondShellExpansion(string argument) =>
        Assert.Throws<ArgumentException>(() => ExternalTerminal.CreateWindowsStartInfo("npm.cmd", [argument], ".", "Titre"));

    [Fact]
    public void WindowsTerminalUsesEncodedLiterals()
    {
        var info = ExternalTerminal.CreateWindowsStartInfo("outil.exe", ["l'utilisateur; $(echo injecte)"], ".", "Titre'; echo injecte; '");
        var script = Encoding.Unicode.GetString(Convert.FromBase64String(info.Arguments.Split(' ')[^1]));
        Assert.Contains("'l''utilisateur; $(echo injecte)'", script);
        Assert.Contains("'Titre''; echo injecte; '''", script);
        Assert.Contains("-NoProfile", info.Arguments);
        Assert.DoesNotContain("cmd", Path.GetFileName(info.FileName));
    }

    [Fact]
    public async Task WindowsEncodedCommandDoesNotEvaluateArgumentOrTitle()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var dir = new TempDirectory();
        var marker = dir.File("INJECTION").Replace("'", "''");
        var payload = "'; [IO.File]::WriteAllText('" + marker + "','injected'); '";
        // Write-Output permet d'observer le littéral évalué par PowerShell sans autre exécutable ni fenêtre.
        var info = ExternalTerminal.CreateWindowsStartInfo("Write-Output", [payload], dir.Path, payload);
        info.UseShellExecute = false; info.CreateNoWindow = true;
        info.Arguments = info.Arguments.Replace("-NoExit ", "");
        info.RedirectStandardOutput = true; info.RedirectStandardError = true;
        using var process = System.Diagnostics.Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15)); }
        finally { if (!process.HasExited) process.Kill(true); }
        Assert.Equal(0, process.ExitCode);
        Assert.Contains(payload, await stdout);
        Assert.False(File.Exists(dir.File("INJECTION")), await stderr);
    }

    [Theory]
    [InlineData("Content-Length: 2147483647\r\n\r\n")]
    [InlineData("Content-Length: -2\r\n\r\n")]
    [InlineData("Content-Length: x\r\n\r\n")]
    [InlineData("Content-Length: 2\r\nContent-Length: 3\r\n\r\n")]
    public async Task LspRejectsInvalidLengthsBeforeAllocating(string header)
    {
        using var input = new MemoryStream(Encoding.ASCII.GetBytes(header));
        using var output = new MemoryStream();
        await using var connection = new JsonRpcConnection(input, output);
        var closed = new TaskCompletionSource<Exception?>();
        connection.Closed += error => closed.TrySetResult(error);
        connection.Start();
        Assert.IsType<IOException>(await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task MalformedLspErrorDoesNotLeaveRequestPending()
    {
        var body = Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":\"invalide\"}}");
        using var input = new MemoryStream(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n").Concat(body).ToArray());
        using var output = new MemoryStream();
        await using var connection = new JsonRpcConnection(input, output);
        var request = connection.RequestAsync("test", null);
        connection.Start();
        await Assert.ThrowsAsync<JsonRpcException>(() => request.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task GitStatusDoesNotExecuteRepositoryFsmonitor()
    {
        using var dir = new TempDirectory();
        async Task Git(params string[] args)
        {
            var result = await CliProcess.RunAsync("git", ["-C", dir.Path, .. args], TimeSpan.FromSeconds(10));
            Assert.Equal(0, result.ExitCode);
        }
        await Git("init", "--initial-branch=main");
        File.WriteAllText(dir.File("surveillant"), "#!/bin/sh\ntouch INJECTION\n");
        await Git("config", "core.fsmonitor", "sh surveillant");
        _ = await new GitRepository().StatusAsync(dir.Path);
        Assert.False(File.Exists(dir.File("INJECTION")));
        // Contrôle positif : la même configuration serait bien exécutée par Git sans la protection.
        await Git("status", "--porcelain");
        Assert.True(File.Exists(dir.File("INJECTION")));
    }
}
