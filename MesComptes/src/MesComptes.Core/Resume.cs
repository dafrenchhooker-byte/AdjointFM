using MesComptes.Core.Modele;

namespace MesComptes.Core;

public sealed record ResumeMois(
    string Mois,
    decimal Depenses,
    decimal Revenus,
    decimal Solde,
    decimal DepensesPro,
    int AClasser,
    IReadOnlyList<(string Categorie, decimal Montant)> PrincipalesDepenses);

/// <summary>Les chiffres de la synthèse, calculés en C# (pour l'affichage, sans ouvrir Excel).</summary>
public static class Resume
{
    public static List<ResumeMois> ParMois(IEnumerable<Operation> operations, Configuration config, int nbPrincipales = 3)
    {
        TypeCategorie? Type(Operation o) => config.TrouverCategorie(o.Categorie ?? "")?.Type;

        return operations
            .GroupBy(o => o.Mois)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var depenses = g.Where(o => Type(o) == TypeCategorie.Depense).ToList();
                return new ResumeMois(
                    Mois: g.Key,
                    Depenses: -depenses.Sum(o => o.Montant),
                    Revenus: g.Where(o => Type(o) == TypeCategorie.Revenu).Sum(o => o.Montant),
                    Solde: g.Where(o => Type(o) != TypeCategorie.Interne).Sum(o => o.Montant),
                    DepensesPro: -g.Where(o => o.Pro).Sum(o => o.Montant),
                    AClasser: g.Count(o => o.Categorie == Configuration.AClasser),
                    PrincipalesDepenses: depenses
                        .GroupBy(o => o.Categorie!)
                        .Select(c => (c.Key, -c.Sum(o => o.Montant)))
                        .OrderByDescending(c => c.Item2)
                        .Take(nbPrincipales)
                        .ToList());
            })
            .ToList();
    }
}
