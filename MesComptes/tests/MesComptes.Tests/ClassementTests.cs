using System.Net;
using System.Text.Json.Nodes;
using MesComptes.Core.Classement;
using MesComptes.Core.Modele;
using static MesComptes.Tests.Exemples;

namespace MesComptes.Tests;

public class ClassementTests
{
    private static readonly string[] Titulaires = ["PAUL", "MARTIN", "DURAND", "ANNE"];
    private static string? Regle(string libelle, decimal montant) => new MoteurRegles(ReglesParDefaut.Toutes).Trouver(Op(libelle, montant), Titulaires);

    [Theory]
    [InlineData("Paiement par carte\nX1234 INTERMARCHE LYON 28/11 - Intermarché", -50, "Courses")]
    [InlineData("Paiement par carte\nX1234 GRAND FRAIS 17/12", -50, "Courses")]
    [InlineData("Paiement par carte\nX1234 LYON DAC DA 12/11 - Intermarché", -72, "Carburant")]
    [InlineData("Paiement par carte\nX1234 RELAIS LYON N 27/11 - TotalEnergies", -64, "Carburant")]
    [InlineData("Prélèvement\nTOTALENERGIES - TotalEnergies - CONTRAT", -80, "Énergie & eau")]
    [InlineData("Paiement par carte\nX1234 UBER EATS 03/12", -20, "Restaurants & sorties")]
    [InlineData("Paiement par carte\nX1234 UBER BV 03/12", -14, "Transports")]
    [InlineData("Paiement par carte\nX1234 DR DUPONT LYON 01/11", -27, "Santé")]
    [InlineData("Paiement par carte\nX1234 AMAZON PAYMENTS PARI 27/11 - Amazon", 36, "Shopping & jouets")] // achat remboursé
    [InlineData("Prélèvement\nCRCAM - Crédit Agricole - PRELEVEMENT PRET PERSONNEL  N  7314", -78, "Crédits")]
    [InlineData("Prélèvement\n0245312 CRCAM - Crédit Agricole - CREDIT AGRICOLE ASSURANCE HABITATION -ECHEANCE 11/2026", -49, "Assurances")]
    [InlineData("Remboursement de prêt\n0000 ECHEANCE 10/11/26 - LOGEMENT RESID.PRINCIPALE", -707, "Logement")]
    [InlineData("Prélèvement\nTenue de compte", -1.9, "Frais bancaires")]
    [InlineData("Virement en votre faveur\nPaie octobre SAS EXEMPLE\nPaie octobre", 1500, "Salaire")]
    [InlineData("Virement en votre faveur\nCAF DU RHONE 2079", 130, "Aides & allocations")]
    [InlineData("Virement en votre faveur\nCPAM DU RHONE", 23, "Remboursements")]
    [InlineData("Retrait au distributeur\nLYON 22/11 08H15", -40, "Retraits d'espèces")]
    [InlineData("Virement émis\nWEB LIVRET A EPARGNE", -200, "Épargne")]
    [InlineData("Paiement par carte\nX1234 TRUC INCONNU 03/12", -20, null)]
    public void Les_regles_reconnaissent_les_libelles_courants(string libelle, decimal montant, string? attendu) =>
        Assert.Equal(attendu, Regle(libelle, montant));

    [Theory]
    [InlineData("Virement en votre faveur\nDE M.       MARTIN PAUL", true)]
    [InlineData("Virement en votre faveur\nCadeau MLE      DURAN\nCadeau", true)] // nom coupé par la banque
    [InlineData("Virement émis\nWEB MLE MARTIN LEA Vacances\nVacances", false)] // même nom, mais pas titulaire
    [InlineData("Virement émis\nWEB SAS EXEMPLE D-26 - DEVIS MARTIN DURAND", false)]
    public void Les_virements_entre_titulaires_ne_sont_pas_des_depenses(string libelle, bool interne) =>
        Assert.Equal(interne, Regle(libelle, -100) == Categories.EntreComptes);

    [Fact]
    public void Un_choix_manuel_est_garde_et_vaut_pour_le_meme_commercant()
    {
        var corrigee = Op("Paiement par carte\nX1234 CARREFOUR LYON 02/12", -15);
        (corrigee.Categorie, corrigee.Source) = ("Maison & travaux", SourceCategorie.Manuel);
        var suivante = Op("Paiement par carte\nX1234 CARREFOUR LYON 20/12", -45);
        ServiceClassement.ClasserParRegles([corrigee, suivante], []);
        Assert.Equal(("Maison & travaux", SourceCategorie.Manuel), (corrigee.Categorie, corrigee.Source));
        Assert.Equal(("Maison & travaux", SourceCategorie.Memoire), (suivante.Categorie, suivante.Source));
    }

    [Fact]
    public async Task L_IA_est_interrogee_une_fois_par_commercant_et_son_avis_est_garde()
    {
        var http = new FauxHttp((_, _) => FauxHttp.Json("""{"message":{"content":"{\"resultats\":[{\"n\":1,\"categorie\":\"jeux & loisirs\"},{\"n\":2,\"categorie\":\"Inventée\"}]}"}}"""));
        var ia = new ClassifieurOllama(new HttpClient(http), new ReglagesOllama { Modele = "qwen3:8b" });
        Operation[] ops = [Op("Paiement par carte\nX1234 LASER STAR 03/12", -20), Op("Paiement par carte\nX1234 LASER STAR 10/12", -25), Op("Paiement par carte\nX1234 TRUC 10/12", -5)];
        ServiceClassement.ClasserParRegles(ops, []);

        var propositions = await ServiceClassement.DemanderIAAsync(ops, ia);
        Assert.Equal(2, ServiceClassement.Appliquer(ops, propositions));

        ServiceClassement.ClasserParRegles(ops, []); // au prochain relevé
        Assert.Equal(["Jeux & loisirs", "Jeux & loisirs", Categories.AClasser], ops.Select(o => o.Categorie));
        var requete = JsonNode.Parse(Assert.Single(http.Requetes).Corps)!;
        Assert.Equal("qwen3:8b", requete["model"]!.GetValue<string>());
        Assert.Equal(Categories.Toutes.Count, requete["format"]!["properties"]!["resultats"]!["items"]!["properties"]!["categorie"]!["enum"]!.AsArray().Count);
    }

    [Theory]
    [InlineData(new[] { "llama3.1:8b", "qwen3:8b" }, "qwen3:8b")]
    [InlineData(new[] { "nomic-embed-text", "llama3.2:3b" }, "llama3.2:3b")]
    [InlineData(new[] { "mistral:7b" }, "mistral:7b")]
    [InlineData(new string[0], null)]
    public void Choix_automatique_du_modele(string[] installes, string? attendu) => Assert.Equal(attendu, ClassifieurOllama.ChoisirModele(installes));

    [Fact]
    public void Toute_regle_vise_une_categorie_connue() => Assert.All(ReglesParDefaut.Toutes, r => Assert.NotNull(Categories.Trouver(r.Categorie)));
}
