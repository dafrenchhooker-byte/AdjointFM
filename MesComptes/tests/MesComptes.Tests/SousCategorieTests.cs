using System.Net.Http.Json;
using System.Text.Json.Nodes;
using MesComptes.App;
using MesComptes.Core;
using MesComptes.Core.Export;
using MesComptes.Core.Modele;

namespace MesComptes.Tests;

public class SousCategorieTests : IDisposable
{
    private readonly DossierTemporaire _dossier = new();
    public void Dispose() => _dossier.Dispose();

    [Fact]
    public void Une_sous_categorie_suit_sa_categorie()
    {
        var depot = Exemples.DepotRempli(_dossier);
        var lidl = depot.Donnees.Operations.First(o => o.Lu.Cle == "LIDL");
        var nom = depot.AjouterCategorie("  Petites   courses ", TypeCategorie.Revenu, Nature.Aucune, "Courses");
        Assert.Equal("Courses › Petites courses", nom);
        var c = depot.ToutesCategories.Single(c => c.Nom == nom);
        Assert.Equal(("Courses", TypeCategorie.Depense, Nature.Courante), (c.Parent, c.Type, c.Nature));
        Assert.Equal("Courses", depot.ToutesCategories[depot.ToutesCategories.ToList().IndexOf(c) - 1].Nom);

        // Le même nom peut servir dans deux catégories, pas deux fois dans la même.
        depot.AjouterCategorie("Petites courses", TypeCategorie.Depense, Nature.Fixe, "Divers");
        Assert.Throws<ArgumentException>(() => depot.AjouterCategorie("petites courses", TypeCategorie.Depense, Nature.Fixe, "Courses"));
        Assert.Throws<ArgumentException>(() => depot.AjouterCategorie("Trop", TypeCategorie.Depense, Nature.Fixe, nom));
        Assert.Throws<ArgumentException>(() => depot.AjouterCategorie("a › b", TypeCategorie.Depense, Nature.Fixe));

        depot.Classer(lidl.Id, nom, memeCommercant: true);
        depot.Budget(nom, 1);
        var alertes = Alertes.Calculer(depot.Donnees.Operations, depot.ToutesCategories, depot.Donnees.Budgets);
        Assert.Contains(alertes, a => a.Type == "budget" && a.Categorie == nom);
        Assert.DoesNotContain(alertes, a => a.Type == "budget" && a.Categorie == "Courses"); // aucun montant fixé pour elle

        var relu = new Depot(_dossier.Fichier("donnees.json"));
        Assert.Equal(nom, relu.Trouver(lidl.Id).Categorie);
        Assert.NotEmpty(ClasseurExcel.Creer(relu.Donnees.Operations, relu.ToutesCategories));

        relu.SupprimerCategorie(nom); // les opérations reviennent dans « Courses »
        Assert.Equal(("Courses", SourceCategorie.Manuel), (relu.Trouver(lidl.Id).Categorie, relu.Trouver(lidl.Id).Source));
        Assert.Empty(relu.Donnees.Budgets);
    }

    [Fact]
    public void Ranger_dans_une_sous_categorie_ne_change_ni_les_totaux_ni_les_conseils()
    {
        var depot = Exemples.DepotRempli(_dossier);
        depot.Budget("Courses", 100);
        string Tout() => System.Text.Json.JsonSerializer.Serialize(new
        {
            conseils = Conseils.Calculer(depot.Donnees.Operations, depot.ToutesCategories, 500),
            alertes = Alertes.Calculer(depot.Donnees.Operations, depot.ToutesCategories, depot.Donnees.Budgets),
        });
        var avant = Tout();
        foreach (var principale in depot.Donnees.Operations.Select(o => o.Categorie!).Where(c => c != Categories.AClasser).Distinct().ToList())
        {
            var sous = depot.AjouterCategorie("Test", TypeCategorie.Depense, Nature.Fixe, principale);
            foreach (var o in depot.Donnees.Operations.Where(o => o.Categorie == principale)) o.Categorie = sous;
        }
        Assert.Equal(avant, Tout());
    }

    [Fact]
    public void Le_budget_d_une_categorie_couvre_celui_de_ses_sous_categories()
    {
        var depot = Exemples.DepotRempli(_dossier);
        var nom = depot.AjouterCategorie("Gros", TypeCategorie.Depense, Nature.Fixe, "Courses");
        depot.Budget("Courses", 1);
        bool Depasse() => Alertes.Calculer(depot.Donnees.Operations, depot.ToutesCategories, depot.Donnees.Budgets).Any(a => a.Type == "budget");
        Assert.True(Depasse());
        depot.Budget(nom, 100_000);
        Assert.False(Depasse());
    }

    [Fact]
    public void Renommer_ne_perd_rien()
    {
        var depot = Exemples.DepotRempli(_dossier);
        var lidl = depot.Donnees.Operations.First(o => o.Lu.Cle == "LIDL");
        depot.AjouterCategorie("Bêtes", TypeCategorie.Depense, Nature.Courante);
        var chat = depot.AjouterCategorie("Chat", TypeCategorie.Depense, Nature.Courante, "Bêtes");
        depot.AjouterCategorie("Bêtes à part", TypeCategorie.Depense, Nature.Courante);
        depot.Classer(lidl.Id, chat, memeCommercant: true);
        depot.Budget(chat, 30);
        depot.Couleur("cat:Bêtes", "#112233");

        Assert.Equal("Animaux", depot.ModifierCategorie("Bêtes", "Animaux", TypeCategorie.Depense, Nature.Plaisir));
        Assert.Equal("Animaux › Chat", depot.Trouver(lidl.Id).Categorie);
        Assert.Equal(30, depot.Donnees.Budgets["Animaux › Chat"]);
        Assert.Equal("#112233", depot.Donnees.Couleurs["cat:Animaux"]);
        Assert.Equal(Nature.Plaisir, depot.ToutesCategories.Single(c => c.Nom == "Animaux › Chat").Nature);
        Assert.Contains(depot.ToutesCategories, c => c.Nom == "Bêtes à part");
        Assert.Equal("Animaux › chat", depot.ModifierCategorie("Animaux › Chat", "chat", default, default));
        Assert.Throws<ArgumentException>(() => depot.ModifierCategorie("Animaux", "Courses", TypeCategorie.Depense, Nature.Fixe));
        Assert.Throws<ArgumentException>(() => depot.ModifierCategorie("Courses", "Autre", TypeCategorie.Depense, Nature.Fixe));

        depot.SupprimerCategorie("Animaux"); // et sa sous-catégorie
        Assert.Equal("Courses", depot.Trouver(lidl.Id).Categorie);
        Assert.Empty(depot.Donnees.Budgets);
        Assert.Single(depot.Donnees.MesCategories);
    }

    [Fact]
    public async Task Creer_un_revenu_et_cocher_une_operation_par_la_page()
    {
        var depot = Exemples.DepotRempli(_dossier);
        await using var serveur = Serveur.Creer(depot, "cle", false);
        await serveur.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(serveur.Urls.First()) };
        await http.GetAsync("/?cle=cle");
        http.DefaultRequestHeaders.Add("X-MesComptes", "1");

        var r = await http.PostAsJsonAsync("/api/categorie", new { action = "ajouter", nom = "Remboursement CPAM", type = "Revenu", nature = "Aucune", budget = 25.5 });
        Assert.Equal("Remboursement CPAM", (string?)(await r.Content.ReadFromJsonAsync<JsonObject>())!["nom"]);
        Assert.Equal(TypeCategorie.Revenu, depot.Donnees.MesCategories.Single().Type);
        Assert.Equal(25.5m, depot.Donnees.Budgets["Remboursement CPAM"]);

        var op = depot.Donnees.Operations[0];
        op.Note = "à garder";
        await http.PostAsJsonAsync("/api/detail", new { id = op.Id, valide = true });
        var relue = new Depot(_dossier.Fichier("donnees.json")).Trouver(op.Id);
        Assert.Equal((true, "à garder"), (relue.Valide, relue.Note));
    }
}
