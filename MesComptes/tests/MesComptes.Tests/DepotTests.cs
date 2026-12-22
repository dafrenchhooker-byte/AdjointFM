using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using MesComptes.App;
using MesComptes.Core;
using MesComptes.Core.Export;
using MesComptes.Core.Modele;

namespace MesComptes.Tests;

public class DepotTests : IDisposable
{
    private readonly DossierTemporaire _dossier = new();
    public void Dispose() => _dossier.Dispose();

    [Fact]
    public void Des_releves_qui_se_chevauchent_ne_comptent_qu_une_fois()
    {
        var depot = Exemples.DepotRempli(_dossier);
        Assert.Equal(74, depot.Donnees.Operations.Count);
        Assert.Equal(2, depot.Donnees.Operations.Count(o => o.Libelle.Contains("CAFE DE LA GARE")));
        Assert.Equal(2, depot.Donnees.Comptes.Count);
    }

    [Fact]
    public void Un_nom_ajoute_apres_coup_par_la_banque_ne_cree_pas_de_doublon()
    {
        var depot = new Depot(_dossier.Fichier("donnees.json"));
        depot.Importer("a.csv", Exemples.Octets(Exemples.Releve.Replace(" - Intermarché", "")));
        var bilan = depot.Importer("b.csv", Exemples.Octets());
        Assert.Equal((5, 0), (bilan.Lues, bilan.Nouvelles));
        Assert.Contains(depot.Donnees.Operations, o => o.Lu.Enseigne == "Intermarché");
    }

    [Fact]
    public void Les_choix_survivent_a_la_fermeture()
    {
        var depot = Exemples.DepotRempli(_dossier);
        var courses = depot.Donnees.Operations.Where(o => o.Lu.Cle == "LIDL").ToList();
        Assert.True(courses.Count > 2);
        depot.Classer(courses[0].Id, "Cadeaux & dons", memeCommercant: false);
        depot.Classer(depot.Donnees.Operations.First(o => o.Lu.Cle == "TABAC PRESSE DU CENTRE").Id, "Divers", memeCommercant: true);

        var relu = new Depot(_dossier.Fichier("donnees.json"));

        Assert.Equal("Cadeaux & dons", relu.Trouver(courses[0].Id).Categorie);
        // Une exception ne déteint pas sur les autres passages.
        Assert.All(courses.Skip(1), o => Assert.Equal("Courses", relu.Trouver(o.Id).Categorie));
        Assert.All(relu.Donnees.Operations.Where(o => o.Lu.Cle == "TABAC PRESSE DU CENTRE"), o => Assert.Equal("Divers", o.Categorie));
    }

    [Fact]
    public void Un_mauvais_fichier_donne_une_erreur_claire_et_ne_change_rien()
    {
        var depot = Exemples.DepotRempli(_dossier);
        Assert.Contains("Date / Libellé", depot.Importer("notes.csv", Exemples.Octets("rien;a;voir\n")).Erreur);
        Assert.NotNull(depot.Importer("faux.xlsx", [1, 2, 3]).Erreur);
        Assert.Contains("CSV", depot.Importer("vieux.xls", [1]).Erreur);
        Assert.Equal(74, depot.Donnees.Operations.Count);
    }

    [Fact]
    public void Les_formules_du_classeur_donnent_les_bons_totaux()
    {
        var ops = Exemples.DepotRempli(_dossier).Donnees.Operations;
        ops.First(o => o.Categorie == "Carburant").Pro = true;
        ops.First(o => o.Categorie == "Courses").Categorie = Categories.AClasser;
        ops.First(o => o.Categorie == "Remboursements").Categorie = Categories.AClasser;
        using var classeur = new XLWorkbook(new MemoryStream(ClasseurExcel.Creer(ops)));

        decimal Total(string feuille, string ligne)
        {
            var f = classeur.Worksheet(feuille);
            var col = f.Row(4).CellsUsed().First(c => c.GetString() == "Total").Address.ColumnNumber;
            return Math.Round((decimal)f.Cell(f.Column(1).CellsUsed().First(c => c.GetString() == ligne).Address.RowNumber, col).Value.GetNumber(), 2);
        }
        TypeCategorie Type(Operation o) => Categories.Trouver(o.Categorie)?.Type ?? (o.Montant < 0 ? TypeCategorie.Depense : TypeCategorie.Revenu);

        Assert.Equal(-ops.Where(o => Type(o) == TypeCategorie.Depense).Sum(o => o.Montant), Total(ClasseurExcel.FeuilleSynthese, "Total dépenses"));
        Assert.Equal(ops.Where(o => Type(o) == TypeCategorie.Revenu).Sum(o => o.Montant), Total(ClasseurExcel.FeuilleSynthese, "Total revenus"));
        Assert.Equal(ops.Sum(o => o.Montant), Total(ClasseurExcel.FeuilleSynthese, "Variation du compte"));
        Assert.Equal(-ops.Where(o => o.Pro).Sum(o => o.Montant), Total(ClasseurExcel.FeuilleDeplacements, "Total dépenses pro"));
    }

    [Fact]
    public async Task L_application_ne_repond_qu_a_sa_propre_fenetre()
    {
        await using var app = Serveur.Creer(Exemples.DepotRempli(_dossier), "secret", arretAutomatique: false);
        await app.StartAsync();
        var adresse = new Uri(app.Urls.First());

        using var inconnu = new HttpClient { BaseAddress = adresse };
        Assert.Equal(HttpStatusCode.Forbidden, (await inconnu.GetAsync("/api/donnees")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await inconnu.GetAsync("/?cle=faux")).StatusCode);

        using var fenetre = new HttpClient { BaseAddress = adresse };
        Assert.Contains("Mes Comptes", await fenetre.GetStringAsync("/?cle=secret"));
        Assert.Equal(HttpStatusCode.Forbidden, (await fenetre.PostAsJsonAsync("/api/effacer", new { })).StatusCode); // sans l'en-tête de l'application
        var donnees = await fenetre.GetFromJsonAsync<JsonObject>("/api/donnees");
        Assert.Equal(74, donnees!["operations"]!.AsArray().Count);

        // Un autre nom de domaine qui pointerait vers ce PC est refusé.
        fenetre.DefaultRequestHeaders.Host = "pirate.example";
        Assert.Equal(HttpStatusCode.Forbidden, (await fenetre.GetAsync("/api/donnees")).StatusCode);
    }
}
