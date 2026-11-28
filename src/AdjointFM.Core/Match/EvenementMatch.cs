namespace AdjointFM.Core.Match;

public enum TypeEvenement
{
    But,
    Remplacement,
    CartonJaune,
    CartonRouge,
    Blessure,

    /// <summary>Le commentaire annonce un changement d'attitude (Valeur : -1 défensif, 0 normal, +1 offensif).</summary>
    ChangementAttitude,
}

/// <summary>Un événement ponctuel du match.</summary>
/// <param name="JoueurId">Le joueur concerné (pour un remplacement : celui qui sort).</param>
/// <param name="JoueurEntrantId">Pour un remplacement : celui qui entre.</param>
/// <param name="Valeur">Donnée supplémentaire (attitude annoncée…).</param>
public sealed record EvenementMatch(
    int Minute,
    TypeEvenement Type,
    Camp Camp,
    string? JoueurId = null,
    string? JoueurEntrantId = null,
    int Valeur = 0);
