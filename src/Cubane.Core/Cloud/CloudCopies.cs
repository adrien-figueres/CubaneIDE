using System.Text.Json;
using System.Text.RegularExpressions;
using Cubane.Core.Agents;
using Cubane.Core.Files;

namespace Cubane.Core.Cloud;

/// <summary>
/// Copies des conversations dont l'utilisateur a demandé la conservation sur le serveur. Un dossier par appareil ; la
/// révision est dans le nom du fichier.
/// </summary>
public sealed partial class CloudCopies(string directory)
{
    private const string TreeFile = "tree.json";

    // Les identifiants viennent du réseau : rien d'autre qu'un GUID n'entre dans un chemin.
    private string Folder(string deviceId) => RemoteChannel.IsId(deviceId)
        ? Path.Combine(directory, deviceId) : throw new InvalidDataException("Appareil invalide.");

    private IEnumerable<(string Id, string Revision, string Path)> Files(string deviceId)
    {
        var folder = Folder(deviceId);
        if (!Directory.Exists(folder)) yield break;
        foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
            if (Path.GetFileNameWithoutExtension(path).Split('.') is [var id, var revision] && RemoteChannel.IsId(id))
                yield return (id, revision, path);
    }

    public bool Has(string deviceId) => File.Exists(Path.Combine(Folder(deviceId), TreeFile));

    public Dictionary<string, string> Known(string deviceId)
    {
        var known = new Dictionary<string, string>();
        foreach (var file in Files(deviceId)) known[file.Id] = file.Revision;
        return known;
    }

    public Task SaveTreeAsync(string deviceId, JsonElement tree)
    {
        var nodes = tree.Deserialize<ConversationNode[]>() ?? throw new InvalidDataException("Arborescence invalide.");
        return AtomicFile.WriteAllBytesAsync(Path.Combine(Folder(deviceId), TreeFile), JsonSerializer.SerializeToUtf8Bytes(nodes));
    }

    public IReadOnlyList<ConversationNode> ReadTree(string deviceId) =>
        JsonSerializer.Deserialize<ConversationNode[]>(File.ReadAllBytes(Path.Combine(Folder(deviceId), TreeFile))) ?? [];

    public async Task SaveAsync(string deviceId, CloudCopy copy)
    {
        if (!RemoteChannel.IsId(copy.Conversation) || copy.Revision is null || !Revision().IsMatch(copy.Revision) || copy.Page?.Messages is null)
            throw new InvalidDataException("Copie invalide.");
        var path = Path.Combine(Folder(deviceId), $"{copy.Conversation}.{copy.Revision}.json");
        await AtomicFile.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(copy.Page)).ConfigureAwait(false);
        foreach (var old in Files(deviceId).Where(f => f.Id == copy.Conversation && f.Revision != copy.Revision).ToArray()) File.Delete(old.Path);
    }

    public CloudPage? Read(string deviceId, string conversation, int before, int limit)
    {
        var file = Files(deviceId).FirstOrDefault(f => f.Id == conversation);
        if (file.Path is null || JsonSerializer.Deserialize<ConversationPage>(File.ReadAllBytes(file.Path)) is not { } page) return null;
        return new(file.Revision, page.Slice(before, limit));
    }

    public void Drop(string deviceId, string conversation)
    {
        foreach (var file in Files(deviceId).Where(f => f.Id == conversation).ToArray()) File.Delete(file.Path);
    }

    public void Delete(string deviceId)
    {
        var folder = Folder(deviceId);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    [GeneratedRegex(@"\A[0-9a-f]{1,16}-[0-9a-f]{1,16}\z")]
    private static partial Regex Revision();
}
