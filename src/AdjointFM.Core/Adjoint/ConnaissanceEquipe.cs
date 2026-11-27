namespace AdjointFM.Core.Adjoint;

/// <summary>
/// Plus l'adjoint est au club depuis longtemps, mieux il lit ton équipe.
/// Ça se traduit par un bonus/malus sur sa note effective.
/// </summary>
public static class ConnaissanceEquipe
{
    /// <summary>Malus d'un adjoint qui vient d'arriver.</summary>
    public const double MalusArrivee = -3.0;

    /// <summary>Bonus d'un adjoint qui connaît le groupe par cœur.</summary>
    public const double BonusMaximal = 1.0;

    /// <summary>Durée et nombre de matchs pour une connaissance complète.</summary>
    public const double JoursPourConnaissanceComplete = 365;
    public const double MatchsPourConnaissanceComplete = 40;

    /// <summary>Niveau de connaissance de 0 (vient d'arriver) à 1 (par cœur).</summary>
    public static double Niveau(ProfilAdjoint adjoint, DateTime dateDuJour)
    {
        double jours = Math.Max(0, (dateDuJour - adjoint.DateArrivee).TotalDays);
        double partTemps = Math.Min(1, jours / JoursPourConnaissanceComplete);
        double partMatchs = Math.Min(1, Math.Max(0, adjoint.MatchsEnsemble) / MatchsPourConnaissanceComplete);
        // Les matchs comptent autant que le temps : un adjoint arrivé il y a
        // un an mais qui n'a jamais été sur le banc ne connaît pas l'équipe en match.
        return 0.5 * partTemps + 0.5 * partMatchs;
    }

    /// <summary>Modificateur appliqué à la note du domaine (de -3 à +1).</summary>
    public static double Modificateur(double niveau) =>
        MalusArrivee + (BonusMaximal - MalusArrivee) * Math.Clamp(niveau, 0, 1);

    public static string Libelle(double niveau) => niveau switch
    {
        < 0.25 => "Découvre le groupe",
        < 0.50 => "S'adapte",
        < 0.80 => "Connaît bien l'équipe",
        _ => "Connaît le groupe par cœur",
    };
}
