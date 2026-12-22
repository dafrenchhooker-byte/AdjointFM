using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MesComptes.Core.Modele;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TypeCategorie
{
    /// <summary>Argent qui sort (courses, loyer…).</summary>
    Depense,
    /// <summary>Argent qui rentre (salaire, remboursements…).</summary>
    Revenu,
    /// <summary>Mouvement entre tes propres comptes : ni dépense ni revenu.</summary>
    Interne,
}

public sealed class Categorie
{
    public required string Nom { get; set; }
    public TypeCategorie Type { get; set; } = TypeCategorie.Depense;
    /// <summary>Apparaît dans le détail de la feuille « Déplacements pro ».</summary>
    public bool Deplacement { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Sens { Tous, Debit, Credit }

public sealed class Regle
{
    public required string Categorie { get; set; }
    /// <summary>
    /// Mots cherchés dans le libellé (sans tenir compte des accents ni des majuscules).
    /// Un mot entier par défaut : « BP » ne reconnaît pas « BPCE ». Terminé par *, c'est un
    /// début de mot : « MCDONALD* » reconnaît « MCDONALDS ».
    /// </summary>
    public List<string> MotsCles { get; set; } = [];
    /// <summary>Ne s'applique qu'aux débits, ou qu'aux crédits.</summary>
    public Sens Sens { get; set; } = Sens.Tous;
    /// <summary>Marque aussi l'opération comme déplacement professionnel.</summary>
    public bool Pro { get; set; }
}

public sealed class ReglagesOllama
{
    public bool Actif { get; set; } = true;
    public string Adresse { get; set; } = "http://localhost:11434";
    /// <summary>Vide : le premier modèle installé dont le nom contient « qwen », sinon « llama », sinon le premier.</summary>
    public string Modele { get; set; } = "";
    /// <summary>Libellés envoyés par requête.</summary>
    public int TailleLot { get; set; } = 20;
    public int DelaiSecondes { get; set; } = 180;
}

public sealed class Configuration
{
    public const string NomFichier = "mescomptes.json";
    public const string AClasser = "À classer";

    public List<Categorie> Categories { get; set; } = [];
    public List<Regle> Regles { get; set; } = [];
    public ReglagesOllama Ollama { get; set; } = new();

    public static readonly JsonSerializerOptions OptionsJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static Configuration Charger(string chemin)
    {
        var config = JsonSerializer.Deserialize<Configuration>(File.ReadAllText(chemin), OptionsJson)
            ?? throw new InvalidDataException($"{chemin} est vide.");
        config.Verifier();
        return config;
    }

    /// <summary>Le fichier s'il existe, sinon la configuration par défaut.</summary>
    public static Configuration ChargerOuDefaut(string chemin) => File.Exists(chemin) ? Charger(chemin) : ConfigurationParDefaut.Creer();

    public void Enregistrer(string chemin) => File.WriteAllText(chemin, JsonSerializer.Serialize(this, OptionsJson));

    public Categorie? TrouverCategorie(string nom) =>
        Categories.FirstOrDefault(c => string.Equals(c.Nom, nom, StringComparison.OrdinalIgnoreCase));

    /// <summary>Toute règle doit viser une catégorie déclarée.</summary>
    public void Verifier()
    {
        var inconnues = Regles.Select(r => r.Categorie).Where(c => TrouverCategorie(c) is null).Distinct().ToList();
        if (inconnues.Count > 0)
            throw new InvalidDataException($"Règles vers des catégories non déclarées : {string.Join(", ", inconnues)}");
        if (TrouverCategorie(AClasser) is not null)
            throw new InvalidDataException($"« {AClasser} » est réservé, ne le déclare pas comme catégorie.");
    }
}
