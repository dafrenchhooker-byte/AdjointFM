using System.Globalization;
using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Match;

namespace AdjointFM.Core.Detection;

/// <summary>
/// Un détecteur reçoit l'historique à chaque nouvelle minute et renvoie les
/// constats apparus. Il garde son propre état : on en crée un par match.
/// </summary>
public interface IDetecteur
{
    IReadOnlyList<Constat> Analyser(HistoriqueMatch historique);
}

internal static class Format
{
    public static string N(double v, string f = "0.0") => v.ToString(f, CultureInfo.InvariantCulture);
    public static string Signe(double v, string f = "0.0") => (v >= 0 ? "+" : "") + N(v, f);
    public static IReadOnlyList<Constat> Aucun { get; } = Array.Empty<Constat>();
}

/// <summary>L'adversaire fait un ou plusieurs remplacements (regroupés par minute).</summary>
public sealed class DetecteurRemplacement : IDetecteur
{
    private int _derniereMinuteTraitee = int.MinValue;

    public IReadOnlyList<Constat> Analyser(HistoriqueMatch historique)
    {
        var actuel = historique.Actuel;
        var nouveaux = actuel.Evenements
            .Where(e => e.Type == TypeEvenement.Remplacement
                        && e.Camp == Camp.Adversaire
                        && e.Minute > _derniereMinuteTraitee
                        && e.Minute <= actuel.Minute)
            .GroupBy(e => e.Minute)
            .OrderBy(g => g.Key)
            .ToList(); // évalué maintenant, avant la mise à jour de la minute traitée
        _derniereMinuteTraitee = actuel.Minute;

        var joueurs = new Dictionary<string, EtatJoueur>();
        foreach (var j in actuel.Adversaire.Joueurs)
            joueurs[j.Id] = j;
        // Nom et poste peuvent être inconnus (première version du plugin) : on reste alors général.
        string? Nom(string? id) => id != null && joueurs.TryGetValue(id, out var j) && j.Nom.Length > 0 ? j.Nom : null;
        string? Poste(string? id) => id != null && joueurs.TryGetValue(id, out var j) && j.Poste.Length > 0 ? j.Poste : null;

        var constats = new List<Constat>();
        foreach (var groupe in nouveaux)
        {
            var changements = groupe.ToList();
            bool nomsConnus = changements.All(e => Nom(e.JoueurEntrantId) != null && Nom(e.JoueurId) != null);
            string description = nomsConnus
                ? string.Join(", ", changements.Select(e =>
                    $"{Nom(e.JoueurEntrantId)}{(Poste(e.JoueurEntrantId) is { } p ? $" ({p})" : "")} remplace {Nom(e.JoueurId)}"))
                : $"{changements.Count} changement(s)";

            constats.Add(new Constat
            {
                Id = $"remplacement-adv-{groupe.Key}",
                Type = TypeConstat.RemplacementAdverse,
                Minute = actuel.Minute,
                Domaine = Domaine.Tactique,
                Difficulte = Difficulte.Evident,
                Intensite = Math.Min(1, 0.4 + 0.15 * (changements.Count - 1)),
                Resume = $"{groupe.Key}' — Remplacement adverse : {description}",
                Details = new Dictionary<string, string>
                {
                    ["minute"] = groupe.Key.ToString(CultureInfo.InvariantCulture),
                    ["nombre"] = changements.Count.ToString(CultureInfo.InvariantCulture),
                    ["entrants"] = nomsConnus ? string.Join(", ", changements.Select(e => Nom(e.JoueurEntrantId))) : "",
                    ["sortants"] = nomsConnus ? string.Join(", ", changements.Select(e => Nom(e.JoueurId))) : "",
                    ["postes"] = string.Join(", ", changements.Select(e => Poste(e.JoueurEntrantId)).Where(p => p != null)),
                },
            });
        }
        return constats;
    }
}

/// <summary>L'adversaire change de formation (et la garde au moins quelques minutes).</summary>
public sealed class DetecteurFormation : IDetecteur
{
    private readonly ReglagesDetection _r;
    private string? _formationConfirmee;
    private string? _candidate;
    private int _candidateDepuis;
    private int _compte;

    public DetecteurFormation(ReglagesDetection? reglages = null) => _r = reglages ?? ReglagesDetection.ParDefaut;

    public IReadOnlyList<Constat> Analyser(HistoriqueMatch historique)
    {
        var actuel = historique.Actuel;
        string formation = actuel.Adversaire.Formation;

        if (_formationConfirmee == null || string.IsNullOrEmpty(formation))
        {
            _formationConfirmee ??= string.IsNullOrEmpty(formation) ? null : formation;
            return Format.Aucun;
        }

        if (formation == _formationConfirmee)
        {
            _candidate = null;
            _compte = 0;
            return Format.Aucun;
        }

        if (formation != _candidate)
        {
            _candidate = formation;
            _candidateDepuis = actuel.Minute;
            _compte = 1;
        }
        else
        {
            _compte++;
        }

        if (_compte < _r.FormationMinutesConfirmation)
            return Format.Aucun;

        string ancienne = _formationConfirmee;
        _formationConfirmee = formation;
        _candidate = null;
        _compte = 0;

        return new[]
        {
            new Constat
            {
                Id = $"formation-{_candidateDepuis}-{formation}",
                Type = TypeConstat.ChangementFormationAdverse,
                Minute = actuel.Minute,
                Domaine = Domaine.Tactique,
                Difficulte = Difficulte.Moyen,
                Intensite = 0.6,
                // « #n » : système dont le jeu ne donne pas le nom (lu dans le commentaire).
                Resume = formation.StartsWith("#", StringComparison.Ordinal)
                    ? $"{_candidateDepuis}' — L'adversaire change de système"
                    : $"{_candidateDepuis}' — L'adversaire passe de {ancienne} à {formation}",
                Details = new Dictionary<string, string>
                {
                    ["ancienne"] = ancienne,
                    ["nouvelle"] = formation,
                    ["depuis"] = _candidateDepuis.ToString(CultureInfo.InvariantCulture),
                },
            },
        };
    }
}

/// <summary>
/// L'adversaire devient plus offensif ou plus défensif. On ne lit pas sa
/// consigne dans le jeu : on la déduit de ce qui se voit (ligne, pressing,
/// joueurs projetés), en comparant les dernières minutes à la période d'avant.
/// </summary>
public sealed class DetecteurAttitude : IDetecteur
{
    private readonly ReglagesDetection _r;
    private int _debutReferenceMinimum = int.MinValue;

    public DetecteurAttitude(ReglagesDetection? reglages = null) => _r = reglages ?? ReglagesDetection.ParDefaut;

    public IReadOnlyList<Constat> Analyser(HistoriqueMatch historique)
    {
        int t = historique.Actuel.Minute;

        // Si le commentaire du jeu a annoncé le changement, DetecteurEvenements s'en charge déjà :
        // on repart de zéro pour ne pas le signaler une deuxième fois quelques minutes plus tard.
        if (historique.Actuel.Evenements.Any(e => e.Type == TypeEvenement.ChangementAttitude
                                                  && e.Camp == Camp.Adversaire && e.Minute >= t - 10))
        {
            _debutReferenceMinimum = t;
            return Format.Aucun;
        }

        var recent = historique.Entre(t - _r.AttitudeFenetreRecente + 1, t).ToList();
        if (recent.Count < _r.AttitudeFenetreRecente)
            return Format.Aucun;

        int finReference = t - _r.AttitudeFenetreRecente;
        int debutReference = Math.Max(finReference - _r.AttitudeFenetreReference + 1, _debutReferenceMinimum);
        var reference = historique.Entre(debutReference, finReference).ToList();
        if (reference.Count < _r.AttitudeReferenceMinimum)
            return Format.Aucun;

        static double Moy(List<EtatMatch> etats, Func<ComportementEquipe, double> f) =>
            etats.Average(e => f(e.Adversaire.Comportement));

        double dLigne = Moy(recent, c => c.HauteurLigneDefensive) - Moy(reference, c => c.HauteurLigneDefensive);
        double dPressing = Moy(recent, c => c.HauteurPressing) - Moy(reference, c => c.HauteurPressing);
        double dProjetes = Moy(recent, c => c.JoueursProjetes) - Moy(reference, c => c.JoueursProjetes);

        double indice = (dLigne / _r.AttitudeEchelleLigne
                         + dPressing / _r.AttitudeEchellePressing
                         + dProjetes / _r.AttitudeEchelleProjetes) / 3.0;

        if (Math.Abs(indice) < _r.AttitudeSeuil)
            return Format.Aucun;

        // Le nouveau comportement devient la référence pour la suite.
        _debutReferenceMinimum = t;

        bool offensif = indice > 0;
        string sens = offensif ? "offensif" : "defensif";
        return new[]
        {
            new Constat
            {
                Id = $"attitude-{t}-{sens}",
                Type = TypeConstat.ChangementAttitudeAdverse,
                Minute = t,
                Domaine = Domaine.Tactique,
                // Un changement très marqué se voit beaucoup plus facilement.
                Difficulte = Math.Abs(indice) >= 2 * _r.AttitudeSeuil ? Difficulte.Moyen : Difficulte.Subtil,
                Intensite = Math.Min(1, Math.Abs(indice) / (2 * _r.AttitudeSeuil)),
                Resume = $"{t}' — L'adversaire semble plus {(offensif ? "offensif" : "défensif")} " +
                         $"(ligne {Format.Signe(dLigne)} m, pressing {Format.Signe(dPressing)} m, " +
                         $"joueurs projetés {Format.Signe(dProjetes)})",
                Details = new Dictionary<string, string>
                {
                    ["sens"] = sens,
                    ["ecart_ligne_m"] = Format.N(dLigne),
                    ["ecart_pressing_m"] = Format.N(dPressing),
                    ["ecart_joueurs_projetes"] = Format.N(dProjetes),
                    ["indice"] = Format.N(indice, "0.00"),
                },
            },
        };
    }
}

/// <summary>Mesure de qui domine sur les dernières minutes.</summary>
/// <param name="Indice">De -1 (l'adversaire domine) à +1 (on domine).</param>
public sealed record MesureBascule(
    double Indice,
    double XgNous, double XgAdversaire,
    int TirsNous, int TirsAdversaire,
    int EntreesNous, int EntreesAdversaire,
    double PartPossession, double PartDuels,
    int OccasionsNous = 0, int OccasionsAdversaire = 0)
{
    /// <summary>
    /// Dominer, ce n'est pas seulement avoir le ballon : il faut du danger concret
    /// (plus de tirs nettement, une occasion franche de plus, ou un vrai écart d'xG).
    /// Une frappe contre deux n'est pas une domination.
    /// </summary>
    public bool DangerConcret(bool pourNous)
    {
        int tirs = pourNous ? TirsNous - TirsAdversaire : TirsAdversaire - TirsNous;
        int occasions = pourNous ? OccasionsNous - OccasionsAdversaire : OccasionsAdversaire - OccasionsNous;
        double xg = pourNous ? XgNous - XgAdversaire : XgAdversaire - XgNous;
        if (tirs < 0 || occasions < 0)
            return false; // ils tirent plus ou se créent plus d'occasions : pas de domination
        return tirs >= 2 || occasions >= 1 || xg >= 0.3;
    }
}

public static class IndicateurBascule
{
    public static MesureBascule? Mesurer(HistoriqueMatch historique, ReglagesDetection? reglages = null)
    {
        var r = reglages ?? ReglagesDetection.ParDefaut;
        var avant = historique.IlYA(r.BasculeFenetre);
        if (avant == null)
            return null;
        var maintenant = historique.Actuel;

        StatsEquipe Delta(Camp c)
        {
            var a = maintenant.Equipe(c).Stats;
            var b = avant.Equipe(c).Stats;
            return new StatsEquipe
            {
                Xg = a.Xg - b.Xg,
                Tirs = a.Tirs - b.Tirs,
                EntreesDernierTiers = a.EntreesDernierTiers - b.EntreesDernierTiers,
                PossessionSecondes = a.PossessionSecondes - b.PossessionSecondes,
                DuelsGagnes = a.DuelsGagnes - b.DuelsGagnes,
            };
        }

        var n = Delta(Camp.Nous);
        var adv = Delta(Camp.Adversaire);

        double possTotale = n.PossessionSecondes + adv.PossessionSecondes;
        double partPossession = possTotale > 0 ? n.PossessionSecondes / possTotale : 0.5;
        int duelsTotal = n.DuelsGagnes + adv.DuelsGagnes;
        double partDuels = duelsTotal > 0 ? (double)n.DuelsGagnes / duelsTotal : 0.5;

        // Occasions franches et phases de pression (quand le jeu les fournit) comptent aussi.
        double occasions = (maintenant.Nous.Stats.OccasionsFranches - avant.Nous.Stats.OccasionsFranches)
                           - (maintenant.Adversaire.Stats.OccasionsFranches - avant.Adversaire.Stats.OccasionsFranches);
        double pression = (maintenant.Adversaire.Stats.PhasesSousPression - avant.Adversaire.Stats.PhasesSousPression)
                          - (maintenant.Nous.Stats.PhasesSousPression - avant.Nous.Stats.PhasesSousPression);
        double brut = 0.5 * occasions + 0.4 * pression
                      + r.BasculePoidsXg * (n.Xg - adv.Xg)
                      + r.BasculePoidsTirs * (n.Tirs - adv.Tirs)
                      + r.BasculePoidsEntrees * (n.EntreesDernierTiers - adv.EntreesDernierTiers)
                      + r.BasculePoidsPossession * (partPossession - 0.5)
                      + r.BasculePoidsDuels * (partDuels - 0.5);

        return new MesureBascule(
            Math.Tanh(brut / r.BasculeEchelle),
            n.Xg, adv.Xg, n.Tirs, adv.Tirs,
            n.EntreesDernierTiers, adv.EntreesDernierTiers,
            partPossession, partDuels,
            maintenant.Nous.Stats.OccasionsFranches - avant.Nous.Stats.OccasionsFranches,
            maintenant.Adversaire.Stats.OccasionsFranches - avant.Adversaire.Stats.OccasionsFranches);
    }
}

public enum EtatBascule
{
    Equilibre,
    DominationNous,
    DominationAdversaire,
}

/// <summary>
/// Signale quand le match bascule d'un côté. Utilise une hystérésis (seuil
/// d'entrée plus haut que le seuil de sortie) et une persistance de quelques
/// minutes, pour ne pas réagir à une simple action chaude.
/// </summary>
public sealed class DetecteurBascule : IDetecteur
{
    private readonly ReglagesDetection _r;
    private EtatBascule? _candidat;
    private int _compte;
    private readonly Dictionary<EtatBascule, int> _derniereAlerte = new();

    public DetecteurBascule(ReglagesDetection? reglages = null) => _r = reglages ?? ReglagesDetection.ParDefaut;

    /// <summary>Qui domine actuellement, selon l'adjoint « parfait ».</summary>
    public EtatBascule Etat { get; private set; } = EtatBascule.Equilibre;

    /// <summary>Dernière mesure calculée (null avant la fin de la première fenêtre).</summary>
    public MesureBascule? DerniereMesure { get; private set; }

    public IReadOnlyList<Constat> Analyser(HistoriqueMatch historique)
    {
        var m = IndicateurBascule.Mesurer(historique, _r);
        DerniereMesure = m;
        if (m == null)
            return Format.Aucun;

        var cible = EtatVise(m.Indice);
        // Pas de « domination » sans danger concret (sinon : simple possession stérile).
        if (cible != EtatBascule.Equilibre && cible != Etat
            && !m.DangerConcret(cible == EtatBascule.DominationNous))
            cible = Etat;
        if (cible == Etat)
        {
            _candidat = null;
            _compte = 0;
            return Format.Aucun;
        }

        if (cible == _candidat)
        {
            _compte++;
        }
        else
        {
            _candidat = cible;
            _compte = 1;
        }

        if (_compte < _r.BasculePersistance)
            return Format.Aucun;

        Etat = cible;
        _candidat = null;
        _compte = 0;

        // Le retour à l'équilibre ne déclenche pas d'alerte : l'état est exposé
        // via la propriété Etat pour annuler une alerte devenue périmée.
        if (cible == EtatBascule.Equilibre)
            return Format.Aucun;

        // Pas de nouvelle alerte dans le même sens juste après la précédente.
        int t = historique.Actuel.Minute;
        if (_derniereAlerte.TryGetValue(cible, out int derniere) && t - derniere < _r.BasculeDelaiRealerte)
            return Format.Aucun;
        _derniereAlerte[cible] = t;
        bool pourNous = cible == EtatBascule.DominationNous;
        string sens = pourNous ? "nous" : "adversaire";
        return new[]
        {
            new Constat
            {
                Id = $"bascule-{t}-{sens}",
                Type = TypeConstat.Bascule,
                Minute = t,
                Domaine = Domaine.Tactique,
                Difficulte = Math.Abs(m.Indice) >= 0.85 ? Difficulte.Moyen : Difficulte.Subtil,
                Intensite = Math.Abs(m.Indice),
                Resume = $"{t}' — Le match bascule en faveur {(pourNous ? "de nous" : "de l'adversaire")} " +
                         $"sur les {_r.BasculeFenetre} dernières minutes (indice {Format.Signe(m.Indice, "0.00")} ; " +
                         $"xG {Format.N(m.XgNous, "0.00")}–{Format.N(m.XgAdversaire, "0.00")}, " +
                         $"tirs {m.TirsNous}–{m.TirsAdversaire}, " +
                         $"entrées dernier tiers {m.EntreesNous}–{m.EntreesAdversaire}, " +
                         $"possession {Format.N(m.PartPossession * 100, "0")} %)",
                Details = new Dictionary<string, string>
                {
                    ["sens"] = sens,
                    ["indice"] = Format.N(m.Indice, "0.00"),
                    ["fenetre_minutes"] = _r.BasculeFenetre.ToString(CultureInfo.InvariantCulture),
                    ["xg_nous"] = Format.N(m.XgNous, "0.00"),
                    ["xg_adversaire"] = Format.N(m.XgAdversaire, "0.00"),
                    ["tirs_nous"] = m.TirsNous.ToString(CultureInfo.InvariantCulture),
                    ["tirs_adversaire"] = m.TirsAdversaire.ToString(CultureInfo.InvariantCulture),
                    ["possession_pct"] = Format.N(m.PartPossession * 100, "0"),
                    ["occasions_nous"] = m.OccasionsNous.ToString(CultureInfo.InvariantCulture),
                    ["occasions_adversaire"] = m.OccasionsAdversaire.ToString(CultureInfo.InvariantCulture),
                },
            },
        };
    }

    private EtatBascule EtatVise(double indice)
    {
        double entree = _r.BasculeSeuilEntree, sortie = _r.BasculeSeuilSortie;
        return Etat switch
        {
            EtatBascule.Equilibre when indice >= entree => EtatBascule.DominationNous,
            EtatBascule.Equilibre when indice <= -entree => EtatBascule.DominationAdversaire,
            EtatBascule.DominationNous when indice <= -entree => EtatBascule.DominationAdversaire,
            EtatBascule.DominationNous when indice < sortie => EtatBascule.Equilibre,
            EtatBascule.DominationAdversaire when indice >= entree => EtatBascule.DominationNous,
            EtatBascule.DominationAdversaire when indice > -sortie => EtatBascule.Equilibre,
            _ => Etat,
        };
    }
}

/// <summary>Fait tourner tous les détecteurs, minute par minute. Un moteur par match.</summary>
public sealed class MoteurDetection
{
    public MoteurDetection(ReglagesDetection? reglages = null)
    {
        var r = reglages ?? ReglagesDetection.ParDefaut;
        Bascule = new DetecteurBascule(r);
        Detecteurs = new IDetecteur[]
        {
            new DetecteurRemplacement(),
            new DetecteurEvenements(),
            new DetecteurFormation(r),
            new DetecteurAttitude(r),
            Bascule,
        };
    }

    public HistoriqueMatch Historique { get; } = new();
    public IReadOnlyList<IDetecteur> Detecteurs { get; }
    public DetecteurBascule Bascule { get; }

    /// <summary>À appeler à chaque nouvelle minute : renvoie les constats apparus.</summary>
    public IReadOnlyList<Constat> Analyser(EtatMatch etat)
    {
        Historique.Ajouter(etat);
        return Detecteurs.SelectMany(d => d.Analyser(Historique)).ToList();
    }
}
