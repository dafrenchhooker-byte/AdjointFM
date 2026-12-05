using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Consignes;
using AdjointFM.Core.Match;
using AdjointFM.Core.Messages;

namespace AdjointFM.Core.Diagnostics;

/// <summary>
/// Deuxième série d'analyses : ce qu'un adjoint voit en plus des grandes tendances
/// (finition, discipline, duels, précision, transitions, moments du match, gardiens,
/// joueurs absents…). Chaque règle s'appuie sur des chiffres que le jeu fournit
/// vraiment (commentaire du match) et propose une consigne applicable quand elle existe.
/// Les gravités restent sous le seuil de pause sauf exception (infériorité numérique) :
/// ce sont surtout des remarques, pour un adjoint qui parle sans arrêter le jeu à tout bout de champ.
/// </summary>
public static class ReglesAvancees
{
    public static IReadOnlyList<IRegleDiagnostic> Toutes { get; } = new IRegleDiagnostic[]
    {
        new RegleFinition(),
        new RegleDefenseExposee(),
        new RegleBatailleDesDuels(),
        new RegleIndiscipline(),
        new RegleAdversaireNerveux(),
        new RegleJeuImprecis(),
        new RegleNosContres(),
        new RegleEntameRatee(),
        new RegleApresUnBut(),
        new RegleSuperioriteNumerique(),
        new RegleGardienDecisif(),
        new RegleGardienAdverseEnFeu(),
        new RegleAdversaireSterile(),
        new RegleDemiOccasions(),
        new RegleFinDeMatchSousPression(),
        new RegleJoueurAbsent(),
        new RegleErreursIndividuelles(),
        new RegleFinisseurMaladroit(),
        new RegleTerritoire(),
        new RegleScoreTrompeur(),
    };

    internal static double Taux(StatsEquipe s) => s.PassesTentees == 0 ? 0 : (double)s.PassesReussies / s.PassesTentees;

    internal static int Fautes(ContexteDiagnostic ctx, Camp camp, int minutes) =>
        ctx.EnJeu(camp).Sum(j => ctx.Delta(camp, j, minutes).Fautes);

    internal static Diagnostic Equipe(ContexteDiagnostic ctx, string id, TypeProbleme type, double gravite,
        string symptome, string cause, string vague, string[] suggestions, ConsigneFM? consigne = null,
        Domaine domaine = Domaine.Tactique, Difficulte difficulte = Difficulte.Moyen, params StatComparee[] preuves) => new()
    {
        Id = id,
        Type = type,
        Minute = ctx.Actuel.Minute,
        Domaine = domaine,
        Difficulte = difficulte,
        Gravite = ReglesDeBase.Borner(gravite, 0, 1),
        Symptome = symptome,
        Cause = cause,
        Vague = vague,
        Suggestions = suggestions,
        AAppliquer = consigne,
        Preuves = preuves,
    };
}

/// <summary>On tire beaucoup mais mal : de loin et à côté, ou on gâche des occasions.</summary>
public sealed class RegleFinition : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var n = ctx.Delta(Camp.Nous, 20);
        if (n.Tirs < 7)
            yield break;
        double cadres = (double)n.TirsCadres / n.Tirs;
        double xgParTir = n.Xg / n.Tirs;
        if (cadres > 0.3 && xgParTir >= 0.08)
            yield break;

        bool deLoin = xgParTir < 0.08;
        yield return ReglesAvancees.Equipe(ctx, "finition", TypeProbleme.Finition,
            0.5 + (0.3 - cadres) + (0.08 - xgParTir) * 3,
            $"{n.Tirs} tirs en {ctx.MinutesPour(20)} min, seulement {n.TirsCadres} cadrés, pour {ReglesDeBase.N(n.Xg)} xG",
            deLoin ? "On frappe de trop loin, dans de mauvaises positions" : "On arrive en position mais on vise mal",
            deLoin ? "On tire beaucoup, mais de trop loin." : "On ne cadre pas assez nos frappes.",
            deLoin
                ? new[] { "Entrer dans la surface avant de frapper", "Faire tourner jusqu'à trouver une vraie ouverture" }
                : new[] { "Garder la même approche : les positions sont bonnes", "Demander plus de sang-froid devant le but" },
            deLoin ? CatalogueConsignes.JouerDansLaSurface : null,
            preuves: new[]
            {
                new StatComparee("Tirs", n.Tirs, ctx.Delta(Camp.Adversaire, 20).Tirs),
                new StatComparee("Tirs cadrés", n.TirsCadres, ctx.Delta(Camp.Adversaire, 20).TirsCadres),
            });
    }
}

/// <summary>Ils se créent des occasions franches dans notre dos ou entre nos lignes.</summary>
public sealed class RegleDefenseExposee : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var e = ctx.Delta(Camp.Adversaire, 20);
        if (e.OccasionsFranches < 2)
            yield break;
        bool dos = e.PassesDansLeDos >= 2;
        yield return ReglesAvancees.Equipe(ctx, "defense-exposee", TypeProbleme.DefenseExposee,
            0.55 + 0.1 * (e.OccasionsFranches - 2),
            $"{e.OccasionsFranches} occasions franches pour eux en {ctx.MinutesPour(20)} min" +
            (dos ? $", dont des ballons joués dans notre dos ({e.PassesDansLeDos})" : ""),
            dos ? "Notre ligne est trop haute : leurs attaquants partent dans notre dos"
                : "On se fait ouvrir trop facilement, il manque de la compacité",
            "On leur laisse de grosses occasions.",
            dos
                ? new[] { "Faire reculer la ligne défensive", "Demander aux latéraux de moins monter" }
                : new[] { "Se regrouper vite à la perte du ballon", "Resserrer les lignes" },
            dos ? CatalogueConsignes.LigneResterPlusBas : CatalogueConsignes.Regroupement,
            Domaine.Tactique, Difficulte.Evident,
            new StatComparee("Occasions franches", ctx.Delta(Camp.Nous, 20).OccasionsFranches, e.OccasionsFranches),
            new StatComparee("Ballons dans le dos", ctx.Delta(Camp.Nous, 20).PassesDansLeDos, e.PassesDansLeDos));
    }
}

/// <summary>On perd la bataille physique (duels).</summary>
public sealed class RegleBatailleDesDuels : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var n = ctx.Delta(Camp.Nous, 20);
        if (n.DuelsDisputes < 20)
            yield break;
        double taux = (double)n.DuelsGagnes / n.DuelsDisputes;
        if (taux > 0.4)
            yield break;
        int jaunes = ctx.EnJeu(Camp.Nous).Count(j => j.CartonJaune);
        bool prudence = jaunes >= 2;
        yield return ReglesAvancees.Equipe(ctx, "duels", TypeProbleme.BatailleDesDuels,
            0.5 + (0.4 - taux),
            $"On ne gagne que {n.DuelsGagnes} duels sur {n.DuelsDisputes} ({ReglesDeBase.Pct(taux)}) en {ctx.MinutesPour(20)} min",
            "Ils sont plus agressifs que nous, on subit physiquement",
            "On perd la bataille physique.",
            prudence
                ? new[] { "On a déjà des cartons : plutôt rester debout et couvrir", "Jouer plus vite pour éviter les duels" }
                : new[] { "Remettre de l'impact dans les duels", "Jouer plus vite pour éviter les duels" },
            prudence ? CatalogueConsignes.NePasSeJeter : CatalogueConsignes.SEngagerPlus,
            Domaine.Mental, Difficulte.Evident,
            new StatComparee("Duels gagnés", n.DuelsGagnes, n.DuelsDisputes - n.DuelsGagnes));
    }
}

/// <summary>On accumule les fautes et les cartons.</summary>
public sealed class RegleIndiscipline : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        int fautes = ReglesAvancees.Fautes(ctx, Camp.Nous, 20);
        int jaunes = ctx.EnJeu(Camp.Nous).Count(j => j.CartonJaune);
        if (fautes < 7 && jaunes < 3)
            yield break;
        yield return ReglesAvancees.Equipe(ctx, "indiscipline", TypeProbleme.Indiscipline,
            0.5 + 0.03 * Math.Max(0, fautes - 7) + 0.08 * Math.Max(0, jaunes - 2),
            jaunes >= 3 ? $"{jaunes} joueurs déjà avertis, {fautes} fautes en {ctx.MinutesPour(20)} min"
                        : $"{fautes} fautes en {ctx.MinutesPour(20)} min",
            "On est nerveux, on se jette : l'arbitre va finir par sortir un rouge",
            "On commet trop de fautes.",
            new[] { "Demander à toute l'équipe de rester sur ses appuis", "Calmer le jeu avec le ballon" },
            CatalogueConsignes.NePasSeJeter, Domaine.Mental, Difficulte.Evident,
            new StatComparee("Fautes", fautes, ReglesAvancees.Fautes(ctx, Camp.Adversaire, 20)));
    }
}

/// <summary>Ils sont nerveux (fautes, cartons) : on peut les provoquer.</summary>
public sealed class RegleAdversaireNerveux : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        int fautes = ReglesAvancees.Fautes(ctx, Camp.Adversaire, 20);
        int jaunes = ctx.EnJeu(Camp.Adversaire).Count(j => j.CartonJaune);
        if (fautes < 7 && jaunes < 3)
            yield break;
        yield return ReglesAvancees.Equipe(ctx, "adversaire-nerveux", TypeProbleme.Opportunite,
            0.45 + 0.04 * Math.Max(0, jaunes - 1),
            jaunes >= 2 ? $"{fautes} fautes et {jaunes} avertis chez eux" : $"{fautes} fautes chez eux en {ctx.MinutesPour(20)} min",
            "Ils sont nerveux et en retard : provoquons-les balle au pied",
            "Ils sont nerveux, il faut les provoquer.",
            new[] { "Consigne : Dribbles : Encourager", "Chercher les joueurs avertis en un contre un" },
            CatalogueConsignes.DribblesEncourager, Domaine.Mental, Difficulte.Evident,
            new StatComparee("Fautes", ReglesAvancees.Fautes(ctx, Camp.Nous, 20), fautes));
    }
}

/// <summary>On rend trop de ballons à la passe sans y être forcés.</summary>
public sealed class RegleJeuImprecis : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var n = ctx.Delta(Camp.Nous, 20);
        var e = ctx.Delta(Camp.Adversaire, 20);
        if (n.PassesTentees < 40 || n.PhasesSousPression > 0)
            yield break; // sous pression, c'est la règle « on étouffe » du banc de touche qui parle
        double taux = ReglesAvancees.Taux(n);
        if (taux > 0.72)
            yield break;
        yield return ReglesAvancees.Equipe(ctx, "imprecis", TypeProbleme.JeuImprecis,
            0.45 + (0.72 - taux) * 2,
            $"{n.PassesReussies} passes réussies sur {n.PassesTentees} ({ReglesDeBase.Pct(taux)}) en {ctx.MinutesPour(20)} min",
            "On rend le ballon trop vite, sans qu'ils nous pressent vraiment",
            "On perd trop de ballons à la passe.",
            new[] { "Jouer dans les pieds et soigner la première passe", "Prendre le temps de construire" },
            CatalogueConsignes.PasserDansLesPieds, Domaine.Joueurs, Difficulte.Moyen,
            new StatComparee("Passes réussies", taux, ReglesAvancees.Taux(e), Pourcentage: true));
    }
}

/// <summary>Nos contre-attaques font mal : il faut en faire une arme.</summary>
public sealed class RegleNosContres : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var n = ctx.Delta(Camp.Nous, 20);
        if (n.ContreAttaques < 3 || n.OccasionsFranches + n.DemiOccasions < 2)
            yield break;
        yield return ReglesAvancees.Equipe(ctx, "nos-contres", TypeProbleme.Opportunite,
            0.5,
            $"{n.ContreAttaques} contres en {ctx.MinutesPour(20)} min, qui ont amené {n.OccasionsFranches + n.DemiOccasions} occasions",
            "Nos contres font mal : il faut partir encore plus vite à la récupération",
            "On fait mal en contre.",
            new[] { "Consigne : Transition offensive : Contre-attaque", "Laisser un attaquant haut pour servir de relais" },
            CatalogueConsignes.ContreAttaque, Domaine.Tactique, Difficulte.Moyen,
            new StatComparee("Contre-attaques", n.ContreAttaques, ctx.Delta(Camp.Adversaire, 20).ContreAttaques));
    }
}

/// <summary>Début de match raté : ils tirent, nous pas.</summary>
public sealed class RegleEntameRatee : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        int t = ctx.Actuel.Minute;
        if (t < 8 || t > 20)
            yield break;
        var n = ctx.Actuel.Nous.Stats;
        var e = ctx.Actuel.Adversaire.Stats;
        if (e.Tirs < 3 || n.Tirs > 0 || ctx.PartPossessionNous() > 0.5)
            yield break;
        yield return ReglesAvancees.Equipe(ctx, "entame", TypeProbleme.EntameRatee,
            0.5 + 0.05 * (e.Tirs - 3),
            $"{e.Tirs} tirs pour eux, aucun pour nous, {ReglesDeBase.Pct(ctx.PartPossessionNous())} de possession",
            "On n'est pas entrés dans le match, on court après le ballon",
            "On a raté notre entame.",
            new[] { "Garder le ballon pour se rassurer", "Ralentir le rythme le temps de reprendre nos esprits" },
            CatalogueConsignes.RalentirLeRythme, Domaine.Mental, Difficulte.Evident,
            new StatComparee("Tirs", n.Tirs, e.Tirs),
            new StatComparee("Possession", ctx.PartPossessionNous(), 1 - ctx.PartPossessionNous(), Pourcentage: true));
    }
}

/// <summary>Juste après un but : garder la tête froide (mené) ou ne pas reculer (devant).</summary>
public sealed class RegleApresUnBut : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        int t = ctx.Actuel.Minute;
        var but = ctx.Actuel.Evenements.LastOrDefault(e => e.Type == TypeEvenement.But);
        if (but == null || t - but.Minute < 2 || t - but.Minute > 6 || t >= 85)
            yield break;
        var apres = ctx.Delta(Camp.Adversaire, t - but.Minute);
        var nousApres = ctx.Delta(Camp.Nous, t - but.Minute);
        int ecart = ctx.Actuel.Nous.Score - ctx.Actuel.Adversaire.Score;

        if (but.Camp == Camp.Nous && ecart >= 1 && apres.Tirs >= 2 && nousApres.Tirs == 0)
            yield return ReglesAvancees.Equipe(ctx, $"apres-but-{but.Minute}", TypeProbleme.MomentDuMatch, 0.5,
                $"Depuis notre but : {apres.Tirs} tirs pour eux, aucun pour nous",
                "On a reculé après avoir marqué, on les invite à revenir",
                "On a reculé depuis le but.",
                new[] { "Continuer à jouer comme avant le but", "Garder une ligne haute, ne pas subir" },
                CatalogueConsignes.LigneResterPlusHaut, Domaine.Mental, Difficulte.Moyen);
        else if (but.Camp == Camp.Adversaire && apres.Tirs >= 2 && nousApres.Tirs == 0)
            yield return ReglesAvancees.Equipe(ctx, $"apres-but-{but.Minute}", TypeProbleme.MomentDuMatch, 0.5,
                $"Depuis leur but : {apres.Tirs} tirs pour eux, aucun pour nous",
                "On a pris un coup sur la tête, ils en profitent",
                "Le but nous a fait mal.",
                new[] { "Se regrouper et souffler quelques minutes", "Garder le ballon pour casser leur élan" },
                CatalogueConsignes.Regroupement, Domaine.Mental, Difficulte.Moyen);
    }
}

/// <summary>Un joueur expulsé d'un côté ou de l'autre change tout.</summary>
public sealed class RegleSuperioriteNumerique : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        int rougesNous = ctx.Actuel.Nous.Joueurs.Count(j => j.CartonRouge);
        int rougesEux = ctx.Actuel.Adversaire.Joueurs.Count(j => j.CartonRouge);
        if (rougesNous == rougesEux || ctx.Actuel.Minute < 3)
            yield break;
        int ecart = ctx.Actuel.Nous.Score - ctx.Actuel.Adversaire.Score;
        if (rougesEux > rougesNous)
            yield return ReglesAvancees.Equipe(ctx, "superiorite", TypeProbleme.Superiorite,
                ecart <= 0 ? 0.65 : 0.5,
                $"Ils jouent à {11 - rougesEux + rougesNous} contre {11}",
                "On a un joueur de plus : il faut faire courir le ballon d'un côté à l'autre pour les épuiser",
                "Ils sont à dix, il faut en profiter.",
                new[] { "Consigne : Dribbles : Encourager", "Faire tourner le ballon et étirer leur bloc", "Être patients : la fatigue jouera pour nous" },
                CatalogueConsignes.DribblesEncourager, Domaine.Tactique, Difficulte.Evident);
        else
            yield return ReglesAvancees.Equipe(ctx, "inferiorite", TypeProbleme.Inferiorite,
                ecart >= 0 ? 0.7 : 0.6,
                $"On joue à {11 - rougesNous + rougesEux} contre 11",
                "À dix, il faut resserrer le bloc et ne pas courir après le ballon",
                "On est à dix, il faut s'organiser.",
                new[] { "Consigne : Transition défensive : Regroupement", "Garder deux lignes compactes", "Sortir un attaquant pour remettre un milieu" },
                CatalogueConsignes.Regroupement, Domaine.Tactique, Difficulte.Evident);
    }
}

/// <summary>Notre gardien nous maintient en vie : on concède trop.</summary>
public sealed class RegleGardienDecisif : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var gardien = ctx.EnJeu(Camp.Nous).FirstOrDefault(j => j.Poste == "GB");
        if (gardien == null)
            yield break;
        var d = ctx.Delta(Camp.Nous, gardien, 25);
        if (d.Arrets < 4)
            yield break;
        var e = ctx.Delta(Camp.Adversaire, 25);
        yield return new Diagnostic
        {
            Id = "gardien-decisif",
            Type = TypeProbleme.GardienDecisif,
            Minute = ctx.Actuel.Minute,
            Domaine = Domaine.Tactique,
            Difficulte = Difficulte.Evident,
            Gravite = ReglesDeBase.Borner(0.5 + 0.05 * (d.Arrets - 4), 0, 0.72),
            Symptome = $"{gardien.Nom} a fait {d.Arrets} arrêts en {ctx.MinutesPour(25)} min",
            Cause = $"{gardien.Nom} nous sauve, mais on leur laisse beaucoup trop de tirs",
            Vague = $"{gardien.Nom} nous sauve la mise.",
            Suggestions = new[] { "Protéger davantage la surface", "Ne pas laisser frapper aussi facilement" },
            JoueurId = gardien.Id,
            Details = ReglesDeBase.Details(("joueur", gardien.Nom)),
            AAppliquer = e.PassesDansLeDos >= 2 ? CatalogueConsignes.LigneResterPlusBas : CatalogueConsignes.Regroupement,
            Preuves = new[] { new StatComparee("Tirs cadrés", ctx.Delta(Camp.Nous, 25).TirsCadres, e.TirsCadres) },
        };
    }
}

/// <summary>Leur gardien sort tout : ne pas se décourager, varier les frappes.</summary>
public sealed class RegleGardienAdverseEnFeu : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var gardien = ctx.EnJeu(Camp.Adversaire).FirstOrDefault(j => j.Poste == "GB");
        if (gardien == null || gardien.Arrets < 5)
            yield break;
        yield return new Diagnostic
        {
            Id = "gardien-adverse",
            Type = TypeProbleme.AdversaireDangereux,
            Minute = ctx.Actuel.Minute,
            Domaine = Domaine.Mental,
            Difficulte = Difficulte.Evident,
            Gravite = 0.46,
            Symptome = $"Leur gardien {gardien.Nom} a déjà fait {gardien.Arrets} arrêts",
            Cause = $"{gardien.Nom} est dans un grand jour, il faut le mettre en difficulté autrement",
            Vague = $"Leur gardien {gardien.Nom} sort tout.",
            Suggestions = new[] { "Chercher la frappe dans la surface plutôt que de loin", "Ne pas se décourager : les occasions sont là" },
            JoueurId = gardien.Id,
            Details = ReglesDeBase.Details(("joueur", gardien.Nom)),
            AAppliquer = CatalogueConsignes.JouerDansLaSurface,
        };
    }
}

/// <summary>Ils ont le ballon mais ne nous font rien : rassurer, ne rien changer.</summary>
public sealed class RegleAdversaireSterile : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        double possession = ctx.PartPossessionNous();
        var e = ctx.Delta(Camp.Adversaire, 20);
        if (ctx.MinutesPour(20) < 15 || possession > 0.38 || e.Tirs > 2 || e.OccasionsFranches > 0)
            yield break;
        yield return ReglesAvancees.Equipe(ctx, "adversaire-sterile", TypeProbleme.Opportunite, 0.45,
            $"{ReglesDeBase.Pct(1 - possession)} de possession pour eux, mais {e.Tirs} tir{(e.Tirs > 1 ? "s" : "")} en {ctx.MinutesPour(20)} min",
            "Ils ont le ballon mais ne nous font aucun mal : notre bloc tient, on peut les attendre",
            "Ils ont le ballon mais ne nous inquiètent pas.",
            new[] { "Consigne : Transition offensive : Contre-attaque", "Rester patients et bien en place" },
            CatalogueConsignes.ContreAttaque, Domaine.Tactique, Difficulte.Subtil,
            new StatComparee("Tirs", ctx.Delta(Camp.Nous, 20).Tirs, e.Tirs),
            new StatComparee("Possession", possession, 1 - possession, Pourcentage: true));
    }
}

/// <summary>Beaucoup de demi-occasions, aucune vraie : il manque le dernier geste.</summary>
public sealed class RegleDemiOccasions : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var n = ctx.Delta(Camp.Nous, 20);
        if (n.DemiOccasions < 4 || n.OccasionsFranches > 0)
            yield break;
        yield return ReglesAvancees.Equipe(ctx, "demi-occasions", TypeProbleme.Opportunite, 0.46,
            $"{n.DemiOccasions} demi-occasions en {ctx.MinutesPour(20)} min, mais aucune occasion franche",
            "On approche souvent mais il manque la dernière passe : il faut entrer dans la surface",
            "On approche, mais sans vraie occasion.",
            new[] { "Consigne : Patience : Jouer le ballon dans la surface", "Une passe de plus avant de frapper" },
            CatalogueConsignes.JouerDansLaSurface, Domaine.Tactique, Difficulte.Moyen,
            new StatComparee("Demi-occasions", n.DemiOccasions, ctx.Delta(Camp.Adversaire, 20).DemiOccasions),
            new StatComparee("Occasions franches", n.OccasionsFranches, ctx.Delta(Camp.Adversaire, 20).OccasionsFranches));
    }
}

/// <summary>Fin de match, on mène d'un but et ils poussent.</summary>
public sealed class RegleFinDeMatchSousPression : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        int ecart = ctx.Actuel.Nous.Score - ctx.Actuel.Adversaire.Score;
        if (ctx.Actuel.Minute < 75 || ecart != 1)
            yield break;
        var e = ctx.Delta(Camp.Adversaire, 10);
        var n = ctx.Delta(Camp.Nous, 10);
        if (e.Tirs < 3 || e.Tirs < 2 * Math.Max(1, n.Tirs))
            yield break;
        yield return ReglesAvancees.Equipe(ctx, "fin-sous-pression", TypeProbleme.MomentDuMatch,
            0.6 + 0.04 * (e.Tirs - 3),
            $"{e.Tirs} tirs pour eux contre {n.Tirs} sur les {ctx.MinutesPour(10)} dernières minutes",
            "Ils poussent pour égaliser : il faut tenir ce but d'avance",
            "Ils poussent fort, il faut tenir.",
            new[] { "Reculer le bloc et fermer l'axe", "Garder le ballon dans leur moitié de terrain", "Faire entrer un défenseur de plus" },
            CatalogueConsignes.LigneResterPlusBas, Domaine.Tactique, Difficulte.Evident,
            new StatComparee("Tirs", n.Tirs, e.Tirs));
    }
}

/// <summary>Un de nos joueurs ne touche presque pas le ballon.</summary>
public sealed class RegleJoueurAbsent : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        if (ctx.Actuel.Minute < 25)
            yield break;
        // Le gardien touche peu de ballons, c'est normal (il est repéré par son poste ou ses arrêts).
        foreach (var j in ctx.EnJeu(Camp.Nous).Where(j => j.Poste != "GB" && j.Arrets == 0 && j.MinutesJouees >= 25))
        {
            var d = ctx.Delta(Camp.Nous, j, 25);
            int actions = d.PassesTentees + d.DuelsDisputes + d.Tirs + d.DribblesReussis + d.Interceptions;
            if (actions > 4)
                continue;
            yield return new Diagnostic
            {
                Id = $"absent-{j.Id}",
                Type = TypeProbleme.JoueurAbsent,
                Minute = ctx.Actuel.Minute,
                Domaine = Domaine.Joueurs,
                Difficulte = Difficulte.Subtil,
                Gravite = 0.45 + 0.02 * (4 - actions),
                Symptome = $"{Joueurs.Avec(j)} n'a touché que {actions} ballon{(actions > 1 ? "s" : "")} en {ctx.MinutesPour(25)} min",
                Cause = $"{j.Nom} est absent du match, il ne vient pas chercher le ballon",
                Vague = $"On ne voit pas {j.Nom}.",
                Suggestions = new[] { $"Demander à {j.Nom} de décrocher pour toucher plus de ballons", $"Le faire changer de côté pour le relancer" },
                JoueurId = j.Id,
                Details = ReglesDeBase.Details(("joueur", j.Nom)),
                AAppliquer = ConsignesJoueur.Decrocher(j.Id, j.Nom),
            };
        }
    }
}

/// <summary>Un joueur enchaîne les erreurs graves.</summary>
public sealed class RegleErreursIndividuelles : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        foreach (var j in ctx.EnJeu(Camp.Nous).Where(j => j.Erreurs >= 2))
        {
            bool gardien = j.Poste == "GB";
            yield return new Diagnostic
            {
                Id = $"erreurs-{j.Id}",
                Type = TypeProbleme.ErreursIndividuelles,
                Minute = ctx.Actuel.Minute,
                Domaine = Domaine.Joueurs,
                Difficulte = Difficulte.Evident,
                Gravite = ReglesDeBase.Borner(0.55 + 0.08 * (j.Erreurs - 2), 0, 0.74),
                Symptome = $"{Joueurs.Avec(j)} a déjà commis {j.Erreurs} erreurs",
                Cause = gardien ? $"{j.Nom} est fébrile, ses relances nous mettent en danger"
                                : $"{j.Nom} n'est pas serein, il prend des risques qu'il ne maîtrise pas",
                Vague = $"{j.Nom} n'est pas serein.",
                Suggestions = gardien
                    ? new[] { $"Demander à {j.Nom} de dégager long, sans risque", "Le rassurer à la pause" }
                    : new[] { $"Demander à {j.Nom} de jouer simple, sans risque", ctx.Actuel.Minute >= Joueurs.MinuteChangementMeforme ? $"Envisager de remplacer {j.Nom}" : $"Le rassurer : il a le temps de se reprendre" },
                JoueurId = j.Id,
                Details = ReglesDeBase.Details(("joueur", j.Nom)),
                AAppliquer = gardien ? CatalogueConsignes.SortiesLongues : ConsignesJoueur.MoinsDeRisques(j.Id, j.Nom),
            };
        }
    }
}

/// <summary>Un attaquant gâche plusieurs grosses occasions.</summary>
public sealed class RegleFinisseurMaladroit : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        foreach (var j in ctx.EnJeu(Camp.Nous).Where(j => j.OccasionsManquees >= 2 && j.Buts == 0))
        {
            yield return new Diagnostic
            {
                Id = $"maladroit-{j.Id}",
                Type = TypeProbleme.Finition,
                Minute = ctx.Actuel.Minute,
                Domaine = Domaine.Mental,
                Difficulte = Difficulte.Evident,
                Gravite = 0.46 + 0.04 * (j.OccasionsManquees - 2),
                Symptome = $"{Joueurs.Avec(j)} a manqué {j.OccasionsManquees} grosses occasions",
                Cause = $"{j.Nom} se procure les occasions mais manque de sang-froid",
                Vague = $"{j.Nom} manque de réussite devant le but.",
                Suggestions = new[] { $"Rassurer {j.Nom} : il est au bon endroit", $"Chercher {j.Nom} dans de meilleures conditions, plus près du but" },
                JoueurId = j.Id,
                Details = ReglesDeBase.Details(("joueur", j.Nom)),
                AAppliquer = j.Tirs >= 5 ? ConsignesJoueur.TirerMoins(j.Id, j.Nom) : null,
            };
        }
    }
}
