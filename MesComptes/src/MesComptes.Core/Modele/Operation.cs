using System.Security.Cryptography;
using System.Text;

namespace MesComptes.Core.Modele;

/// <summary>D'où vient la catégorie d'une opération.</summary>
public enum SourceCategorie
{
    /// <summary>Pas encore classée.</summary>
    Aucune,
    /// <summary>Un mot-clé des règles a reconnu le libellé.</summary>
    Regle,
    /// <summary>Même commerçant qu'une opération déjà classée.</summary>
    Memoire,
    /// <summary>L'IA locale (Ollama) a proposé la catégorie.</summary>
    IA,
    /// <summary>Choisie ou corrigée à la main dans le classeur : jamais modifiée ensuite.</summary>
    Manuel,
}

/// <summary>
/// Une ligne de relevé. Montant négatif = dépense (débit), positif = rentrée (crédit).
/// </summary>
public sealed class Operation
{
    public required DateOnly Date { get; init; }
    public required string Libelle { get; init; }
    public required decimal Montant { get; init; }
    public required string Compte { get; init; }

    /// <summary>
    /// Rang de l'opération parmi les opérations identiques (même compte, date, montant, libellé)
    /// d'un même relevé : deux cafés au même prix le même jour restent deux opérations.
    /// </summary>
    public int Occurrence { get; init; } = 1;

    public string? Categorie { get; set; }
    public SourceCategorie Source { get; set; } = SourceCategorie.Aucune;

    /// <summary>Dépense liée à un déplacement professionnel.</summary>
    public bool Pro { get; set; }

    /// <summary>Remarque libre (reprise du classeur).</summary>
    public string? Note { get; set; }

    /// <summary>La catégorie proposée par le programme (règle, mémoire ou IA), avant toute correction.</summary>
    public string? CategorieAuto { get; set; }

    public string Mois => $"{Date.Year:D4}-{Date.Month:D2}";

    /// <summary>
    /// Identifiant stable : le même d'un export à l'autre, ce qui permet de dédoublonner des
    /// relevés qui se chevauchent et de retrouver les corrections faites dans le classeur.
    /// </summary>
    public string Id
    {
        get => _id ??= Calculer();
        init => _id = string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private string? _id;

    private string Calculer()
    {
        var cle = $"{Compte}|{Date:yyyy-MM-dd}|{Montant.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}|{Texte.Normaliser(Libelle)}|{Occurrence}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(cle));
        return Convert.ToHexString(hash, 0, 6);
    }

    public override string ToString() => $"{Date:dd/MM/yyyy} {Compte} {Montant,10:0.00} {Libelle}";
}
