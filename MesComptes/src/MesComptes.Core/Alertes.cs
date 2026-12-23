using System.Globalization;
using System.Text.RegularExpressions;
using MesComptes.Core.Import;
using MesComptes.Core.Modele;

namespace MesComptes.Core;

/// <param name="Gravite">« critique », « attention » ou « info ».</param>
/// <param name="Cherche">Texte à chercher dans les opérations pour voir de quoi on parle.</param>
public sealed record Alerte(string Mois, string Type, string Gravite, string Titre, string Detail, decimal Montant, string Cherche = "", string Categorie = "");

/// <summary>
/// Repère les dépenses à surveiller et les mois excessifs. Ce sont des signaux à vérifier, chacun avec
/// sa règle : l'application ne juge pas à ta place ce qui était utile ou non.
/// </summary>
public static partial class Alertes
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private static string Euros(decimal m) => m.ToString("N2", Fr) + " €";
    private static string Mois(Operation o) => o.Date.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    public static List<Alerte> Calculer(IReadOnlyList<Operation> operations, IReadOnlyList<Categorie> categories, IReadOnlyDictionary<string, decimal> budgets)
    {
        var parNom = categories.ToDictionary(c => c.Nom, StringComparer.OrdinalIgnoreCase);
        Categorie? Cat(Operation o) => parNom.GetValueOrDefault(o.Categorie ?? "");
        bool EstDepense(Operation o) => (Cat(o)?.Type ?? (o.Montant < 0 ? TypeCategorie.Depense : TypeCategorie.Revenu)) == TypeCategorie.Depense;

        var depenses = operations.Where(o => o.Montant < 0 && EstDepense(o)).ToList();
        var alertes = new List<Alerte>();

        // ── Frais et pénalités qu'on aurait pu éviter ──
        foreach (var o in depenses.Where(o => Evitable().IsMatch(Texte.Normaliser(o.Libelle))))
            alertes.Add(new(Mois(o), "frais", "critique", $"Frais évitables : {o.Lu.Enseigne}",
                $"Le {o.DateAchat:dd/MM}. Agios, rejet ou amende : à éviter la prochaine fois, et souvent négociable avec la banque.", -o.Montant, o.Lu.Enseigne));

        // ── Deux paiements identiques le même jour ──
        foreach (var g in depenses.Where(o => o.Lu.Moyen == Moyen.Carte && o.Montant <= -10).GroupBy(o => (Date: o.DateAchat, o.Montant, o.Lu.Cle)).Where(g => g.Count() > 1))
            alertes.Add(new(Mois(g.First()), "double", "attention", $"Payé {g.Count()} fois : {g.First().Lu.Enseigne}",
                $"{g.Count()} paiements de {Euros(-g.Key.Montant)} le {g.Key.Date:dd/MM}. Vérifie que ce n'est pas un double débit.", -g.Key.Montant * (g.Count() - 1), g.First().Lu.Enseigne));

        // ── Prélèvements qui augmentent ──
        foreach (var g in depenses.Where(o => o.Lu.Moyen is Moyen.Prelevement or Moyen.Pret || Categorie.Contient("Abonnements", o.Categorie)).GroupBy(o => o.Lu.Cle).Where(g => g.Key.Length > 0))
        {
            var parMois = g.GroupBy(Mois).OrderBy(m => m.Key).Select(m => (Mois: m.Key, Total: -m.Sum(o => o.Montant), Nombre: m.Count(), Op: m.First())).ToList();
            for (var i = 1; i < parMois.Count; i++)
            {
                var (avant, apres) = (parMois[i - 1].Total, parMois[i].Total);
                // Deux échéances tombées le même mois ne sont pas une hausse.
                if (parMois[i].Nombre == parMois[i - 1].Nombre && apres - avant >= 2 && apres >= avant * 1.05m)
                    alertes.Add(new(parMois[i].Mois, "hausse", "attention", $"En hausse : {parMois[i].Op.Lu.Enseigne}",
                        $"{Euros(avant)} puis {Euros(apres)}. Regarde si le tarif a changé.", apres - avant, parMois[i].Op.Lu.Enseigne));
            }
        }

        // ── Dépense très au-dessus de l'habitude ──
        foreach (var g in depenses.Where(o => Cat(o)?.Nature is Nature.Courante or Nature.Plaisir && !Categorie.Contient("Courses", o.Categorie)).GroupBy(o => Categorie.Principale(o.Categorie)).Where(g => g.Count() >= 5))
        {
            var habituel = Mediane(g.Select(o => -o.Montant));
            foreach (var o in g.Where(o => -o.Montant >= 100 && -o.Montant > habituel * 3))
                alertes.Add(new(Mois(o), "inhabituelle", "info", $"Grosse dépense : {o.Lu.Enseigne}",
                    $"Le {o.DateAchat:dd/MM}, alors qu'un achat en « {g.Key} » est d'environ {Euros(habituel)}.", -o.Montant, o.Lu.Enseigne));
        }

        // ── Petites dépenses répétées ──
        foreach (var g in depenses.Where(o => o.Lu.Moyen == Moyen.Carte && Cat(o)?.Nature is Nature.Courante or Nature.Plaisir)
                     .GroupBy(o => (Mois: Mois(o), o.Lu.Enseigne)).Where(g => g.Count() >= 6))
            alertes.Add(new(g.Key.Mois, "repetition", "info", $"{g.Count()} passages : {g.Key.Enseigne}",
                $"{Euros(-g.Average(o => o.Montant))} en moyenne. Les petites sommes répétées pèsent vite.", -g.Sum(o => o.Montant), g.Key.Enseigne));

        // ── Budgets et mois excessifs ──
        var mois = operations.Select(Mois).Distinct().Order().ToList();
        decimal Total(string m, string? categorie = null) =>
            -operations.Where(o => Mois(o) == m && EstDepense(o) && (categorie is null || Categorie.Contient(categorie, o.Categorie))).Sum(o => o.Montant);

        var enCours = Conseils.MoisEnCours(operations) is { } c ? $"{c.Annee:0000}-{c.Mois:00}" : null;
        for (var i = 0; i < mois.Count; i++)
        {
            var m = mois[i];
            foreach (var (categorie, saisi) in budgets)
            {
                // Le budget d'une catégorie couvre au moins celui de ses sous-catégories.
                var budget = Math.Max(saisi, budgets.Where(b => b.Key != categorie && Categorie.Principale(b.Key) == categorie).Sum(b => b.Value));
                var depense = Total(m, categorie);
                if (depense > budget)
                    alertes.Add(new(m, "budget", "critique", $"Budget dépassé : {categorie}",
                        $"{Euros(depense)} pour un budget de {Euros(budget)}.", depense - budget, Categorie: categorie));
            }

            var variation = Conseils.HorsEpargne(operations.Where(o => Mois(o) == m));
            if (variation < 0 && m != enCours)
                alertes.Add(new(m, "deficit", "attention", "Le compte a baissé",
                    $"De {Euros(-variation)} entre le début et la fin du mois, épargne mise à part.", -variation));

            var precedents = mois.Take(i).TakeLast(6).ToList();
            if (precedents.Count < 2) continue;
            var normal = Mediane(precedents.Select(p => Total(p)));
            var total = Total(m);
            if (total <= normal * 1.15m || total - normal < 150) continue;
            var causes = categories.Where(c => c.Type == TypeCategorie.Depense && c.Parent is null)
                .Select(c => (c.Nom, Ecart: Total(m, c.Nom) - precedents.Average(p => Total(p, c.Nom))))
                .Where(c => c.Ecart > 20).OrderByDescending(c => c.Ecart).Take(3)
                .Select(c => $"{c.Nom} +{Euros(Math.Round(c.Ecart, 2))}");
            alertes.Add(new(m, "mois", "critique", "Mois excessif",
                $"{Euros(total)} dépensés contre environ {Euros(normal)} d'habitude. Surtout : {string.Join(", ", causes)}.", total - normal));
        }

        return alertes.OrderByDescending(a => a.Mois).ThenBy(a => a.Gravite == "critique" ? 0 : a.Gravite == "attention" ? 1 : 2).ThenByDescending(a => a.Montant).ToList();
    }

    private static decimal Mediane(IEnumerable<decimal> valeurs)
    {
        var v = valeurs.Order().ToList();
        return v.Count == 0 ? 0 : v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
    }

    [GeneratedRegex(@"\b(AGIOS|INTERETS DEBITEURS|COMMISSION D.INTERVENTION|FRAIS (DE )?(REJET|IRREGULARITE|INTERVENTION)|PENALITE|MAJORATION|AMENDE|ANTAI|FORFAIT POST)")]
    private static partial Regex Evitable();
}
