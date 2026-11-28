using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Detection;
using AdjointFM.Core.Match;
using AdjointFM.Core.Simulation;

namespace AdjointFM.Tests;

public class DetectionTests
{
    private const int NombreMatchs = 200;

    private static List<Constat> Jouer(ScenarioMatch scenario, ulong graine)
    {
        var moteur = new MoteurDetection();
        return GenerateurMatch.Jouer(scenario, graine).SelectMany(moteur.Analyser).ToList();
    }

    private static IEnumerable<List<Constat>> PlusieursMatchs(ScenarioMatch scenario) =>
        Enumerable.Range(1, NombreMatchs).Select(i => Jouer(scenario, (ulong)i * 6151UL));

    private static string? Sens(Constat c) => c.Details.TryGetValue("sens", out var s) ? s : null;

    [Fact]
    public void Remplacement_adverse_signale_a_la_minute_meme_avec_les_noms()
    {
        var remplacement = Jouer(Scenarios.RemontadeAdverse, 1)
            .Single(c => c.Type == TypeConstat.RemplacementAdverse);

        Assert.Equal(58, remplacement.Minute);
        Assert.Equal(Difficulte.Evident, remplacement.Difficulte);
        Assert.Equal("Silva", remplacement.Details["entrants"]);
        Assert.Equal("Romero", remplacement.Details["sortants"]);
        Assert.Equal("AD", remplacement.Details["postes"]);
    }

    [Fact]
    public void Nos_propres_remplacements_ne_sont_pas_signales()
    {
        var scenario = Scenarios.Equilibre with
        {
            Actions = new ActionScenario[] { new Remplacer(60, Camp.Nous, "BU", "Lefèvre") },
        };
        Assert.DoesNotContain(Jouer(scenario, 1), c => c.Type == TypeConstat.RemplacementAdverse);
    }

    [Fact]
    public void Plusieurs_remplacements_a_la_meme_minute_font_un_seul_constat()
    {
        var scenario = Scenarios.Equilibre with
        {
            Actions = new ActionScenario[]
            {
                new Remplacer(70, Camp.Adversaire, "BU", "Silva"),
                new Remplacer(70, Camp.Adversaire, "MC1", "Duarte"),
            },
        };
        var constat = Jouer(scenario, 1).Single(c => c.Type == TypeConstat.RemplacementAdverse);
        Assert.Equal("2", constat.Details["nombre"]);
        Assert.Equal("Silva, Duarte", constat.Details["entrants"]);
    }

    [Fact]
    public void Changement_de_formation_confirme_apres_deux_minutes()
    {
        var formation = Jouer(Scenarios.RemontadeAdverse, 1)
            .Single(c => c.Type == TypeConstat.ChangementFormationAdverse);

        Assert.Equal(59, formation.Minute);
        Assert.Equal("4-4-2", formation.Details["ancienne"]);
        Assert.Equal("4-2-3-1", formation.Details["nouvelle"]);
    }

    [Fact]
    public void Une_formation_qui_ne_dure_qu_une_minute_est_ignoree()
    {
        var scenario = Scenarios.Equilibre with
        {
            Actions = new ActionScenario[]
            {
                new ChangerFormation(40, Camp.Adversaire, "5-3-2"),
                new ChangerFormation(41, Camp.Adversaire, "4-4-2"),
            },
        };
        Assert.DoesNotContain(Jouer(scenario, 1), c => c.Type == TypeConstat.ChangementFormationAdverse);
    }

    [Fact]
    public void Attitude_plus_offensive_detectee_rapidement()
    {
        var detections = PlusieursMatchs(Scenarios.RemontadeAdverse)
            .Select(m => m.FirstOrDefault(c => c.Type == TypeConstat.ChangementAttitudeAdverse && Sens(c) == "offensif"))
            .ToList();

        double taux = detections.Count(d => d != null) / (double)NombreMatchs;
        Assert.True(taux >= 0.9, $"Détectée dans seulement {taux:P0} des matchs");
        Assert.All(detections.Where(d => d != null), d => Assert.InRange(d!.Minute, 58, 66));
    }

    [Fact]
    public void Attitude_plus_defensive_detectee()
    {
        double taux = PlusieursMatchs(Scenarios.AdversaireRecule)
            .Count(m => m.Any(c => c.Type == TypeConstat.ChangementAttitudeAdverse && Sens(c) == "defensif" && c.Minute >= 65))
            / (double)NombreMatchs;
        Assert.True(taux >= 0.9, $"Détectée dans seulement {taux:P0} des matchs");
    }

    [Fact]
    public void Une_frappe_contre_deux_n_est_pas_une_domination()
    {
        var m = new AdjointFM.Core.Detection.MesureBascule(0.9, 0.05, 0.2, 1, 2, 9, 2, 0.7, 0.6);
        Assert.False(m.DangerConcret(pourNous: true));
        var vraie = new AdjointFM.Core.Detection.MesureBascule(0.9, 0.6, 0.1, 5, 1, 9, 2, 0.6, 0.6, 1, 0);
        Assert.True(vraie.DangerConcret(pourNous: true));
    }

    [Fact]
    public void Bascule_en_faveur_de_l_adversaire_detectee_apres_son_changement()
    {
        var premieres = PlusieursMatchs(Scenarios.RemontadeAdverse)
            .Select(m => m.FirstOrDefault(c => c.Type == TypeConstat.Bascule && Sens(c) == "adversaire" && c.Minute >= 58))
            .ToList();

        double taux = premieres.Count(d => d != null) / (double)NombreMatchs;
        Assert.True(taux >= 0.9, $"Détectée dans seulement {taux:P0} des matchs");
        var minutes = premieres.Where(d => d != null).Select(d => d!.Minute).OrderBy(x => x).ToList();
        Assert.InRange(minutes[minutes.Count / 2], 60, 72);
    }

    [Fact]
    public void Bascule_en_notre_faveur_quand_l_adversaire_recule()
    {
        double taux = PlusieursMatchs(Scenarios.AdversaireRecule)
            .Count(m => m.Any(c => c.Type == TypeConstat.Bascule && Sens(c) == "nous" && c.Minute >= 65))
            / (double)NombreMatchs;
        // 80 % et non 90 % : sans danger concret (tirs, occasions), la possession seule n'est plus une domination.
        Assert.True(taux >= 0.8, $"Détectée dans seulement {taux:P0} des matchs");
    }

    [Fact]
    public void Peu_de_fausses_alertes_dans_un_match_equilibre()
    {
        var matchs = PlusieursMatchs(Scenarios.Equilibre).ToList();
        double bascules = matchs.Sum(m => m.Count(c => c.Type == TypeConstat.Bascule)) / (double)NombreMatchs;
        double attitudes = matchs.Sum(m => m.Count(c => c.Type == TypeConstat.ChangementAttitudeAdverse)) / (double)NombreMatchs;

        Assert.True(bascules <= 0.05, $"{bascules:0.00} fausse(s) bascule(s) par match");
        Assert.True(attitudes <= 0.05, $"{attitudes:0.00} faux changement(s) d'attitude par match");
    }

    [Fact]
    public void Pas_deux_alertes_de_bascule_dans_le_meme_sens_en_moins_de_15_minutes()
    {
        foreach (var match in PlusieursMatchs(Scenarios.RemontadeAdverse))
        {
            var bascules = match.Where(c => c.Type == TypeConstat.Bascule).ToList();
            foreach (var groupe in bascules.GroupBy(Sens))
            {
                var minutes = groupe.Select(c => c.Minute).ToList();
                for (int i = 1; i < minutes.Count; i++)
                    Assert.True(minutes[i] - minutes[i - 1] >= 15);
            }
        }
    }

    [Fact]
    public void Les_identifiants_de_constats_sont_uniques_et_stables()
    {
        var a = Jouer(Scenarios.RemontadeAdverse, 3);
        var b = Jouer(Scenarios.RemontadeAdverse, 3);
        Assert.Equal(a.Select(c => c.Id), b.Select(c => c.Id));
        Assert.Equal(a.Count, a.Select(c => c.Id).Distinct().Count());
    }

    [Fact]
    public void L_historique_refuse_une_minute_qui_recule()
    {
        var h = new HistoriqueMatch();
        h.Ajouter(new EtatMatch { Minute = 10 });
        Assert.Throws<ArgumentException>(() => h.Ajouter(new EtatMatch { Minute = 10 }));
    }
}
