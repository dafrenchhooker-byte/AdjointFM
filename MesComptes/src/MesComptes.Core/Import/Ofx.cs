using System.Text.RegularExpressions;
using MesComptes.Core.Modele;

namespace MesComptes.Core.Import;

/// <summary>
/// Lecture d'un relevé OFX (format « Money » proposé par la plupart des banques).
/// Gère l'OFX 1.x (SGML, balises non fermées) comme l'OFX 2 (XML).
/// </summary>
internal static partial class Ofx
{
    public static ReleveLu Lire(string chemin, string texte, string compteRepli, string? compteImpose)
    {
        var avertissements = new List<string>();
        var compte = compteImpose
            ?? (Balise(texte, "ACCTID") is { Length: > 0 } numero ? $"Compte {LecteurReleve.MasquerNumeros(numero)}" : compteRepli);

        var operations = new List<Operation>();
        var occurrences = new Dictionary<string, int>();
        foreach (Match bloc in Transaction().Matches(texte))
        {
            var t = bloc.Groups[1].Value;
            var texteDate = Balise(t, "DTPOSTED");
            if (texteDate.Length < 8 || !LecteurReleve.LireDate(texteDate[..8], out var date))
            {
                avertissements.Add($"opération ignorée : date illisible « {texteDate} »");
                continue;
            }
            if (!LecteurReleve.LireMontant(Balise(t, "TRNAMT"), out var montant))
            {
                avertissements.Add("opération ignorée : montant illisible");
                continue;
            }
            var nom = Balise(t, "NAME");
            var memo = Balise(t, "MEMO");
            var libelle = Texte.Aplatir(memo.Length > 0 && !memo.Equals(nom, StringComparison.OrdinalIgnoreCase) ? $"{nom} {memo}" : nom);
            var cle = $"{date:yyyyMMdd}|{montant}|{Texte.Normaliser(libelle)}";
            occurrences[cle] = occurrences.GetValueOrDefault(cle) + 1;
            operations.Add(new Operation { Date = date, Libelle = libelle, Montant = montant, Compte = compte, Occurrence = occurrences[cle] });
        }
        return new ReleveLu(chemin, compte, operations, avertissements);
    }

    private static string Balise(string texte, string nom)
    {
        var m = Regex.Match(texte, $@"<{nom}>([^<\r\n]*)", RegexOptions.IgnoreCase);
        return m.Success ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim() : "";
    }

    [GeneratedRegex(@"<STMTTRN>(.*?)(?=</STMTTRN>|<STMTTRN>|</BANKTRANLIST>)", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Transaction();
}
