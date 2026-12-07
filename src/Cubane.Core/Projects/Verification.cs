using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cubane.Core.Agents;
using Cubane.Core.Files;
using Cubane.Core.Workspace;

namespace Cubane.Core.Projects;

public enum VerificationSource { Cubane, Cli, LanguageServer }
public enum VerificationStatus { Running, Succeeded, Failed, Cancelled, Unconfirmed, Snapshot }
public enum TurnFileRelation { Matches, Different, Unknown }
public sealed record VerificationDiagnostic(string Path, int Line, int Column, string Severity, string Message);
public sealed record VerificationResult(string Id, VerificationSource Source, string Name, string Root,
    string Command, string WorkingDirectory, VerificationStatus Status, DateTimeOffset Started)
{
    public int? ExitCode { get; init; }
    public long DurationMs { get; init; }
    public string Output { get; init; } = "";
    public bool OutputTruncated { get; init; }
    public IReadOnlyList<VerificationDiagnostic> Diagnostics { get; init; } = [];
    public string? WorkspaceDigest { get; init; }
    public bool Partial { get; init; }
    public bool ChangedDuringRun { get; init; }
    public TurnFileRelation Relation { get; init; } = TurnFileRelation.Unknown;
}

public static partial class VerificationDiagnostics
{
    public static VerificationDiagnostic? Parse(string text, string cwd)
    {
        text = CommandRun.StripAnsi(text);
        var match = DotNet().Match(text);
        if (!match.Success) match = Colon().Match(text);
        if (!match.Success || !int.TryParse(match.Groups["line"].Value, out var line) || line < 1) return null;
        var column = int.TryParse(match.Groups["column"].Value, out var c) && c > 0 ? c : 1;
        try
        {
            var path = Path.GetFullPath(match.Groups["path"].Value.Trim(), cwd);
            return new(path, line, column, match.Groups["severity"].Value.ToLowerInvariant(), SecretRedactor.Redact(match.Groups["message"].Value));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return null; }
    }
    [GeneratedRegex(@"^\s*(?<path>.+?)\((?<line>\d+),(?<column>\d+)(?:,\d+,\d+)?\)\s*:\s*(?<severity>error|warning)\b\s*(?<message>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex DotNet();
    [GeneratedRegex(@"^\s*(?<path>.+?):(?<line>\d+)(?::(?<column>\d+))?\s*:\s*(?<severity>error|warning)\b\s*:?\s*(?<message>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex Colon();
}

public static class VerificationRunner
{
    public static Task<(string Digest, bool Partial)> FingerprintAsync(string root) => Task.Run(() =>
        ProjectSnapshot.Capture(root, captureContent: true, contentBudgetBytes: 0).GetDigest());

    public static async Task<TurnFileRelation> RelationAsync(IReadOnlyList<FileChange> files, string root)
    {
        if (files.Count == 0) return TurnFileRelation.Unknown;
        var unknown = false;
        foreach (var file in files)
        {
            var path = file.FullPath ?? Path.GetFullPath(file.RelativePath, root);
            if (file.Kind == FileChangeKind.Deleted)
            { if (File.Exists(path) || Directory.Exists(path)) return TurnFileRelation.Different; continue; }
            if (!File.Exists(path)) return TurnFileRelation.Different;
            if (file.AfterHash is null) { unknown = true; continue; }
            await using var stream = File.OpenRead(path);
            var buffer = new byte[ProjectSnapshot.MaxContentBytes + 1];
            var count = await stream.ReadAtLeastAsync(buffer, buffer.Length, false);
            if (count > ProjectSnapshot.MaxContentBytes || Convert.ToHexString(SHA256.HashData(buffer.AsSpan(0, count))) != file.AfterHash)
                return TurnFileRelation.Different;
        }
        return unknown ? TurnFileRelation.Unknown : TurnFileRelation.Matches;
    }

    public static async Task<VerificationResult> RunAsync(ProjectCommand command, string root, VerificationResult started,
        CancellationToken ct, Action<string>? progress = null)
    {
        const int halfLog = 64_000;
        var head = new StringBuilder(); var tail = new StringBuilder();
        var diagnostics = new List<VerificationDiagnostic>();
        var logLock = new object();
        bool truncated = false;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var before = await FingerprintAsync(root);
            ct.ThrowIfCancellationRequested();
            using var run = CommandRun.Start(command, root, (line, stderr) =>
            {
                lock (logLock)
                {
                    var shortLine = line.Length > 20_000 ? line[..20_000] : line;
                    truncated |= shortLine.Length != line.Length;
                    var diagnostic = VerificationDiagnostics.Parse(shortLine, command.ResolveWorkingDirectory(root));
                    if (diagnostic is not null && diagnostics.Count < 200 && !diagnostics.Contains(diagnostic)) diagnostics.Add(diagnostic);
                    var text = (stderr ? "[stderr] " : "") + shortLine + "\n";
                    var take = Math.Min(halfLog - head.Length, text.Length);
                    if (take > 0) head.Append(text.AsSpan(0, take));
                    if (take < text.Length)
                    {
                        tail.Append(text.AsSpan(take));
                        if (tail.Length > halfLog) { tail.Remove(0, tail.Length - halfLog); truncated = true; }
                    }
                    progress?.Invoke(SecretRedactor.Redact(shortLine));
                }
            });
            using var registration = ct.Register(run.Stop);
            var code = await run.Completion;
            var after = await FingerprintAsync(root);
            string output;
            lock (logLock) output = SecretRedactor.Redact(head + (truncated ? "\n[… journal tronqué …]\n" : "") + tail.ToString());
            return started with
            {
                Status = ct.IsCancellationRequested || run.StopRequested ? VerificationStatus.Cancelled : code == 0 ? VerificationStatus.Succeeded : VerificationStatus.Failed,
                ExitCode = code, DurationMs = clock.ElapsedMilliseconds, Output = output, OutputTruncated = truncated,
                Diagnostics = diagnostics.ToList(), WorkspaceDigest = after.Digest,
                Partial = before.Partial || after.Partial || diagnostics.Count == 200, ChangedDuringRun = before.Digest != after.Digest,
            };
        }
        catch (OperationCanceledException) { return started with { Status = VerificationStatus.Cancelled, DurationMs = clock.ElapsedMilliseconds }; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException or NotSupportedException)
        { return started with { Status = VerificationStatus.Failed, DurationMs = clock.ElapsedMilliseconds, Output = SecretRedactor.Redact(ex.Message) }; }
    }
}
