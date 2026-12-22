using System.Net;
using System.Text.Json.Nodes;
using MesComptes.Core.Classement;
using MesComptes.Core.Modele;
using Xunit;

namespace MesComptes.Tests;

public class ClassementTests
{
    private static Operation Op(string libelle, decimal montant, int jour = 1) =>
        new() { Date = new DateOnly(2026, 12, jour), Libelle = libelle, Montant = montant, Compte = "Compte courant" };

    private static readonly MoteurRegles Regles = new(ConfigurationParDefaut.Creer().Regles);

    [Theory]
    [InlineData("PAIEMENT PAR CARTE X4521 CARREFOUR MARKET 17/12", -50, "Courses")]
    [InlineData("PAIEMENT PAR CARTE X4521 GRAND FRAIS 17/12", -50, "Courses")]
    [InlineData("PAIEMENT PAR CARTE X4521 MCDONALDS 03/12", -9, "Restaurants & sorties")]
    [InlineData("PAIEMENT PAR CARTE X4521 UBER EATS 03/12", -20, "Restaurants & sorties")]
    [InlineData("PAIEMENT PAR CARTE X4521 UBER BV 03/12", -14, "Transports")]
    [InlineData("PRELEVEMENT TOTALENERGIES ELECTRICITE ET GAZ", -80, "Énergie & eau")]
    [InlineData("PAIEMENT PAR CARTE X4521 TOTAL ENERGIES RELAIS", -60, "Carburant")]
    [InlineData("PAIEMENT PAR CARTE X4521 BP AUTOROUTE", -60, "Carburant")]
    [InlineData("VIREMENT EN VOTRE FAVEUR SOCIETE EXEMPLE SALAIRE", 2000, "Salaire")]
    [InlineData("VIREMENT EN VOTRE FAVEUR CPAM DU RHONE", 23, "Remboursements")]
    [InlineData("PAIEMENT PAR CARTE X4521 PHARMACIE DU CENTRE", -12, "Santé")]
    [InlineData("VIREMENT EMIS VERS LIVRET A", -200, "Épargne")]
    public void Les_regles_par_defaut_reconnaissent_les_libelles_courants(string libelle, decimal montant, string attendu)
    {
        Assert.Equal(attendu, Regles.Trouver(libelle, montant)?.Categorie);
    }

    [Fact]
    public void Un_mot_cle_est_un_mot_entier_sauf_avec_etoile()
    {
        Assert.NotEqual("Carburant", Regles.Trouver("VIREMENT BPCE PREVOYANCE", -10)?.Categorie);
        Assert.Equal("Restaurants & sorties", Regles.Trouver("CARTE X4521 MCDONALDS", -9)?.Categorie);
        Assert.Null(Regles.Trouver("PAIEMENT PAR CARTE X4521 TABAC DU COIN", -5));
    }

    [Fact]
    public void Le_sens_est_respecte()
    {
        // « SALAIRE » est une règle de crédit : un débit qui le mentionne n'est pas un salaire.
        Assert.NotEqual("Salaire", Regles.Trouver("VIREMENT EMIS AVANCE SUR SALAIRE", -100)?.Categorie);
    }

    [Theory]
    [InlineData("PAIEMENT PAR CARTE X4521 BOULANGERIE DU PARC 03/12", "BOULANGERIE DU PARC")]
    [InlineData("PAIEMENT PAR CARTE X4521 BOULANGERIE DU PARC 17/12", "BOULANGERIE DU PARC")]
    [InlineData("PRELEVEMENT FREE MOBILE REF 123456", "FREE MOBILE REF")]
    [InlineData("VIREMENT EN VOTRE FAVEUR M DUPONT PIERRE", "M DUPONT PIERRE")]
    public void La_cle_marchand_ignore_dates_et_numeros(string libelle, string attendu)
    {
        Assert.Equal(attendu, CleMarchand.Calculer(libelle));
    }

    private sealed class FausseIA(Func<DemandeClassement, string?> reponse) : IClassifieurIA
    {
        public List<DemandeClassement> Demandes { get; } = [];
        public IReadOnlyList<ExempleClassement> DerniersExemples { get; private set; } = [];

        public Task<IReadOnlyList<string?>> ClasserAsync(IReadOnlyList<DemandeClassement> demandes, IReadOnlyList<Categorie> categories,
            IReadOnlyList<ExempleClassement> exemples, CancellationToken annulation = default)
        {
            Demandes.AddRange(demandes);
            DerniersExemples = exemples;
            return Task.FromResult<IReadOnlyList<string?>>(demandes.Select(reponse).ToList());
        }
    }

    [Fact]
    public async Task L_IA_est_interrogee_une_fois_par_commercant()
    {
        var ia = new FausseIA(_ => "Loisirs");
        var ops = new List<Operation>
        {
            Op("PAIEMENT PAR CARTE X4521 LASER GAME STAR 03/12", -20, 3),
            Op("PAIEMENT PAR CARTE X4521 LASER GAME STAR 10/12", -25, 10),
            Op("PAIEMENT PAR CARTE X4521 CARREFOUR 10/12", -40, 10),
        };

        var bilan = await new ServiceClassement(ConfigurationParDefaut.Creer(), ia).ClasserAsync(ops);

        Assert.Single(ia.Demandes);
        Assert.Equal(2, bilan.ParIA);
        Assert.Equal(1, bilan.ParRegle);
        Assert.All(ops.Take(2), o => Assert.Equal(("Loisirs", SourceCategorie.IA), (o.Categorie, o.Source)));
    }

    [Fact]
    public async Task Les_corrections_manuelles_sont_gardees_et_apprises()
    {
        var ia = new FausseIA(_ => "Divers");
        var corrigee = Op("PAIEMENT PAR CARTE X4521 GARAGE MARTIN 02/12", -300, 2);
        corrigee.Categorie = "Transports";
        corrigee.Source = SourceCategorie.Manuel;
        var carrefourCorrige = Op("PAIEMENT PAR CARTE X4521 CARREFOUR 01/12", -15, 1);
        carrefourCorrige.Categorie = "Maison & bricolage";
        carrefourCorrige.Source = SourceCategorie.Manuel;
        var nouvelle = Op("PAIEMENT PAR CARTE X4521 GARAGE MARTIN 20/12", -45, 20);

        var bilan = await new ServiceClassement(ConfigurationParDefaut.Creer(), ia).ClasserAsync([corrigee, carrefourCorrige, nouvelle]);

        Assert.Equal("Transports", corrigee.Categorie);
        Assert.Equal("Maison & bricolage", carrefourCorrige.Categorie);
        Assert.Equal(("Transports", SourceCategorie.Memoire), (nouvelle.Categorie, nouvelle.Source));
        Assert.Empty(ia.Demandes);
        Assert.Equal(2, bilan.Manuelles);
    }

    [Fact]
    public async Task Sans_IA_ce_qui_reste_est_a_classer()
    {
        var ia = new FausseIA(_ => throw new HttpRequestException("Connection refused"));
        var op = Op("PAIEMENT PAR CARTE X4521 TRUC INCONNU", -10);

        var bilan = await new ServiceClassement(ConfigurationParDefaut.Creer(), ia).ClasserAsync([op]);

        Assert.Equal(Configuration.AClasser, op.Categorie);
        Assert.Equal(1, bilan.AClasser);
        Assert.Contains("Connection refused", bilan.ErreurIA);
    }

    [Fact]
    public async Task Reclasser_redemande_a_l_IA_mais_pas_les_corrections()
    {
        var ia = new FausseIA(_ => "Loisirs");
        var parIA = Op("PAIEMENT PAR CARTE X4521 LASER GAME STAR", -20);
        parIA.Categorie = "Divers"; parIA.CategorieAuto = "Divers"; parIA.Source = SourceCategorie.IA;
        var manuelle = Op("PAIEMENT PAR CARTE X4521 CINE PARADISO", -9);
        manuelle.Categorie = "Cadeaux & dons"; manuelle.Source = SourceCategorie.Manuel;

        await new ServiceClassement(ConfigurationParDefaut.Creer(), ia).ClasserAsync([parIA, manuelle]);
        Assert.Equal("Divers", parIA.Categorie);

        await new ServiceClassement(ConfigurationParDefaut.Creer(), ia).ClasserAsync([parIA, manuelle], reclasser: true);
        Assert.Equal("Loisirs", parIA.Categorie);
        Assert.Equal("Cadeaux & dons", manuelle.Categorie);
    }

    [Fact]
    public async Task Ollama_recoit_un_schema_et_ses_reponses_sont_verifiees()
    {
        var http = new FauxHttp((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/api/tags" => FauxHttp.Json("""{"models":[{"name":"nomic-embed-text:latest"},{"name":"llama3.1:8b"},{"name":"qwen2.5:7b"}]}"""),
            "/api/chat" => FauxHttp.Json("""{"message":{"role":"assistant","content":"{\"resultats\":[{\"n\":1,\"categorie\":\"loisirs\"},{\"n\":2,\"categorie\":\"Inventée\"}]}"}}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        var config = ConfigurationParDefaut.Creer();
        var ia = new ClassifieurOllama(new HttpClient(http), config.Ollama);

        var reponses = await ia.ClasserAsync([new("LASER GAME STAR", -20), new("TRUC", -5)], config.Categories, []);

        Assert.Equal("qwen2.5:7b", ia.Modele);
        Assert.Equal(["Loisirs", null], reponses);
        var requete = JsonNode.Parse(http.Requetes.Single(r => r.Url == "/api/chat").Corps)!;
        Assert.Equal("qwen2.5:7b", requete["model"]!.GetValue<string>());
        var enumCategories = requete["format"]!["properties"]!["resultats"]!["items"]!["properties"]!["categorie"]!["enum"]!.AsArray();
        Assert.Equal(config.Categories.Count, enumCategories.Count);
        Assert.Contains("LASER GAME STAR", requete["messages"]![1]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task Ollama_decoupe_en_lots()
    {
        var appels = 0;
        var http = new FauxHttp((_, corps) =>
        {
            appels++;
            return FauxHttp.Json("""{"message":{"content":"{\"resultats\":[{\"n\":1,\"categorie\":\"Divers\"},{\"n\":2,\"categorie\":\"Divers\"}]}"}}""");
        });
        var config = ConfigurationParDefaut.Creer();
        config.Ollama.Modele = "qwen2.5:7b";
        config.Ollama.TailleLot = 2;
        var ia = new ClassifieurOllama(new HttpClient(http), config.Ollama);

        var reponses = await ia.ClasserAsync([new("A", -1), new("B", -1), new("C", -1)], config.Categories, []);

        Assert.Equal(2, appels);
        Assert.Equal(["Divers", "Divers", "Divers"], reponses);
    }

    [Theory]
    [InlineData(new[] { "llama3.1:8b", "qwen3:8b" }, "qwen3:8b")]
    [InlineData(new[] { "nomic-embed-text", "llama3.2:3b" }, "llama3.2:3b")]
    [InlineData(new[] { "mistral:7b" }, "mistral:7b")]
    [InlineData(new string[0], null)]
    public void Choix_automatique_du_modele(string[] installes, string? attendu)
    {
        Assert.Equal(attendu, ClassifieurOllama.ChoisirModele(installes));
    }
}
