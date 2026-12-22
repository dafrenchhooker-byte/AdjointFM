using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MesComptes.Core.Modele;

public static partial class Texte
{
    /// <summary>Majuscules, sans accents, espaces simples : pour comparer des libellés.</summary>
    public static string Normaliser(string texte)
    {
        var decompose = texte.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decompose.Length);
        foreach (var c in decompose)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToUpperInvariant(c));
        }
        return Espaces().Replace(sb.ToString(), " ").Trim();
    }

    /// <summary>Remplace retours à la ligne et espaces multiples par un seul espace.</summary>
    public static string Aplatir(string texte) => Espaces().Replace(texte, " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Espaces();
}
