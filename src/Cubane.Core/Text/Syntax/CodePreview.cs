using TextMateSharp.Grammars;
using TextMateSharp.Registry;

namespace Cubane.Core.Text.Syntax;

public readonly record struct CodeSpan(int Start, int Length, string Role);

/// <summary>Portées TextMate pour les extraits en lecture seule. La source reste intacte.</summary>
public static class CodePreview
{
    private static readonly Lazy<SyntaxRegistry> Languages = new(() => new());
    private static readonly Lazy<Registry> Grammars = new(() => new(Languages.Value));
    private static readonly SemaphoreSlim Gate = new(1);

    public static async Task<IReadOnlyList<CodeSpan>> AnalyzeAsync(string text, string? language, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(language) || text.Length is 0 or > 32768) return [];
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try { return await Task.Run(() => Analyze(text, language, token), token).ConfigureAwait(false); }
        finally { Gate.Release(); }
    }

    private static List<CodeSpan> Analyze(string text, string language, CancellationToken token)
    {
        var id = language.Trim().Split(' ', 2)[0].ToLowerInvariant();
        id = id switch
        {
            "c#" or "cs" => "csharp", "c++" => "cpp", "js" => "javascript", "ts" => "typescript",
            "py" => "python", "sh" or "bash" or "zsh" => "shellscript", "ps1" or "pwsh" => "powershell",
            "md" => "markdown", _ => id
        };
        var syntax = Languages.Value.ById(id) ?? Languages.Value.ForFile("code." + id);
        if (syntax is null || Grammars.Value.LoadGrammar(syntax.ScopeName) is not { } grammar) return [];
        List<CodeSpan> result = [];
        IStateStack? state = null;
        int offset = 0;
        foreach (var raw in text.Split('\n'))
        {
            token.ThrowIfCancellationRequested();
            var line = raw.TrimEnd('\r');
            if (line.Length > 4096) return [];
            var parsed = grammar.TokenizeLine(line, state, TimeSpan.FromMilliseconds(50));
            state = parsed.RuleStack;
            foreach (var item in parsed.Tokens)
            {
                var length = Math.Min(line.Length, item.EndIndex) - item.StartIndex;
                if (length <= 0) continue;
                for (int i = item.Scopes.Count - 1; i >= 0; i--)
                {
                    var scope = item.Scopes[i];
                    string? role = scope.Split('.', 2)[0] switch
                    {
                        "comment" => "Comment", "string" => "String", "constant" => "Constant",
                        "storage" or "keyword" => "Keyword", "entity" or "support" => "Name", _ => null
                    };
                    if (role is null) continue;
                    result.Add(new(offset + item.StartIndex, length, role));
                    if (result.Count > 1200) return [];
                    break;
                }
            }
            offset += raw.Length + 1;
        }
        return result;
    }
}
