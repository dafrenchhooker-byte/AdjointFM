using MesComptes.Core.Modele;

namespace MesComptes.Core.Classement;

public sealed record BilanClassement(
    int Manuelles,
    int ParRegle,
    int ParMemoire,
    int ParIA,
    int AClasser,
    string? ErreurIA,
    IReadOnlyList<string> CategoriesInconnues);

/// <summary>
/// Donne une catégorie à chaque opération, dans cet ordre :
/// 1. ce que tu as choisi à la main dans le classeur n'est jamais touché ;
/// 2. même commerçant qu'une opération que tu as classée à la main ;
/// 3. règles à mots-clés de mescomptes.json ;
/// 4. même commerçant qu'une opération déjà classée par l'IA ;
/// 5. l'IA locale, une seule question par commerçant ;
/// 6. sinon « À classer ».
/// </summary>
public sealed class ServiceClassement
{
    private readonly Configuration _config;
    private readonly IClassifieurIA? _ia;
    private readonly MoteurRegles _regles;

    public ServiceClassement(Configuration config, IClassifieurIA? ia)
    {
        _config = config;
        _ia = ia;
        _regles = new MoteurRegles(config.Regles);
    }

    /// <param name="reclasser">Oublie les catégories données par l'IA lors des passages précédents.</param>
    public async Task<BilanClassement> ClasserAsync(IReadOnlyList<Operation> operations, bool reclasser = false,
        IProgress<string>? progres = null, CancellationToken annulation = default)
    {
        // Remise à zéro de ce qui doit être recalculé. Les règles sont toujours réappliquées :
        // c'est instantané et ça suit les modifications de mescomptes.json.
        foreach (var op in operations)
        {
            var aRecalculer = op.Source switch
            {
                SourceCategorie.Manuel => false,
                SourceCategorie.Regle or SourceCategorie.Aucune => true,
                _ => reclasser,
            };
            if (aRecalculer || op.Categorie is null)
            {
                op.Categorie = null;
                op.Source = SourceCategorie.Aucune;
            }
        }

        var memoireManuelle = Memoire(operations.Where(o => o.Source == SourceCategorie.Manuel));
        var memoireAuto = Memoire(operations.Where(o => o.Source is SourceCategorie.IA or SourceCategorie.Memoire));

        var restantes = new List<Operation>();
        foreach (var op in operations.Where(o => o.Categorie is null))
        {
            var cle = CleMarchand.Calculer(op.Libelle);
            if (cle.Length > 0 && memoireManuelle.TryGetValue(cle, out var apprise))
            {
                Affecter(op, apprise, SourceCategorie.Memoire);
            }
            else if (_regles.Trouver(op) is { } regle)
            {
                Affecter(op, regle.Categorie, SourceCategorie.Regle);
                if (regle.Pro) op.Pro = true;
            }
            else if (cle.Length > 0 && memoireAuto.TryGetValue(cle, out var deja))
            {
                Affecter(op, deja, SourceCategorie.Memoire);
            }
            else restantes.Add(op);
        }

        string? erreurIA = null;
        if (restantes.Count > 0 && _ia is not null)
        {
            // Une question par commerçant : 12 passages à la même boulangerie = 1 question.
            var groupes = restantes.GroupBy(o => (Cle: CleMarchand.Calculer(o.Libelle) is { Length: > 0 } k ? k : Texte.Normaliser(o.Libelle), Credit: o.Montant > 0)).ToList();
            var demandes = groupes.Select(g => new DemandeClassement(g.First().Libelle, g.First().Montant)).ToList();
            var exemples = operations
                .Where(o => o.Source == SourceCategorie.Manuel && o.Categorie is not null)
                .DistinctBy(o => CleMarchand.Calculer(o.Libelle))
                .Take(30)
                .Select(o => new ExempleClassement(o.Libelle, o.Montant, o.Categorie!))
                .ToList();
            progres?.Report($"IA locale : {demandes.Count} commerçant(s) à classer…");
            try
            {
                var reponses = await _ia.ClasserAsync(demandes, _config.Categories, exemples, annulation);
                for (var i = 0; i < groupes.Count; i++)
                {
                    if (reponses[i] is not { } categorie) continue;
                    foreach (var op in groupes[i])
                    {
                        Affecter(op, categorie, SourceCategorie.IA);
                    }
                }
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                erreurIA = e is TaskCanceledException && !annulation.IsCancellationRequested
                    ? "l'IA locale a mis trop de temps à répondre"
                    : e.Message;
            }
        }

        var aClasser = 0;
        foreach (var op in operations.Where(o => o.Categorie is null))
        {
            op.Categorie = Configuration.AClasser;
            op.CategorieAuto = Configuration.AClasser;
            op.Source = SourceCategorie.Aucune;
            aClasser++;
        }

        var inconnues = operations
            .Select(o => o.Categorie!)
            .Where(c => c != Configuration.AClasser && _config.TrouverCategorie(c) is null)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new BilanClassement(
            Manuelles: operations.Count(o => o.Source == SourceCategorie.Manuel),
            ParRegle: operations.Count(o => o.Source == SourceCategorie.Regle),
            ParMemoire: operations.Count(o => o.Source == SourceCategorie.Memoire),
            ParIA: operations.Count(o => o.Source == SourceCategorie.IA),
            AClasser: aClasser,
            ErreurIA: erreurIA,
            CategoriesInconnues: inconnues);
    }

    private static void Affecter(Operation op, string categorie, SourceCategorie source)
    {
        op.Categorie = categorie;
        op.CategorieAuto = categorie;
        op.Source = source;
    }

    /// <summary>Commerçant → catégorie la plus fréquente parmi ces opérations.</summary>
    private static Dictionary<string, string> Memoire(IEnumerable<Operation> operations) =>
        operations
            .Where(o => o.Categorie is not null && o.Categorie != Configuration.AClasser)
            .Select(o => (Cle: CleMarchand.Calculer(o.Libelle), o.Categorie))
            .Where(x => x.Cle.Length > 0)
            .GroupBy(x => x.Cle)
            .ToDictionary(g => g.Key, g => g.GroupBy(x => x.Categorie!).OrderByDescending(c => c.Count()).First().Key);
}
