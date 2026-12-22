using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using MesComptes.App;
using MesComptes.Core;
using Microsoft.Extensions.Hosting;

// --dossier <chemin> : où garder les données (par défaut, le dossier personnel de l'utilisateur)
// --sans-fenetre     : ne pas ouvrir de fenêtre (l'adresse est écrite dans la console)
var dossier = args.SkipWhile(a => a != "--dossier").Skip(1).FirstOrDefault()
    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MesComptes");
var sansFenetre = args.Contains("--sans-fenetre");
Directory.CreateDirectory(dossier);
var fichierSession = Path.Combine(dossier, "session.txt");

// Déjà ouverte ? On rouvre la même : deux copies écriraient dans le même fichier.
if (File.Exists(fichierSession) && await RepondAsync(File.ReadAllText(fichierSession)))
{
    Ouvrir(File.ReadAllText(fichierSession));
    return;
}

Depot depot;
try { depot = new Depot(Path.Combine(dossier, "donnees.json")); }
catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
{
    // Pas de console dans une application Windows : on laisse une trace lisible.
    File.WriteAllText(Path.Combine(dossier, "erreur.txt"),
        $"Le fichier donnees.json n'a pas pu être lu : {e.Message}\nLa version précédente est dans donnees.json.bak.");
    throw;
}

var cle = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
var verrou = new object();
await using var telephones = new AccesTelephone(dossier, depot, verrou);
var app = Serveur.Creer(depot, cle, arretAutomatique: !sansFenetre, verrouCommun: verrou, partage: telephones, liaison: new Liaison(dossier));
await app.StartAsync();
await telephones.ReprendreAsync();
var adresse = $"{app.Urls.First()}/?cle={cle}";
File.WriteAllText(fichierSession, adresse);
if (sansFenetre) Console.WriteLine(adresse);
else Ouvrir(adresse);

await app.WaitForShutdownAsync();
File.Delete(fichierSession);

static async Task<bool> RepondAsync(string adresse)
{
    try
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(2) };
        return (await http.GetAsync(adresse)).StatusCode == HttpStatusCode.Redirect;
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException) { return false; }
}

// Edge est présent sur tout Windows ; --app donne une vraie fenêtre d'application.
static void Ouvrir(string adresse)
{
    if (OperatingSystem.IsWindows())
    {
        try
        {
            Process.Start(new ProcessStartInfo("msedge.exe", $"--app=\"{adresse}\" --window-size=1280,900") { UseShellExecute = true });
            return;
        }
        catch (System.ComponentModel.Win32Exception) { /* pas d'Edge : navigateur habituel */ }
    }
    Process.Start(new ProcessStartInfo(adresse) { UseShellExecute = true });
}
