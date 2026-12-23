using System.Text.Json.Serialization;
using MesComptes.Core.Import;

namespace MesComptes.Core.Modele;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TypeCategorie
{
    Depense,
    Revenu,
    /// <summary>Mouvement entre les comptes des mêmes personnes : ni dépense ni revenu.</summary>
    Interne,
}

/// <summary>À quel point on peut agir sur une dépense.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Nature
{
    Aucune,
    /// <summary>Engagé, tombe tous les mois : prêts, énergie, assurances…</summary>
    Fixe,
    /// <summary>Nécessaire, mais le montant dépend de toi : courses, carburant…</summary>
    Courante,
    /// <summary>Choisi : sorties, shopping, loisirs…</summary>
    Plaisir,
}

/// <param name="Nom">Pour une sous-catégorie, le nom complet : « Assurances › Voiture ». Deux catégories peuvent ainsi avoir la même.</param>
public sealed record Categorie(string Nom, TypeCategorie Type, Nature Nature = Nature.Aucune, bool Deplacement = false)
{
    public const string Separateur = " › ";

    /// <summary>La catégorie qui contient celle-ci, ou nul si elle est principale.</summary>
    [JsonIgnore]
    public string? Parent => Principale(Nom) is var p && p.Length < Nom.Length ? p : null;

    /// <summary>« Assurances » pour « Assurances › Voiture » comme pour « Assurances ».</summary>
    public static string Principale(string? nom) =>
        nom is null ? "" : nom.IndexOf(Separateur, StringComparison.Ordinal) is > 0 and var i ? nom[..i] : nom;

    /// <summary>L'opération est dans cette catégorie, ou dans une de ses sous-catégories.</summary>
    public static bool Contient(string categorie, string? nom) => nom == categorie || Principale(nom) == categorie;
}

public enum Sens { Tous, Debit, Credit }

/// <param name="MotsCles">
/// Mots entiers cherchés dans le libellé, sans accents ni majuscules. « MCDONALD* » reconnaît un début de mot.
/// </param>
/// <param name="Moyens">Vide : tous les moyens de paiement.</param>
public sealed record Regle(string Categorie, Sens Sens, string[] MotsCles, Moyen[] Moyens);

public sealed class ReglagesOllama
{
    public string Adresse { get; set; } = "http://localhost:11434";
    /// <summary>Vide : le premier modèle installé dont le nom contient « qwen », sinon « llama », sinon le premier.</summary>
    public string Modele { get; set; } = "";
    /// <summary>Libellés envoyés par requête.</summary>
    public int TailleLot { get; set; } = 15;
    public int DelaiSecondes { get; set; } = 300;
}

public static class Categories
{
    public const string AClasser = "À classer";
    public const string EntreComptes = "Virements internes";

    public static readonly IReadOnlyList<Categorie> Toutes =
    [
        new("Logement", TypeCategorie.Depense, Nature.Fixe),
        new("Énergie & eau", TypeCategorie.Depense, Nature.Fixe),
        new("Crédits", TypeCategorie.Depense, Nature.Fixe),
        new("Assurances", TypeCategorie.Depense, Nature.Fixe),
        new("Téléphone & internet", TypeCategorie.Depense, Nature.Fixe),
        new("Impôts & taxes", TypeCategorie.Depense, Nature.Fixe),
        new("Frais bancaires", TypeCategorie.Depense, Nature.Fixe),
        new("Courses", TypeCategorie.Depense, Nature.Courante),
        new("Carburant", TypeCategorie.Depense, Nature.Courante, Deplacement: true),
        new("Péages & parking", TypeCategorie.Depense, Nature.Courante, Deplacement: true),
        new("Transports", TypeCategorie.Depense, Nature.Courante, Deplacement: true),
        new("Voiture & entretien", TypeCategorie.Depense, Nature.Courante),
        new("Santé", TypeCategorie.Depense, Nature.Courante),
        new("Enfants & école", TypeCategorie.Depense, Nature.Courante),
        new("Maison & travaux", TypeCategorie.Depense, Nature.Courante),
        new("Retraits d'espèces", TypeCategorie.Depense, Nature.Courante),
        new("Divers", TypeCategorie.Depense, Nature.Courante),
        new("Restaurants & sorties", TypeCategorie.Depense, Nature.Plaisir, Deplacement: true),
        new("Abonnements", TypeCategorie.Depense, Nature.Plaisir),
        new("Shopping & jouets", TypeCategorie.Depense, Nature.Plaisir),
        new("Jeux & loisirs", TypeCategorie.Depense, Nature.Plaisir),
        new("Hôtels & voyages", TypeCategorie.Depense, Nature.Plaisir, Deplacement: true),
        new("Beauté & coiffeur", TypeCategorie.Depense, Nature.Plaisir),
        new("Tabac & presse", TypeCategorie.Depense, Nature.Plaisir),
        new("Cadeaux & dons", TypeCategorie.Depense, Nature.Plaisir),
        new("Salaire", TypeCategorie.Revenu),
        new("Aides & allocations", TypeCategorie.Revenu),
        new("Remboursements", TypeCategorie.Revenu),
        new("Autres revenus", TypeCategorie.Revenu),
        new(EntreComptes, TypeCategorie.Interne),
        new("Épargne", TypeCategorie.Interne),
    ];

    public static Categorie? Trouver(string? nom) =>
        Toutes.FirstOrDefault(c => string.Equals(c.Nom, nom, StringComparison.OrdinalIgnoreCase));
}
