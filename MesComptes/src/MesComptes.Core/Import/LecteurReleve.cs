using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using MesComptes.Core.Modele;

namespace MesComptes.Core.Import;

/// <summary>Résultat de la lecture d'un fichier de relevé.</summary>
public sealed record ReleveLu(string Fichier, string Compte, IReadOnlyList<Operation> Operations, IReadOnlyList<string> Avertissements);

/// <summary>
/// Lit un export de relevé : CSV ou Excel (.xlsx) téléchargé depuis le site du Crédit Agricole,
/// ou OFX. Le format CA est reconnu de façon souple : quelques lignes d'en-tête (nom du compte,
/// période), puis un tableau « Date ; Libellé ; Débit euros ; Crédit euros ». Un tableau avec une
/// seule colonne « Montant » signé est aussi accepté.
/// </summary>
public static partial class LecteurReleve
{
    public static readonly string[] ExtensionsLues = [".csv", ".txt", ".xlsx", ".ofx"];

    /// <param name="compteImpose">Nom de compte à utiliser plutôt que celui trouvé dans le fichier.</param>
    public static ReleveLu Lire(string chemin, string? compteImpose = null)
    {
        var extension = Path.GetExtension(chemin).ToLowerInvariant();
        var repli = compteImpose ?? Path.GetFileNameWithoutExtension(chemin);
        return extension switch
        {
            ".xlsx" => LireGrille(chemin, LireGrilleExcel(chemin), repli, compteImpose),
            ".ofx" => Ofx.Lire(chemin, Csv.Decoder(File.ReadAllBytes(chemin)), repli, compteImpose),
            ".xls" => throw new FormatException(
                $"{Path.GetFileName(chemin)} : l'ancien format .xls n'est pas lu. Ouvre-le dans Excel et enregistre-le en .xlsx, ou télécharge le relevé en CSV."),
            _ => LireGrille(chemin, Csv.Lire(Csv.Decoder(File.ReadAllBytes(chemin))), repli, compteImpose),
        };
    }

    public static ReleveLu LireTexte(string nomFichier, string texte, string? compteImpose = null) =>
        LireGrille(nomFichier, Csv.Lire(texte), compteImpose ?? Path.GetFileNameWithoutExtension(nomFichier), compteImpose);

    private static List<string[]> LireGrilleExcel(string chemin)
    {
        using var classeur = new XLWorkbook(chemin);
        var feuille = classeur.Worksheets.First();
        var grille = new List<string[]>();
        var plage = feuille.RangeUsed();
        if (plage is null) return grille;
        foreach (var ligne in plage.Rows())
        {
            grille.Add(ligne.Cells().Select(c => c.Value.Type switch
            {
                XLDataType.DateTime => c.Value.GetDateTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                XLDataType.Number => c.Value.GetNumber().ToString(CultureInfo.InvariantCulture),
                _ => c.Value.ToString(CultureInfo.InvariantCulture),
            }).ToArray());
        }
        return grille;
    }

    internal static ReleveLu LireGrille(string chemin, List<string[]> grille, string compteRepli, string? compteImpose)
    {
        var avertissements = new List<string>();
        var entete = grille.FindIndex(EstEntete);
        if (entete < 0)
            throw new FormatException($"{Path.GetFileName(chemin)} : aucune ligne d'en-tête « Date / Libellé » trouvée. Est-ce bien un relevé d'opérations ?");

        var colonnes = grille[entete].Select(Texte.Normaliser).ToArray();
        var colDate = TrouverColonneDate(colonnes);
        var colLibelle = Array.FindIndex(colonnes, c => c.Contains("LIBELL"));
        var colDebit = Array.FindIndex(colonnes, c => c.Contains("DEBIT"));
        var colCredit = Array.FindIndex(colonnes, c => c.Contains("CREDIT"));
        var colMontant = Array.FindIndex(colonnes, c => c.Contains("MONTANT"));
        if (colDebit < 0 && colCredit < 0 && colMontant < 0)
            throw new FormatException($"{Path.GetFileName(chemin)} : ni colonnes Débit/Crédit ni colonne Montant.");

        var compte = compteImpose ?? TrouverCompte(grille.Take(entete)) ?? compteRepli;

        var operations = new List<Operation>();
        var occurrences = new Dictionary<string, int>();
        for (var i = entete + 1; i < grille.Count; i++)
        {
            var ligne = grille[i];
            var texteDate = Cellule(ligne, colDate);
            if (string.IsNullOrWhiteSpace(texteDate)) continue;
            if (!LireDate(texteDate, out var date))
            {
                // Lignes de pied (« Solde au… ») : on les signale seulement si elles ressemblent à une opération.
                if (!string.IsNullOrWhiteSpace(Cellule(ligne, colLibelle)) && (Cellule(ligne, colDebit) + Cellule(ligne, colCredit) + Cellule(ligne, colMontant)).Any(char.IsDigit))
                    avertissements.Add($"ligne {i + 1} ignorée : date illisible « {texteDate} »");
                continue;
            }

            decimal montant;
            if (colMontant >= 0 && colDebit < 0 && colCredit < 0)
            {
                if (!LireMontant(Cellule(ligne, colMontant), out montant)) { avertissements.Add($"ligne {i + 1} ignorée : montant illisible"); continue; }
            }
            else
            {
                var aDebit = LireMontant(Cellule(ligne, colDebit), out var debit);
                var aCredit = LireMontant(Cellule(ligne, colCredit), out var credit);
                if (!aDebit && !aCredit) { avertissements.Add($"ligne {i + 1} ignorée : ni débit ni crédit"); continue; }
                montant = (aCredit ? Math.Abs(credit) : 0m) - (aDebit ? Math.Abs(debit) : 0m);
            }

            var libelle = Texte.Aplatir(Cellule(ligne, colLibelle));
            var cle = $"{date:yyyyMMdd}|{montant}|{Texte.Normaliser(libelle)}";
            occurrences[cle] = occurrences.GetValueOrDefault(cle) + 1;
            operations.Add(new Operation { Date = date, Libelle = libelle, Montant = montant, Compte = compte, Occurrence = occurrences[cle] });
        }

        return new ReleveLu(chemin, compte, operations, avertissements);
    }

    private static bool EstEntete(string[] ligne)
    {
        var cellules = ligne.Select(Texte.Normaliser).ToArray();
        return cellules.Any(c => c.StartsWith("DATE")) && cellules.Any(c => c.Contains("LIBELL"));
    }

    /// <summary>« Date » ou « Date opération » de préférence à « Date valeur ».</summary>
    private static int TrouverColonneDate(string[] colonnes)
    {
        var i = Array.FindIndex(colonnes, c => c == "DATE" || c.StartsWith("DATE OP"));
        return i >= 0 ? i : Array.FindIndex(colonnes, c => c.StartsWith("DATE"));
    }

    /// <summary>Cherche le nom du compte dans les lignes au-dessus du tableau.</summary>
    private static string? TrouverCompte(IEnumerable<string[]> lignesAvant)
    {
        foreach (var ligne in lignesAvant)
        {
            foreach (var cellule in ligne)
            {
                var n = Texte.Normaliser(cellule);
                if (n.Contains("COMPTE") || n.Contains("LIVRET") || n.StartsWith("LDD") || n.StartsWith("PEL") || n.StartsWith("CEL"))
                {
                    if (n.StartsWith("TELECHARGEMENT") || n.StartsWith("SOLDE") || n.StartsWith("LISTE")) continue;
                    return MasquerNumeros(Texte.Aplatir(cellule));
                }
            }
        }
        return null;
    }

    /// <summary>Ne garde que les 4 derniers chiffres d'un numéro de compte ou de carte.</summary>
    public static string MasquerNumeros(string texte) =>
        LongNumero().Replace(texte, m => "…" + m.Value[^4..]);

    private static string Cellule(string[] ligne, int i) => i >= 0 && i < ligne.Length ? ligne[i].Trim() : "";

    private static readonly string[] FormatsDate = ["dd/MM/yyyy", "d/M/yyyy", "dd/MM/yy", "yyyy-MM-dd", "dd-MM-yyyy", "dd.MM.yyyy", "yyyyMMdd"];

    public static bool LireDate(string texte, out DateOnly date)
    {
        texte = texte.Trim();
        // Une date Excel lue comme texte « 01/12/2026 00:00:00 ».
        var espace = texte.IndexOf(' ');
        if (espace > 0) texte = texte[..espace];
        return DateOnly.TryParseExact(texte, FormatsDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    /// <summary>Lit « 1 234,56 », « -45.2 », « 12,00 € », « +3,10 ».</summary>
    public static bool LireMontant(string texte, out decimal montant)
    {
        montant = 0;
        var t = new string(texte.Where(c => char.IsDigit(c) || c is ',' or '.' or '-' or '+').ToArray());
        if (t.Length == 0 || !t.Any(char.IsDigit)) return false;
        var virgule = t.LastIndexOf(',');
        var point = t.LastIndexOf('.');
        if (virgule >= 0 && point >= 0)
        {
            // Le dernier des deux est la virgule décimale, l'autre sépare les milliers.
            t = virgule > point ? t.Replace(".", "").Replace(',', '.') : t.Replace(",", "");
        }
        else if (virgule >= 0) t = t.Replace(',', '.');
        return decimal.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out montant);
    }

    [GeneratedRegex(@"\d{6,}")]
    private static partial Regex LongNumero();
}
