using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MesComptes.Core.Import;

namespace MesComptes.Core.Modele;

/// <summary>D'où vient la catégorie d'une opération.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SourceCategorie
{
    /// <summary>Pas encore classée.</summary>
    Aucune,
    /// <summary>Une règle a reconnu le libellé.</summary>
    Regle,
    /// <summary>Même commerçant qu'une opération déjà classée.</summary>
    Memoire,
    /// <summary>L'IA locale (Ollama) a proposé la catégorie.</summary>
    IA,
    /// <summary>Choisie à la main : jamais modifiée ensuite.</summary>
    Manuel,
}

/// <summary>Une ligne de relevé. Montant négatif = débit, positif = crédit.</summary>
public sealed partial class Operation
{
    public required string Id { get; init; }
    public required DateOnly Date { get; init; }
    public required decimal Montant { get; init; }
    public required string Compte { get; init; }

    /// <summary>Le libellé tel que la banque l'écrit, une ligne par ligne non vide.</summary>
    public required string Libelle
    {
        get => _libelle;
        set { _libelle = value; Lu = LecteurLibelle.Lire(value); }
    }
    private string _libelle = "";

    /// <summary>Ce qu'on a compris du libellé. Recalculé à chaque chargement, jamais enregistré.</summary>
    [JsonIgnore]
    public LibelleLu Lu { get; internal set; } = LibelleLu.Vide;

    /// <summary>
    /// Jour du paiement par carte, écrit « 27/11 » dans le libellé ; à défaut, la date de la banque.
    /// Sert seulement à l'affichage : les totaux suivent toujours <see cref="Date"/>.
    /// </summary>
    [JsonIgnore]
    public DateOnly DateAchat
    {
        get
        {
            if (Lu.Moyen is not (Moyen.Carte or Moyen.Retrait)) return Date;
            var lu = JourDeCarte().Match(Lu.Detail);
            if (!lu.Success) return Date;
            foreach (var annee in (int[])[Date.Year, Date.Year - 1])
                if (DateOnly.TryParseExact($"{lu.Groups[1].Value}/{annee}", "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var jour)
                    && jour <= Date && Date.DayNumber - jour.DayNumber <= 60)
                    return jour;
            return Date;
        }
    }

    [GeneratedRegex(@"^X\d{4}\s.*?\s(\d{2}/\d{2})(?:\s+-\s.*)?\s*$")]
    private static partial Regex JourDeCarte();

    public string? Categorie { get; set; }
    public SourceCategorie Source { get; set; } = SourceCategorie.Aucune;

    /// <summary>Classée à la main pour elle seule : son commerçant garde sa catégorie habituelle.</summary>
    public bool Exception { get; set; }

    /// <summary>Dépense liée à un déplacement professionnel.</summary>
    public bool Pro { get; set; }
    /// <summary>Vérifiée et cochée par l'utilisateur.</summary>
    public bool Valide { get; set; }
    public string? Note { get; set; }

    /// <summary>Marquée par l'utilisateur comme une dépense qu'il aurait préféré éviter.</summary>
    public bool Regret { get; set; }
    /// <summary>Argent reçu : vrai s'il sert au mois suivant, faux s'il sert à son mois, nul pour la règle automatique.</summary>
    public bool? MoisSuivant { get; set; }
    /// <summary>Sinistre, travaux, vacances… : pour suivre un ensemble de dépenses et de remboursements.</summary>
    public string? Projet { get; set; }

    /// <summary>Même commerçant, même sens : ce qu'on apprend de l'une vaut pour l'autre.</summary>
    [JsonIgnore]
    public (string Cle, bool Credit) CleMemoire => (Lu.Cle, Montant > 0);

    /// <summary>
    /// Clé de dédoublonnage. Le Crédit Agricole ajoute parfois après coup le nom propre du commerçant
    /// à la fin du libellé : on ne garde donc que le début, qui ne change pas d'un export à l'autre.
    /// </summary>
    public static string CleDoublon(string compte, DateOnly date, decimal montant, string libelle)
    {
        var lu = LecteurLibelle.Lire(libelle);
        var debut = Texte.Normaliser(lu.Detail);
        if (debut.Length > 16) debut = debut[..16];
        return $"{compte}|{date:yyyy-MM-dd}|{montant.ToString("0.00", CultureInfo.InvariantCulture)}|{lu.Moyen}|{debut}";
    }

    /// <param name="occurrence">Rang parmi les opérations de même clé dans un relevé : deux cafés identiques restent deux.</param>
    public static string CalculerId(string cleDoublon, int occurrence) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{cleDoublon}|{occurrence}")), 0, 8);
}
