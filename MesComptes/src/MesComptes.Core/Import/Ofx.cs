using System.Text.RegularExpressions;
using MesComptes.Core.Modele;

namespace MesComptes.Core.Import;

/// <summary>
/// Lecture d'un relevé OFX (format « Money » proposé par la plupart des banques).
/// Gère l'OFX 1.x (SGML, balises non fermées) comme l'OFX 2 (XML).
/// </summary>
internal static partial class Ofx
{
    public static ReleveLu Lire(string texte, string compteRepli)
    {
        var avertissements = new List<string>();
        var compte = Balise(texte, "ACCTID") is { Length: > 0 } numero ? $"Compte {LecteurReleve.MasquerNumeros(numero)}" : compteRepli;

        var fabrique = new LecteurReleve.Fabrique(compte);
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
            fabrique.Ajouter(date, montant, libelle);
        }
        return new ReleveLu(compte, fabrique.Operations, avertissements);
    }

    private static string Balise(string texte, string nom)
    {
        var m = Regex.Match(texte, $@"<{nom}>([^<\r\n]*)", RegexOptions.IgnoreCase);
        return m.Success ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim() : "";
    }

    [GeneratedRegex(@"<STMTTRN>(.*?)(?=</STMTTRN>|<STMTTRN>|</BANKTRANLIST>)", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Transaction();
}
