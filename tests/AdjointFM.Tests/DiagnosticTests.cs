using AdjointFM.Core.Diagnostics;
using AdjointFM.Core.Match;
using AdjointFM.Core.Simulation;

namespace AdjointFM.Tests;

public class DiagnosticTests
{
    private const int NombreMatchs = 100;

    /// <summary>Diagnostics à une minute donnée, pour plusieurs matchs du même scénario.</summary>
    private static List<IReadOnlyList<Diagnostic>> A(ScenarioMatch scenario, int minute)
    {
        var resultats = new List<IReadOnlyList<Diagnostic>>();
        for (int i = 1; i <= NombreMatchs; i++)
        {
            var historique = new HistoriqueMatch();
            foreach (var etat in GenerateurMatch.Jouer(scenario, (ulong)i * 3571UL))
            {
                historique.Ajouter(etat);
                if (etat.Minute == minute)
                    break;
            }
            resultats.Add(new MoteurDiagnostic().Analyser(historique));
        }
        return resultats;
    }

    private static double Part(List<IReadOnlyList<Diagnostic>> matchs, Func<Diagnostic, bool> critere) =>
        matchs.Count(m => m.Any(critere)) / (double)matchs.Count;

    private static double PartEnTete(List<IReadOnlyList<Diagnostic>> matchs, TypeProbleme type) =>
        matchs.Count(m => m.Count > 0 && m[0].Type == type) / (double)matchs.Count;

    private static string Joueur(Diagnostic d) => d.Details.TryGetValue("joueur", out var j) ? j : "";

    [Fact]
    public void Rien_avant_dix_minutes_de_jeu()
    {
        Assert.All(A(Scenarios.DominationSterile, 8), m => Assert.Empty(m));
    }

    [Fact]
    public void Match_equilibre_peu_de_faux_problemes_a_la_40e()
    {
        // Les simples remarques (gravité < 0,6 : un joueur un peu en dessous…) ne comptent pas ici.
        double part = Part(A(Scenarios.Equilibre, 40), d => d.Type != TypeProbleme.Fatigue && d.Gravite >= 0.6);
        Assert.True(part <= 0.2, $"Problème signalé dans {part:P0} des matchs équilibrés");
    }

    [Fact]
    public void Profondeur_exploitee_reperee_et_en_tete()
    {
        var matchs = A(Scenarios.ProfondeurAdverse, 45);
        Assert.True(Part(matchs, d => d.Type == TypeProbleme.ProfondeurExploitee) >= 0.8);
        Assert.True(PartEnTete(matchs, TypeProbleme.ProfondeurExploitee) >= 0.75);
        var exemple = matchs.SelectMany(m => m).First(d => d.Type == TypeProbleme.ProfondeurExploitee);
        Assert.Contains("Baisser la ligne défensive d'un cran", exemple.Suggestions);
    }

    [Fact]
    public void Espace_entre_les_lignes_designe_le_joueur_adverse()
    {
        var matchs = A(Scenarios.EspaceEntreLignes, 50);
        Assert.True(Part(matchs, d => d.Type == TypeProbleme.EspaceEntreLignes) >= 0.95);
        Assert.True(Part(matchs, d => d.Type == TypeProbleme.EspaceEntreLignes && d.Details["adversaire"] == "Castro") >= 0.8);
    }

    [Fact]
    public void Domination_sterile_reperee()
    {
        Assert.True(Part(A(Scenarios.DominationSterile, 30), d => d.Type == TypeProbleme.DominationSterile) >= 0.9);
    }

    [Fact]
    public void Pressing_epuisant_inefficace_et_fatigue_avant_la_mi_temps()
    {
        var matchs = A(Scenarios.PressingEpuisant, 50);
        Assert.True(Part(matchs, d => d.Type == TypeProbleme.PressingInefficace) >= 0.6);
        Assert.True(Part(matchs, d => d.Type == TypeProbleme.Fatigue) >= 0.8);
    }

    [Fact]
    public void Remontada_le_cote_gauche_et_le_lateral_averti()
    {
        var matchs = A(Scenarios.RemontadeAdverse, 80);
        Assert.True(Part(matchs, d => d.Type == TypeProbleme.RisqueDeuxiemeJaune && Joueur(d) == "Dupont") >= 0.9);
        Assert.True(Part(matchs, d => d.Id == "flanc-Gauche") >= 0.65);
        Assert.Equal(0, Part(matchs, d => d.Id == "flanc-Droite"), 1);
    }

    [Fact]
    public void Joueur_a_cote_de_la_plaque_repere()
    {
        double part = Part(A(Scenarios.JoueurDansLeDur, 60), d => d.Type == TypeProbleme.JoueurEnDifficulte && Joueur(d) == "Lambert");
        Assert.True(part >= 0.55, $"Lambert repéré dans seulement {part:P0} des matchs");
    }

    [Fact]
    public void Les_diagnostics_sont_classes_du_plus_grave_au_moins_grave()
    {
        foreach (var m in A(Scenarios.RemontadeAdverse, 80))
            for (int i = 1; i < m.Count; i++)
                Assert.True(m[i - 1].Gravite >= m[i].Gravite);
    }

    [Fact]
    public void Chaque_diagnostic_a_une_cause_des_suggestions_et_une_version_vague()
    {
        var tous = Scenarios.Tous.SelectMany(s => A(s, 75).Take(10)).SelectMany(m => m).ToList();
        Assert.NotEmpty(tous);
        Assert.All(tous, d =>
        {
            Assert.False(string.IsNullOrWhiteSpace(d.Symptome));
            Assert.False(string.IsNullOrWhiteSpace(d.Cause));
            Assert.False(string.IsNullOrWhiteSpace(d.Vague));
            Assert.NotEmpty(d.Suggestions);
            Assert.InRange(d.Gravite, 0, 1);
        });
    }

    [Fact]
    public void Intervalle_de_confiance_coherent()
    {
        var historique = new HistoriqueMatch();
        historique.Ajouter(new EtatMatch { Minute = 0 });
        var ctx = new ContexteDiagnostic(historique, ReglagesDiagnostic.ParDefaut);

        Assert.Equal((0.0, 1.0), ctx.Intervalle(0, 0));
        var (basse, haute) = ctx.Intervalle(5, 10);
        Assert.InRange(0.5, basse, haute);
        // Avec plus d'actions, l'intervalle se resserre.
        var (basse2, haute2) = ctx.Intervalle(50, 100);
        Assert.True(haute2 - basse2 < haute - basse);
    }
}
