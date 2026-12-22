using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using MesComptes.Core.Modele;

namespace MesComptes.Core.Import;

/// <summary>Résultat de la lecture d'un fichier de relevé.</summary>
public sealed record ReleveLu(string Compte, IReadOnlyList<Operation> Operations, IReadOnlyList<string> Avertissements)
{
    /// <summary>Noms et prénoms des titulaires, pour reconnaître les virements entre leurs comptes.</summary>
    public IReadOnlyList<string> Titulaires { get; init; } = [];
    public decimal? Solde { get; init; }
    public DateOnly? DateSolde { get; init; }
}

/// <summary>
/// Lit un export de relevé : CSV ou Excel (.xlsx) téléchargé depuis le site du Crédit Agricole, ou OFX.
/// Format CA : titulaires, compte et solde en tête, puis un tableau
/// « Date d'opération ; Libellé ; Débit euros ; Crédit euros » aux libellés sur plusieurs lignes.
/// Un tableau avec une seule colonne « Montant » signée est aussi accepté.
/// </summary>
public static partial class LecteurReleve
{
    public static ReleveLu Lire(string nomFichier, byte[] contenu)
    {
        var repli = Path.GetFileNameWithoutExtension(nomFichier);
        return Path.GetExtension(nomFichier).ToLowerInvariant() switch
        {
            ".xlsx" => LireGrille(LireGrilleExcel(contenu), repli),
            ".ofx" => Ofx.Lire(Csv.Decoder(contenu), repli),
            ".xls" => throw new FormatException("l'ancien format .xls n'est pas lu. Choisis CSV sur le site de la banque."),
            _ => LireGrille(Csv.Lire(Csv.Decoder(contenu)), repli),
        };
    }

    private static List<string[]> LireGrilleExcel(byte[] contenu)
    {
        using var classeur = new XLWorkbook(new MemoryStream(contenu));
        var plage = classeur.Worksheets.First().RangeUsed();
        if (plage is null) return [];
        return plage.Rows().Select(ligne => ligne.Cells().Select(c => c.Value.Type switch
        {
            XLDataType.DateTime => c.Value.GetDateTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            XLDataType.Number => c.Value.GetNumber().ToString(CultureInfo.InvariantCulture),
            _ => c.Value.ToString(CultureInfo.InvariantCulture),
        }).ToArray()).ToList();
    }

    /// <summary>Numérote les opérations identiques d'un relevé et leur donne leur identifiant.</summary>
    internal sealed class Fabrique(string compte)
    {
        private readonly Dictionary<string, int> _occurrences = [];
        public List<Operation> Operations { get; } = [];

        public void Ajouter(DateOnly date, decimal montant, string libelle)
        {
            var cle = Operation.CleDoublon(compte, date, montant, libelle);
            var rang = _occurrences[cle] = _occurrences.GetValueOrDefault(cle) + 1;
            Operations.Add(new Operation { Id = Operation.CalculerId(cle, rang), Date = date, Montant = montant, Compte = compte, Libelle = libelle });
        }
    }

    internal static ReleveLu LireGrille(List<string[]> grille, string compteRepli)
    {
        var avertissements = new List<string>();
        var entete = grille.FindIndex(EstEntete);
        if (entete < 0)
            throw new FormatException("aucune ligne d'en-tête « Date / Libellé » trouvée. Est-ce bien un relevé d'opérations ?");

        var colonnes = grille[entete].Select(Texte.Normaliser).ToArray();
        var colDate = TrouverColonneDate(colonnes);
        var colLibelle = Array.FindIndex(colonnes, c => c.Contains("LIBELL"));
        var colDebit = Array.FindIndex(colonnes, c => c.Contains("DEBIT"));
        var colCredit = Array.FindIndex(colonnes, c => c.Contains("CREDIT"));
        var colMontant = Array.FindIndex(colonnes, c => c.Contains("MONTANT"));
        if (colDebit < 0 && colCredit < 0 && colMontant < 0)
            throw new FormatException("ni colonnes Débit/Crédit ni colonne Montant.");

        var compte = TrouverCompte(grille.Take(entete)) ?? compteRepli;

        var fabrique = new Fabrique(compte);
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

            var lignesLibelle = Cellule(ligne, colLibelle).Split('\n').Select(Texte.Aplatir).Where(l => l.Length > 0);
            fabrique.Ajouter(date, montant, string.Join('\n', lignesLibelle));
        }

        var enTete = string.Join('\n', grille.Take(entete).Select(l => Texte.Aplatir(string.Join(' ', l))));
        var solde = LigneSolde().Match(enTete);
        var soldeLu = solde.Success && LireMontant(solde.Groups[2].Value, out var montantSolde) ? montantSolde : (decimal?)null;
        return new ReleveLu(compte, fabrique.Operations, avertissements)
        {
            Titulaires = TrouverTitulaires(enTete),
            Solde = soldeLu,
            DateSolde = soldeLu is not null && LireDate(solde.Groups[1].Value, out var dateSolde) ? dateSolde : null,
        };
    }

    /// <summary>« M.OU MME PAUL MARTIN DURAND ANNE » donne PAUL, MARTIN, DURAND, ANNE.</summary>
    private static List<string> TrouverTitulaires(string enTete)
    {
        foreach (var ligne in enTete.Split('\n'))
        {
            var m = LigneTitulaires().Match(Texte.Normaliser(ligne));
            if (!m.Success) continue;
            return Texte.Normaliser(ligne).Split(new[] { ' ', '.' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(mot => mot.Length >= 3 && mot is not ("MME" or "MLE" or "MLLE" or "MONSIEUR" or "MADAME"))
                .Distinct().ToList();
        }
        return [];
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
                    return MasquerNumeros(NumeroDeCarte().Replace(Texte.Aplatir(cellule), " "));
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

    [GeneratedRegex(@"\s+(?:carte\s+)?n°\s*", RegexOptions.IgnoreCase)]
    private static partial Regex NumeroDeCarte();

    [GeneratedRegex(@"^Solde au (\d{2}/\d{2}/\d{4})\s+(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex LigneSolde();

    [GeneratedRegex(@"^(?:M\.|MR\b|MME\b|MLE\b|MLLE\b|MONSIEUR\b|MADAME\b)")]
    private static partial Regex LigneTitulaires();

    [GeneratedRegex(@"\d{6,}")]
    private static partial Regex LongNumero();
}
