using System.Net;
using System.Text;
using MesComptes.Core;
using MesComptes.Core.Import;
using MesComptes.Core.Modele;

namespace MesComptes.Tests;

public sealed class DossierTemporaire : IDisposable
{
    public string Chemin { get; } = Directory.CreateTempSubdirectory("mescomptes-").FullName;
    public string Fichier(string relatif) => Path.Combine(Chemin, relatif);
    public void Dispose() => Directory.Delete(Chemin, recursive: true);
}

/// <summary>Faux Ollama : enregistre les requêtes et répond ce qu'on lui dit.</summary>
public sealed class FauxHttp(Func<HttpRequestMessage, string, HttpResponseMessage> reponse) : HttpMessageHandler
{
    public List<(string Url, string Corps)> Requetes { get; } = [];

    public static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage requete, CancellationToken annulation)
    {
        var corps = requete.Content is null ? "" : await requete.Content.ReadAsStringAsync(annulation);
        Requetes.Add((requete.RequestUri!.AbsolutePath, corps));
        return reponse(requete, corps);
    }
}

public static class Exemples
{
    /// <summary>Un export au format exact du Crédit Agricole. Personnes, commerces et numéros sont inventés.</summary>
    public const string Releve = """

        Téléchargement du 22/12/2026;


        M.OU MME PAUL MARTIN DURAND ANNE
        Compte de Dépôt carte n° 12345678901;
        Solde au 22/12/2026 1 362,92 €

        Liste des opérations du compte entre le 01/11/2026 et le 30/11/2026;

        Date d'opération;Libellé;Débit euros;Crédit euros;
        30/11/2026;"Paiement par carte
        X1234 INTERMARCHE LYON     28/11 - Intermarché



        ";10,59;;
        27/11/2026;"Virement en votre faveur
        DE M.       MARTIN PAUL



        ";;1 700,00;
        12/11/2026;"Paiement par carte
        X1234 CAFE DE LA GARE 12/11



        ";2,50;;
        12/11/2026;"Paiement par carte
        X1234 CAFE DE LA GARE 12/11



        ";2,50;;
        09/11/2026;"Prélèvement
        CRCAM EXEMPLE - Crédit Agricole - PRELEVEMENT PRET AUTOMOBILE                  N  73192721000
        871202615012120000                 ;FR73871390000                      ;26301-5320000-SH17600
        871202615012120000
        FR73871390000
        26301-5320000-SH17600";131,96;;


        """;

    public static byte[] Octets(string texte = Releve) { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); return Encoding.GetEncoding(1252).GetBytes(texte); }

    public static Operation Op(string libelle, decimal montant, int jour = 1) =>
        new() { Id = Guid.NewGuid().ToString(), Date = new DateOnly(2026, 12, jour), Libelle = libelle, Montant = montant, Compte = "Compte" };

    /// <summary>Les relevés d'exemple du projet (deux se chevauchent en novembre).</summary>
    public static Depot DepotRempli(DossierTemporaire dossier)
    {
        var racine = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(racine, "exemples"))) racine = Path.GetDirectoryName(racine)!;
        var depot = new Depot(dossier.Fichier("donnees.json"));
        foreach (var f in Directory.GetFiles(Path.Combine(racine, "exemples"), "*.csv").Order())
            if (depot.Importer(Path.GetFileName(f), File.ReadAllBytes(f)).Erreur is { } e) throw new InvalidDataException(e);
        return depot;
    }
}
