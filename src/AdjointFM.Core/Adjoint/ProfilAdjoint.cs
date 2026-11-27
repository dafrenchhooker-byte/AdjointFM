namespace AdjointFM.Core.Adjoint;

/// <summary>Les grands domaines d'analyse de l'adjoint.</summary>
public enum Domaine
{
    /// <summary>Changements adverses, bascule du match, organisation.</summary>
    Tactique,
    /// <summary>Joueur en difficulté, duel perdu, joueur neutralisé.</summary>
    Joueurs,
    /// <summary>Fatigue, risque de blessure.</summary>
    Physique,
    /// <summary>Nervosité, risque de carton, moral.</summary>
    Mental,
}

/// <summary>
/// Attributs de l'adjoint, tels qu'ils seront lus dans FM27 (notes de 1 à 20).
/// Les noms anglais sont ceux du jeu ; les noms français restent à vérifier.
/// </summary>
public sealed record ProfilAdjoint
{
    public string Nom { get; init; } = "Adjoint";

    public int TacticalKnowledge { get; init; } = 10;   // Connaissance tactique
    public int JudgingPlayerAbility { get; init; } = 10; // Jugement des capacités
    public int CoachingTactical { get; init; } = 10;
    public int CoachingTechnical { get; init; } = 10;
    public int CoachingFitness { get; init; } = 10;
    public int CoachingMental { get; init; } = 10;
    public int ManManagement { get; init; } = 10;        // Gestion des hommes

    /// <summary>Date d'arrivée au club (sert à la connaissance de l'équipe).</summary>
    public DateTime DateArrivee { get; init; }

    /// <summary>Nombre de matchs officiels déjà vécus avec ton équipe.</summary>
    public int MatchsEnsemble { get; init; }

    /// <summary>
    /// Note brute (1-20) de l'adjoint dans un domaine, à partir de ses attributs.
    /// Un adjoint peut donc être excellent en tactique et moyen sur la fatigue.
    /// </summary>
    public double NoteDomaine(Domaine domaine) => domaine switch
    {
        Domaine.Tactique => 0.7 * TacticalKnowledge + 0.3 * CoachingTactical,
        Domaine.Joueurs => 0.7 * JudgingPlayerAbility + 0.3 * CoachingTechnical,
        Domaine.Physique => 0.8 * CoachingFitness + 0.2 * JudgingPlayerAbility,
        Domaine.Mental => 0.6 * CoachingMental + 0.4 * ManManagement,
        _ => throw new ArgumentOutOfRangeException(nameof(domaine)),
    };
}
