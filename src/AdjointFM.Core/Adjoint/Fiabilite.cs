namespace AdjointFM.Core.Adjoint;

/// <summary>À quel point un constat est facile à voir depuis le banc.</summary>
public enum Difficulte
{
    /// <summary>Remplacement, carton rouge, blessure : tout le monde le voit.</summary>
    Evident,
    /// <summary>Changement de formation, un joueur qui souffre.</summary>
    Moyen,
    /// <summary>Changement de mentalité, pressing ajusté, bascule naissante.</summary>
    Subtil,
}

/// <summary>Ce que l'adjoint fait réellement de l'info, à un instant donné.</summary>
public enum QualitePerception
{
    /// <summary>Info parfaite et immédiate. Possible même pour un adjoint faible.</summary>
    Parfaite,
    /// <summary>Info juste et précise, mais donnée avec quelques minutes de retard.</summary>
    JusteMaisTardive,
    /// <summary>Le bon problème, mais sans précision (pas de nom, pas de chiffre).</summary>
    Vague,
    /// <summary>Un diagnostic plausible mais pas le plus pertinent.</summary>
    CauseSecondaire,
    /// <summary>L'adjoint ne remarque rien.</summary>
    Ratee,
}

/// <summary>Probabilités de chaque issue pour une note effective donnée.</summary>
public sealed record Probabilites(
    double Parfaite,
    double JusteMaisTardive,
    double Vague,
    double CauseSecondaire,
    double Ratee)
{
    public double Juste => Parfaite + JusteMaisTardive;
}

/// <summary>
/// Le modèle de fiabilité. Principe : chaque alerte est un tirage.
/// Un bon adjoint a plus de chances d'être parfait, mais même un adjoint
/// faible peut avoir une info 100 % juste et immédiate sur le moment.
/// Toutes les valeurs sont réglables.
/// </summary>
public sealed record ReglagesFiabilite
{
    /// <summary>Chance d'une info parfaite pour une note de 1, puis de 20.</summary>
    public double ParfaiteNoteMin { get; init; } = 0.15;
    public double ParfaiteNoteMax { get; init; } = 0.85;

    /// <summary>Part des cas « juste mais en retard » (plafonnée par ce qui reste).</summary>
    public double JusteMaisTardive { get; init; } = 0.25;

    /// <summary>Répartition des erreurs restantes (la somme vaut 1).</summary>
    public double PartVague { get; init; } = 0.50;
    public double PartCauseSecondaire { get; init; } = 0.30;
    public double PartRatee { get; init; } = 0.20;

    /// <summary>Bonus de note selon la difficulté : un événement évident est vu par tous.</summary>
    public double BonusEvident { get; init; } = 8;
    public double BonusMoyen { get; init; } = 0;
    public double BonusSubtil { get; init; } = -3;

    /// <summary>Retard d'une info parfaite (minutes de jeu).</summary>
    public int RetardParfaiteMax { get; init; } = 1;

    /// <summary>Retard d'une info tardive (minutes) : fourchette pour un adjoint élite (note 20)…</summary>
    public int RetardEliteMin { get; init; } = 2;
    public int RetardEliteMax { get; init; } = 4;

    /// <summary>… et pour un adjoint très faible (note 1). Entre les deux, c'est proportionnel.</summary>
    public int RetardFaibleMin { get; init; } = 6;
    public int RetardFaibleMax { get; init; } = 12;

    public static ReglagesFiabilite ParDefaut { get; } = new();
}

/// <summary>Le résultat d'un tirage : ce que l'adjoint va dire, et quand.</summary>
public sealed record Perception(
    QualitePerception Qualite,
    int RetardMinutes,
    double NoteEffective)
{
    public bool Signale => Qualite != QualitePerception.Ratee;
    public bool Precise => Qualite is QualitePerception.Parfaite or QualitePerception.JusteMaisTardive;
}

public sealed class ModeleFiabilite
{
    private readonly ReglagesFiabilite _reglages;

    public ModeleFiabilite(ReglagesFiabilite? reglages = null)
    {
        _reglages = reglages ?? ReglagesFiabilite.ParDefaut;
    }

    /// <summary>
    /// Note effective (1-20) : note du domaine + connaissance de l'équipe
    /// + facilité du constat.
    /// </summary>
    public double NoteEffective(ProfilAdjoint adjoint, Domaine domaine, Difficulte difficulte, DateTime dateDuJour)
    {
        double niveau = ConnaissanceEquipe.Niveau(adjoint, dateDuJour);
        double note = adjoint.NoteDomaine(domaine)
                      + ConnaissanceEquipe.Modificateur(niveau)
                      + BonusDifficulte(difficulte);
        return Math.Clamp(note, 1, 20);
    }

    public Probabilites ProbabilitesPour(double noteEffective)
    {
        var r = _reglages;
        double x = (Math.Clamp(noteEffective, 1, 20) - 1) / 19.0;

        double parfaite = Lerp(r.ParfaiteNoteMin, r.ParfaiteNoteMax, x);
        double tardive = Math.Min(r.JusteMaisTardive, 1 - parfaite);
        double reste = Math.Max(0, 1 - parfaite - tardive);

        return new Probabilites(
            parfaite,
            tardive,
            reste * r.PartVague,
            reste * r.PartCauseSecondaire,
            reste * r.PartRatee);
    }

    /// <summary>
    /// Tire ce que l'adjoint perçoit d'un constat. Le tirage est déterministe :
    /// même match + même constat = même résultat, donc recharger la sauvegarde
    /// ne permet pas de « retirer » un meilleur conseil.
    /// </summary>
    public Perception Tirer(
        ProfilAdjoint adjoint,
        Domaine domaine,
        Difficulte difficulte,
        DateTime dateDuJour,
        ulong graine)
    {
        var rng = new GenerateurDeterministe(graine);
        double note = NoteEffective(adjoint, domaine, difficulte, dateDuJour);
        var p = ProbabilitesPour(note);

        double t = rng.Suivant();
        QualitePerception qualite =
            t < p.Parfaite ? QualitePerception.Parfaite :
            t < p.Parfaite + p.JusteMaisTardive ? QualitePerception.JusteMaisTardive :
            t < p.Parfaite + p.JusteMaisTardive + p.Vague ? QualitePerception.Vague :
            t < 1 - p.Ratee ? QualitePerception.CauseSecondaire :
            QualitePerception.Ratee;

        int retard = qualite switch
        {
            QualitePerception.Parfaite => rng.Entier(0, _reglages.RetardParfaiteMax),
            QualitePerception.Ratee => 0,
            _ => RetardTardif(note, rng),
        };

        return new Perception(qualite, retard, note);
    }

    private int RetardTardif(double note, GenerateurDeterministe rng)
    {
        double x = (note - 1) / 19.0;
        int min = (int)Math.Round(Lerp(_reglages.RetardFaibleMin, _reglages.RetardEliteMin, x));
        int max = (int)Math.Round(Lerp(_reglages.RetardFaibleMax, _reglages.RetardEliteMax, x));
        return rng.Entier(min, Math.Max(min, max));
    }

    private double BonusDifficulte(Difficulte d) => d switch
    {
        Difficulte.Evident => _reglages.BonusEvident,
        Difficulte.Moyen => _reglages.BonusMoyen,
        Difficulte.Subtil => _reglages.BonusSubtil,
        _ => 0,
    };

    private static double Lerp(double a, double b, double x) => a + (b - a) * x;
}
