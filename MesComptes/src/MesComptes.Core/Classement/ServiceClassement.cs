using MesComptes.Core.Modele;

namespace MesComptes.Core.Classement;

/// <summary>
/// Donne une catégorie à chaque opération, dans cet ordre :
/// 1. ce qui a été choisi à la main n'est jamais touché ;
/// 2. même commerçant qu'une opération classée à la main ;
/// 3. règles ;
/// 4. ce que l'IA locale a déjà proposé pour ce commerçant ;
/// 5. sinon « À classer », que l'IA locale peut compléter.
/// </summary>
public static class ServiceClassement
{
    private static readonly MoteurRegles Regles = new(ReglesParDefaut.Toutes);

    public static void ClasserParRegles(IReadOnlyList<Operation> operations, IReadOnlyCollection<string> titulaires)
    {
        var manuelles = Memoire(operations, SourceCategorie.Manuel);
        var parIA = Memoire(operations, SourceCategorie.IA);
        foreach (var op in operations.Where(o => o.Source != SourceCategorie.Manuel))
        {
            var cle = op.CleMemoire;
            if (cle.Cle.Length > 0 && manuelles.TryGetValue(cle, out var apprise)) (op.Categorie, op.Source) = (apprise, SourceCategorie.Memoire);
            else if (Regles.Trouver(op, titulaires) is { } regle) (op.Categorie, op.Source) = (regle, SourceCategorie.Regle);
            else if (cle.Cle.Length > 0 && parIA.TryGetValue(cle, out var deja)) (op.Categorie, op.Source) = (deja, SourceCategorie.IA);
            else if (op.Source != SourceCategorie.IA) (op.Categorie, op.Source) = (Categories.AClasser, SourceCategorie.Aucune);
        }
    }

    /// <summary>
    /// Interroge l'IA locale, une question par commerçant (12 passages au même endroit = 1 question).
    /// Ne modifie rien : renvoie les propositions, à appliquer avec <see cref="Appliquer"/>.
    /// </summary>
    public static async Task<Dictionary<(string Cle, bool Credit), string>> DemanderIAAsync(
        IReadOnlyList<Operation> operations, IClassifieurIA ia, CancellationToken annulation = default, IReadOnlyList<Categorie>? categories = null)
    {
        var groupes = operations.Where(o => o.Categorie == Categories.AClasser && o.Lu.Cle.Length > 0).GroupBy(o => o.CleMemoire).ToList();
        var exemples = operations.Where(o => o.Source == SourceCategorie.Manuel && o.Categorie is not null)
            .DistinctBy(o => o.CleMemoire).Take(30)
            .Select(o => new ExempleClassement(Decrire(o), o.Montant, o.Categorie!)).ToList();
        var reponses = await ia.ClasserAsync(
            groupes.Select(g => new DemandeClassement(Decrire(g.First()), g.First().Montant)).ToList(), categories ?? Categories.Toutes, exemples, annulation);

        var propositions = new Dictionary<(string, bool), string>();
        for (var i = 0; i < groupes.Count; i++)
            if (reponses[i] is { } categorie) propositions[groupes[i].Key] = categorie;
        return propositions;
    }

    /// <summary>Ne touche que ce qui est encore à classer. Renvoie le nombre d'opérations classées.</summary>
    public static int Appliquer(IEnumerable<Operation> operations, IReadOnlyDictionary<(string Cle, bool Credit), string> propositions)
    {
        var n = 0;
        foreach (var op in operations.Where(o => o.Categorie == Categories.AClasser))
        {
            if (!propositions.TryGetValue(op.CleMemoire, out var categorie)) continue;
            (op.Categorie, op.Source) = (categorie, SourceCategorie.IA);
            n++;
        }
        return n;
    }

    private static string Decrire(Operation o) =>
        $"{o.Lu.Moyen} {o.Lu.Detail}" + (o.Lu.Motif.Length > 0 ? $" ({o.Lu.Motif})" : "");

    private static Dictionary<(string Cle, bool Credit), string> Memoire(IEnumerable<Operation> operations, SourceCategorie source) =>
        operations.Where(o => o.Source == source && !o.Exception && o.Categorie is not null && o.Categorie != Categories.AClasser && o.Lu.Cle.Length > 0)
            .GroupBy(o => o.CleMemoire)
            .ToDictionary(g => g.Key, g => g.GroupBy(o => o.Categorie!).OrderByDescending(c => c.Count()).First().Key);
}
