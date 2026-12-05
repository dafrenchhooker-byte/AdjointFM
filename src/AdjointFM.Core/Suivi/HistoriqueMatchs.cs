using AdjointFM.Core.Match;

namespace AdjointFM.Core.Suivi;

/// <summary>
/// L'historique des matchs joués avec l'adjoint : un résumé par match (score, stats
/// d'équipe, note et détail de chaque joueur, conseils donnés pendant le match,
/// consignes appliquées). C'est la matière de l'adjoint d'après-match : comparer les
/// matchs, repérer ce qui revient, ce qui progresse et ce qui s'use.
/// </summary>
public sealed class HistoriqueMatchs
{
    public List<ResumeMatch> Matchs { get; init; } = new();

    /// <summary>Ajoute (ou remplace, si le même match est enregistré deux fois) le résumé d'un match.</summary>
    public ResumeMatch Enregistrer(EtatMatch fin, DateTime date, IEnumerable<ConseilDonne> conseils, IEnumerable<string> consignesAppliquees,
        AdjointFM.Core.Adjoint.ProfilAdjoint? adjoint = null)
    {
        var resume = new ResumeMatch
        {
            MatchId = fin.MatchId,
            Date = date,
            Nous = fin.Nous.Nom,
            Adversaire = fin.Adversaire.Nom,
            ButsPour = fin.Nous.Score,
            ButsContre = fin.Adversaire.Score,
            Minute = fin.Minute,
            StatsNous = StatsDe(fin.Nous.Stats),
            StatsEux = StatsDe(fin.Adversaire.Stats),
            Joueurs = Evaluateur.Equipe(fin, Camp.Nous).Select(e => JoueurDe(e, Camp.Nous))
                .Concat(Evaluateur.Equipe(fin, Camp.Adversaire).Select(e => JoueurDe(e, Camp.Adversaire)))
                .ToList(),
            Conseils = conseils.ToList(),
            ConsignesAppliquees = consignesAppliquees.Distinct().ToList(),
            Adjoint = adjoint,
            Competition = fin.Competition,
            Domicile = fin.Domicile,
            CouleurNous = fin.Nous.Couleur,
            CouleurNous2 = fin.Nous.CouleurSecondaire,
            CouleurEux = fin.Adversaire.Couleur,
            CouleurEux2 = fin.Adversaire.CouleurSecondaire,
            Faits = FaitsDe(fin),
            Centre = fin.Centre is { Vide: false } c ? c : Matchs.FirstOrDefault(m => m.MatchId == fin.MatchId)?.Centre,
        };
        Matchs.RemoveAll(m => m.MatchId == resume.MatchId);
        Matchs.Add(resume);
        return resume;
    }

    /// <summary>
    /// Ajoute au match les données du centre de données lues après coup (carte des passes
    /// ouverte après le coup de sifflet…). Renvoie faux si le match n'est pas dans l'historique.
    /// </summary>
    public bool AjouterCentre(string matchId, AdjointFM.Core.Centre.DonneesCentre donnees)
    {
        int i = Matchs.FindIndex(m => m.MatchId == matchId);
        if (i < 0)
            return false;
        var m = Matchs[i];
        Matchs[i] = m with { Centre = (m.Centre ?? new AdjointFM.Core.Centre.DonneesCentre()).Avec(donnees) };
        return true;
    }

    /// <summary>Les N derniers matchs, du plus récent au plus ancien.</summary>
    public IEnumerable<ResumeMatch> Derniers(int n) => Matchs.OrderByDescending(m => m.Date).ThenByDescending(m => m.MatchId).Take(n);

    /// <summary>Buts, cartons et changements, avec les noms (le fil du match).</summary>
    private static List<FaitDeMatch> FaitsDe(EtatMatch fin)
    {
        var noms = fin.Nous.Joueurs.Concat(fin.Adversaire.Joueurs).GroupBy(j => j.Id).ToDictionary(g => g.Key, g => g.First().Nom);
        string? Nom(string? id) => id != null && noms.TryGetValue(id, out var n) ? n : null;
        return fin.Evenements
            .Where(e => e.Type is TypeEvenement.But or TypeEvenement.CartonJaune or TypeEvenement.CartonRouge or TypeEvenement.Remplacement)
            .Select(e => new FaitDeMatch(e.Minute,
                e.Type switch { TypeEvenement.But => "but", TypeEvenement.CartonJaune => "jaune", TypeEvenement.CartonRouge => "rouge", _ => "changement" },
                e.Camp == Camp.Nous, Nom(e.JoueurId) ?? "", Nom(e.JoueurEntrantId)))
            .OrderBy(f => f.Minute)
            .ToList();
    }

    private static StatsResume StatsDe(StatsEquipe s) => new()
    {
        Tirs = s.Tirs,
        TirsCadres = s.TirsCadres,
        Xg = Math.Round(s.Xg, 2),
        PassesTentees = s.PassesTentees,
        PassesReussies = s.PassesReussies,
        DuelsGagnes = s.DuelsGagnes,
        DuelsDisputes = s.DuelsDisputes,
        OccasionsFranches = s.OccasionsFranches,
        ContreAttaques = s.ContreAttaques,
        PossessionSecondes = Math.Round(s.PossessionSecondes),
    };

    private static JoueurResume JoueurDe(EvaluationJoueur e, Camp camp)
    {
        var j = e.Joueur;
        return new JoueurResume
        {
            Id = j.Id,
            Nom = j.Nom,
            Numero = j.Numero,
            Poste = j.Poste,
            Camp = camp,
            Minutes = j.MinutesJouees,
            Note = Math.Round(e.Note, 1),
            Fiable = e.Fiable,
            Positifs = e.Positifs.Select(c => c.ToString()).ToList(),
            Negatifs = e.Negatifs.Select(c => c.ToString()).ToList(),
            Buts = j.Buts,
            PassesDecisives = j.PassesDecisives,
            PassesCles = j.PassesCles,
            Tirs = j.Tirs,
            TirsCadres = j.TirsCadres,
            DribblesReussis = j.DribblesReussis,
            DuelsGagnes = j.DuelsGagnes,
            DuelsDisputes = j.DuelsDisputes,
            PassesReussies = j.PassesReussies,
            PassesTentees = j.PassesTentees,
            Interceptions = j.Interceptions,
            Fautes = j.Fautes,
            Erreurs = j.Erreurs,
            Arrets = j.Arrets,
            CartonJaune = j.CartonJaune,
            CartonRouge = j.CartonRouge,
        };
    }
}

public sealed record ResumeMatch
{
    public string MatchId { get; init; } = "";
    public DateTime Date { get; init; }
    public string Nous { get; init; } = "";
    public string Adversaire { get; init; } = "";
    public int ButsPour { get; init; }
    public int ButsContre { get; init; }
    public int Minute { get; init; }
    public StatsResume StatsNous { get; init; } = new();
    public StatsResume StatsEux { get; init; } = new();
    public List<JoueurResume> Joueurs { get; init; } = new();
    public List<ConseilDonne> Conseils { get; init; } = new();
    public List<string> ConsignesAppliquees { get; init; } = new();

    public string Competition { get; init; } = "";
    public bool Domicile { get; init; } = true;
    public string CouleurNous { get; init; } = "";
    public string CouleurNous2 { get; init; } = "";
    public string CouleurEux { get; init; } = "";
    public string CouleurEux2 { get; init; } = "";
    public List<FaitDeMatch> Faits { get; init; } = new();

    /// <summary>L'adjoint de ce match (son niveau décide de ce qu'il dit au débrief).</summary>
    public AdjointFM.Core.Adjoint.ProfilAdjoint? Adjoint { get; init; }

    /// <summary>Ce que le mod a lu dans le centre de données de FM (classement, xG, zones, passes).</summary>
    public AdjointFM.Core.Centre.DonneesCentre? Centre { get; init; }

    public string Resultat => ButsPour > ButsContre ? "Victoire" : ButsPour < ButsContre ? "Défaite" : "Nul";
}

public sealed record StatsResume
{
    public int Tirs { get; init; }
    public int TirsCadres { get; init; }
    public double Xg { get; init; }
    public int PassesTentees { get; init; }
    public int PassesReussies { get; init; }
    public int DuelsGagnes { get; init; }
    public int DuelsDisputes { get; init; }
    public int OccasionsFranches { get; init; }
    public int ContreAttaques { get; init; }
    public double PossessionSecondes { get; init; }
}

public sealed record JoueurResume
{
    public string Id { get; init; } = "";
    public string Nom { get; init; } = "";
    public int Numero { get; init; }
    public string Poste { get; init; } = "";
    public Camp Camp { get; init; }
    public int Minutes { get; init; }
    public double Note { get; init; }
    public bool Fiable { get; init; }
    public List<string> Positifs { get; init; } = new();
    public List<string> Negatifs { get; init; } = new();
    public int Buts { get; init; }
    public int PassesDecisives { get; init; }
    public int PassesCles { get; init; }
    public int Tirs { get; init; }
    public int TirsCadres { get; init; }
    public int DribblesReussis { get; init; }
    public int DuelsGagnes { get; init; }
    public int DuelsDisputes { get; init; }
    public int PassesReussies { get; init; }
    public int PassesTentees { get; init; }
    public int Interceptions { get; init; }
    public int Fautes { get; init; }
    public int Erreurs { get; init; }
    public int Arrets { get; init; }
    public bool CartonJaune { get; init; }
    public bool CartonRouge { get; init; }
}

/// <summary>Un conseil donné pendant le match (pour repérer ceux qui reviennent d'un match à l'autre).</summary>
public sealed record ConseilDonne(int Minute, string Titre, string Texte, string? Joueur, string? Conseil);

/// <summary>Un fait du match : but, carton ou changement (Joueur : buteur, averti, ou sortant ; Autre : entrant).</summary>
public sealed record FaitDeMatch(int Minute, string Type, bool Nous, string Joueur, string? Autre = null);
