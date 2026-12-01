using AdjointFM.Core.Consignes;
using AdjointFM.Protocole;

namespace AdjointFM.Tests;

public class ConsignesTests
{
    [Fact]
    public void Le_catalogue_n_a_pas_de_doublon()
    {
        var cles = CatalogueConsignes.Toutes.Select(c => (c.Id, c.Valeur)).ToList();
        Assert.Equal(cles.Count, cles.Distinct().Count());
        Assert.Equal(CatalogueConsignes.Toutes.Count, CatalogueConsignes.Toutes.Select(c => c.Libelle).Distinct().Count());
    }

    [Fact]
    public void Une_consigne_passe_par_le_protocole()
    {
        var message = new MessageProtocole { Type = "appliquer", Actions = new[] { CatalogueConsignes.Regroupement } };
        var relu = ProtocoleJson.Lire(ProtocoleJson.Ecrire(message));
        Assert.NotNull(relu?.Actions);
        Assert.Equal(CatalogueConsignes.Regroupement, relu!.Actions![0]);
    }
}

public class ReglesAvanceesTests
{
    [Fact]
    public void La_deuxieme_serie_d_analyses_parle_dans_les_scenarios()
    {
        var moteur = new AdjointFM.Core.Diagnostics.MoteurDiagnostic();
        var types = new HashSet<AdjointFM.Core.Diagnostics.TypeProbleme>();
        foreach (var scenario in AdjointFM.Core.Simulation.Scenarios.Tous)
            foreach (ulong graine in new ulong[] { 3, 17, 29 })
            {
                var historique = new AdjointFM.Core.Match.HistoriqueMatch();
                foreach (var etat in AdjointFM.Core.Simulation.GenerateurMatch.Jouer(scenario, graine))
                {
                    historique.Ajouter(etat);
                    foreach (var d in moteur.Analyser(historique))
                        types.Add(d.Type);
                }
            }
        var nouveaux = types.Where(t => t >= AdjointFM.Core.Diagnostics.TypeProbleme.Finition).ToList();
        Assert.True(nouveaux.Count >= 4, $"Nouvelles analyses vues : {string.Join(", ", nouveaux)}");
    }
}

public class PostesFMTests
{
    [Theory]
    [InlineData(1L, "GB")]
    [InlineData(4L, "DD")]
    [InlineData(8L, "DG")]
    [InlineData(2097168L, "DC")]   // M. Laros, D (C) à droite de l'axe
    [InlineData(1048592L, "DC")]   // S. Bröker, D (C) à gauche de l'axe
    [InlineData(2098176L, "MC")]   // I. El Filali
    [InlineData(2048L, "AD")]      // S. Barglan, MO (D)
    [InlineData(4096L, "AG")]      // I. Boumassaoudi, MO (G)
    [InlineData(1064960L, "BT")]   // K. Monzialo
    public void Les_codes_de_poste_de_FM_sont_decodes(long code, string poste) =>
        Assert.Equal(poste, AdjointFM.Core.Match.Postes.DepuisCodeFM(code));
}

public class MarquageTests
{
    private static AdjointFM.Core.Match.EtatJoueur J(string id, string poste, bool jaune = false, int duels = 0, int gagnes = 0) =>
        new() { Id = id, Nom = id, Poste = poste, CartonJaune = jaune, DuelsDisputes = duels, DuelsGagnes = gagnes };

    private static readonly AdjointFM.Core.Match.EtatJoueur[] Nous =
    {
        J("GB", "GB"), J("Fortes", "DD"), J("Laros", "DC", jaune: true), J("Broker", "DC", duels: 10, gagnes: 7),
        J("Maas", "DG"), J("ElFilali", "MC"), J("Barglan", "AD"), J("Monzialo", "BT"),
    };

    [Theory]
    [InlineData("BT", "Broker")]      // l'attaquant axial : le défenseur central non averti
    [InlineData("AD", "Maas")]        // leur ailier droit attaque notre côté gauche
    [InlineData("AG", "Fortes")]
    [InlineData("MO", "ElFilali")]    // leur meneur : un milieu axial
    public void Le_marqueur_est_choisi_selon_le_poste(string posteAdverse, string attendu) =>
        Assert.Equal(attendu, AdjointFM.Core.Consignes.ConsignesJoueur.Marqueur(J("Rhein", posteAdverse), Nous)?.Id);

    [Fact]
    public void Le_marquage_demande_deux_crans_sans_le_ballon()
    {
        var c = AdjointFM.Core.Consignes.ConsignesJoueur.MarquageIndividuel("1", "S. Bröker", "T. Rhein");
        Assert.Equal((14, -2, false), (c.Id, c.Valeur, c.EnPossession));
        Assert.Contains("T. Rhein", c.Libelle);
    }
}

public class HistoriqueTests
{
    [Fact]
    public void Un_match_est_resume_une_seule_fois()
    {
        var etats = AdjointFM.Core.Simulation.GenerateurMatch.Jouer(AdjointFM.Core.Simulation.Scenarios.Equilibre, 5).ToList();
        var fin = etats[^1];
        var h = new AdjointFM.Core.Suivi.HistoriqueMatchs();
        var conseils = new[] { new AdjointFM.Core.Suivi.ConseilDonne(30, "Banc de touche", "Ils reculent", null, "Consigne : Exploiter la largeur") };
        var r = h.Enregistrer(fin, new DateTime(2027, 2, 1), conseils, new[] { "Tirs de loin : Encourager" });
        h.Enregistrer(fin, new DateTime(2027, 2, 1), conseils, Array.Empty<string>());

        Assert.Single(h.Matchs);
        Assert.Equal(fin.Nous.Score, r.ButsPour);
        Assert.Contains(r.Joueurs, j => j.Camp == AdjointFM.Core.Match.Camp.Nous);
        Assert.Contains(r.Joueurs, j => j.Camp == AdjointFM.Core.Match.Camp.Adversaire);
        Assert.Single(r.Conseils);
    }

    [Fact]
    public void L_historique_passe_par_le_json()
    {
        var fin = AdjointFM.Core.Simulation.GenerateurMatch.Jouer(AdjointFM.Core.Simulation.Scenarios.LargeVictoire, 9).Last();
        var h = new AdjointFM.Core.Suivi.HistoriqueMatchs();
        h.Enregistrer(fin, new DateTime(2027, 3, 1), Array.Empty<AdjointFM.Core.Suivi.ConseilDonne>(), Array.Empty<string>());
        string json = System.Text.Json.JsonSerializer.Serialize(h, AdjointFM.Protocole.ProtocoleJson.Options);
        var relu = System.Text.Json.JsonSerializer.Deserialize<AdjointFM.Core.Suivi.HistoriqueMatchs>(json, AdjointFM.Protocole.ProtocoleJson.Options)!;
        Assert.Equal(h.Matchs[0].Joueurs.Count, relu.Matchs[0].Joueurs.Count);
        Assert.Equal(h.Matchs[0].Resultat, relu.Matchs[0].Resultat);
    }
}

public class ApresMatchTests
{
    private static AdjointFM.Core.Suivi.HistoriqueMatchs Saison()
    {
        var h = new AdjointFM.Core.Suivi.HistoriqueMatchs();
        var scenarios = AdjointFM.Core.Simulation.Scenarios.Tous;
        for (int i = 0; i < 4; i++)
        {
            var etats = AdjointFM.Core.Simulation.GenerateurMatch.Jouer(scenarios[i % scenarios.Count], (ulong)(i + 3)).ToList();
            var fin = etats[^1] with { MatchId = $"m{i}" };
            var adjoint = new AdjointFM.Core.Pilotage.AdjointEnMatch(new AdjointFM.Core.Adjoint.ProfilAdjoint { Nom = "A" }, new DateTime(2027, 1, 1), $"m{i}");
            var conseils = etats.SelectMany(e => adjoint.Minute(e).Messages)
                .Select(m => new AdjointFM.Core.Suivi.ConseilDonne(m.Minute, m.Titre, m.Accroche ?? m.Texte, m.Joueurs.FirstOrDefault()?.Nom, m.Conseil)).ToList();
            h.Enregistrer(fin, new DateTime(2027, 1, 1).AddDays(7 * i), conseils, Array.Empty<string>());
        }
        return h;
    }

    [Fact]
    public void Le_debrief_s_appuie_sur_des_chiffres_et_compare_les_matchs()
    {
        var h = Saison();
        var dernier = h.Matchs[^1];
        var d = AdjointFM.Core.ApresMatch.AdjointApresMatch.Analyser(dernier, h.Matchs, AdjointFM.Core.ApresMatch.NiveauAdjoint.Elite);
        Assert.Equal(3, d.MatchsCompares);
        Assert.Contains(d.Constats, c => c.Id == "bilan");
        Assert.All(d.Constats, c => Assert.True(c.Texte.Count > 0));
        Assert.All(d.Constats.Where(c => c.Min != "elite" || c.Texte.ContainsKey("elite")), c => Assert.True(c.Preuves.Count > 0 || c.Id == "homme-du-match"));
        Assert.NotEmpty(d.Joueurs);
    }

    [Fact]
    public void La_forme_se_compare_a_la_moyenne_de_la_saison_dans_la_competition_du_match()
    {
        var h = Saison().Matchs;
        var championnat = h[0] with { Competition = "KKD", Date = new DateTime(2026, 9, 1) };
        var coupe = h[1] with { Competition = "Coupe", Date = new DateTime(2026, 10, 1) };
        var saisonPassee = h[2] with { Competition = "KKD", Date = new DateTime(2026, 5, 1) };
        var ceMatch = h[3] with { Competition = "KKD", Date = new DateTime(2026, 11, 1) };
        var tous = new[] { championnat, coupe, saisonPassee, ceMatch };

        var d = AdjointFM.Core.ApresMatch.AdjointApresMatch.Analyser(ceMatch, tous, AdjointFM.Core.ApresMatch.NiveauAdjoint.Bon);

        var j = d.Joueurs.First(x => x.Moyenne != null);
        var attendu = championnat.Joueurs.First(x => x.Id == j.Id && x.Camp == AdjointFM.Core.Match.Camp.Nous).Note;
        Assert.Equal(1, j.MatchsSaison);
        Assert.Equal(Math.Round(attendu, 2), j.Moyenne);
        Assert.Contains("KKD", d.LibelleSaison);
        Assert.Contains("2026-2027", d.LibelleSaison);
        Assert.NotEmpty(d.Duels);
    }

    [Fact]
    public void L_adjoint_modeste_voit_moins_mais_parle_de_chaque_match()
    {
        var h = Saison();
        foreach (var m in h.Matchs)
        {
            var d = AdjointFM.Core.ApresMatch.AdjointApresMatch.Analyser(m, h.Matchs, AdjointFM.Core.ApresMatch.NiveauAdjoint.Modeste);
            var modeste = d.Constats.Where(c => c.VisiblePar(AdjointFM.Core.ApresMatch.NiveauAdjoint.Modeste)).ToList();
            var elite = d.Constats.Where(c => c.VisiblePar(AdjointFM.Core.ApresMatch.NiveauAdjoint.Elite)).ToList();
            Assert.True(modeste.Count <= elite.Count);
            // Même modeste, l'adjoint reste un professionnel : il parle de chaque match.
            Assert.True(modeste.Count >= 3, $"Seulement {modeste.Count} remarques pour l'adjoint modeste");
            Assert.All(modeste, c => Assert.True(c.Texte.ContainsKey("modeste")));
        }
    }

    [Fact]
    public void Le_niveau_vient_des_attributs_de_l_adjoint()
    {
        var p = new AdjointFM.Core.Adjoint.ProfilAdjoint { TacticalKnowledge = 18, JudgingPlayerAbility = 17, CoachingTactical = 16 };
        Assert.Equal(AdjointFM.Core.ApresMatch.NiveauAdjoint.Elite, AdjointFM.Core.ApresMatch.AdjointApresMatch.NiveauDe(p));
        Assert.Equal(AdjointFM.Core.ApresMatch.NiveauAdjoint.Modeste,
            AdjointFM.Core.ApresMatch.AdjointApresMatch.NiveauDe(p with { TacticalKnowledge = 6, JudgingPlayerAbility = 7, CoachingTactical = 8 }));
    }
}

public class FinDeMatchTests
{
    [Theory]
    [InlineData("EventFullTimePlayerDominating", true)]
    [InlineData("EventTeamHadBetterOfMatchWon", true)]
    [InlineData("EventHalfTimePlayerDominating", false)]
    [InlineData("EventTimeAddedOn", false)]
    public void Le_coup_de_sifflet_final_est_reconnu(string evenement, bool fin) =>
        Assert.Equal(fin, AdjointFM.Plugin.AgregateurCommentaire.EstFinDeMatch(evenement));
}
