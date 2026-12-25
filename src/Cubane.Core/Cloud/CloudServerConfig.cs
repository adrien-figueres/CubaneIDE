using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cubane.Core.Cloud;

/// <summary>Section « Remote » de remote.json, écrite par l'installeur et lue par le serveur.</summary>
public sealed class CloudServerConfig
{
    public const string FileName = "remote.json";
    public const int DefaultPort = 8765;

    public int Port { get; set; } = DefaultPort;
    /// <summary>Accepte les autres appareils ; exige un compte administrateur et un certificat.</summary>
    public bool Network { get; set; }
    /// <summary>Dans un conteneur, c'est la publication du port par Docker qui limite l'accès.</summary>
    public bool Container { get; set; }
    /// <summary>Nom du PFX, relatif au dossier de données. Absent : HTTP.</summary>
    public string? Certificate { get; set; }
    /// <summary>Noms acceptés dans l'adresse, en plus de l'adresse locale et des adresses IP.</summary>
    public string[] Hosts { get; set; } = [];
    public string? AdminUser { get; set; }
    public string? AdminPasswordHash { get; set; }
    /// <summary>Les nouvelles versions s'installent seules, la nuit. Affiché dans l'administration.</summary>
    public bool AutoUpdate { get; set; }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true
    };

    private sealed class Root { public CloudServerConfig? Remote { get; set; } }

    public string ToJson() => JsonSerializer.Serialize(new Root { Remote = this }, Options);

    public static CloudServerConfig? FromJson(string json) => JsonSerializer.Deserialize<Root>(json, Options)?.Remote;

    /// <summary>
    /// Refuse les noms inconnus : une page Web malveillante pourrait sinon faire pointer son propre nom vers ce serveur.
    /// Une adresse IP ne permet pas ce détournement.
    /// </summary>
    public bool AcceptsHost(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host == "127.0.0.1") return true;
        return Network && (IPAddress.TryParse(host, out _) || Hosts.Contains(host, StringComparer.OrdinalIgnoreCase));
    }
}
