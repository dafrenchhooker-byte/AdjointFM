using System.Globalization;
using AdjointFM.Core.Match;

namespace AdjointFM.Core.Suivi;

/// <summary>Un match d'un joueur, gardé en mémoire.</summary>
public sealed class PerformanceMatch
{
    public string MatchId { get; set; } = "";
    public DateTime Date { get; set; }
    public string Adversaire { get; set; } = "";
    public double Note { get; set; }
    public int Minutes { get; set; }
    public int Buts { get; set; }
    public int PassesDecisives { get; set; }
    public int Fautes { get; set; }
    public bool Carton { get; set; }
}

/// <summary>Tout ce que l'adjoint se rappelle d'un joueur (le nôtre ou un adversaire).</summary>
public sealed class FicheJoueur
{
    public string Id { get; set; } = "";
    public string Nom { get; set; } = "";
    public bool NotreJoueur { get; set; }
    public List<PerformanceMatch> Matchs { get; set; } = new();
}

/// <summary>
/// La mémoire de l'adjoint d'un match à l'autre. L'application la sauvegarde
/// dans un fichier (memoire.json) ; ici, aucune lecture ni écriture de fichier.
/// </summary>
public sealed class MemoireJoueurs
{
    /// <summary>Clé : identifiant unique du joueur dans le jeu.</summary>
    public Dictionary<string, FicheJoueur> Joueurs { get; set; } = new();

    public int NombreMatchs => Joueurs.Values.SelectMany(f => f.Matchs).Select(m => m.MatchId).Distinct().Count();

    /// <summary>Enregistre la fin d'un match (une seule fois par match).</summary>
    public void EnregistrerMatch(EtatMatch fin, DateTime date)
    {
        foreach (var camp in new[] { Camp.Nous, Camp.Adversaire })
        {
            string adversaire = fin.Equipe(camp == Camp.Nous ? Camp.Adversaire : Camp.Nous).Nom;
            foreach (var evaluation in Evaluateur.Equipe(fin, camp).Where(e => e.Fiable))
            {
                var j = evaluation.Joueur;
                if (!Joueurs.TryGetValue(j.Id, out var fiche))
                    Joueurs[j.Id] = fiche = new FicheJoueur { Id = j.Id };
                fiche.Nom = j.Nom;
                fiche.NotreJoueur = camp == Camp.Nous;
                if (fiche.Matchs.Any(m => m.MatchId == fin.MatchId))
                    continue;
                fiche.Matchs.Add(new PerformanceMatch
                {
                    MatchId = fin.MatchId,
                    Date = date,
                    Adversaire = adversaire,
                    Note = Math.Round(evaluation.Note, 1),
                    Minutes = j.MinutesJouees,
                    Buts = j.Buts,
                    PassesDecisives = j.PassesDecisives,
                    Fautes = j.Fautes,
                    Carton = j.CartonJaune || j.CartonRouge,
                });
            }
        }
    }

    /// <summary>
    /// Une remarque sur la série du joueur, ou null s'il n'y a rien de notable.
    /// Ne tient compte que des matchs précédents (pas du match en cours).
    /// </summary>
    public string? Tendance(string joueurId, string matchEnCours)
    {
        if (!Joueurs.TryGetValue(joueurId, out var fiche))
            return null;
        var passes = fiche.Matchs.Where(m => m.MatchId != matchEnCours).OrderBy(m => m.Date).ToList();
        if (passes.Count == 0)
            return null;
        var fr = CultureInfo.GetCultureInfo("fr-FR");
        var derniers = passes.Skip(Math.Max(0, passes.Count - 5)).ToList();

        if (!fiche.NotreJoueur)
        {
            var dernier = passes[passes.Count - 1];
            if (dernier.Buts > 0 || dernier.Note >= 7.5)
                return $"Il nous avait déjà fait mal la dernière fois ({DecrireMatch(dernier, fr)}).";
            if (dernier.Note <= 6.0)
                return $"La dernière fois, on l'avait bien tenu ({dernier.Note.ToString("0.0", fr)}).";
            return null;
        }

        int seriesDifficiles = 0;
        for (int i = passes.Count - 1; i >= 0 && passes[i].Note < 6.3; i--)
            seriesDifficiles++;
        if (seriesDifficiles >= 2)
            return $"C'est son {Ordinal(seriesDifficiles + 1)} match difficile de suite.";

        double moyenne = derniers.Average(m => m.Note);
        if (derniers.Count >= 3 && moyenne >= 7.2)
            return $"Il est en grande forme : {moyenne.ToString("0.0", fr)} de moyenne sur ses {derniers.Count} derniers matchs.";

        int butsRecents = derniers.Sum(m => m.Buts);
        if (butsRecents >= 3)
            return $"Il a marqué {butsRecents} buts sur ses {derniers.Count} derniers matchs.";

        int cartons = derniers.Count(m => m.Carton);
        if (cartons >= 3)
            return $"Attention : {cartons} cartons sur ses {derniers.Count} derniers matchs.";

        return null;
    }

    private static string DecrireMatch(PerformanceMatch m, CultureInfo fr)
    {
        var morceaux = new List<string>();
        if (m.Buts > 0) morceaux.Add(m.Buts > 1 ? $"{m.Buts} buts" : "un but");
        if (m.PassesDecisives > 0) morceaux.Add(m.PassesDecisives > 1 ? $"{m.PassesDecisives} passes décisives" : "une passe décisive");
        morceaux.Add($"note {m.Note.ToString("0.0", fr)}");
        return string.Join(", ", morceaux);
    }

    private static string Ordinal(int n) => n == 1 ? "1er" : $"{n}e";
}
