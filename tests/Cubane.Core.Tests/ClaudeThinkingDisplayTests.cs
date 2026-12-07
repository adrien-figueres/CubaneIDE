using System.Runtime.Versioning;
using Cubane.Core.Agents;
using Cubane.Core.Agents.ClaudeCode;

namespace Cubane.Core.Tests;

/// <summary>
/// Option « --thinking-display summarized » (résumé de la réflexion) et outils de tâches : ajoutés à chaque tour, avec
/// repli si la version installée refuse l'option.
/// </summary>
public class ClaudeThinkingDisplayTests
{
    [Fact]
    public void Arguments_AddThinkingDisplayOnlyWhenAsked()
    {
        var detection = new ProviderDetection { Installed = true, ExecutablePath = "claude" };
        var request = new AgentTurnRequest { WorkingDirectory = ".", Prompt = "x" };
        Assert.DoesNotContain(ClaudeCodeProvider.ThinkingDisplayOption, ClaudeCodeProvider.BuildArguments(request, detection));
        var args = ClaudeCodeProvider.BuildArguments(request, detection, thinkingSummaries: true);
        var at = args.IndexOf(ClaudeCodeProvider.ThinkingDisplayOption);
        Assert.Equal("summarized", args[at + 1]);
    }

    [Fact]
    public void Arguments_AddTaskListHintOnlyWhenTheCliSupportsIt()
    {
        var request = new AgentTurnRequest { WorkingDirectory = ".", Prompt = "x" };
        var without = new ProviderDetection { Installed = true, ExecutablePath = "claude" };
        Assert.DoesNotContain("--append-system-prompt", ClaudeCodeProvider.BuildArguments(request, without));
        var with = without with { Features = new HashSet<string> { ClaudeCodeProvider.FeatureAppendSystemPrompt } };
        var args = ClaudeCodeProvider.BuildArguments(request, with);
        Assert.Equal(ClaudeCodeProvider.TaskListHint, args[args.IndexOf("--append-system-prompt") + 1]);
        Assert.Contains("TaskCreate", ClaudeCodeProvider.TaskListHint);

        // Réglage désactivé : pas de consigne, même si la CLI l'accepte.
        Assert.DoesNotContain("--append-system-prompt", ClaudeCodeProvider.BuildArguments(request with { TaskListHint = false }, with));
    }

    [Fact]
    public void Setting_IsOnByDefault_AndOldSettingsFilesKeepItOn()
    {
        Assert.True(new Cubane.Core.Settings.AppSettings().AgentTaskListHint);
        var old = System.Text.Json.JsonSerializer.Deserialize<Cubane.Core.Settings.AppSettings>("""{"AgentProviderId":"claude-code"}""")!;
        Assert.True(old.AgentTaskListHint);
        var off = System.Text.Json.JsonSerializer.Deserialize<Cubane.Core.Settings.AppSettings>("""{"AgentTaskListHint":false}""")!;
        Assert.False(off.AgentTaskListHint);
    }

    [Theory]
    [InlineData(1, "error: unknown option '--thinking-display'", true)]
    [InlineData(1, "error: option '--thinking-display <display>' argument 'summarized' is invalid.", true)]
    [InlineData(1, "error: unknown option '--autre'", false)]
    [InlineData(0, "error: unknown option '--thinking-display'", false)]
    [InlineData(1, "Authentication failed", false)]
    public void Rejection_IsRecognisedOnlyForThisOption(int exitCode, string stderr, bool expected) =>
        Assert.Equal(expected, ClaudeCodeProvider.IsThinkingDisplayRejection(exitCode, stderr));

    /// <summary>
    /// Fausse CLI : refuse « --thinking-display » si <paramref name="reject"/>, sinon renvoie un tour minimal dont le
    /// texte rapporte la valeur de la variable des outils de tâches et la présence de l'option.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private static string FakeClaude(string dir, bool reject)
    {
        var path = Path.Combine(dir, "claude");
        File.WriteAllText(path, $$$"""
            #!/bin/sh
            opt=non
            for a in "$@"; do [ "$a" = "--thinking-display" ] && opt=oui; done
            if [ "$opt" = oui ] && [ "{{{(reject ? "1" : "0")}}}" = 1 ]; then
              echo "error: unknown option '--thinking-display'" >&2
              exit 1
            fi
            cat > /dev/null
            echo '{"type":"system","subtype":"init","session_id":"s1"}'
            echo "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"todo=$CLAUDE_CODE_ENABLE_TODO_TOOLS option=$opt\"}]}}"
            echo '{"type":"result","subtype":"success","is_error":false,"result":"ok","duration_ms":1,"num_turns":1}'

            """.Replace("\r\n", "\n"));
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private static async Task<List<AgentEvent>> Turn(string exe, string version)
    {
        var provider = new ClaudeCodeProvider(() => exe);
        var detection = new ProviderDetection { Installed = true, ExecutablePath = exe, Version = version };
        var events = new List<AgentEvent>();
        await foreach (var e in provider.RunTurnAsync(detection, new AgentTurnRequest { WorkingDirectory = Path.GetDirectoryName(exe)!, Prompt = "x" }))
            events.Add(e);
        return events;
    }

    [Fact]
    public async Task RejectedOption_TurnIsReplayedWithout_AndRememberedForThatVersion()
    {
        if (OperatingSystem.IsWindows())
            return; // script shell : vérifié sous Linux (WSL)
        var dir = Directory.CreateTempSubdirectory("cubane-claude-").FullName;
        try
        {
            var exe = FakeClaude(dir, reject: true);
            var version = Guid.NewGuid().ToString("N");
            var first = await Turn(exe, version);
            Assert.Contains(first, e => e is AgentNoticeEvent n && n.Message.Contains("--thinking-display"));
            Assert.Equal("todo=1 option=non", Assert.Single(first.OfType<AssistantTextEvent>()).Text);
            Assert.DoesNotContain(first, e => e is AgentErrorEvent);
            Assert.Single(first.OfType<TurnCompletedEvent>());

            // Tour suivant : l'option n'est plus tentée, sans nouvel avis.
            var second = await Turn(exe, version);
            Assert.DoesNotContain(second, e => e is AgentNoticeEvent);
            Assert.Equal("todo=1 option=non", Assert.Single(second.OfType<AssistantTextEvent>()).Text);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task AcceptedOption_IsSent_WithTodoToolsVariable()
    {
        if (OperatingSystem.IsWindows())
            return; // script shell : vérifié sous Linux (WSL)
        var dir = Directory.CreateTempSubdirectory("cubane-claude-").FullName;
        try
        {
            var events = await Turn(FakeClaude(dir, reject: false), Guid.NewGuid().ToString("N"));
            Assert.Equal("todo=1 option=oui", Assert.Single(events.OfType<AssistantTextEvent>()).Text);
            Assert.DoesNotContain(events, e => e is AgentNoticeEvent or AgentErrorEvent);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
