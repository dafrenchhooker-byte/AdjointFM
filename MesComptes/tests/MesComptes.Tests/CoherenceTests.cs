using System.Text.Json.Nodes;
using MesComptes.App;
using MesComptes.Core;
using MesComptes.Core.Modele;

namespace MesComptes.Tests;

public class CoherenceTests
{
    private static int _numero;
    private static Operation Op(string date, decimal montant, string libelle, string categorie) =>
        new() { Id = $"t{++_numero}", Date = DateOnly.Parse(date), Montant = montant, Libelle = libelle, Compte = "C", Categorie = categorie };

    private static List<Alerte> Alertes_(params Operation[] ops) => Alertes.Calculer(ops, Categories.Toutes, new Dictionary<string, decimal>());

    [Fact]
    public void Deux_achats_de_jours_differents_ne_sont_pas_un_double_debit()
    {
        Operation Achat(string jour) => Op("2026-11-30", -20, $"Paiement par carte\nX1234 BOUTIQUE EXEMPLE {jour}", "Divers");
        Assert.DoesNotContain(Alertes_(Achat("25/11"), Achat("27/11")), a => a.Type == "double");
        Assert.Contains(Alertes_(Achat("27/11"), Achat("27/11")), a => a.Type == "double");
    }

    [Fact]
    public void Deux_prelevements_le_meme_mois_ne_sont_pas_une_hausse()
    {
        Operation Facture(string date, decimal montant) => Op(date, -montant, "Prelevement\nEXEMPLE TELECOM", "Téléphone & internet");
        Assert.DoesNotContain(Alertes_(Facture("2026-10-05", 30), Facture("2026-11-02", 30), Facture("2026-11-30", 30)), a => a.Type == "hausse");
        Assert.Contains(Alertes_(Facture("2026-10-05", 30), Facture("2026-11-05", 36)), a => a.Type == "hausse");
    }

    [Fact]
    public void L_argent_mis_sur_un_livret_compte_pour_l_objectif()
    {
        Operation[] ops = [Op("2026-11-02", 2000, "Virement\nPAIE", "Salaire"), Op("2026-11-10", -1500, "Prelevement\nLOYER", "Logement"), Op("2026-11-28", -500, "Virement\nLIVRET", "Épargne")];
        var (bilan, conseils) = Conseils.Calculer(ops, Categories.Toutes, objectif: 400);
        Assert.Equal(0, bilan.Reste);
        Assert.DoesNotContain(conseils, c => c.Titre.StartsWith("Il manque"));
        Assert.DoesNotContain(Alertes_([.. ops, Op("2026-11-29", -100, "Virement\nLIVRET", "Épargne")]), a => a.Type == "deficit");
    }

    [Fact]
    public void Un_mois_en_cours_ne_fausse_ni_les_moyennes_ni_les_alertes()
    {
        Operation[] ops = [Op("2026-11-02", 2000, "Virement\nPAIE", "Salaire"), Op("2026-11-28", -1500, "Prelevement\nLOYER", "Logement"), Op("2026-12-05", -900, "Prelevement\nLOYER", "Logement")];
        var (bilan, _) = Conseils.Calculer(ops, Categories.Toutes, 0);
        Assert.Equal((1, 2000m, 1500m), (bilan.Mois, bilan.Revenus, bilan.Depenses));
        Assert.DoesNotContain(Alertes_(ops), a => a.Type == "deficit");
        Assert.Equal(1, Conseils.Calculer([ops[2]], Categories.Toutes, 0).Bilan.Mois);
    }

    [Fact]
    public void Chaque_cheque_se_classe_seul_et_la_vue_ne_change_plus_apres_coup()
    {
        using var dossier = new DossierTemporaire();
        var depot = new Depot(dossier.Fichier("donnees.json"));
        depot.Donnees.Operations.AddRange([Op("2026-11-02", -50, "Cheque 111", "À classer"), Op("2026-11-03", -70, "Cheque 222", "À classer")]);
        var vue = Serveur.Vue(depot);
        depot.Donnees.Operations.Clear(); // un autre appareil modifie pendant l'envoi
        var operations = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(vue))!["operations"]!.AsArray();
        Assert.Equal(2, operations.Count);
        Assert.NotEqual((string?)operations[0]!["commercant"], (string?)operations[1]!["commercant"]);
    }
}
