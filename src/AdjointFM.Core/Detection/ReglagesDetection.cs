namespace AdjointFM.Core.Detection;

/// <summary>
/// Tous les seuils des détecteurs. Les valeurs par défaut sont calibrées sur le
/// simulateur ; il faudra les ajuster avec des données réelles de FM27.
/// </summary>
public sealed record ReglagesDetection
{
    // --- Changement de formation ---

    /// <summary>Minutes pendant lesquelles une nouvelle formation doit tenir avant d'être signalée.</summary>
    public int FormationMinutesConfirmation { get; init; } = 2;

    // --- Changement d'attitude adverse (déduit du comportement) ---

    /// <summary>Minutes récentes comparées à la période de référence.</summary>
    public int AttitudeFenetreRecente { get; init; } = 5;

    /// <summary>Durée maximale de la période de référence (juste avant la fenêtre récente).</summary>
    public int AttitudeFenetreReference { get; init; } = 10;

    /// <summary>Durée minimale de la période de référence pour pouvoir comparer.</summary>
    public int AttitudeReferenceMinimum { get; init; } = 5;

    /// <summary>Écart qui compte pour « 1 point » sur chaque indice.</summary>
    public double AttitudeEchelleLigne { get; init; } = 5;     // mètres
    public double AttitudeEchellePressing { get; init; } = 5;  // mètres
    public double AttitudeEchelleProjetes { get; init; } = 1;  // joueurs

    /// <summary>Moyenne des trois indices à dépasser pour signaler un changement.</summary>
    public double AttitudeSeuil { get; init; } = 1.0;

    // --- Bascule du match ---

    public int BasculeFenetre { get; init; } = 10;

    // Les tirs et le xG sont rares sur 10 minutes, donc très « bruités » :
    // ils pèsent moins que les entrées dans le dernier tiers et la possession.
    public double BasculePoidsXg { get; init; } = 1.0;
    public double BasculePoidsTirs { get; init; } = 0.05;
    public double BasculePoidsEntrees { get; init; } = 0.12;
    public double BasculePoidsPossession { get; init; } = 5.0;
    public double BasculePoidsDuels { get; init; } = 1.0;

    /// <summary>Plus l'échelle est grande, moins l'indicateur réagit (indice = tanh(brut / échelle)).</summary>
    public double BasculeEchelle { get; init; } = 1.5;

    /// <summary>Hystérésis : on entre en domination au-dessus de ce seuil…</summary>
    public double BasculeSeuilEntree { get; init; } = 0.7;

    /// <summary>…et on n'en sort qu'en repassant sous celui-ci.</summary>
    public double BasculeSeuilSortie { get; init; } = 0.35;

    /// <summary>Minutes consécutives au-dessus du seuil avant de signaler.</summary>
    public int BasculePersistance { get; init; } = 2;

    /// <summary>Après une alerte de bascule, pas de nouvelle alerte dans le même sens avant ce délai.</summary>
    public int BasculeDelaiRealerte { get; init; } = 15;

    public static ReglagesDetection ParDefaut { get; } = new();
}
