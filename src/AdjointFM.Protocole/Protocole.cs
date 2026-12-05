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
    /// Application → plugin : « pause », « reprise », « inverser » (échanger nous et l'adversaire),
    /// « bulle » (afficher un message de l'adjoint dans le jeu), « fermer-bulle »,
    /// « basculer » (lecture / pause, comme la barre espace dans FM).
    /// </summary>
    public string Type { get; init; } = "";

    public string? MatchId { get; init; }

    /// <summary>Date dans la partie (pour l'ancienneté de l'adjoint au club).</summary>
    public DateTime? Date { get; init; }

    /// <summary>Les attributs de ton adjoint, lus dans le jeu (avec « debut »).</summary>
    public ProfilAdjoint? Adjoint { get; init; }

    public EtatMatch? Etat { get; init; }

    /// <summary>
    /// Plugin → application, « centre » : ce que le mod a lu dans le centre de données de FM
    /// (classement, xG, zones d'action, carte des passes…), pour le match MatchId.
    /// </summary>
    public AdjointFM.Core.Centre.DonneesCentre? Centre { get; init; }

    /// <summary>Texte libre (version du plugin, message d'erreur, texte de la bulle…).</summary>
    public string? Texte { get; init; }

    /// <summary>Pour une bulle : titre, priorité (« Info », « Important », « Urgent »), suggestions.</summary>
    public string? Titre { get; init; }
    public string? Priorite { get; init; }
    public IReadOnlyList<string>? Suggestions { get; init; }

    /// <summary>
    /// Consignes applicables : avec « bulle » (bouton « Appliquer » dans le jeu),
    /// ou avec « appliquer » (application → plugin : appliquer la première).
    /// Le plugin répond « resultat » (Texte = ce qui s'est passé, Titre = libellé de la consigne).
    /// </summary>
    public IReadOnlyList<AdjointFM.Core.Consignes.ConsigneFM>? Actions { get; init; }

    public static MessageProtocole Pause { get; } = new() { Type = "pause" };
    public static MessageProtocole Reprise { get; } = new() { Type = "reprise" };
    public static MessageProtocole Inverser { get; } = new() { Type = "inverser" };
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
