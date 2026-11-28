using System.Globalization;
using AdjointFM.Core.Match;

namespace AdjointFM.Core.Suivi;

/// <summary>Une ligne de la note : « 2 passes clés : +0,5 ».</summary>
public sealed record Contribution(string Libelle, int Nombre, double Points)
{
    public override string ToString() => $"{Nombre} {Libelle}";
}

/// <summary>La note « maison » d'un joueur et ce qui l'explique.</summary>
public sealed record EvaluationJoueur(
    EtatJoueur Joueur,
    Camp Camp,
    double Note,
    IReadOnlyList<Contribution> Positifs,
    IReadOnlyList<Contribution> Negatifs,
    bool Fiable)
{
    public string NoteTexte => Note.ToString("0.0", CultureInfo.GetCultureInfo("fr-FR"));

    /// <summary>« 2 passes clés, 3 dribbles réussis » (les plus importants d'abord).</summary>
    public string ResumePositifs(int max = 3) => string.Join(", ", Positifs.Take(max));

    public string ResumeNegatifs(int max = 3) => string.Join(", ", Negatifs.Take(max));
}

/// <summary>
/// Note de 3 à 10 (6,5 = match moyen) calculée à partir de tout ce que le joueur
/// a fait. Si le jeu fournit sa propre note, c'est elle qui est utilisée ; le
/// détail des actions sert alors seulement à expliquer.
/// </summary>
public static class Evaluateur
{
    /// <summary>En dessous, on ne juge pas (trop peu de temps ou d'actions).</summary>
    public const int MinutesMinimum = 12;
    public const int ActionsMinimum = 5;

    public static EvaluationJoueur Evaluer(EtatJoueur j, Camp camp)
    {
        var lignes = new List<Contribution>();
        void Ajouter(string libelleSingulier, string libellePluriel, int nombre, double parAction)
        {
            if (nombre > 0)
                lignes.Add(new Contribution(nombre > 1 ? libellePluriel : libelleSingulier, nombre, nombre * parAction));
        }

        int passesRatees = Math.Max(0, j.PassesTentees - j.PassesReussies);
        int duelsPerdus = Math.Max(0, j.DuelsDisputes - j.DuelsGagnes);
        int tirsCadresSansBut = Math.Max(0, j.TirsCadres - j.Buts);

        Ajouter("but", "buts", j.Buts, 1.0);
        Ajouter("passe décisive", "passes décisives", j.PassesDecisives, 0.7);
        Ajouter("arrêt", "arrêts", j.Arrets, 0.3);
        Ajouter("passe clé", "passes clés", j.PassesCles, 0.25);
        Ajouter("tir cadré", "tirs cadrés", tirsCadresSansBut, 0.15);
        Ajouter("dribble réussi", "dribbles réussis", j.DribblesReussis, 0.15);
        // Dégagements et interceptions sont nombreux pour une défense qui subit : poids faible, apport plafonné.
        if (j.Interceptions > 0)
            lignes.Add(new Contribution(j.Interceptions > 1 ? "ballons récupérés" : "ballon récupéré", j.Interceptions,
                Math.Min(0.8, j.Interceptions * 0.05)));
        Ajouter("duel gagné", "duels gagnés", j.DuelsGagnes, 0.08);

        Ajouter("occasion manquée", "occasions manquées", j.OccasionsManquees, -0.35);
        Ajouter("ballon perdu", "ballons perdus", j.Erreurs, -0.25);
        Ajouter("faute", "fautes", j.Fautes, -0.12);
        Ajouter("passe ratée", "passes ratées", passesRatees, -0.08);
        Ajouter("duel perdu", "duels perdus", duelsPerdus, -0.07);
        if (j.CartonJaune) lignes.Add(new Contribution("carton jaune", 1, -0.3));
        if (j.CartonRouge) lignes.Add(new Contribution("carton rouge", 1, -1.5));

        double note = j.Note > 0
            ? j.Note
            : Math.Max(3, Math.Min(10, 6.5 + lignes.Sum(l => l.Points)));

        int actions = j.PassesTentees + j.DuelsDisputes + j.Tirs + j.Fautes + j.Erreurs + j.Interceptions + j.Arrets;
        bool fiable = j.Note > 0 || (j.MinutesJouees >= MinutesMinimum && actions >= ActionsMinimum)
                      // Sans minutes connues (simulateur), on se contente du nombre d'actions.
                      || (j.MinutesJouees == 0 && actions >= ActionsMinimum * 2);

        return new EvaluationJoueur(
            j, camp, note,
            lignes.Where(l => l.Points > 0).OrderByDescending(l => l.Points).ToList(),
            lignes.Where(l => l.Points < 0).OrderBy(l => l.Points).ToList(),
            fiable);
    }

    /// <summary>Ce qu'un joueur produit devant le but (buts, passes décisives et clés, tirs cadrés, dribbles).</summary>
    public static double Menace(EtatJoueur j) =>
        j.Buts * 1.0 + j.PassesDecisives * 0.7 + j.PassesCles * 0.25
        + Math.Max(0, j.TirsCadres - j.Buts) * 0.15 + j.DribblesReussis * 0.15;

    /// <summary>Évalue tous les joueurs nommés et présents d'une équipe.</summary>
    public static List<EvaluationJoueur> Equipe(EtatMatch etat, Camp camp) =>
        etat.Equipe(camp).Joueurs
            .Where(j => !string.IsNullOrEmpty(j.Nom) && (j.EnJeu || j.MinutesJouees > 0))
            .Select(j => Evaluer(j, camp))
            .ToList();
}
