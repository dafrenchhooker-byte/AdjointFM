using System.Text.RegularExpressions;
using MesComptes.Core.Modele;

namespace MesComptes.Core.Classement;

/// <summary>Applique les règles à mots-clés de la configuration, dans l'ordre.</summary>
public sealed class MoteurRegles
{
    private readonly List<(Regle Regle, Regex Motif)> _regles;

    public MoteurRegles(IEnumerable<Regle> regles)
    {
        _regles = regles
            .Where(r => r.MotsCles.Count > 0)
            .Select(r => (r, Compiler(r.MotsCles)))
            .ToList();
    }

    public Regle? Trouver(Operation op) => Trouver(op.Libelle, op.Montant);

    public Regle? Trouver(string libelle, decimal montant)
    {
        var texte = Texte.Normaliser(libelle);
        foreach (var (regle, motif) in _regles)
        {
            if (regle.Sens == Sens.Debit && montant >= 0) continue;
            if (regle.Sens == Sens.Credit && montant <= 0) continue;
            if (motif.IsMatch(texte)) return regle;
        }
        return null;
    }

    /// <summary>
    /// Un mot-clé est cherché comme mot entier ; * remplace la fin d'un mot (« MCDONALD* »)
    /// ou un mot entier (« VERS * COMPTE »).
    /// </summary>
    internal static Regex Compiler(IEnumerable<string> motsCles)
    {
        var alternatives = motsCles
            .Select(Texte.Normaliser)
            .Where(m => m.Length > 0)
            .Select(m => string.Join(@"\s+", m.Split(' ').Select(mot => mot == "*" ? @"\S+" : Regex.Escape(mot).Replace(@"\*", @"[\w&.'-]*"))));
        return new Regex($@"(?<![\w&])(?:{string.Join("|", alternatives)})(?![\w&])", RegexOptions.CultureInvariant);
    }
}
