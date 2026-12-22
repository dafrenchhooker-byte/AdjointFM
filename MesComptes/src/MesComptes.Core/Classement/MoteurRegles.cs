using System.Text.RegularExpressions;
using MesComptes.Core.Import;
using MesComptes.Core.Modele;

namespace MesComptes.Core.Classement;

/// <summary>Applique les règles, dans l'ordre, au libellé et au nom du commerçant.</summary>
public sealed partial class MoteurRegles
{
    private readonly List<(Regle Regle, Regex? Motif)> _regles;

    public MoteurRegles(IEnumerable<Regle> regles) =>
        _regles = regles.Select(r => (r, r.MotsCles is ["*"] ? null : Compiler(r.MotsCles))).ToList();

    /// <param name="titulaires">Noms et prénoms des titulaires du compte.</param>
    public string? Trouver(Operation op, IReadOnlyCollection<string> titulaires)
    {
        if (EstEntreTitulaires(op.Lu, titulaires)) return Categories.EntreComptes;

        // Un crédit sur la carte est un achat remboursé : il se déduit de la catégorie du commerçant.
        var debit = op.Montant < 0 || op.Lu.Moyen == Moyen.Carte;
        var texte = Texte.Normaliser($"{op.Libelle.Split('\n')[0]} | {op.Lu.Detail} | {op.Lu.Enseigne} | {op.Lu.Motif}");
        foreach (var (regle, motif) in _regles)
        {
            if (regle.Sens == (debit ? Sens.Credit : Sens.Debit)) continue;
            if (regle.Moyens.Length > 0 && !regle.Moyens.Contains(op.Lu.Moyen)) continue;
            if (motif is null || motif.IsMatch(texte)) return regle.Categorie;
        }
        return null;
    }

    /// <summary>
    /// Un virement de ou vers « M. MARTIN PAUL » quand Paul Martin est titulaire. Tous les mots du nom
    /// doivent être ceux d'un titulaire (un enfant qui porte le même nom n'en est pas un) ; le dernier
    /// peut être coupé par la banque (« M. MART »).
    /// </summary>
    private static bool EstEntreTitulaires(LibelleLu lu, IReadOnlyCollection<string> titulaires)
    {
        if (lu.Moyen != Moyen.Virement || titulaires.Count == 0) return false;
        var m = Personne().Match(Texte.Normaliser(lu.Enseigne));
        if (!m.Success) return false;
        var mots = m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return mots.Length > 0
            && mots[..^1].All(titulaires.Contains)
            && (titulaires.Contains(mots[^1]) || (mots[^1].Length >= 4 && titulaires.Any(t => t.StartsWith(mots[^1]))));
    }

    /// <summary>Un mot-clé est un mot entier ; « * » remplace la fin du mot.</summary>
    internal static Regex Compiler(IEnumerable<string> motsCles)
    {
        var alternatives = motsCles.Select(m => Regex.Escape(Texte.Normaliser(m)).Replace(@"\*", @"[\w&.'-]*").Replace(@"\ ", @"\s+"));
        return new Regex($@"(?<![\w&])(?:{string.Join("|", alternatives)})(?![\w&])", RegexOptions.CultureInvariant);
    }

    [GeneratedRegex(@"^(?:M|MR|MME|MLE|MLLE|MONSIEUR|MADAME)\.?\s+(.+)$")]
    private static partial Regex Personne();
}
