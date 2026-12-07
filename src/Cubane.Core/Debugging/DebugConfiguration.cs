using System.Text.Json;
using System.Text.Json.Nodes;

namespace Cubane.Core.Debugging;

public sealed record DebugConfiguration(string Name, string Adapter, IReadOnlyList<string> Arguments, string Request, JsonObject Configuration);
public static class DebugConfigurations
{
    public static string PathOf(string root) => Path.Combine(root, ".cubane", "debug.json");
    public static IReadOnlyList<DebugConfiguration> Load(string root)
    {
        if (!File.Exists(PathOf(root))) return [];
        var file = new FileInfo(PathOf(root)); if (file.Length > 512 * 1024) throw new IOException("Configuration de débogage trop volumineuse.");
        var json = JsonNode.Parse(File.ReadAllText(file.FullName), documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (json?["schemaVersion"]?.GetValue<int>() != 1) throw new IOException("Version de configuration de débogage non prise en charge.");
        var result = new List<DebugConfiguration>();
        foreach (var item in (json["configurations"] as JsonArray ?? []).Take(30).OfType<JsonObject>())
        {
            var adapter = item["adapter"]?.GetValue<string>() ?? "";
            var request = item["request"]?.GetValue<string>() ?? "launch";
            if (string.IsNullOrWhiteSpace(adapter)) throw new IOException("Renseignez « adapter » : chemin ou commande de l’adaptateur DAP stdio installé.");
            if (request is not ("launch" or "attach")) throw new IOException("La requête doit être launch ou attach.");
            result.Add(new(item["name"]?.GetValue<string>() ?? adapter, adapter.Replace("${workspaceFolder}", root),
                (item["args"] as JsonArray ?? []).Select(n => (n?.GetValue<string>() ?? "").Replace("${workspaceFolder}", root)).ToList(), request,
                (JsonObject)(item["configuration"]?.DeepClone() ?? new JsonObject())));
        }
        return result;
    }
    public static bool CreateTemplate(string root)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf(root))!);
        try
        {
            using var stream = new FileStream(PathOf(root), FileMode.CreateNew, FileAccess.Write);
            JsonSerializer.Serialize(stream, new { schemaVersion = 1, configurations = new[] { new { name = "Mon programme", adapter = "", args = Array.Empty<string>(), request = "launch",
                configuration = new { program = "${workspaceFolder}/chemin/vers/programme", cwd = "${workspaceFolder}", console = "internalConsole" } } } }, new JsonSerializerOptions { WriteIndented = true });
            return true;
        }
        catch (IOException) when (File.Exists(PathOf(root))) { return false; }
    }
    public static JsonObject Expand(JsonObject configuration, string root)
    {
        JsonNode? Walk(JsonNode? node) => node switch
        {
            JsonObject obj => new JsonObject(obj.Select(p => KeyValuePair.Create(p.Key, Walk(p.Value)))),
            JsonArray array => new JsonArray(array.Select(Walk).ToArray()),
            JsonValue value when value.TryGetValue<string>(out var text) => JsonValue.Create(text.Replace("${workspaceFolder}", root)),
            _ => node?.DeepClone(),
        };
        var result = (JsonObject)Walk(configuration)!;
        return result;
    }
}
