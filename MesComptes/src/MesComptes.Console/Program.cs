using System.Globalization;
using System.Text;
using MesComptes.Core;
using MesComptes.Core.Classement;
using MesComptes.Core.Modele;

Console.OutputEncoding = Encoding.UTF8;
var fr = CultureInfo.GetCultureInfo("fr-FR");
CultureInfo.DefaultThreadCurrentCulture = fr;
CultureInfo.CurrentCulture = fr;

var commande = args.Length > 0 && !args[0].StartsWith('-') ? args[0].ToLowerInvariant() : "analyser";
var reste = args.Length > 0 && !args[0].StartsWith('-') ? args[1..] : args;

try
{
    return commande switch
    {
        "analyser" => await Analyser(reste),
        "init" => Init(reste),
        "ollama" => await TesterOllama(reste),
        "aide" or "help" or "-h" or "--help" => Aide(),
        _ => Aide($"Commande inconnue : {commande}"),
    };
}
catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException or FormatException or UnauthorizedAccessException)
{
    Erreur(e.Message);
    return 1;
}

static async Task<int> Analyser(string[] args)
{
    var o = Options.Lire(args);
    if (!Directory.Exists(o.Dossier))
    {
        Erreur($"Le dossier des relevés « {o.Dossier} » n'existe pas. Lance d'abord : mescomptes init");
        return 1;
    }

    var progres = new Progress<string>(m => Console.WriteLine($"  {m}"));
    var resultat = await Analyse.LancerAsync(new OptionsAnalyse
    {
        DossierExports = o.Dossier,
        Classeur = o.Classeur,
        FichierConfiguration = o.Config,
        SansIA = o.SansIA,
        Reclasser = o.Reclasser,
        Modele = o.Modele,
    }, progres: progres);
    await Task.Delay(50); // laisse passer les derniers messages de progression

    Console.WriteLine();
    if (resultat.ConfigurationCreee) Console.WriteLine($"Configuration créée : {o.Config} (catégories et règles, à adapter)");
    foreach (var r in resultat.Import.Releves)
        Console.WriteLine($"  {Path.GetRelativePath(o.Dossier, r.Fichier),-40} {r.Compte,-28} {r.Operations.Count,5} opérations" + (r.Avertissements.Count > 0 ? $"  ({r.Avertissements.Count} ligne(s) ignorée(s))" : ""));
    foreach (var e in resultat.Import.Erreurs) Attention(e);

    var b = resultat.Bilan;
    Console.WriteLine();
    Console.WriteLine($"{resultat.Operations.Count} opérations dans le classeur : {resultat.Nouvelles} nouvelle(s), {resultat.Import.Doublons} doublon(s) écarté(s).");
    Console.WriteLine($"Classement : {b.Manuelles} à la main, {b.ParRegle} par règle, {b.ParMemoire} par mémoire, {b.ParIA} par l'IA{(resultat.ModeleIA is { } m ? $" ({m})" : "")}, {b.AClasser} à classer.");
    if (b.ErreurIA is not null) Attention($"IA locale indisponible : {b.ErreurIA}. Vérifie qu'Ollama tourne (mescomptes ollama), ou relance avec --sans-ia.");
    if (b.CategoriesInconnues.Count > 0) Attention($"Catégories absentes de {o.Config} : {string.Join(", ", b.CategoriesInconnues)}");

    var mois = Resume.ParMois(resultat.Operations, resultat.Configuration);
    if (mois.Count > 0)
    {
        Console.WriteLine();
        Console.WriteLine($"{"Mois",-9}{"Dépenses",13}{"Revenus",13}{"Solde",13}{"Pro",11}  Principaux postes");
        foreach (var r in mois.TakeLast(12))
        {
            var postes = string.Join(", ", r.PrincipalesDepenses.Select(p => $"{p.Categorie} {p.Montant:N0} €"));
            Console.WriteLine($"{r.Mois,-9}{r.Depenses,13:N2}{r.Revenus,13:N2}{r.Solde,13:N2}{r.DepensesPro,11:N2}  {postes}" + (r.AClasser > 0 ? $"  [{r.AClasser} à classer]" : ""));
        }
    }

    Console.WriteLine();
    Console.WriteLine($"Classeur écrit : {Path.GetFullPath(o.Classeur)}");
    Console.WriteLine("Corrige les catégories et coche « Pro » directement dans Excel : la prochaine analyse les gardera.");
    return 0;
}

static int Init(string[] args)
{
    var o = Options.Lire(args);
    Directory.CreateDirectory(o.Dossier);
    Directory.CreateDirectory(Path.Combine(o.Dossier, "Compte courant"));
    if (File.Exists(o.Config)) Console.WriteLine($"{o.Config} existe déjà : rien changé.");
    else
    {
        ConfigurationParDefaut.Creer().Enregistrer(o.Config);
        Console.WriteLine($"Créé : {o.Config} (catégories, règles, réglages de l'IA locale)");
    }
    Console.WriteLine($"Créé : {Path.Combine(o.Dossier, "Compte courant")}");
    Console.WriteLine();
    Console.WriteLine("Ensuite :");
    Console.WriteLine($"  1. Range tes exports du Crédit Agricole dans {o.Dossier}, un sous-dossier par compte");
    Console.WriteLine("     (« Compte courant », « Livret A »…). CSV, Excel .xlsx ou OFX.");
    Console.WriteLine("  2. Lance : mescomptes analyser");
    return 0;
}

static async Task<int> TesterOllama(string[] args)
{
    var o = Options.Lire(args);
    var config = Configuration.ChargerOuDefaut(o.Config);
    if (o.Modele is not null) config.Ollama.Modele = o.Modele;
    var ia = new ClassifieurOllama(new HttpClient(), config.Ollama);
    try
    {
        var modeles = await ia.ListerModelesAsync();
        Console.WriteLine($"Ollama répond sur {config.Ollama.Adresse}. Modèles installés :");
        foreach (var m in modeles) Console.WriteLine($"  - {m}");
        var choisi = await ia.ResoudreModeleAsync();
        Console.WriteLine($"Modèle utilisé : {choisi}");

        Console.WriteLine("Essai de classement…");
        var essai = await ia.ClasserAsync(
            [new("PAIEMENT PAR CARTE X1234 BOULANGERIE DU MARCHE 03/12", -4.20m), new("PRELEVEMENT FREE MOBILE", -19.99m)],
            config.Categories, []);
        Console.WriteLine($"  Boulangerie → {essai[0] ?? "(pas de réponse)"}");
        Console.WriteLine($"  Free Mobile → {essai[1] ?? "(pas de réponse)"}");
        return 0;
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
    {
        Erreur($"Ollama ne répond pas sur {config.Ollama.Adresse} : {e.Message}");
        Console.WriteLine("Lance Ollama (l'application, ou « ollama serve »), puis installe un modèle : ollama pull qwen2.5:7b");
        return 1;
    }
}

static int Aide(string? message = null)
{
    if (message is not null) Erreur(message);
    Console.WriteLine("""
        MesComptes : analyse tes relevés bancaires dans un classeur Excel, avec une IA locale.

        mescomptes init                      prépare le dossier « exports » et mescomptes.json
        mescomptes analyser [dossier]        lit les relevés et écrit MesComptes.xlsx
        mescomptes ollama                    vérifie que l'IA locale répond

        Options :
          --classeur <fichier.xlsx>   classeur à produire et à relire (défaut : MesComptes.xlsx)
          --config <fichier.json>     catégories et règles (défaut : mescomptes.json)
          --modele <nom>              modèle Ollama, ex. qwen2.5:7b (défaut : réglage, sinon détecté)
          --sans-ia                   règles et mémoire seulement
          --reclasser                 redemande à l'IA ce qu'elle avait classé (garde tes corrections)
        """);
    return message is null ? 0 : 1;
}

static void Erreur(string message)
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.Error.WriteLine($"Erreur : {message}");
    Console.ResetColor();
}

static void Attention(string message)
{
    Console.ForegroundColor = ConsoleColor.Yellow;
    Console.WriteLine($"Attention : {message}");
    Console.ResetColor();
}

internal sealed record Options(string Dossier, string Classeur, string Config, bool SansIA, bool Reclasser, string? Modele)
{
    public static Options Lire(string[] args)
    {
        string dossier = "exports", classeur = "MesComptes.xlsx", config = Configuration.NomFichier;
        string? modele = null;
        bool sansIA = false, reclasser = false;
        for (var i = 0; i < args.Length; i++)
        {
            string Valeur() => i + 1 < args.Length ? args[++i] : throw new FormatException($"{args[i]} attend une valeur.");
            switch (args[i])
            {
                case "--classeur": classeur = Valeur(); break;
                case "--config": config = Valeur(); break;
                case "--modele": modele = Valeur(); break;
                case "--sans-ia": sansIA = true; break;
                case "--reclasser": reclasser = true; break;
                default:
                    if (args[i].StartsWith('-')) throw new FormatException($"Option inconnue : {args[i]}");
                    dossier = args[i];
                    break;
            }
        }
        return new Options(dossier, classeur, config, sansIA, reclasser, modele);
    }
}
