using MesComptes.Core.Modele;

namespace MesComptes.Core.Import;

public sealed record ResultatImport(
    IReadOnlyList<Operation> Operations,
    IReadOnlyList<ReleveLu> Releves,
    int Doublons,
    IReadOnlyList<string> Erreurs);

/// <summary>
/// Lit tous les relevés d'un dossier et les fusionne.
///
/// Rangement conseillé : un sous-dossier par compte (« exports/Compte courant/*.csv »,
/// « exports/Livret A/*.csv ») ; le nom du sous-dossier devient alors le nom du compte.
/// Des fichiers posés directement dans le dossier prennent le nom de compte trouvé dans
/// l'export, ou à défaut le nom du fichier.
///
/// Les relevés peuvent se chevaucher (export de novembre puis de novembre-décembre) :
/// une opération déjà vue n'est comptée qu'une fois.
/// </summary>
public static class ImportDossier
{
    /// <param name="ignorer">Fichiers à ne pas lire (le classeur lui-même, s'il est rangé dans le dossier).</param>
    public static ResultatImport Lire(string dossier, IEnumerable<string>? ignorer = null)
    {
        var exclus = new HashSet<string>((ignorer ?? []).Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(dossier))
            throw new DirectoryNotFoundException($"Dossier introuvable : {dossier}");

        var releves = new List<ReleveLu>();
        var erreurs = new List<string>();
        var fichiers = Directory.EnumerateFiles(dossier, "*", SearchOption.AllDirectories)
            .Where(f => LecteurReleve.ExtensionsLues.Contains(Path.GetExtension(f).ToLowerInvariant()) || Path.GetExtension(f).Equals(".xls", StringComparison.OrdinalIgnoreCase))
            .Where(f => !Path.GetFileName(f).StartsWith("~$")) // fichiers verrous d'Excel
            .Where(f => !f.EndsWith(".tmp.xlsx", StringComparison.OrdinalIgnoreCase) && !exclus.Contains(Path.GetFullPath(f)))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);

        foreach (var fichier in fichiers)
        {
            try
            {
                releves.Add(LecteurReleve.Lire(fichier, NomSousDossier(dossier, fichier)));
            }
            catch (Exception e) when (e is FormatException or IOException or InvalidDataException)
            {
                erreurs.Add(e.Message.StartsWith(Path.GetFileName(fichier)) ? e.Message : $"{Path.GetFileName(fichier)} : {e.Message}");
            }
        }

        var (operations, doublons) = Fusionner(releves.SelectMany(r => r.Operations));
        return new ResultatImport(operations, releves, doublons, erreurs);
    }

    /// <summary>Garde une seule fois chaque opération (même identifiant), triées par date.</summary>
    public static (List<Operation> Operations, int Doublons) Fusionner(IEnumerable<Operation> toutes)
    {
        var vues = new Dictionary<string, Operation>();
        var doublons = 0;
        foreach (var op in toutes)
        {
            if (!vues.TryAdd(op.Id, op)) doublons++;
        }
        var triees = vues.Values
            .OrderBy(o => o.Date).ThenBy(o => o.Compte, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.Libelle, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return (triees, doublons);
    }

    private static string? NomSousDossier(string racine, string fichier)
    {
        var relatif = Path.GetRelativePath(racine, fichier);
        var premier = relatif.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return premier.Length > 1 ? premier[0] : null;
    }
}
