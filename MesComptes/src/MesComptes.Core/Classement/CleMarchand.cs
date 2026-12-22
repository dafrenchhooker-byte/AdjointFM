using System.Text.RegularExpressions;
using MesComptes.Core.Modele;

namespace MesComptes.Core.Classement;

/// <summary>
/// Réduit un libellé à ce qui désigne le commerçant ou l'émetteur, pour reconnaître
/// « PAIEMENT PAR CARTE X4521 BOULANGERIE DUPONT 03/12 » et
/// « PAIEMENT PAR CARTE X4521 BOULANGERIE DUPONT 17/12 » comme le même commerçant.
/// </summary>
public static partial class CleMarchand
{
    private static readonly string[] Prefixes =
    [
        "PAIEMENT PAR CARTE", "PAIEMENT CARTE", "PAIEMENT CB", "ACHAT CB", "CARTE", "CB",
        "PRELEVEMENT SEPA", "PRELEVEMENT", "PRLV SEPA", "PRLV",
        "VIREMENT EN VOTRE FAVEUR", "VIREMENT EMIS", "VIREMENT RECU", "VIREMENT SEPA", "VIREMENT", "VIR SEPA", "VIR",
        "RETRAIT AU DISTRIBUTEUR", "RETRAIT DAB", "RETRAIT",
        "AVOIR CARTE", "REMBOURSEMENT CARTE",
    ];

    public static string Calculer(string libelle)
    {
        var t = Texte.Normaliser(libelle);
        foreach (var prefixe in Prefixes)
        {
            if (t.StartsWith(prefixe + " ") || t == prefixe)
            {
                t = t[prefixe.Length..];
                break;
            }
        }
        // Les mots qui contiennent un chiffre : numéro de carte, date, référence de mandat…
        var mots = t.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(m => !m.Any(char.IsDigit))
            .Select(m => Ponctuation().Replace(m, ""))
            .Where(m => m.Length > 0)
            .Take(4);
        return string.Join(' ', mots);
    }

    [GeneratedRegex(@"^[^\w&]+|[^\w&]+$")]
    private static partial Regex Ponctuation();
}
