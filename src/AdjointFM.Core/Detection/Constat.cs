using AdjointFM.Core.Adjoint;

namespace AdjointFM.Core.Detection;

public enum TypeConstat
{
    RemplacementAdverse,
    ChangementFormationAdverse,
    ChangementAttitudeAdverse,
    Bascule,

    /// <summary>Le commentaire du jeu annonce que l'adversaire change d'attitude.</summary>
    AttitudeAnnoncee,
    CartonJaune,
    CartonRouge,
    But,
}

/// <summary>
/// Ce qui s'est réellement passé, tel que mesuré par les détecteurs (la « vérité
/// terrain »). L'adjoint, lui, perçoit ce constat plus ou moins bien selon sa
/// fiabilité : c'est le rôle de <see cref="ModeleFiabilite"/>.
/// </summary>
public sealed record Constat
{
    /// <summary>Identifiant stable dans le match (sert aussi de graine pour le tirage de l'adjoint).</summary>
    public string Id { get; init; } = "";

    public TypeConstat Type { get; init; }
    public int Minute { get; init; }
    public Domaine Domaine { get; init; }
    public Difficulte Difficulte { get; init; }

    /// <summary>Importance de 0 à 1 : servira à décider s'il faut mettre le match en pause.</summary>
    public double Intensite { get; init; }

    /// <summary>Description factuelle, pour le débogage et le simulateur.</summary>
    public string Resume { get; init; } = "";

    /// <summary>Données utiles pour rédiger le message (joueurs, formations, chiffres…).</summary>
    public IReadOnlyDictionary<string, string> Details { get; init; } = new Dictionary<string, string>();
}
