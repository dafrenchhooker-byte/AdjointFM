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
