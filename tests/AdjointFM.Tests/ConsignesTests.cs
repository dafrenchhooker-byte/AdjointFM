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
