using Cubane.Core.Agents;
using Cubane.Core.Workspace;

namespace Cubane.Core.Tests;

public class DevelopmentRecapTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static DateTimeOffset At(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0, TimeSpan.Zero);

    private static readonly string ProjectA = Path.Combine(Path.GetTempPath(), "boutique");
    private static readonly string ProjectB = Path.Combine(Path.GetTempPath(), "api");

    private static AgentSessionRecord Conversation(string id, string title, string folder, params (DateTimeOffset Time, string Prompt, bool? Ok, string[] Files)[] turns)
    {
        var r = new AgentSessionRecord { Id = id, Title = title, ProviderId = "claude-code", WorkingDirectory = folder };
        foreach (var (time, prompt, ok, files) in turns)
        {
            r.Events.Add(new UserPromptEvent(prompt) { Time = time });
            r.Events.Add(new AssistantTextEvent("## Fait\nJ'ai corrigé le fichier.") { Time = time });
            if (files.Length > 0)
                // « +chemin » : fichier créé ; sinon modifié.
                r.Events.Add(new FilesChangedEvent(files.Select(f => f.StartsWith('+')
                    ? new FileChange(f[1..], FileChangeKind.Created)
                    : new FileChange(f, FileChangeKind.Modified)).ToList(), false, []) { Time = time });
            if (ok is { } success)
                r.Events.Add(new TurnCompletedEvent(!success, "ok", 0.5, 60_000, 2, [], null) { Usage = new TokenUsage(1000, 500), Time = time.AddMinutes(1) });
        }
        return r;
    }

    [Fact]
    public void Periods_DayAndWeek()
    {
        var day = RecapPeriod.Day(new DateOnly(2026, 12, 1), Utc);
        Assert.Equal(At(1, 0), day.Start);
        Assert.Equal(At(2, 0), day.End);
        Assert.Equal("2026-12-01", day.FileStem);

        var week = RecapPeriod.Week(new DateOnly(2026, 12, 3), Utc); // jeudi
        Assert.Equal(new DateOnly(2026, 11, 30), week.FirstDay); // lundi
        Assert.Equal(new DateOnly(2026, 12, 6), week.LastDay);
        Assert.Equal("2026-S49", week.FileStem);
        Assert.Contains("semaine 49", week.Label);
        Assert.Equal(new DateOnly(2026, 11, 30), RecapPeriod.Week(new DateOnly(2026, 11, 30), Utc).FirstDay);
        Assert.Equal(new DateOnly(2026, 11, 30), RecapPeriod.Week(new DateOnly(2026, 12, 6), Utc).FirstDay); // dimanche
    }

    [Fact]
    public void Build_Day_KeepsOnlyTurnsOfThePeriod_GroupedByProject()
    {
        var records = new[]
        {
            Conversation("a1", "[Boutique] Panier", ProjectA,
                (At(1, 9), "Ajoute le panier", true, ["+src/Cart.cs"]),
                (At(1, 10), "Corrige le total", false, ["src/Cart.cs"])),
            Conversation("a0", "Ancienne", ProjectA, (At(2, 9), "Demain", true, [])),
            Conversation("b1", "Routes", ProjectB, (At(1, 11), "Ajoute la route", null, ["api/routes.ts"])),
        };
        var recap = DevelopmentRecap.Build(records, RecapPeriod.Day(new DateOnly(2026, 12, 1), Utc),
            p => p == ProjectA ? "Boutique" : "API", zone: Utc);

        Assert.Equal(2, recap.Projects.Count);
        Assert.Equal("Boutique", recap.Projects[0].Name); // le plus actif d'abord
        var cart = Assert.Single(recap.Projects[0].Conversations);
        Assert.Equal(2, cart.Turns.Count);
        Assert.Equal(RecapTurnOutcome.Failed, cart.Turns[1].Outcome);
        Assert.Equal("J'ai corrigé le fichier.", cart.Turns[0].Answer); // la phrase plutôt que le titre « ## Fait »
        var file = Assert.Single(cart.Files);
        Assert.Equal(FileChangeKind.Created, file.Kind); // créé puis modifié dans la journée
        Assert.Equal(RecapTurnOutcome.Unfinished, recap.Projects[1].Conversations[0].Turns[0].Outcome);
    }

    [Fact]
    public void Build_ProjectFilter()
    {
        var records = new[]
        {
            Conversation("a1", "Panier", ProjectA, (At(1, 9), "x", true, [])),
            Conversation("b1", "Routes", ProjectB, (At(1, 9), "y", true, [])),
            new AgentSessionRecord { Id = "s1", Title = "Hors", IsStandalone = true, WorkingDirectory = ProjectA, Events = [new UserPromptEvent("z") { Time = At(1, 9) }] },
        };
        var recap = DevelopmentRecap.Build(records, RecapPeriod.Day(new DateOnly(2026, 12, 1), Utc), projectFilter: ProjectA, zone: Utc);
        Assert.Equal("Panier", Assert.Single(Assert.Single(recap.Projects).Conversations).Title);

        var all = DevelopmentRecap.Build(records, RecapPeriod.Day(new DateOnly(2026, 12, 1), Utc), zone: Utc);
        Assert.Equal(3, all.Projects.Count);
        Assert.True(all.Projects[^1].IsStandalone); // « Hors projet » en dernier
    }

    [Fact]
    public void Week_HasSevenDaysAndDailyTable()
    {
        var records = new[]
        {
            Conversation("a1", "Panier", ProjectA, (At(1, 9), "Mardi", true, ["a.cs"]), (At(3, 9), "Jeudi", true, ["b.cs"])),
        };
        var recap = DevelopmentRecap.Build(records, RecapPeriod.Week(new DateOnly(2026, 12, 1), Utc), _ => "Boutique", zone: Utc);
        Assert.Equal(7, recap.Days.Count);
        Assert.Equal(1, recap.Days[1].Turns); // mardi 1er
        Assert.Equal(1, recap.Days[3].Turns); // jeudi 3
        Assert.Equal(0, recap.Days[0].Turns);

        var md = recap.ToMarkdown(now: At(6, 18));
        Assert.StartsWith("# Récapitulatif de la semaine", md);
        Assert.Contains("## Jour par jour", md);
        Assert.Contains("## Boutique", md);
        Assert.Contains("### Panier", md);
        Assert.Contains("Mardi", md);
        Assert.Contains("Modifié `a.cs`", md);
        Assert.Contains("Fichiers touchés : 2 (2 modifiés)", md);
        Assert.Contains("2 demandes", md);
    }

    [Fact]
    public void Markdown_Day_FlagsWhatNeedsAttention_AndRedactsSecrets()
    {
        var records = new[]
        {
            Conversation("a1", "Panier", ProjectA,
                (At(1, 9), "Utilise la clé sk-ant-api03-ABCDEFGHIJKLMNOPQRSTUVWXYZabcdef0123456789", false, []),
                (At(1, 10), "Relance", null, [])),
        };
        var md = DevelopmentRecap.Build(records, RecapPeriod.Day(new DateOnly(2026, 12, 1), Utc), _ => "Boutique", zone: Utc)
            .ToMarkdown("Boutique", At(1, 18));
        Assert.StartsWith("# Récapitulatif du jour — Boutique", md);
        Assert.Contains("✗ échec", md);
        Assert.Contains("⏸ sans fin enregistrée", md);
        Assert.Contains("À reprendre", md);
        Assert.DoesNotContain("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdef0123456789", md);
        Assert.DoesNotContain("## Jour par jour", md);
    }

    [Fact]
    public void Markdown_Empty()
    {
        var md = DevelopmentRecap.Build([], RecapPeriod.Day(new DateOnly(2026, 12, 1), Utc), zone: Utc).ToMarkdown();
        Assert.Contains("Aucune demande", md);
    }

    [Fact]
    public void TurnsOf_ImageOnlyPrompt()
    {
        var r = new AgentSessionRecord { Events = [new UserPromptEvent("") { Images = ["a.png", "b.png"], Time = At(1, 9) }] };
        Assert.Equal("(images)", Assert.Single(DevelopmentRecap.TurnsOf(r)).Prompt);
    }
}
