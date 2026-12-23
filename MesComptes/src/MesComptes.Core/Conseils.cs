using System.Globalization;
using MesComptes.Core.Modele;

namespace MesComptes.Core;

/// <param name="ParAn">Ce que ça pèse ou pourrait faire gagner sur un an (0 si on ne sait pas).</param>
public sealed record Conseil(string Titre, string Detail, decimal ParAn);

/// <summary>Les moyennes mensuelles, sur les six derniers mois connus.</summary>
public sealed record Bilan(int Mois, decimal Revenus, decimal Depenses, decimal Fixes, decimal Plaisirs, decimal Reste);

/// <summary>Des conseils de budget calculés à partir des relevés, sans IA.</summary>
public static class Conseils
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private static string Euros(decimal m) => Math.Round(m).ToString("N0", Fr) + " €";

    /// <summary>Le dernier mois, tant que son relevé s'arrête avant le 25 : sa paie n'est pas encore là.</summary>
    internal static (int Annee, int Mois)? MoisEnCours(IReadOnlyList<Operation> operations) =>
        operations.Count > 0 && operations.Max(o => o.Date) is { Day: < 25 } fin ? (fin.Year, fin.Month) : null;

    /// <summary>La variation du compte, sans compter comme une perte l'argent mis de côté.</summary>
    internal static decimal HorsEpargne(IEnumerable<Operation> operations) =>
        operations.Where(o => !Categorie.Contient("Épargne", o.Categorie)).Sum(o => o.Montant);

    public static (Bilan Bilan, List<Conseil> Liste) Calculer(IReadOnlyList<Operation> operations, IReadOnlyList<Categorie> categories, decimal objectif)
    {
        var parNom = categories.ToDictionary(c => c.Nom, StringComparer.OrdinalIgnoreCase);
        Categorie? Cat(Operation o) => parNom.GetValueOrDefault(o.Categorie ?? "");
        TypeCategorie Genre(Operation o) => Cat(o)?.Type ?? (o.Montant < 0 ? TypeCategorie.Depense : TypeCategorie.Revenu);

        var connus = operations.Select(o => (o.Date.Year, o.Date.Month)).Distinct().OrderDescending().ToList();
        if (connus.Count > 1 && MoisEnCours(operations) == connus[0]) connus.RemoveAt(0); // un mois incomplet fausserait les moyennes
        var mois = connus.Take(6).ToHashSet();
        var recentes = operations.Where(o => mois.Contains((o.Date.Year, o.Date.Month))).ToList();
        var n = Math.Max(1, mois.Count);
        var depenses = recentes.Where(o => Genre(o) == TypeCategorie.Depense).ToList();
        decimal ParMois(IEnumerable<Operation> l) => Math.Round(-l.Sum(o => o.Montant) / n, 2);
        List<Operation> De(string categorie) => depenses.Where(o => Categorie.Contient(categorie, o.Categorie)).ToList();

        var revenus = Math.Round(recentes.Where(o => Genre(o) == TypeCategorie.Revenu).Sum(o => o.Montant) / n, 2);
        // Le « reste » suit le compte lui-même, virements internes compris.
        var bilan = new Bilan(mois.Count, revenus, ParMois(depenses), ParMois(depenses.Where(o => Cat(o)?.Nature == Nature.Fixe)),
            ParMois(depenses.Where(o => Cat(o)?.Nature == Nature.Plaisir)), Math.Round(recentes.Sum(o => o.Montant) / n, 2));

        var liste = new List<Conseil>();
        if (operations.Count == 0) return (bilan, liste);

        var garde = Math.Round(HorsEpargne(recentes) / n, 2);
        if (objectif > 0 && garde < objectif)
        {
            var manque = objectif - garde;
            var pistes = depenses.Where(o => Cat(o)?.Nature is Nature.Plaisir or Nature.Courante)
                .GroupBy(o => Categorie.Principale(o.Categorie)).Select(g => (g.Key, ParMois: ParMois(g))).OrderByDescending(g => g.ParMois).Take(3)
                .Select(g => $"{g.Key} ({Euros(g.ParMois)} par mois)");
            liste.Add(new($"Il manque {Euros(manque)} par mois pour ton objectif", $"Les postes où tu peux agir : {string.Join(", ", pistes)}.", manque * 12));
        }
        else if (garde < 0)
            liste.Add(new("Le compte baisse en moyenne", $"Environ {Euros(-garde)} de plus sortent qu'il n'en entre chaque mois.", -garde * 12));

        var frais = De("Frais bancaires");
        if (frais.Count > 0) liste.Add(new("Frais bancaires", $"{Euros(ParMois(frais))} par mois. Demande à ta banque ce qui peut être supprimé ou négocié.", ParMois(frais) * 12));

        var abonnements = De("Abonnements");
        if (abonnements.Count > 0)
            liste.Add(new("Abonnements", $"{string.Join(", ", abonnements.Select(o => o.Lu.Enseigne).Distinct())}. Gardes-tu tout ?", ParMois(abonnements) * 12));

        var telephone = De("Téléphone & internet");
        var lignes = telephone.GroupBy(o => (o.Date.Year, o.Date.Month)).Select(g => g.Count()).DefaultIfEmpty().Max();
        if (lignes >= 2) liste.Add(new($"{lignes} prélèvements de téléphone ou internet", $"{Euros(ParMois(telephone))} par mois. Une offre groupée coûte souvent moins cher.", 0));

        var assurances = De("Assurances");
        var contrats = assurances.GroupBy(o => (o.Date.Year, o.Date.Month)).Select(g => g.Count()).DefaultIfEmpty().Max();
        if (contrats >= 3) liste.Add(new($"{contrats} prélèvements d'assurance", $"{Euros(ParMois(assurances))} par mois. Vérifie les doublons de garanties, puis compare les tarifs une fois par an.", 0));

        var courses = De("Courses");
        if (courses.Count / n >= 10)
            liste.Add(new($"{courses.Count / n} passages en courses par mois", "Avec une liste et moins de passages, on achète moins. Avec 10 % de moins :", ParMois(courses) * 12 * 0.10m));

        if (bilan.Plaisirs > 0) liste.Add(new("Plaisirs", $"{Euros(bilan.Plaisirs)} par mois. En réduisant d'un cinquième :", bilan.Plaisirs * 12 * 0.20m));

        if (bilan.Fixes > 0)
            liste.Add(new("Épargne de précaution", $"Vise au moins un mois de charges fixes de côté, soit {Euros(bilan.Fixes)}. Trois mois, c'est confortable.", 0));

        return (bilan, liste);
    }
}
