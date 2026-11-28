using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Consignes;
using AdjointFM.Core.Match;
using AdjointFM.Core.Messages;

namespace AdjointFM.Core.Diagnostics;

/// <summary>
/// Le « ressenti » de l'adjoint, comme le banc de touche de FM : il voit une faille
/// (ou une occasion) dans le jeu des 15 dernières minutes et propose une consigne
/// d'équipe précise, avec les mots de FM (« Exploiter la largeur »…).
/// La première suggestion est toujours la consigne à appliquer.
/// </summary>
public sealed class RegleRessenti : IRegleDiagnostic
{
    private static double Taux(StatsEquipe s) => s.PassesTentees == 0 ? 0 : (double)s.PassesReussies / s.PassesTentees;

    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var nous = ctx.Delta(Camp.Nous);
        var eux = ctx.Delta(Camp.Adversaire);
        int minute = ctx.Actuel.Minute;
        double possession = ctx.PartPossessionNous();
        int ecart = ctx.Actuel.Nous.Score - ctx.Actuel.Adversaire.Score;

        Diagnostic Idee(string id, string ressenti, string preuve, string consigne, double gravite, string? autre = null, ConsigneFM? applicable = null, params StatComparee[] preuves) => new()
        {
            Id = $"ressenti-{id}",
            Type = TypeProbleme.Opportunite,
            Minute = minute,
            Domaine = Domaine.Tactique,
            Difficulte = Difficulte.Moyen,
            Gravite = gravite,
            Symptome = preuve,
            Cause = ressenti,
            Suggestions = autre == null ? new[] { $"Consigne : {consigne}" } : new[] { $"Consigne : {consigne}", autre },
            Vague = ressenti,
            Details = ReglesDeBase.Details(("consigne", consigne)),
            Preuves = preuves,
            AAppliquer = applicable,
        };

        // 1. Un couloir où ça passe bien chez nous : on insiste.
        var entrees = nous.EntreesParCouloir;
        if (entrees.Total >= 6)
        {
            foreach (var (couloir, nom) in new[] { (Couloir.Gauche, "gauche"), (Couloir.Droite, "droit") })
            {
                double part = entrees[couloir] / entrees.Total;
                if (part >= 0.55 && nous.XgParCouloir[couloir] >= 0.15)
                    yield return Idee($"couloir-{couloir}",
                        $"J'ai l'impression que ça passe facilement sur notre côté {nom}, on devrait insister.",
                        $"{ReglesDeBase.Pct(part)} de nos attaques passent par là depuis {ctx.Minutes} min",
                        couloir == Couloir.Gauche ? "Concentrer le jeu à gauche" : "Concentrer le jeu à droite", 0.5, null, null,
                        new StatComparee($"Attaques côté {nom}", entrees[couloir], eux.EntreesParCouloir[couloir]),
                        new StatComparee($"xG côté {nom}", Math.Round(nous.XgParCouloir[couloir], 2), Math.Round(eux.XgParCouloir[couloir], 2)));
            }
        }

        // 2. Ils ont reculé (attitude annoncée ou on a le ballon sans espace) : élargir et patienter.
        bool ontRecule = ctx.Actuel.Evenements.Any(e => e.Type == TypeEvenement.ChangementAttitude
                                                        && e.Camp == Camp.Adversaire && e.Valeur < 0 && e.Minute >= minute - 15);
        if (ontRecule || (possession >= 0.6 && nous.OccasionsFranches == 0 && nous.Tirs <= 2 && ctx.Minutes >= 10))
            yield return Idee("bloc-bas",
                "Ils se sont regroupés devant leur surface : il faut les étirer.",
                ontRecule ? "Ils viennent de passer en mode prudent" : $"{ReglesDeBase.Pct(possession)} de possession mais très peu d'occasions",
                "Exploiter la largeur", 0.5, "Tenter davantage de frappes de loin", CatalogueConsignes.TirsDeLoinEncourager,
                new StatComparee("Possession", possession, 1 - possession, Pourcentage: true),
                new StatComparee("Tirs", nous.Tirs, eux.Tirs),
                new StatComparee("Occasions franches", nous.OccasionsFranches, eux.OccasionsFranches));

        // 3. Ils nous piquent en contre.
        if (eux.ContreAttaques >= 2 && ecart >= 0)
            yield return Idee("contres",
                "Ils nous font mal en contre-attaque, on se découvre trop.",
                $"{eux.ContreAttaques} contres adverses en {ctx.Minutes} min",
                "Prévenir les contres", 0.55, "Garder un milieu en couverture quand on attaque", CatalogueConsignes.Regroupement,
                new StatComparee("Contre-attaques", nous.ContreAttaques, eux.ContreAttaques),
                new StatComparee("Occasions franches", nous.OccasionsFranches, eux.OccasionsFranches));

        // 4. On est étouffés par leur pressing.
        if (nous.PhasesSousPression >= 1 && nous.PassesTentees >= 15
            && (double)nous.PassesReussies / nous.PassesTentees <= 0.78)
            yield return Idee("pressing-adverse",
                "On a du mal à sortir le ballon, ils nous étouffent.",
                $"{nous.PassesReussies} passes réussies sur {nous.PassesTentees} en {ctx.Minutes} min, et des phases sous pression",
                "Jouer plus direct", 0.55, "Viser l'attaquant en pivot pour sauter le milieu", CatalogueConsignes.SortiesLongues,
                new StatComparee("Passes réussies", Taux(nous), Taux(eux), Pourcentage: true),
                new StatComparee("Phases sous pression", nous.PhasesSousPression, eux.PhasesSousPression));

        // 5. Ils perdent des ballons : presser plus haut.
        if (eux.PassesTentees >= 20 && (double)eux.PassesReussies / eux.PassesTentees <= 0.75 && minute < 80)
            yield return Idee("presser",
                "Ils sont fébriles à la relance, on peut les presser plus haut.",
                $"Ils ne réussissent que {ReglesDeBase.Pct((double)eux.PassesReussies / eux.PassesTentees)} de leurs passes depuis {ctx.Minutes} min",
                "Contre-pressing", 0.5, "Monter la ligne d'engagement", CatalogueConsignes.ContrePressing,
                new StatComparee("Passes réussies", Taux(nous), Taux(eux), Pourcentage: true),
                new StatComparee("Pressings réussis", nous.PressingsReussis, eux.PressingsReussis));

        // 6. La profondeur est là : jouer dans leur dos.
        if (nous.PassesDansLeDos >= 2 && nous.OccasionsFranches >= 1)
            yield return Idee("profondeur",
                "Leur défense laisse de l'espace dans son dos, il faut le chercher.",
                $"{nous.PassesDansLeDos} ballons joués dans leur dos en {ctx.Minutes} min",
                "Passes dans la profondeur", 0.5, null, CatalogueConsignes.PasserDansLesEspaces,
                new StatComparee("Ballons dans le dos", nous.PassesDansLeDos, eux.PassesDansLeDos),
                new StatComparee("Occasions franches", nous.OccasionsFranches, eux.OccasionsFranches));

        // 7. Beaucoup d'occasions franches sans marquer : ne rien changer.
        if (nous.OccasionsFranches >= 2 && ecart <= 0)
            yield return Idee("patience",
                "On se crée les bonnes occasions, le but va venir : surtout on ne change rien.",
                $"{nous.OccasionsFranches} occasions franches en {ctx.Minutes} min",
                "Garder la même approche", 0.45, "Demander plus de sang-froid à la finition", null,
                new StatComparee("Occasions franches", nous.OccasionsFranches, eux.OccasionsFranches),
                new StatComparee("Tirs cadrés", nous.TirsCadres, eux.TirsCadres));
    }
}
