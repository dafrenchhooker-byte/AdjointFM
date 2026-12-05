using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Consignes;
using AdjointFM.Core.Match;
using AdjointFM.Core.Messages;

namespace AdjointFM.Core.Diagnostics;

/// <summary>
/// On est enfermés dans notre camp : d'après les zones d'action de FM (part de toutes les actions
/// du match jouées dans chaque tiers), l'adversaire vit dans notre tiers défensif.
/// N'apparaît que si le panneau « Zones d'action » est affiché pendant le match.
/// </summary>
public sealed class RegleTerritoire : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var c = ctx.Actuel.Centre;
        if (c?.ZonesNous is not { } nous || c.ZonesEux is not { } eux || ctx.Actuel.Minute < 20)
            yield break;
        // Leur présence dans notre camp contre la nôtre dans le leur (en points de % des actions).
        double ecart = eux.Attaque - nous.Attaque;
        if (ecart < 8)
            yield break;
        bool menes = ctx.Actuel.Nous.Score < ctx.Actuel.Adversaire.Score;
        yield return ReglesAvancees.Equipe(ctx, "territoire", TypeProbleme.Territoire,
            0.45 + Math.Min(0.25, (ecart - 8) / 40),
            $"Zones d'action FM : {Pct(eux.Attaque)} des actions dans notre dernier tiers, {Pct(nous.Attaque)} dans le leur",
            menes ? "On est enfermés et on court après le score : il faut ressortir le ballon"
                  : "On est enfermés dans notre camp, on n'arrive plus à ressortir",
            "On ne sort plus de notre camp.",
            new[] { "Viser les espaces dans leur dos pour les faire reculer", "Sortir plus vite en transition" },
            menes ? CatalogueConsignes.PasserDansLesEspaces : CatalogueConsignes.ContreAttaque,
            Domaine.Tactique, Difficulte.Moyen,
            new StatComparee("Actions dans le dernier tiers", nous.Attaque / 100, eux.Attaque / 100, true),
            new StatComparee("Actions au milieu", nous.Milieu / 100, eux.Milieu / 100, true));
    }

    private static string Pct(double v) => v.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " %";
}

/// <summary>
/// Le score ne raconte pas le match : d'après la courbe des xG de FM, on mène sans le mériter
/// (il faut se protéger), ou on est derrière en ayant créé bien plus (il faut insister).
/// </summary>
public sealed class RegleScoreTrompeur : IRegleDiagnostic
{
    public IEnumerable<Diagnostic> Evaluer(ContexteDiagnostic ctx)
    {
        var c = ctx.Actuel.Centre;
        if (c == null || c.Tirs.Count < 4 || ctx.Actuel.Minute < 30)
            yield break;
        double xgNous = c.XgEntre(true, 0, 200), xgEux = c.XgEntre(false, 0, 200);
        int ecartScore = ctx.Actuel.Nous.Score - ctx.Actuel.Adversaire.Score;
        var preuves = new[]
        {
            new StatComparee("xG (FM)", Math.Round(xgNous, 2), Math.Round(xgEux, 2)),
            new StatComparee("Tirs", c.Tirs.Count(t => t.Nous), c.Tirs.Count(t => !t.Nous)),
        };
        string chiffres = $"xG FM : {ReglesDeBase.N(xgNous)} pour nous, {ReglesDeBase.N(xgEux)} pour eux";
        if (ecartScore > 0 && xgEux - xgNous >= 0.8)
            yield return ReglesAvancees.Equipe(ctx, "score-trompeur-devant", TypeProbleme.ScoreTrompeur,
                0.5 + Math.Min(0.2, (xgEux - xgNous - 0.8) / 4),
                $"On mène mais {chiffres}",
                "Le score nous flatte : ils se créent de meilleures occasions que nous",
                "On mène, mais ils ont eu les meilleures occasions.",
                new[] { "Se regrouper à la perte du ballon", "Resserrer les lignes, ne pas offrir d'espaces" },
                CatalogueConsignes.Regroupement, Domaine.Tactique, Difficulte.Moyen, preuves);
        else if (ecartScore <= 0 && xgNous - xgEux >= 0.8)
            yield return ReglesAvancees.Equipe(ctx, "score-trompeur-derriere", TypeProbleme.ScoreTrompeur,
                0.45 + Math.Min(0.2, (xgNous - xgEux - 0.8) / 4),
                $"{(ecartScore == 0 ? "Égalité" : "On est menés")} mais {chiffres}",
                "On fait ce qu'il faut : les occasions sont pour nous, le but va venir",
                "On mérite mieux que ce score.",
                new[] { "Garder le même plan, ne pas paniquer", "Continuer à entrer dans la surface" },
                CatalogueConsignes.JouerDansLaSurface, Domaine.Tactique, Difficulte.Moyen, preuves);
    }
}
