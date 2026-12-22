using MesComptes.Core.Classement;
using MesComptes.Core.Export;
using MesComptes.Core.Import;
using MesComptes.Core.Modele;

namespace MesComptes.Core;

public sealed record OptionsAnalyse
{
    /// <summary>Dossier des exports bancaires (un sous-dossier par compte, conseillé).</summary>
    public required string DossierExports { get; init; }
    /// <summary>Classeur produit, et relu au passage suivant.</summary>
    public required string Classeur { get; init; }
    public required string FichierConfiguration { get; init; }
    public bool SansIA { get; init; }
    public bool Reclasser { get; init; }
    /// <summary>Remplace le modèle de la configuration.</summary>
    public string? Modele { get; init; }
}

public sealed record ResultatAnalyse(
    ResultatImport Import,
    int Anciennes,
    int Nouvelles,
    BilanClassement Bilan,
    IReadOnlyList<Operation> Operations,
    Configuration Configuration,
    bool ConfigurationCreee,
    string? ModeleIA);

/// <summary>
/// Le traitement complet, le même pour la ligne de commande et pour l'application :
/// relire le classeur, importer les relevés, classer, réécrire le classeur.
/// </summary>
public static class Analyse
{
    public static async Task<ResultatAnalyse> LancerAsync(OptionsAnalyse options, HttpClient? http = null,
        IProgress<string>? progres = null, CancellationToken annulation = default)
    {
        var configurationCreee = !File.Exists(options.FichierConfiguration);
        var config = Configuration.ChargerOuDefaut(options.FichierConfiguration);
        if (configurationCreee) config.Enregistrer(options.FichierConfiguration);
        if (!string.IsNullOrWhiteSpace(options.Modele)) config.Ollama.Modele = options.Modele;

        var anciennes = new List<Operation>();
        if (File.Exists(options.Classeur))
        {
            progres?.Report($"Lecture du classeur existant {Path.GetFileName(options.Classeur)}…");
            anciennes = ClasseurExcel.Lire(options.Classeur);
        }

        progres?.Report($"Lecture des relevés dans {options.DossierExports}…");
        var import = ImportDossier.Lire(options.DossierExports, [options.Classeur]);

        // Le classeur d'abord : ses catégories, notes et cases Pro l'emportent.
        var (operations, _) = ImportDossier.Fusionner(anciennes.Concat(import.Operations));
        var nouvelles = operations.Count - anciennes.DistinctBy(o => o.Id).Count();

        ClassifieurOllama? ia = null;
        if (!options.SansIA && config.Ollama.Actif)
            ia = new ClassifieurOllama(http ?? new HttpClient(), config.Ollama);

        var bilan = await new ServiceClassement(config, ia).ClasserAsync(operations, options.Reclasser, progres, annulation);

        progres?.Report($"Écriture de {Path.GetFileName(options.Classeur)}…");
        EcrireSansRisque(options.Classeur, operations, config);

        return new ResultatAnalyse(import, anciennes.Count, nouvelles, bilan, operations, config, configurationCreee, ia?.Modele);
    }

    /// <summary>
    /// Écrit d'abord un fichier temporaire, garde l'ancien classeur en .bak, puis remplace :
    /// une erreur en cours de route ne fait jamais perdre les corrections faites à la main.
    /// </summary>
    private static void EcrireSansRisque(string chemin, IReadOnlyList<Operation> operations, Configuration config)
    {
        var temporaire = chemin + ".tmp.xlsx";
        ClasseurExcel.Ecrire(temporaire, operations, config);
        try
        {
            if (File.Exists(chemin)) File.Copy(chemin, chemin + ".bak", overwrite: true);
            File.Move(temporaire, chemin, overwrite: true);
        }
        catch (IOException e)
        {
            File.Delete(temporaire);
            throw new IOException($"Impossible de remplacer {Path.GetFileName(chemin)} : est-il ouvert dans Excel ? Ferme-le et relance. ({e.Message})", e);
        }
        catch (UnauthorizedAccessException e)
        {
            File.Delete(temporaire);
            throw new IOException($"Impossible de remplacer {Path.GetFileName(chemin)} : est-il ouvert dans Excel ? Ferme-le et relance.", e);
        }
    }
}
