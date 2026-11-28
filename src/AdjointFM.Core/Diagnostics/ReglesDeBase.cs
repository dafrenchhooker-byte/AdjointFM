using System.Globalization;
using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Match;

namespace AdjointFM.Core.Diagnostics;

/// <summary>Les règles fournies avec le mod. Chacune relie un symptôme à une cause et à des suggestions.</summary>
public static class ReglesDeBase
{
    /// <summary>Toutes les règles : les grandes tendances, puis la deuxième série (ReglesAvancees).</summary>
    public static IReadOnlyList<IRegleDiagnostic> Toutes { get; } = Base().Concat(ReglesAvancees.Toutes).ToList();

    private static IEnumerable<IRegleDiagnostic> Base() => new IRegleDiagnostic[]
    {
        new RegleFlancFaible(),
        new RegleJoueurEnDifficulte(),
        new RegleJoueurEnDessous(),
        new RegleJoueurEnForme(),
        new RegleFautesRepetees(),
        new RegleAdversaireDangereux(),
        new RegleAdversaireFragile(),
        new RegleGestionDuScore(),
        new RegleRessenti(),
        new RegleFatigue(),
        new RegleRisqueDeuxiemeJaune(),
        new RegleProfondeurExploitee(),
        new ReglePressingInefficace(),
        new RegleEspaceEntreLignes(),
        new RegleDominationSterile(),
    };

    internal static double Borner(double v, double min = 0, double max = 1) => Math.Max(min, Math.Min(max, v));
    internal static string Pct(double v) => (v * 100).ToString("0", CultureInfo.InvariantCulture) + " %";
    internal static string N(double v, string f = "0.00") => v.ToString(f, CultureInfo.InvariantCulture);
    internal static double Taux(int reussis, int total) => total > 0 ? (double)reussis / total : 0;

    internal static Dictionary<string, string> Details(params (string Cle, object Valeur)[] valeurs) =>
        valeurs.ToDictionary(v => v.Cle, v => Convert.ToString(v.Valeur, CultureInfo.InvariantCulture) ?? "");
}

/// <summary>Un de nos côtés prend l'eau : la majorité des attaques adverses passe par là.</summary>
public sealed class RegleFlancFaible : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var r = ctx.Reglages;
        int fenetre = r.FenetreCouloir;
        var adv = ctx.Delta(Camp.Adversaire, fenetre);
        double total = adv.EntreesParCouloir.Total;
        if (total < r.FlancEntreesMinimum)
            yield break;

        foreach (var couloirAdverse in new[] { Couloir.Gauche, Couloir.Droite })
        {
            double part = adv.EntreesParCouloir[couloirAdverse] / total;
            if (part < r.FlancPartMinimum ||
                ctx.Intervalle(adv.EntreesParCouloir[couloirAdverse], total).Basse < r.FlancPartBorneBasse)
                continue;

            double xgTotal = adv.XgParCouloir.Total;
            double partXg = xgTotal > 0 ? adv.XgParCouloir[couloirAdverse] / xgTotal : part;
            var notreCouloir = ParCouloir.VuParLAutreEquipe(couloirAdverse);
            string cote = Postes.NomCouloir(notreCouloir);

            var nosJoueurs = ctx.EnJeu(Camp.Nous).Where(j => Postes.CouloirDe(j.Poste) == notreCouloir).ToList();
            var lateral = nosJoueurs.FirstOrDefault(j => Postes.EstLateral(j.Poste));
            var ailier = nosJoueurs.FirstOrDefault(j => Postes.EstCoteOffensif(j.Poste));

            // Le joueur de notre côté qui perd le plus ses duels…
            var enDifficulte = nosJoueurs
                .Select(j => (Joueur: j, D: ctx.Delta(Camp.Nous, j, fenetre)))
                .Where(x => x.D.DuelsDisputes >= 3)
                .OrderBy(x => ReglesDeBase.Taux(x.D.DuelsGagnes, x.D.DuelsDisputes))
                .FirstOrDefault();
            // … et l'adversaire de ce côté qui en gagne le plus.
            var bourreau = ctx.EnJeu(Camp.Adversaire)
                .Where(j => Postes.CouloirDe(j.Poste) == couloirAdverse)
                .Select(j => (Joueur: j, D: ctx.Delta(Camp.Adversaire, j, fenetre)))
                .Where(x => x.D.DuelsGagnes >= 3)
                .OrderByDescending(x => x.D.DuelsGagnes)
                .FirstOrDefault();

            string cause;
            string? joueurId = null;
            if (enDifficulte.Joueur != null &&
                ReglesDeBase.Taux(enDifficulte.D.DuelsGagnes, enDifficulte.D.DuelsDisputes) <= 0.45)
            {
                int perdus = enDifficulte.D.DuelsDisputes - enDifficulte.D.DuelsGagnes;
                cause = $"{enDifficulte.Joueur.Nom} ({enDifficulte.Joueur.Poste}) perd ses duels : " +
                        $"{perdus} perdus sur {enDifficulte.D.DuelsDisputes}" +
                        (bourreau.Joueur != null ? $", face à {bourreau.Joueur.Nom}" : "");
                joueurId = enDifficulte.Joueur.Id;
            }
            else
            {
                cause = $"Notre côté {cote} n'est pas assez protégé";
            }

            var suggestions = new List<string>();
            if (ailier != null && lateral != null)
                suggestions.Add($"Demander à {ailier.Nom} de redescendre aider {lateral.Nom}");
            suggestions.Add($"Doubler le couloir {cote} : consigne au milieu de ce côté de rester plus bas");
            if (lateral != null && (lateral.Condition < 0.7 || lateral.CartonJaune))
            {
                string raison = lateral.CartonJaune ? "averti" : $"à {ReglesDeBase.Pct(lateral.Condition)} de condition";
                suggestions.Add($"Remplacer {lateral.Nom} ({raison})");
            }

            yield return new Diagnostic
            {
                Id = $"flanc-{notreCouloir}",
                Type = TypeProbleme.FlancFaible,
                Minute = ctx.Actuel.Minute,
                Domaine = Domaine.Tactique,
                Difficulte = Difficulte.Moyen,
                Gravite = ReglesDeBase.Borner(
                    ReglesDeBase.Borner((part - 0.4) / 0.35) * ReglesDeBase.Borner(total / 12, 0.5, 1)
                    + (partXg >= 0.5 ? 0.15 : 0)),
                Symptome = $"{ReglesDeBase.Pct(part)} des attaques adverses passent par notre côté {cote} " +
                           $"({adv.EntreesParCouloir[couloirAdverse]:0} entrées dans le dernier tiers sur {total:0} en {ctx.MinutesPour(fenetre)} min)",
                Cause = cause,
                Suggestions = suggestions,
                Vague = $"On souffre sur notre côté {cote}.",
                JoueurId = joueurId,
                Details = ReglesDeBase.Details(
                    ("couloir", notreCouloir), ("part", ReglesDeBase.N(part)), ("part_xg", ReglesDeBase.N(partXg)),
                    ("joueur", enDifficulte.Joueur?.Nom ?? ""), ("adversaire", bourreau.Joueur?.Nom ?? "")),
            };
        }
    }
}

/// <summary>Un de nos joueurs perd ses duels ou rate ses passes.</summary>
public sealed class RegleJoueurEnDifficulte : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var r = ctx.Reglages;
        foreach (var joueur in ctx.EnJeu(Camp.Nous).Where(j => j.Poste != "GB"))
        {
            // On regarde d'abord le dernier quart d'heure (problème récent), puis des
            // périodes plus longues jusqu'au match entier : un joueur ne dispute que
            // quelques duels par quart d'heure, il faut du volume pour conclure.
            EtatJoueur d = joueur;
            int fenetre = 0;
            bool duels = false, passes = false;
            foreach (int f in new[] { r.Fenetre, r.FenetreJoueur, int.MaxValue })
            {
                d = ctx.Delta(Camp.Nous, joueur, f);
                fenetre = f;
                // « Même dans le meilleur cas », il reste sous le taux attendu.
                duels = d.DuelsDisputes >= r.JoueurDuelsMinimum &&
                        ctx.Intervalle(d.DuelsGagnes, d.DuelsDisputes).Haute <= r.JoueurDuelsTauxMaximum;
                passes = d.PassesTentees >= r.JoueurPassesMinimum &&
                         ctx.Intervalle(d.PassesReussies, d.PassesTentees).Haute <= r.JoueurPassesTauxMaximum;
                if (duels || passes)
                    break;
            }
            if (!duels && !passes)
                continue;

            double tauxDuels = ReglesDeBase.Taux(d.DuelsGagnes, d.DuelsDisputes);
            double tauxPasses = ReglesDeBase.Taux(d.PassesReussies, d.PassesTentees);

            var symptomes = new List<string>();
            var suggestions = new List<string>();
            if (duels)
            {
                symptomes.Add($"{d.DuelsDisputes - d.DuelsGagnes} duels perdus sur {d.DuelsDisputes}");
                suggestions.Add($"Demander à {joueur.Nom} de moins s'engager et de rester en couverture");
            }
            if (passes)
            {
                symptomes.Add($"{d.PassesReussies} passes réussies sur {d.PassesTentees} ({ReglesDeBase.Pct(tauxPasses)})");
                suggestions.Add($"Demander à {joueur.Nom} de prendre moins de risques à la passe");
            }
            if (ctx.Actuel.Minute >= Joueurs.MinuteChangementMeforme)
                suggestions.Add($"Envisager de remplacer {joueur.Nom}");

            // Un joueur en difficulté est important, rarement urgent : plafond à 0,78.
            double gravite = 0.3
                             + (duels ? 0.5 - tauxDuels : 0)
                             + (passes ? (0.82 - tauxPasses) * 0.8 : 0);

            yield return new Diagnostic
            {
                Id = $"en-dessous-{joueur.Id}", // même identifiant que RegleJoueurEnDessous : on n'en parle qu'une fois
                Type = TypeProbleme.JoueurEnDifficulte,
                Minute = ctx.Actuel.Minute,
                Domaine = Domaine.Joueurs,
                Difficulte = Difficulte.Moyen,
                Gravite = ReglesDeBase.Borner(gravite, 0, 0.78),
                Symptome = $"{joueur.Nom} ({joueur.Poste}) : {string.Join(", ", symptomes)} " +
                           (fenetre == int.MaxValue ? "depuis le début du match" : $"en {ctx.MinutesPour(fenetre)} min"),
                Cause = duels
                    ? $"{joueur.Nom} est dominé dans les duels"
                    : $"{joueur.Nom} est en difficulté balle au pied, sous pression",
                Suggestions = suggestions,
                Vague = $"{joueur.Nom} n'est pas dans son match.",
                JoueurId = joueur.Id,
                AAppliquer = passes ? AdjointFM.Core.Consignes.ConsignesJoueur.MoinsDeRisques(joueur.Id, joueur.Nom) : null,
                Details = ReglesDeBase.Details(
                    ("joueur", joueur.Nom), ("taux_duels", ReglesDeBase.N(tauxDuels)), ("taux_passes", ReglesDeBase.N(tauxPasses))),
            };
        }
    }
}

/// <summary>Un joueur est à bout physiquement.</summary>
public sealed class RegleFatigue : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        double seuil = ctx.Reglages.FatigueSeuil;
        foreach (var joueur in ctx.EnJeu(Camp.Nous).Where(j => j.Poste != "GB" && j.Condition <= seuil))
        {
            var suggestions = new List<string> { $"Remplacer {joueur.Nom}" };
            if (ctx.Actuel.Minute < 60)
                suggestions.Add($"Ou lui demander de presser moins souvent pour se ménager");

            yield return new Diagnostic
            {
                Id = $"fatigue-{joueur.Id}",
                Type = TypeProbleme.Fatigue,
                Minute = ctx.Actuel.Minute,
                Domaine = Domaine.Physique,
                Difficulte = Difficulte.Moyen,
                Gravite = ReglesDeBase.Borner(0.4 + (seuil - joueur.Condition) * 2.5 + (joueur.CartonJaune ? 0.15 : 0)),
                Symptome = $"{joueur.Nom} ({joueur.Poste}) est à {ReglesDeBase.Pct(joueur.Condition)} de condition physique" +
                           (joueur.CartonJaune ? ", et il est averti" : ""),
                Cause = "Il fatigue : risque de blessure et de baisse de niveau",
                Suggestions = suggestions,
                Vague = $"{joueur.Nom} commence à tirer la langue.",
                JoueurId = joueur.Id,
                AAppliquer = ctx.Actuel.Minute < 60 ? AdjointFM.Core.Consignes.ConsignesJoueur.PresserMoins(joueur.Id, joueur.Nom) : null,
                Details = ReglesDeBase.Details(("joueur", joueur.Nom), ("condition", ReglesDeBase.N(joueur.Condition))),
            };
        }
    }
}

/// <summary>Un défenseur averti continue à aller au duel : risque d'expulsion.</summary>
public sealed class RegleRisqueDeuxiemeJaune : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        foreach (var joueur in ctx.EnJeu(Camp.Nous).Where(j => j.CartonJaune && (Postes.EstDefensif(j.Poste) || j.Poste.Length == 0 || j.Fautes >= 2)))
        {
            var d = ctx.Delta(Camp.Nous, joueur);
            // Des fautes depuis le début du match, ou beaucoup de duels récents : il est sur le fil.
            if (d.DuelsDisputes < ctx.Reglages.JauneDuelsMinimum && joueur.Fautes < 2)
                continue;
            int perdus = d.DuelsDisputes - d.DuelsGagnes + joueur.Fautes;

            yield return new Diagnostic
            {
                Id = $"jaune-{joueur.Id}",
                Type = TypeProbleme.RisqueDeuxiemeJaune,
                Minute = ctx.Actuel.Minute,
                Domaine = Domaine.Mental,
                Difficulte = Difficulte.Moyen,
                // Ce qui inquiète, c'est surtout de perdre ses duels (donc de devoir faire faute).
                Gravite = ReglesDeBase.Borner(
                    0.35 + 0.8 * Math.Max(0, (double)(d.DuelsDisputes - d.DuelsGagnes) / Math.Max(1, d.DuelsDisputes) - 0.45)
                    + 0.08 * joueur.Fautes
                    + 0.01 * Math.Min(d.DuelsDisputes, 15) + (joueur.Condition < 0.7 ? 0.1 : 0), 0, 0.95),
                Symptome = joueur.Fautes >= 2
                    ? $"{joueur.Nom} est averti et a déjà commis {joueur.Fautes} fautes"
                    : $"{joueur.Nom}{(joueur.Poste.Length > 0 ? $" ({joueur.Poste})" : "")} est averti et a disputé {d.DuelsDisputes} duels " +
                      $"en {ctx.Minutes} min ({d.DuelsDisputes - d.DuelsGagnes} perdus)",
                Cause = "Il risque un deuxième carton jaune",
                Suggestions = new[]
                {
                    $"Demander à {joueur.Nom} de lever le pied dans les duels",
                    ctx.Actuel.Minute >= Joueurs.MinuteChangementAverti
                        ? $"Remplacer {joueur.Nom} avant qu'il ne soit expulsé"
                        : $"Décaler {joueur.Nom} pour qu'il soit moins exposé aux duels",
                },
                Vague = $"Attention à {joueur.Nom}, il est sur le fil avec son carton.",
                JoueurId = joueur.Id,
                AAppliquer = AdjointFM.Core.Consignes.ConsignesJoueur.TaclerMoins(joueur.Id, joueur.Nom),
                Details = ReglesDeBase.Details(("joueur", joueur.Nom), ("duels", d.DuelsDisputes), ("perdus", perdus)),
            };
        }
    }
}

/// <summary>L'adversaire joue dans notre dos.</summary>
public sealed class RegleProfondeurExploitee : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var r = ctx.Reglages;
        int n = ctx.Delta(Camp.Adversaire).PassesDansLeDos;
        if (n < r.ProfondeurMinimum)
            yield break;

        double ligne = ctx.Moyenne(Camp.Nous, c => c.HauteurLigneDefensive);
        bool ligneHaute = ligne >= r.LigneHaute;

        var suggestions = new List<string>();
        if (ligneHaute)
            suggestions.Add("Baisser la ligne défensive d'un cran");
        suggestions.Add("Demander aux défenseurs centraux de couvrir la profondeur");
        suggestions.Add("Presser davantage le porteur pour l'empêcher de lever la tête");

        yield return new Diagnostic
        {
            Id = "profondeur",
            Type = TypeProbleme.ProfondeurExploitee,
            Minute = ctx.Actuel.Minute,
            Domaine = Domaine.Tactique,
            Difficulte = Difficulte.Moyen,
            Gravite = ReglesDeBase.Borner(0.3 + 0.08 * n + (ligneHaute ? 0.15 : 0)),
            Symptome = $"{n} ballons joués dans notre dos en {ctx.Minutes} min",
            Cause = ligneHaute
                ? $"Notre ligne défensive est haute ({ligne:0} m) et ils exploitent l'espace derrière"
                : "Ils trouvent la profondeur entre nos défenseurs",
            Suggestions = suggestions,
                AAppliquer = AdjointFM.Core.Consignes.CatalogueConsignes.LigneResterPlusBas,
            Vague = "Ils nous prennent dans le dos.",
            Details = ReglesDeBase.Details(("ballons", n), ("hauteur_ligne_m", ReglesDeBase.N(ligne, "0"))),
        };
    }
}

/// <summary>Notre pressing ne récupère rien (et fatigue l'équipe).</summary>
public sealed class ReglePressingInefficace : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var r = ctx.Reglages;
        var nous = ctx.Delta(Camp.Nous);
        if (nous.PressingsTentes < r.PressingMinimum)
            yield break;
        double taux = ReglesDeBase.Taux(nous.PressingsReussis, nous.PressingsTentes);
        if (ctx.Intervalle(nous.PressingsReussis, nous.PressingsTentes).Haute > r.PressingTauxMaximum)
            yield break;

        var joueurs = ctx.EnJeu(Camp.Nous).Where(j => j.Poste != "GB").ToList();
        double condition = joueurs.Count > 0 ? joueurs.Average(j => j.Condition) : 1;
        bool epuisant = condition < r.ConditionEquipeBasse;

        yield return new Diagnostic
        {
            Id = "pressing",
            Type = TypeProbleme.PressingInefficace,
            Minute = ctx.Actuel.Minute,
            Domaine = Domaine.Tactique,
            Difficulte = Difficulte.Subtil,
            Gravite = ReglesDeBase.Borner(0.3 + (0.3 - taux) * 1.5 + (epuisant ? 0.1 : 0)),
            Symptome = $"Notre pressing ne récupère que {nous.PressingsReussis} ballons sur {nous.PressingsTentes} " +
                       $"({ReglesDeBase.Pct(taux)}) en {ctx.Minutes} min",
            Cause = epuisant
                ? $"Il ne fonctionne pas et il épuise l'équipe (condition moyenne {ReglesDeBase.Pct(condition)})"
                : "L'adversaire ressort trop facilement de notre pressing",
            Suggestions = new[]
            {
                "Baisser l'intensité du pressing",
                "Reculer la ligne de pressing et défendre en bloc",
            },
            Vague = "Notre pressing ne sert pas à grand-chose.",
            Details = ReglesDeBase.Details(("taux", ReglesDeBase.N(taux)), ("condition_moyenne", ReglesDeBase.N(condition))),
        };
    }
}

/// <summary>L'adversaire trouve des joueurs libres entre notre milieu et notre défense.</summary>
public sealed class RegleEspaceEntreLignes : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var r = ctx.Reglages;
        int n = ctx.Delta(Camp.Adversaire).ReceptionsEntreLignes;
        if (n < r.EntreLignesMinimum)
            yield break;

        var principal = ctx.EnJeu(Camp.Adversaire)
            .Select(j => (Joueur: j, Receptions: ctx.Delta(Camp.Adversaire, j).ReceptionsEntreLignes))
            .Where(x => x.Receptions >= 3)
            .OrderByDescending(x => x.Receptions)
            .FirstOrDefault();
        bool aUnMilieuDefensif = ctx.EnJeu(Camp.Nous).Any(j => j.Poste == "MDC");

        var suggestions = new List<string> { "Resserrer le bloc : réduire l'écart entre la défense et le milieu" };
        suggestions.Add(aUnMilieuDefensif
            ? "Demander au milieu défensif de rester devant la défense"
            : "Passer avec un milieu défensif devant la défense");
        if (principal.Joueur != null)
            suggestions.Add($"Marquer {principal.Joueur.Nom} individuellement");

        yield return new Diagnostic
        {
            Id = "entre-lignes",
            Type = TypeProbleme.EspaceEntreLignes,
            Minute = ctx.Actuel.Minute,
            Domaine = Domaine.Tactique,
            Difficulte = Difficulte.Subtil,
            Gravite = ReglesDeBase.Borner(0.4 + 0.06 * (n - r.EntreLignesMinimum)),
            Symptome = $"Ils ont reçu {n} ballons entre notre milieu et notre défense en {ctx.Minutes} min" +
                       (principal.Joueur != null ? $", dont {principal.Receptions} pour {principal.Joueur.Nom}" : ""),
            Cause = "Il y a trop d'espace entre nos lignes",
            Suggestions = suggestions,
            Vague = "Ils trouvent trop facilement des solutions au milieu.",
            JoueurId = principal.Joueur?.Id,
            Details = ReglesDeBase.Details(("receptions", n), ("adversaire", principal.Joueur?.Nom ?? "")),
        };
    }
}

/// <summary>On a le ballon mais on ne se crée rien.</summary>
public sealed class RegleDominationSterile : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var r = ctx.Reglages;
        var nous = ctx.Delta(Camp.Nous);
        double possession = ctx.PartPossessionNous();
        if (possession < r.SterilePossessionMinimum || nous.Xg > r.SterileXgMaximum ||
            nous.EntreesDernierTiers < r.SterileEntreesMinimum)
            yield break;

        yield return new Diagnostic
        {
            Id = "domination-sterile",
            Type = TypeProbleme.DominationSterile,
            Minute = ctx.Actuel.Minute,
            Domaine = Domaine.Tactique,
            Difficulte = Difficulte.Moyen,
            Gravite = ReglesDeBase.Borner(0.3 + (possession - r.SterilePossessionMinimum) * 2 + (r.SterileXgMaximum - nous.Xg), 0, 0.8),
            Symptome = $"{ReglesDeBase.Pct(possession)} de possession et {nous.EntreesDernierTiers} entrées dans le dernier tiers, " +
                       $"mais {nous.Tirs} tir(s) pour {ReglesDeBase.N(nous.Xg)} xG en {ctx.Minutes} min",
            Cause = "On a le ballon mais on ne se crée rien : jeu trop lent ou trop prévisible",
            Suggestions = new[]
            {
                "Jouer dans les espaces plutôt que dans les pieds, et accélérer le rythme",
                "Chercher plus de centres et de frappes de loin",
                "Faire entrer un joueur qui attaque la profondeur",
            },
            Vague = "On a le ballon mais on n'en fait rien.",
            AAppliquer = AdjointFM.Core.Consignes.CatalogueConsignes.PasserDansLesEspaces,
            Details = ReglesDeBase.Details(("possession", ReglesDeBase.N(possession)), ("xg", ReglesDeBase.N(nous.Xg))),
        };
    }
}
