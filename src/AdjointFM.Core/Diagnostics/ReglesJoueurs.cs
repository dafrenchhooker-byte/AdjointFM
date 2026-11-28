using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Match;
using AdjointFM.Core.Suivi;

namespace AdjointFM.Core.Diagnostics;

/// <summary>Outils communs aux règles sur les joueurs.</summary>
public static class Joueurs
{
    public static List<EvaluationJoueur> Fiables(ContexteDiagnostic ctx, Camp camp) =>
        Evaluateur.Equipe(ctx.Actuel, camp).Where(e => e.Fiable && e.Joueur.EnJeu).ToList();

    public static int Ecart(ContexteDiagnostic ctx) => ctx.Actuel.Nous.Score - ctx.Actuel.Adversaire.Score;

    /// <summary>Avant cette minute, l'adjoint ne propose pas de sortir un joueur pour méforme.</summary>
    public const int MinuteChangementMeforme = 55;

    /// <summary>Avant cette minute, pas de changement proposé pour un joueur averti.</summary>
    public const int MinuteChangementAverti = 30;

    public static string Avec(EtatJoueur j) => j.Numero > 0 ? $"{j.Nom} (n°{j.Numero})" : j.Nom;

    public static string N1(double v) => v.ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
}

/// <summary>
/// Un de nos joueurs est nettement en dessous du reste de l'équipe, même si le
/// résultat est bon (« on mène 3-0 mais Martin passe à côté »).
/// </summary>
public sealed class RegleJoueurEnDessous : IRegleDiagnostic
{
    public double EcartAvecEquipe { get; init; } = 0.9;
    public double NoteMaximum { get; init; } = 6.3;

    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var equipe = Joueurs.Fiables(ctx, Camp.Nous);
        if (equipe.Count < 4)
            yield break;
        double moyenne = equipe.Average(e => e.Note);
        int ecart = Joueurs.Ecart(ctx);

        foreach (var e in equipe.Where(e => e.Note <= NoteMaximum && e.Note <= moyenne - EcartAvecEquipe))
        {
            var j = e.Joueur;
            var principal = e.Negatifs.FirstOrDefault();
            var suggestions = new List<string>();
            string cause = principal?.Libelle switch
            {
                "passe ratée" or "passes ratées" => $"{j.Nom} gaspille trop de ballons à la passe",
                "duel perdu" or "duels perdus" => $"{j.Nom} est dominé dans les duels",
                "ballon perdu" or "ballons perdus" => $"{j.Nom} perd des ballons dangereux",
                "occasion manquée" or "occasions manquées" => $"{j.Nom} manque de réalisme devant le but",
                "faute" or "fautes" => $"{j.Nom} est en retard et fait trop de fautes",
                _ => $"{j.Nom} n'est pas dans son match",
            };
            switch (principal?.Libelle)
            {
                case "passe ratée" or "passes ratées" or "ballon perdu" or "ballons perdus":
                    suggestions.Add(principal?.Libelle is "ballon perdu" or "ballons perdus"
                        ? $"Demander à {j.Nom} de moins dribbler et de jouer simple"
                        : $"Demander à {j.Nom} de prendre moins de risques à la passe");
                    break;
                case "duel perdu" or "duels perdus":
                    suggestions.Add($"Faire aider {j.Nom} par un coéquipier, ou lui demander de moins s'engager");
                    break;
                case "faute" or "fautes":
                    suggestions.Add($"Demander à {j.Nom} de lever le pied");
                    break;
                case "occasion manquée" or "occasions manquées":
                    suggestions.Add($"Rassurer {j.Nom} : il se crée des occasions, il faut rester patient");
                    break;
            }
            // Pas de changement pour méforme avant l'heure de jeu : il a le temps de se reprendre.
            if (ctx.Actuel.Minute >= Joueurs.MinuteChangementMeforme)
                suggestions.Add(ecart >= 2
                    ? $"Le match est maîtrisé : c'est le bon moment pour sortir {j.Nom}"
                    : $"Envisager de remplacer {j.Nom}");
            else if (suggestions.Count == 0)
                suggestions.Add($"Parler à {j.Nom} : il a le temps de se reprendre");

            yield return new Diagnostic
            {
                Id = $"en-dessous-{j.Id}",
                Type = TypeProbleme.JoueurEnDifficulte,
                Minute = ctx.Actuel.Minute,
                Domaine = Domaine.Joueurs,
                Difficulte = Difficulte.Moyen,
                Gravite = ReglesDeBase.Borner(0.45 + (moyenne - e.Note - EcartAvecEquipe) * 0.25, 0, 0.78),
                Symptome = $"{Joueurs.Avec(j)} est en dessous : {Joueurs.N1(e.Note)} contre {Joueurs.N1(moyenne)} " +
                           $"de moyenne pour l'équipe ({e.ResumeNegatifs()})",
                Cause = cause,
                Suggestions = suggestions,
                Vague = $"{j.Nom} n'est pas dans son match.",
                JoueurId = j.Id,
                AAppliquer = principal?.Libelle switch
                {
                    "passe ratée" or "passes ratées" => AdjointFM.Core.Consignes.ConsignesJoueur.MoinsDeRisques(j.Id, j.Nom),
                    "ballon perdu" or "ballons perdus" => AdjointFM.Core.Consignes.ConsignesJoueur.DribblerMoins(j.Id, j.Nom),
                    "faute" or "fautes" => AdjointFM.Core.Consignes.ConsignesJoueur.TaclerMoins(j.Id, j.Nom),
                    "occasion manquée" or "occasions manquées" when j.Tirs >= 4 => AdjointFM.Core.Consignes.ConsignesJoueur.TirerMoins(j.Id, j.Nom),
                    _ => null,
                },
                Details = ReglesDeBase.Details(("joueur", j.Nom), ("note", Joueurs.N1(e.Note)), ("moyenne", Joueurs.N1(moyenne))),
            };
        }
    }
}

/// <summary>Un de nos joueurs fait un très gros match.</summary>
public sealed class RegleJoueurEnForme : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var equipe = Joueurs.Fiables(ctx, Camp.Nous);
        if (equipe.Count < 4)
            yield break;
        double moyenne = equipe.Average(e => e.Note);
        var meilleur = equipe.OrderByDescending(e => e.Note).First();
        if (meilleur.Note < 7.6 || meilleur.Note < moyenne + 0.8)
            yield break;

        var j = meilleur.Joueur;
        // Ce qu'on peut lui demander dans FM pour profiter de sa forme.
        AdjointFM.Core.Consignes.ConsigneFM? aAppliquer =
            j.DribblesReussis >= 3 ? AdjointFM.Core.Consignes.ConsignesJoueur.DribblerPlus(j.Id, j.Nom)
            : j.PassesCles >= 2 ? AdjointFM.Core.Consignes.ConsignesJoueur.PlusDeRisques(j.Id, j.Nom)
            : null;
        var suggestions = new List<string>
        {
            j.DribblesReussis >= 3 ? $"Laisser {j.Nom} provoquer : lui demander de dribbler plus"
            : j.PassesCles >= 2 ? $"Laisser {j.Nom} tenter davantage la passe décisive"
            : $"Chercher {j.Nom} encore plus souvent",
        };
        if (j.CartonJaune) suggestions.Add($"Attention, {j.Nom} est averti : ne pas le mettre en danger");
        if (j.Condition < 0.7) suggestions.Add($"{j.Nom} commence à fatiguer ({ReglesDeBase.Pct(j.Condition)})");

        yield return new Diagnostic
        {
            Id = $"en-forme-{j.Id}",
            Type = TypeProbleme.JoueurEnForme,
            Minute = ctx.Actuel.Minute,
            Domaine = Domaine.Joueurs,
            Difficulte = Difficulte.Moyen,
            Gravite = 0.45, // une bonne nouvelle : simple remarque, jamais de pause
            Symptome = $"{Joueurs.Avec(j)} fait un gros match : {Joueurs.N1(meilleur.Note)} ({meilleur.ResumePositifs()})",
            Cause = "C'est notre meilleur joueur en ce moment",
            Suggestions = suggestions,
            Vague = $"{j.Nom} fait un gros match.",
            JoueurId = j.Id,
            AAppliquer = aAppliquer,
            Details = ReglesDeBase.Details(("joueur", j.Nom), ("note", Joueurs.N1(meilleur.Note))),
        };
    }
}

/// <summary>Un de nos joueurs (pas encore averti) accumule les fautes.</summary>
public sealed class RegleFautesRepetees : IRegleDiagnostic
{
    public int FautesMinimum { get; init; } = 3;

    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        foreach (var j in ctx.EnJeu(Camp.Nous).Where(j => !j.CartonJaune && j.Fautes >= FautesMinimum))
        {
            yield return new Diagnostic
            {
                Id = $"fautes-{j.Id}",
                Type = TypeProbleme.FautesRepetees,
                Minute = ctx.Actuel.Minute,
                Domaine = Domaine.Mental,
                Difficulte = Difficulte.Moyen,
                Gravite = ReglesDeBase.Borner(0.5 + 0.08 * (j.Fautes - FautesMinimum), 0, 0.8),
                Symptome = $"{Joueurs.Avec(j)} a déjà commis {j.Fautes} fautes",
                Cause = "Il va finir par prendre un carton",
                Suggestions = new[] { $"Demander à {j.Nom} de lever le pied", $"Décaler {j.Nom} pour qu'il soit moins exposé" },
                Vague = $"{j.Nom} fait trop de fautes, attention au carton.",
                JoueurId = j.Id,
                AAppliquer = AdjointFM.Core.Consignes.ConsignesJoueur.TaclerMoins(j.Id, j.Nom),
                Details = ReglesDeBase.Details(("joueur", j.Nom), ("fautes", j.Fautes)),
            };
        }
    }
}

/// <summary>Un adversaire fait très mal.</summary>
public sealed class RegleAdversaireDangereux : IRegleDiagnostic
{
    /// <summary>Ex. : un but et une passe clé, ou 3 passes clés et 3 dribbles.</summary>
    public double SeuilMenace { get; init; } = 1.3;

    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var adversaires = Joueurs.Fiables(ctx, Camp.Adversaire);
        if (adversaires.Count == 0)
            yield break;
        // Le danger, c'est ce qu'il produit devant (pas les duels ou les interceptions).
        var e = adversaires.OrderByDescending(x => Evaluateur.Menace(x.Joueur)).First();
        var j = e.Joueur;
        double menace = Evaluateur.Menace(j);
        if (menace < SeuilMenace)
            yield break;
        var marqueur = AdjointFM.Core.Consignes.ConsignesJoueur.Marqueur(j, ctx.EnJeu(Camp.Nous));

        yield return new Diagnostic
        {
            Id = $"danger-{j.Id}",
            Type = TypeProbleme.AdversaireDangereux,
            Minute = ctx.Actuel.Minute,
            Domaine = Domaine.Joueurs,
            Difficulte = Difficulte.Moyen,
            // Une remarque en général ; plus grave s'il a déjà marqué ou fait marquer.
            Gravite = ReglesDeBase.Borner(0.45 + Math.Min(0.15, (menace - SeuilMenace) * 0.1)
                                          + (j.Buts + j.PassesDecisives > 0 ? 0.15 : 0), 0, 0.8),
            Symptome = $"{Joueurs.Avec(j)} fait mal : " + string.Join(", ", e.Positifs
                .Where(c => c.Libelle.Contains("but") || c.Libelle.Contains("passe") || c.Libelle.Contains("tir") || c.Libelle.Contains("dribble"))
                .Take(3)),
            Cause = "C'est leur joueur le plus dangereux",
            Suggestions = marqueur != null
                ? new[]
                {
                    $"Faire marquer {j.Nom} par {marqueur.Nom} (marquage individuel)",
                    $"Presser {j.Nom} dès qu'il reçoit le ballon",
                }
                : new[]
                {
                    $"Marquer {j.Nom} de près (consigne de marquage individuel)",
                    $"Presser {j.Nom} dès qu'il reçoit le ballon",
                },
            Vague = $"{j.Nom} nous pose beaucoup de problèmes.",
            JoueurId = j.Id,
            AAppliquer = marqueur != null
                ? AdjointFM.Core.Consignes.ConsignesJoueur.MarquageIndividuel(marqueur.Id, marqueur.Nom, j.Nom)
                : null,
            Details = ReglesDeBase.Details(("joueur", j.Nom), ("note", Joueurs.N1(e.Note))),
        };
    }
}

/// <summary>Un adversaire est en difficulté ou averti : il faut en profiter.</summary>
public sealed class RegleAdversaireFragile : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var adversaires = Joueurs.Fiables(ctx, Camp.Adversaire);
        if (adversaires.Count < 4)
            yield break;
        double moyenne = adversaires.Average(e => e.Note);

        // D'abord un défenseur averti (on peut le provoquer), sinon le plus faible.
        var cible = adversaires
            .Where(e => e.Joueur.CartonJaune && (Postes.EstDefensif(e.Joueur.Poste) || e.Joueur.Poste.Length == 0))
            .OrderBy(e => e.Note).FirstOrDefault()
            ?? adversaires.Where(e => e.Note <= 6.0 && e.Note <= moyenne - 0.7).OrderBy(e => e.Note).FirstOrDefault();
        if (cible == null)
            yield break;

        var j = cible.Joueur;
        string symptome = j.CartonJaune
            ? $"{Joueurs.Avec(j)} est averti" + (cible.Negatifs.Count > 0 ? $" et en difficulté ({cible.ResumeNegatifs(2)})" : "")
            : $"{Joueurs.Avec(j)} est à la peine : {Joueurs.N1(cible.Note)} ({cible.ResumeNegatifs()})";

        yield return new Diagnostic
        {
            Id = $"fragile-{j.Id}",
            Type = TypeProbleme.AdversaireFragile,
            Minute = ctx.Actuel.Minute,
            Domaine = Domaine.Joueurs,
            Difficulte = Difficulte.Moyen,
            Gravite = ReglesDeBase.Borner(0.4 + (j.CartonJaune ? 0.15 : 0) + Math.Max(0, moyenne - cible.Note) * 0.1, 0, 0.7),
            Symptome = symptome,
            Cause = j.CartonJaune ? "Il ne peut plus aller au duel franchement" : "C'est leur point faible en ce moment",
            Suggestions = new[]
            {
                $"Provoquer {j.Nom} en un contre un, jouer sur son côté",
                $"Presser {j.Nom} quand il a le ballon",
            },
            Vague = $"{j.Nom} est en difficulté en face, il faut en profiter.",
            JoueurId = j.Id,
            Details = ReglesDeBase.Details(("joueur", j.Nom), ("note", Joueurs.N1(cible.Note))),
        };
    }
}

/// <summary>Le score appelle une gestion particulière (match plié, ou match à renverser).</summary>
public sealed class RegleGestionDuScore : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        int ecart = Joueurs.Ecart(ctx);
        int minute = ctx.Actuel.Minute;

        if (ecart >= 3 && minute >= 55)
        {
            var avertis = ctx.EnJeu(Camp.Nous).Where(j => j.CartonJaune).Select(j => j.Nom).ToList();
            var fatigues = ctx.EnJeu(Camp.Nous).Where(j => j.Condition < 0.75).OrderBy(j => j.Condition).Select(j => j.Nom).Take(2).ToList();
            var suggestions = new List<string> { "Garder le ballon et baisser le tempo" };
            if (avertis.Count > 0) suggestions.Add($"Sortir les joueurs avertis ({string.Join(", ", avertis)})");
            if (fatigues.Count > 0) suggestions.Add($"Faire souffler {string.Join(" et ", fatigues)}");
            suggestions.Add("Donner du temps de jeu aux remplaçants");

            yield return new Diagnostic
            {
                Id = "match-plie",
                Type = TypeProbleme.MatchPlie,
                Minute = minute,
                Domaine = Domaine.Tactique,
                Difficulte = Difficulte.Evident,
                Gravite = 0.45,
                Symptome = $"On mène de {ecart} buts à la {minute}e",
                Cause = "Le match est plié : il faut penser à la suite",
                Suggestions = suggestions,
                Vague = "Le match est plié, on peut gérer.",
                Details = ReglesDeBase.Details(("ecart", ecart)),
            };
        }
        else if (ecart <= -2 && minute >= 60)
        {
            yield return new Diagnostic
            {
                Id = "match-a-renverser",
                Type = TypeProbleme.MatchARenverser,
                Minute = minute,
                Domaine = Domaine.Tactique,
                Difficulte = Difficulte.Evident,
                Gravite = 0.6,
                Symptome = $"On est mené de {-ecart} buts à la {minute}e",
                Cause = "Il faut prendre des risques maintenant",
                Suggestions = new[]
                {
                    "Passer en attitude offensive",
                    "Faire entrer un attaquant supplémentaire",
                    "Monter la ligne défensive et presser plus haut",
                },
                Vague = "Il faut tenter quelque chose, on n'a plus rien à perdre.",
                Details = ReglesDeBase.Details(("ecart", ecart)),
            };
        }
    }
}
