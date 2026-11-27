using System.Text.Json;
using System.Text.Json.Serialization;
using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Match;

namespace AdjointFM.Protocole;

/// <summary>
/// Les messages échangés entre le plugin (dans FM27) et l'application de
/// l'adjoint, une ligne JSON par message, sur 127.0.0.1 (ton PC uniquement).
/// </summary>
public sealed record MessageProtocole
{
    /// <summary>
    /// Plugin → application : « debut » (nouveau match), « etat » (une minute de jeu), « fin ».
    /// Application → plugin : « pause », « reprise ».
    /// </summary>
    public string Type { get; init; } = "";

    public string? MatchId { get; init; }

    /// <summary>Date dans la partie (pour l'ancienneté de l'adjoint au club).</summary>
    public DateTime? Date { get; init; }

    /// <summary>Les attributs de ton adjoint, lus dans le jeu (avec « debut »).</summary>
    public ProfilAdjoint? Adjoint { get; init; }

    public EtatMatch? Etat { get; init; }

    /// <summary>Texte libre (version du plugin, message d'erreur…).</summary>
    public string? Texte { get; init; }

    public static MessageProtocole Pause { get; } = new() { Type = "pause" };
    public static MessageProtocole Reprise { get; } = new() { Type = "reprise" };
}

public static class ProtocoleJson
{
    public const int PortParDefaut = 47827;

    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false,
    };

    public static string Ecrire(MessageProtocole message) => JsonSerializer.Serialize(message, Options);

    /// <summary>Lit une ligne ; renvoie null si elle n'est pas un message valide.</summary>
    public static MessageProtocole? Lire(string ligne)
    {
        try
        {
            return JsonSerializer.Deserialize<MessageProtocole>(ligne, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
