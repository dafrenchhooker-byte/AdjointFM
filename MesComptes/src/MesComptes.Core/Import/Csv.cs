using System.Text;

namespace MesComptes.Core.Import;

/// <summary>
/// Lecture CSV tolérante : séparateur deviné (; , ou tabulation), champs entre guillemets
/// pouvant contenir des retours à la ligne (les libellés du Crédit Agricole en ont).
/// </summary>
public static class Csv
{
    static Csv() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>
    /// Décode les octets d'un fichier : UTF-8 s'il est valide, sinon Windows-1252
    /// (l'encodage habituel des exports bancaires ouverts sous Windows).
    /// </summary>
    public static string Decoder(byte[] octets)
    {
        if (octets.Length >= 3 && octets[0] == 0xEF && octets[1] == 0xBB && octets[2] == 0xBF)
            return Encoding.UTF8.GetString(octets, 3, octets.Length - 3);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(octets);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1252).GetString(octets);
        }
    }

    public static List<string[]> Lire(string texte)
    {
        var separateur = DevinerSeparateur(texte);
        var lignes = new List<string[]>();
        var champs = new List<string>();
        var champ = new StringBuilder();
        var entreGuillemets = false;

        for (var i = 0; i < texte.Length; i++)
        {
            var c = texte[i];
            if (entreGuillemets)
            {
                if (c == '"')
                {
                    if (i + 1 < texte.Length && texte[i + 1] == '"') { champ.Append('"'); i++; }
                    else entreGuillemets = false;
                }
                else champ.Append(c);
                continue;
            }

            if (c == '"') entreGuillemets = true;
            else if (c == separateur) { champs.Add(champ.ToString()); champ.Clear(); }
            else if (c == '\r') { /* ignoré : la fin de ligne est le \n */ }
            else if (c == '\n')
            {
                champs.Add(champ.ToString()); champ.Clear();
                lignes.Add(champs.ToArray()); champs.Clear();
            }
            else champ.Append(c);
        }

        if (champ.Length > 0 || champs.Count > 0)
        {
            champs.Add(champ.ToString());
            lignes.Add(champs.ToArray());
        }
        return lignes;
    }

    /// <summary>Le séparateur le plus fréquent hors guillemets sur les premières lignes.</summary>
    public static char DevinerSeparateur(string texte)
    {
        int pointVirgule = 0, virgule = 0, tab = 0, lignes = 0;
        var entreGuillemets = false;
        foreach (var c in texte)
        {
            if (c == '"') entreGuillemets = !entreGuillemets;
            if (entreGuillemets) continue;
            switch (c)
            {
                case ';': pointVirgule++; break;
                case ',': virgule++; break;
                case '\t': tab++; break;
                case '\n': if (++lignes >= 40) goto fin; break;
            }
        }
    fin:
        // Le point-virgule l'emporte à égalité : les montants français contiennent des virgules.
        if (pointVirgule >= virgule && pointVirgule >= tab && pointVirgule > 0) return ';';
        return tab > virgule ? '\t' : ',';
    }
}
