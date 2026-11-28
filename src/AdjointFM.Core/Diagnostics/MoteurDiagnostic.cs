using AdjointFM.Core.Match;

namespace AdjointFM.Core.Diagnostics;

/// <summary>Ce que voit une règle : la période analysée et des raccourcis de calcul.</summary>
public sealed class ContexteDiagnostic
{
    private readonly HistoriqueMatch _historique;
    private readonly List<EtatMatch> _fenetre;

    public ContexteDiagnostic(HistoriqueMatch historique, ReglagesDiagnostic reglages)
    {
        _historique = historique;
        Reglages = reglages;
        Actuel = historique.Actuel;
        Debut = DebutPour(reglages.Fenetre);
        _fenetre = historique.Entre(Debut.Minute + 1, Actuel.Minute).ToList();
        if (_fenetre.Count == 0)
            _fenetre.Add(Actuel);
    }

    public ReglagesDiagnostic Reglages { get; }
    public EtatMatch Actuel { get; }

    /// <summary>Début de la période standard.</summary>
    public EtatMatch Debut { get; }

    /// <summary>Durée réellement analysée, en minutes (période standard).</summary>
    public int Minutes => Actuel.Minute - Debut.Minute;

    /// <summary>Début d'une période de <paramref name="minutes"/> minutes (ou le coup d'envoi).</summary>
    public EtatMatch DebutPour(int minutes) => _historique.IlYA(minutes) ?? _historique.Etats[0];

    public int MinutesPour(int minutes) => Actuel.Minute - DebutPour(minutes).Minute;

    /// <summary>Ce qu'une équipe a fait pendant la période (standard ou de la durée donnée).</summary>
    public StatsEquipe Delta(Camp camp, int? minutes = null)
    {
        var debut = minutes.HasValue ? DebutPour(minutes.Value) : Debut;
        return Actuel.Equipe(camp).Stats.Moins(debut.Equipe(camp).Stats);
    }

    /// <summary>Ce qu'un joueur a fait pendant la période (entré en cours : depuis son entrée).</summary>
    public EtatJoueur Delta(Camp camp, EtatJoueur joueur, int? minutes = null)
    {
        var debut = minutes.HasValue ? DebutPour(minutes.Value) : Debut;
        return joueur.Moins(debut.Equipe(camp).Joueurs.FirstOrDefault(j => j.Id == joueur.Id));
    }

    /// <summary>Joueurs sur le terrain dont on connaît le nom (sinon, impossible d'en parler).</summary>
    public IEnumerable<EtatJoueur> EnJeu(Camp camp) =>
        Actuel.Equipe(camp).Joueurs.Where(j => j.EnJeu && !string.IsNullOrEmpty(j.Nom));

    public double Moyenne(Camp camp, Func<ComportementEquipe, double> mesure) =>
        _fenetre.Average(e => mesure(e.Equipe(camp).Comportement));

    /// <summary>Part de possession de notre équipe pendant la période (0,5 si inconnue).</summary>
    public double PartPossessionNous()
    {
        double n = Delta(Camp.Nous).PossessionSecondes, a = Delta(Camp.Adversaire).PossessionSecondes;
        return n + a > 0 ? n / (n + a) : 0.5;
    }

    /// <summary>
    /// Intervalle de Wilson : la vraie proportion est probablement entre ces deux
    /// bornes. Évite de conclure sur 2 duels perdus sur 3.
    /// </summary>
    public (double Basse, double Haute) Intervalle(double succes, double total)
    {
        if (total <= 0)
            return (0, 1);
        double z = Reglages.Confiance, p = succes / total, z2 = z * z;
        double centre = p + z2 / (2 * total);
        double marge = z * Math.Sqrt(p * (1 - p) / total + z2 / (4 * total * total));
        double diviseur = 1 + z2 / total;
        return (Math.Max(0, (centre - marge) / diviseur), Math.Min(1, (centre + marge) / diviseur));
    }
}

public interface IRegleDiagnostic
{
    IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic contexte);
}

/// <summary>
/// Passe toutes les règles sur la période récente et renvoie les problèmes
/// trouvés, du plus grave au moins grave.
/// </summary>
public sealed class MoteurDiagnostic
{
    private readonly ReglagesDiagnostic _reglages;

    public MoteurDiagnostic(ReglagesDiagnostic? reglages = null, IEnumerable<IRegleDiagnostic>? regles = null)
    {
        _reglages = reglages ?? ReglagesDiagnostic.ParDefaut;
        Regles = (regles ?? ReglesDeBase.Toutes).ToList();
    }

    public IReadOnlyList<IRegleDiagnostic> Regles { get; }

    public IReadOnlyList<Diagnostic> Analyser(HistoriqueMatch historique)
    {
        if (historique.Etats.Count == 0)
            return Array.Empty<Diagnostic>();

        var contexte = new ContexteDiagnostic(historique, _reglages);
        if (contexte.Minutes < _reglages.FenetreMinimum)
            return Array.Empty<Diagnostic>();

        // Deux règles peuvent viser le même joueur pour le même problème : on garde la plus grave.
        return Regles
            .SelectMany(r => r.Evaluer(contexte))
            .OrderByDescending(d => d.Gravite)
            .ThenBy(d => d.Id, StringComparer.Ordinal)
            .GroupBy(d => d.JoueurId == null ? d.Id : $"{d.Type}|{d.JoueurId}")
            .Select(g => g.First())
            .ToList();
    }
}
