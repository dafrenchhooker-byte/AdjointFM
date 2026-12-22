using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MesComptes.Core.Modele;

namespace MesComptes.Core.Import;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Moyen { Autre, Carte, Prelevement, Virement, Retrait, Depot, Pret, Cheque }

/// <param name="Detail">Le libellé sans son type (« Paiement par carte »…), tel que la banque l'écrit.</param>
/// <param name="Enseigne">Le nom à afficher : commerçant, organisme ou personne.</param>
/// <param name="NomBanque">Vrai si la banque a fourni elle-même un nom propre.</param>
/// <param name="Motif">Précision éventuelle (« Prêt automobile », « Périscolaire »…).</param>
/// <param name="Cle">Identifie le commerçant, sans date ni numéro.</param>
public sealed record LibelleLu(Moyen Moyen, string Detail, string Enseigne, bool NomBanque, string Motif, string Cle)
{
    public static readonly LibelleLu Vide = new(Moyen.Autre, "", "", false, "", "");
}

/// <summary>
/// Comprend un libellé du Crédit Agricole. Exemple :
/// <code>
/// Paiement par carte
/// X1234 INTERMARCHE LYON 28/11 - Intermarché
/// </code>
/// donne : carte, « Intermarché », clé « INTERMARCHE LYON ».
/// </summary>
public static partial class LecteurLibelle
{
    private static readonly (string Debut, Moyen Moyen)[] Types =
    [
        ("PAIEMENT PAR CARTE", Moyen.Carte), ("PAIEMENT CARTE", Moyen.Carte), ("PAIEMENT CB", Moyen.Carte), ("ACHAT CB", Moyen.Carte),
        ("AVOIR CARTE", Moyen.Carte), ("REMBOURSEMENT PAR CARTE", Moyen.Carte), ("REMBOURSEMENT CARTE", Moyen.Carte),
        ("REMBOURSEMENT DE PRET", Moyen.Pret),
        ("PRELEVEMENT SEPA", Moyen.Prelevement), ("PRELEVEMENT", Moyen.Prelevement), ("PRLV SEPA", Moyen.Prelevement), ("PRLV", Moyen.Prelevement), ("REGLEMENT", Moyen.Prelevement),
        ("VIREMENT EN VOTRE FAVEUR", Moyen.Virement), ("VIREMENT EMIS", Moyen.Virement), ("VIREMENT RECU", Moyen.Virement), ("VIREMENT SEPA", Moyen.Virement), ("VIREMENT", Moyen.Virement), ("VIR SEPA", Moyen.Virement), ("VIR", Moyen.Virement),
        ("RETRAIT AU DISTRIBUTEUR", Moyen.Retrait), ("RETRAIT", Moyen.Retrait),
        ("VERSEMENT D'ESPECES", Moyen.Depot), ("VERSEMENT", Moyen.Depot),
        ("REMISE DE CHEQUE", Moyen.Cheque), ("CHEQUE EMIS", Moyen.Cheque), ("CHEQUE", Moyen.Cheque),
    ];

    public static LibelleLu Lire(string libelle)
    {
        var lignes = libelle.Split('\n').Select(Texte.Aplatir).Where(l => l.Length > 0).ToList();
        if (lignes.Count == 0) return LibelleLu.Vide;

        var moyen = Moyen.Autre;
        var premiere = Texte.Normaliser(lignes[0]);
        foreach (var (debut, m) in Types)
        {
            if (premiere != debut && !premiere.StartsWith(debut + " ")) continue;
            moyen = m;
            lignes[0] = lignes[0][debut.Length..].Trim();
            if (lignes[0].Length == 0) lignes.RemoveAt(0);
            break;
        }
        var detail = lignes.Count > 0 ? lignes[0] : "";
        var suite = lignes.Count > 1 ? lignes[1] : "";

        return moyen switch
        {
            Moyen.Carte => Carte(detail),
            Moyen.Virement => Virement(detail, suite),
            Moyen.Retrait => new(moyen, detail, "Retrait d'espèces", false, Titre(SansNumeros(detail)), "RETRAIT"),
            Moyen.Depot => new(moyen, detail, "Dépôt d'espèces", false, Titre(SansNumeros(detail)), "DEPOT"),
            Moyen.Cheque => new(moyen, detail, "Chèque", false, detail, ""),
            Moyen.Pret => Pret(detail),
            _ => Prelevement(moyen, detail),
        };
    }

    private static LibelleLu Carte(string detail)
    {
        var m = FormatCarte().Match(detail);
        var brut = Intermediaire().Replace(m.Groups["brut"].Value, "").Trim();
        var propre = m.Groups["propre"].Value.Trim();
        var court = SansNumeros(brut);
        if (court.Length == 0) court = brut;
        return new(Moyen.Carte, detail, propre.Length > 0 ? propre : Titre(court), propre.Length > 0, "", Texte.Normaliser(court));
    }

    /// <summary>« CREANCIER - Nom propre - MOTIF … »</summary>
    private static LibelleLu Prelevement(Moyen moyen, string detail)
    {
        var parties = detail.Split(" - ", 3, StringSplitOptions.TrimEntries);
        var nomBanque = parties.Length >= 2 && parties[1].Any(char.IsLetter);
        var nom = nomBanque ? parties[1] : Titre(SansNumeros(parties[0]));
        if (nom.Length == 0) nom = detail;

        var motif = SansNumeros(FinDeMotif().Replace(parties.Length > 2 ? parties[2] : "", ""));
        motif = DebutDeMotif().Replace(motif, "").Trim(' ', '-', '/');
        if (Texte.Normaliser(nom).Contains(Texte.Normaliser(motif))) motif = "";
        return new(moyen, detail, nom, nomBanque, Phrase(motif), Texte.Normaliser($"{nom} {motif}"));
    }

    private static LibelleLu Pret(string detail)
    {
        var i = detail.IndexOf(" - ", StringComparison.Ordinal);
        var motif = i >= 0 ? detail[(i + 3)..] : SansNumeros(detail);
        return new(Moyen.Pret, detail, "Remboursement de prêt", false, Phrase(motif), Texte.Normaliser($"PRET {motif}"));
    }

    /// <summary>
    /// « WEB SOCIETE X Facture 12 » suivi de la ligne « Facture 12 » : le motif, répété (et parfois
    /// coupé) dans le nom, est retiré pour ne garder que la personne ou l'organisme.
    /// </summary>
    private static LibelleLu Virement(string detail, string suite)
    {
        var parties = detail.Split(" - ", 2, StringSplitOptions.TrimEntries);
        var nom = DebutVirement().Replace(parties[0], "");
        if (suite.Length > 0)
        {
            if (nom.StartsWith(suite, StringComparison.OrdinalIgnoreCase)) nom = nom[suite.Length..];
            else
                for (var n = Math.Min(suite.Length, nom.Length); n >= 3; n--)
                    if (nom.EndsWith(" " + suite[..n].TrimEnd(), StringComparison.OrdinalIgnoreCase)) { nom = nom[..^suite[..n].TrimEnd().Length]; break; }
        }
        nom = SansNumeros(nom);
        if (nom.Length == 0) nom = parties[0];

        var motif = SansNumeros(suite);
        if (motif.Length == 0 && parties.Length > 1) motif = SansNumeros(parties[1]);
        if (Texte.Normaliser(motif).Contains(Texte.Normaliser(nom))) motif = "";
        return new(Moyen.Virement, detail, Titre(nom), false, Phrase(motif), Texte.Normaliser(nom));
    }

    /// <summary>
    /// La banque ne fournit pas toujours le nom propre d'un commerçant : s'il est connu ailleurs pour
    /// le même libellé, on le reprend, pour que ses passages soient regroupés.
    /// </summary>
    public static void Harmoniser(IReadOnlyList<Operation> operations)
    {
        var noms = operations.Where(o => o.Lu is { Moyen: Moyen.Carte, NomBanque: true })
            .GroupBy(o => o.Lu.Cle)
            .ToDictionary(g => g.Key, g => g.GroupBy(o => o.Lu.Enseigne).OrderByDescending(n => n.Count()).First().Key);
        foreach (var op in operations)
            if (op.Lu is { Moyen: Moyen.Carte, NomBanque: false } && noms.TryGetValue(op.Lu.Cle, out var nom))
                op.Lu = op.Lu with { Enseigne = nom };
    }

    /// <summary>Retire les mots qui contiennent un chiffre : numéros, dates, références.</summary>
    private static string SansNumeros(string texte) =>
        string.Join(' ', texte.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(m => !m.Any(char.IsDigit))).Trim(' ', '-', '/');

    private static readonly HashSet<string> Sigles = ["CAF", "SAS", "SARL", "EURL", "DGFIP", "CPAM", "EDF", "SNCF", "SFR", "KFC", "BP", "APGIS", "MGEN", "URSSAF"];

    /// <summary>« MARTIN PAUL » devient « Martin Paul » ; un texte déjà en minuscules est laissé tel quel.</summary>
    private static string Titre(string texte) =>
        texte.Any(char.IsLower) ? texte
            : string.Join(' ', texte.Split(' ').Select(m => Sigles.Contains(m) ? m : CultureInfo.GetCultureInfo("fr-FR").TextInfo.ToTitleCase(m.ToLowerInvariant())));

    private static string Phrase(string texte) =>
        texte.Length == 0 || texte.Any(char.IsLower) ? texte : texte[0] + texte[1..].ToLowerInvariant();

    [GeneratedRegex(@"^(?:X\d{4}\s+)?(?<brut>.*?)(?:\s+\d{2}/\d{2})?(?:\s+-\s+(?<propre>.+))?$")]
    private static partial Regex FormatCarte();

    [GeneratedRegex(@"^(?:SumUp|UEP|SP|PAYPAL|ZETTLE|SQ|LS)\s*\*\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Intermediaire();

    [GeneratedRegex(@"\s*-?\s*\b(?:ECHEANCE|N DE FACTURE|RUM:|COTISATION DU CONTRAT)\b.*$|\s*/\s*REGLEMENT\b.*$", RegexOptions.IgnoreCase)]
    private static partial Regex FinDeMotif();

    [GeneratedRegex(@"^PRELEVEMENT\s+|\s+N$", RegexOptions.IgnoreCase)]
    private static partial Regex DebutDeMotif();

    [GeneratedRegex(@"^(?:WEB|INST|DE)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex DebutVirement();
}
