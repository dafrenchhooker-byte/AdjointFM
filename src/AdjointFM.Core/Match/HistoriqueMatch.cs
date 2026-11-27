namespace AdjointFM.Core.Match;

/// <summary>Les états successifs du match, une entrée par minute.</summary>
public sealed class HistoriqueMatch
{
    private readonly List<EtatMatch> _etats = new();

    public IReadOnlyList<EtatMatch> Etats => _etats;

    public EtatMatch Actuel => _etats.Count > 0
        ? _etats[_etats.Count - 1]
        : throw new InvalidOperationException("Aucun état de match enregistré.");

    public EtatMatch? Precedent => _etats.Count > 1 ? _etats[_etats.Count - 2] : null;

    public void Ajouter(EtatMatch etat)
    {
        if (_etats.Count > 0 && etat.Minute <= Actuel.Minute)
            throw new ArgumentException(
                $"Minute {etat.Minute} reçue après la minute {Actuel.Minute} : les minutes doivent être croissantes.",
                nameof(etat));
        _etats.Add(etat);
    }

    /// <summary>
    /// L'état d'il y a <paramref name="minutes"/> minutes (le plus récent qui
    /// n'est pas plus tard que ça), ou null si le match n'a pas encore duré si longtemps.
    /// </summary>
    public EtatMatch? IlYA(int minutes)
    {
        int cible = Actuel.Minute - minutes;
        for (int i = _etats.Count - 1; i >= 0; i--)
        {
            if (_etats[i].Minute <= cible)
                return _etats[i];
        }
        return null;
    }

    /// <summary>Les états dont la minute est comprise entre <paramref name="de"/> et <paramref name="a"/> (inclus).</summary>
    public IEnumerable<EtatMatch> Entre(int de, int a) =>
        _etats.Where(e => e.Minute >= de && e.Minute <= a);
}
