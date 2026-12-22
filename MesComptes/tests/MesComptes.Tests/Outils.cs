using System.Net;
using System.Text;

namespace MesComptes.Tests;

/// <summary>Dossier temporaire effacé à la fin du test.</summary>
public sealed class DossierTemporaire : IDisposable
{
    public string Chemin { get; } = Directory.CreateTempSubdirectory("mescomptes-").FullName;

    public string Fichier(string relatif) => Path.Combine(Chemin, relatif);

    public string Ecrire(string relatif, string contenu, Encoding? encodage = null)
    {
        var chemin = Fichier(relatif);
        Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
        File.WriteAllText(chemin, contenu, encodage ?? new UTF8Encoding(false));
        return chemin;
    }

    public void Dispose()
    {
        try { Directory.Delete(Chemin, recursive: true); } catch (IOException) { }
    }
}

/// <summary>Faux serveur HTTP : enregistre les requêtes et répond ce qu'on lui dit.</summary>
public sealed class FauxHttp : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, string, HttpResponseMessage> _reponse;
    public List<(string Url, string Corps)> Requetes { get; } = [];

    public FauxHttp(Func<HttpRequestMessage, string, HttpResponseMessage> reponse) => _reponse = reponse;

    public static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage requete, CancellationToken annulation)
    {
        var corps = requete.Content is null ? "" : await requete.Content.ReadAsStringAsync(annulation);
        Requetes.Add((requete.RequestUri!.AbsolutePath, corps));
        return _reponse(requete, corps);
    }
}

public static class Exemples
{
    /// <summary>Un export au format du Crédit Agricole (libellés sur plusieurs lignes).</summary>
    public const string ReleveCA = """
        Téléchargement du 21/12/2026;

        Compte de Dépôt carte n° 12345678901;
        Solde au 20/12/2026 1 234,56 €;

        Liste des opérations du compte entre le 01/12/2026 et le 20/12/2026;

        Date;Libellé;Débit euros;Crédit euros;
        18/12/2026;"PAIEMENT PAR CARTE
         X4521 CARREFOUR MARKET 17/12
        ";54,32;;
        15/12/2026;"VIREMENT EN VOTRE FAVEUR
        SOCIETE EXEMPLE SALAIRE
        ";;2 150,00;
        12/12/2026;"PAIEMENT PAR CARTE
         X4521 CAFE DE LA GARE 12/12
        ";2,50;;
        12/12/2026;"PAIEMENT PAR CARTE
         X4521 CAFE DE LA GARE 12/12
        ";2,50;;
        """;

    /// <summary>Le dossier exemples/exports du dépôt.</summary>
    public static string DossierExports
    {
        get
        {
            var dossier = AppContext.BaseDirectory;
            while (dossier is not null && !Directory.Exists(Path.Combine(dossier, "exemples", "exports")))
                dossier = Path.GetDirectoryName(dossier);
            return Path.Combine(dossier ?? throw new DirectoryNotFoundException("exemples/exports"), "exemples", "exports");
        }
    }

    public static void CopierDossier(string source, string destination)
    {
        foreach (var fichier in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var cible = Path.Combine(destination, Path.GetRelativePath(source, fichier));
            Directory.CreateDirectory(Path.GetDirectoryName(cible)!);
            File.Copy(fichier, cible);
        }
    }
}
