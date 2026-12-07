using System.Text.RegularExpressions;

namespace Cubane.Core.Agents;

/// <summary>
/// Masque les secrets courants avant écriture dans l'historique ou les journaux.
/// Heuristique : réduit le risque sans garantir l'absence de tout secret.
/// </summary>
public static partial class SecretRedactor
{
    public const string Mask = "«secret masqué»";
    private static readonly string JsonMask = System.Text.Json.JsonEncodedText.Encode(Mask).ToString();

    public static string Redact(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;
        text = KnownTokenRegex().Replace(text, Mask);
        text = AssignmentRegex().Replace(text, m => text.AsSpan(m.Groups["value"].Index).StartsWith(Mask) ||
            text.AsSpan(m.Groups["value"].Index).StartsWith(JsonMask)
            ? m.Value : m.Groups["key"].Value + m.Groups["sep"].Value + Mask);
        text = BearerRegex().Replace(text, "Bearer " + Mask);
        text = PrivateKeyRegex().Replace(text, Mask);
        return text;
    }

    /// <summary>Masquage destiné aux comparaisons : conserve les fins de ligne et donc leurs numéros.</summary>
    public static string RedactCode(string text)
    {
        text = PrivateKeyRegex().Replace(text, match =>
            Regex.Replace(match.Value, @"[^\r\n]+", Mask));
        return Redact(text);
    }

    // Jetons à préfixe reconnaissable : Anthropic, OpenAI, GitHub, Google, AWS, Slack, JWT.
    [GeneratedRegex(@"\b(sk-ant-[A-Za-z0-9_\-]{10,}|sk-(proj-)?[A-Za-z0-9_\-]{20,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|AIza[0-9A-Za-z_\-]{30,}|AKIA[0-9A-Z]{16}|xox[baprs]-[A-Za-z0-9\-]{10,}|eyJ[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,})")]
    private static partial Regex KnownTokenRegex();

    // « API_KEY=valeur », « "password": "valeur" », « token: valeur »…
    [GeneratedRegex(@"(?<key>\b[\w\-]*(api[_\-]?key|secret|password|passwd|token|access[_\-]?key)[\w\-]*\b[""']?)(?<sep>\s*[:=]\s*[""']?)(?<value>[^\s""',;}{]{6,})", RegexOptions.IgnoreCase)]
    private static partial Regex AssignmentRegex();

    [GeneratedRegex(@"\bBearer\s+[A-Za-z0-9_\-\.=]{10,}", RegexOptions.IgnoreCase)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z ]*PRIVATE KEY-----")]
    private static partial Regex PrivateKeyRegex();
}
