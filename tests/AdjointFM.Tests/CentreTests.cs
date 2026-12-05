using AdjointFM.Core.ApresMatch;
using AdjointFM.Core.Centre;
using AdjointFM.Core.Diagnostics;
using AdjointFM.Core.Match;
using AdjointFM.Core.Simulation;
using AdjointFM.Core.Suivi;
using AdjointFM.Protocole;

namespace AdjointFM.Tests;

public class CentreTests
{
    // Les positions relevées dans FM (MVV - Den Bosch), numéros de notre équipe.
    private static readonly (int N, double X, double Y)[] NosPositions =
    {
        (1, 0.3, -42.6), (22, 14.5, -5.9), (33, 6.6, -12.9), (25, -5.6, -12.6), (3, -15.9, -4.4), (50, 6.9, 1.5),
        (35, -3.2, 1.5), (2, 17.6, 1.9), (6, 0.3, -5.7), (40, -14.5, 7.3), (8, 6.6, 11.2),
    };

    private static DonneesCentre Exemple(IReadOnlyList<int> numeros, IReadOnlyList<int> leurs) => new()
    {
        ClassementNous = new LigneClassement(9, 21, 9, 5, 7, 30, 28, 32),
        ClassementEux = new LigneClassement(11, 20, 8, 5, 7, 25, 27, 29),
        ClassementNousApres = new LigneClassement(7, 22, 10, 5, 7, 32, 28, 35),
        EquipesAuClassement = 20,
        Tirs = new()
        {
            new(8.2, 0.05, true), new(12.5, 0.31, false), new(22, 0.08, true), new(38, 0.45, true), new(52, 0.12, false),
            new(63.4, 0.6, true), new(70, 0.22, true), new(81, 0.4, false), new(88, 0.35, false),
        },
        ZonesNous = new ZonesAction(14, 25, 21),
        ZonesEux = new ZonesAction(12, 18, 10),
        TexteZones = "Den Bosch a dominé le territoire.",
        PositionsNous = NosPositions.Select((p, i) => new JoueurCarte(numeros[i], p.X, p.Y)).ToList(),
        PositionsEux = NosPositions.Select((p, i) => new JoueurCarte(leurs[i], -p.X, p.Y + 4)).ToList(),
        PassesNous = NosPositions.Select((p, i) => new JoueurCarte(numeros[i], p.X, p.Y + 6, 20 + i * 4, 70 + i,
            new List<LienPasse> { new(numeros[(i + 1) % 11], i == 3 ? 1 : 0.3) })).ToList(),
    };

    private static ResumeMatch MatchAvecCentre(out List<int> nos, out List<int> leurs)
    {
        var etats = GenerateurMatch.Jouer(Scenarios.Tous[0], 4, "c1").ToList();
        var h = new HistoriqueMatchs();
        h.Enregistrer(etats[^1], new DateTime(2027, 1, 15), new List<ConseilDonne>(), Array.Empty<string>());
        var m = h.Matchs[0];
        nos = m.Joueurs.Where(j => j.Camp == Camp.Nous).Select(j => j.Numero).Take(11).ToList();
        leurs = m.Joueurs.Where(j => j.Camp == Camp.Adversaire).Select(j => j.Numero).Take(11).ToList();
        return m;
    }

    [Fact]
    public void Le_debrief_utilise_le_centre_de_donnees_de_fm()
    {
        var m = MatchAvecCentre(out var nos, out var leurs);
        m = m with { Centre = Exemple(nos, leurs) };
        var d = AdjointApresMatch.Analyser(m, new[] { m }, NiveauAdjoint.Elite);

        Assert.NotNull(d.Centre);
        Assert.Contains(d.Constats, c => c.Id == "xg-periodes");
        Assert.Contains(d.Constats, c => c.Id == "territoire" && c.Sorte != "moins");
        Assert.Contains(d.Constats, c => c.Id == "plaque-tournante");
        var bloc = d.Constats.Single(c => c.Id == "bloc");
        // Relevé réel : les quatre plus bas à environ 43 m de notre but sur la moyenne du match.
        Assert.Contains("43 m", bloc.Texte["bon"][0]);
        Assert.Contains("médian", bloc.Texte["bon"][0]);
        Assert.All(d.Constats, c => Assert.True(c.Texte.ContainsKey("modeste") || c.Min != "modeste"));
    }

    [Fact]
    public void Sans_centre_de_donnees_pas_de_constat_du_centre()
    {
        var m = MatchAvecCentre(out _, out _);
        var d = AdjointApresMatch.Analyser(m, new[] { m }, NiveauAdjoint.Elite);
        Assert.DoesNotContain(d.Constats, c => c.Id is "xg-periodes" or "territoire" or "plaque-tournante" or "bloc");
    }

    [Fact]
    public void Les_cartes_inversees_sont_redressees_d_apres_les_numeros()
    {
        var m = MatchAvecCentre(out var nos, out var leurs);
        var inverse = Exemple(leurs, nos);
        var redresse = inverse.Redresser(nos, leurs);
        Assert.Equal(nos, redresse.PositionsNous.Select(j => j.Numero).ToList());
        // Déjà dans le bon sens : rien ne change.
        Assert.Equal(nos, redresse.Redresser(nos, leurs).PositionsNous.Select(j => j.Numero).ToList());
    }

    [Fact]
    public void Le_message_centre_fait_l_aller_retour_en_json()
    {
        var c = Exemple(Enumerable.Range(1, 11).ToList(), Enumerable.Range(12, 11).ToList());
        var ligne = ProtocoleJson.Ecrire(new MessageProtocole { Type = "centre", MatchId = "m1", Centre = c });
        var relu = ProtocoleJson.Lire(ligne)!;
        Assert.Equal(ligne, ProtocoleJson.Ecrire(relu));
        Assert.Equal(9, relu.Centre!.ClassementNous!.Rang);
        Assert.Equal(c.Tirs.Count, relu.Centre.Tirs.Count);
    }

    [Fact]
    public void Les_donnees_se_completent_au_fil_du_match()
    {
        var avant = new DonneesCentre { ClassementNous = new LigneClassement(9, 21, 9, 5, 7, 30, 28, 32) };
        var pendant = new DonneesCentre
        {
            ClassementNous = new LigneClassement(8, 22, 10, 5, 7, 31, 28, 35),
            ClassementNousApres = new LigneClassement(8, 22, 10, 5, 7, 31, 28, 35),
            Tirs = new() { new(10, 0.1, true) },
        };
        var total = avant.Avec(pendant);
        Assert.Equal(9, total.ClassementNous!.Rang); // le classement d'avant le match reste celui d'avant
        Assert.Equal(8, total.ClassementNousApres!.Rang);
        Assert.Single(total.Tirs);
    }

    [Fact]
    public void L_adjoint_signale_qu_on_est_enfermes_d_apres_les_zones_d_action()
    {
        var etats = GenerateurMatch.Jouer(Scenarios.Tous[0], 2, "z1").Where(e => e.Minute <= 40).ToList();
        var h = new HistoriqueMatch();
        foreach (var e in etats)
            h.Ajouter(e with { Centre = new DonneesCentre { ZonesNous = new ZonesAction(22, 20, 6), ZonesEux = new ZonesAction(8, 20, 24) } });
        var ctx = new ContexteDiagnostic(h, new ReglagesDiagnostic());
        var d = new RegleTerritoire().Evaluer(ctx).ToList();
        Assert.Single(d);
        Assert.NotNull(d[0].AAppliquer);

        var h2 = new HistoriqueMatch();
        foreach (var e in etats) h2.Ajouter(e);
        Assert.Empty(new RegleTerritoire().Evaluer(new ContexteDiagnostic(h2, new ReglagesDiagnostic())));
    }
}
