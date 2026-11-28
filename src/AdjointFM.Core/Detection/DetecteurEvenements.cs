using System.Globalization;
using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Match;
using AdjointFM.Core.Suivi;

namespace AdjointFM.Core.Detection;

/// <summary>
/// Les moments forts, au moment où ils arrivent : cartons, buts, et changement
/// d'attitude adverse annoncé par le commentaire du jeu.
/// </summary>
public sealed class DetecteurEvenements : IDetecteur
{
    private int _derniereMinuteTraitee = int.MinValue;

    public IReadOnlyList<Constat> Analyser(HistoriqueMatch historique)
    {
        var actuel = historique.Actuel;
        var nouveaux = actuel.Evenements
            .Where(e => e.Minute > _derniereMinuteTraitee && e.Minute <= actuel.Minute)
            .ToList();
        _derniereMinuteTraitee = actuel.Minute;

        var constats = new List<Constat>();
        int index = 0;
        foreach (var e in nouveaux)
        {
            index++;
            var joueur = e.JoueurId == null ? null : actuel.Equipe(e.Camp).Joueurs.FirstOrDefault(j => j.Id == e.JoueurId);
            string nom = joueur?.Nom ?? "";
            var details = new Dictionary<string, string>
            {
                ["camp"] = e.Camp == Camp.Nous ? "nous" : "adversaire",
                ["joueur"] = nom,
                ["minute"] = e.Minute.ToString(CultureInfo.InvariantCulture),
            };
            if (joueur != null && !string.IsNullOrEmpty(nom))
            {
                var evaluation = Evaluateur.Evaluer(joueur, e.Camp);
                if (evaluation.Fiable)
                    details["note"] = evaluation.NoteTexte;
                details["fautes"] = joueur.Fautes.ToString(CultureInfo.InvariantCulture);
                if (joueur.Numero > 0)
                    details["numero"] = joueur.Numero.ToString(CultureInfo.InvariantCulture);
            }

            Constat? constat = e.Type switch
            {
                TypeEvenement.CartonJaune => Creer(TypeConstat.CartonJaune, Domaine.Mental, e.Camp == Camp.Nous ? 0.6 : 0.4,
                    $"{e.Minute}' — Carton jaune pour {(nom.Length > 0 ? nom : "un joueur")} ({details["camp"]})"),
                TypeEvenement.CartonRouge => Creer(TypeConstat.CartonRouge, Domaine.Mental, 0.9,
                    $"{e.Minute}' — Expulsion ({details["camp"]})"),
                TypeEvenement.But => Creer(TypeConstat.But, Domaine.Tactique, e.Camp == Camp.Nous ? 0.4 : 0.7,
                    $"{e.Minute}' — But ({details["camp"]})"),
                TypeEvenement.ChangementAttitude when e.Camp == Camp.Adversaire => Creer(TypeConstat.AttitudeAnnoncee, Domaine.Tactique, 0.65,
                    $"{e.Minute}' — Le commentaire annonce que l'adversaire passe en mode " +
                    (e.Valeur > 0 ? "offensif" : e.Valeur < 0 ? "défensif" : "normal")),
                _ => null,
            };
            if (constat == null)
                continue;
            if (e.Type == TypeEvenement.ChangementAttitude)
                details["sens"] = e.Valeur > 0 ? "offensif" : e.Valeur < 0 ? "defensif" : "normal";
            constats.Add(constat with
            {
                Id = $"{constat.Type}-{e.Minute}-{e.JoueurId ?? index.ToString(CultureInfo.InvariantCulture)}-{details["camp"]}",
                Minute = actuel.Minute,
                Details = details,
            });
        }
        return constats;
    }

    private static Constat Creer(TypeConstat type, Domaine domaine, double intensite, string resume) => new()
    {
        Type = type,
        Domaine = domaine,
        // Un carton, un but ou une annonce du commentaire : tout le monde le voit.
        Difficulte = Difficulte.Evident,
        Intensite = intensite,
        Resume = resume,
    };
}
