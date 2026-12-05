using AdjointFM.Core.Adjoint;

namespace AdjointFM.Core.Diagnostics;

public enum TypeProbleme
{
    FlancFaible,
    JoueurEnDifficulte,
    Fatigue,
    RisqueDeuxiemeJaune,
    ProfondeurExploitee,
    PressingInefficace,
    EspaceEntreLignes,
    DominationSterile,
    JoueurEnForme,
    FautesRepetees,
    AdversaireDangereux,
    AdversaireFragile,
    MatchPlie,
    MatchARenverser,

    /// <summary>Le « ressenti » de l'adjoint : une faille ou une occasion, avec une consigne d'équipe.</summary>
    Opportunite,

    // Deuxième série d'analyses (ReglesAvancees).
    Finition,
    DefenseExposee,
    BatailleDesDuels,
    Indiscipline,
    JeuImprecis,
    EntameRatee,
    MomentDuMatch,
    Superiorite,
    Inferiorite,
    GardienDecisif,
    JoueurAbsent,
    ErreursIndividuelles,

    // Lu dans le centre de données de FM (zones d'action, courbe des xG).
    Territoire,
    ScoreTrompeur,
}

/// <summary>
/// Un problème identifié dans notre jeu : le symptôme mesuré, la cause probable
/// et ce qu'on peut faire. Les diagnostics sont classés par gravité ; un adjoint
/// qui se trompe (« cause secondaire ») choisira le deuxième de la liste.
/// </summary>
public sealed record Diagnostic
{
    /// <summary>Identifiant stable pour un même problème (« flanc-Gauche », « fatigue-nous-DG »…).</summary>
    public string Id { get; init; } = "";

    public TypeProbleme Type { get; init; }
    public int Minute { get; init; }
    public Domaine Domaine { get; init; }
    public Difficulte Difficulte { get; init; }

    /// <summary>De 0 à 1 : sert à classer les diagnostics entre eux.</summary>
    public double Gravite { get; init; }

    /// <summary>Ce qu'on mesure (« 62 % des attaques adverses passent par notre gauche »).</summary>
    public string Symptome { get; init; } = "";

    /// <summary>L'explication (« Dupont perd ses duels face à Silva »).</summary>
    public string Cause { get; init; } = "";

    /// <summary>Ce que l'adjoint propose, du plus recommandé au moins recommandé.</summary>
    public IReadOnlyList<string> Suggestions { get; init; } = Array.Empty<string>();

    /// <summary>Le même problème, dit sans nom ni chiffre (pour un adjoint « vague »).</summary>
    public string Vague { get; init; } = "";

    /// <summary>Le joueur concerné, s'il y en a un.</summary>
    public string? JoueurId { get; init; }

    public IReadOnlyDictionary<string, string> Details { get; init; } = new Dictionary<string, string>();

    /// <summary>Quelques chiffres « pour convaincre » (nous / eux), affichés en barres sur la fiche.</summary>
    /// <summary>Une consigne que le bouton « Appliquer » peut envoyer à FM (sinon : conseil à lire).</summary>
    public AdjointFM.Core.Consignes.ConsigneFM? AAppliquer { get; init; }

    public IReadOnlyList<AdjointFM.Core.Messages.StatComparee> Preuves { get; init; } = Array.Empty<AdjointFM.Core.Messages.StatComparee>();
}
