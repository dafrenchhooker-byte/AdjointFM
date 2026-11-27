namespace AdjointFM.Core.Diagnostics;

/// <summary>
/// Seuils des règles de diagnostic. Calibrés sur le simulateur : à ajuster avec
/// de vraies données FM27.
/// </summary>
public sealed record ReglagesDiagnostic
{
    /// <summary>Période analysée (minutes de jeu).</summary>
    public int Fenetre { get; init; } = 15;

    /// <summary>En dessous de cette durée analysée, on ne conclut rien.</summary>
    public int FenetreMinimum { get; init; } = 10;

    /// <summary>Période plus longue pour juger un joueur (peu de duels par quart d'heure).</summary>
    public int FenetreJoueur { get; init; } = 30;

    /// <summary>Période pour juger un couloir.</summary>
    public int FenetreCouloir { get; init; } = 20;

    /// <summary>
    /// Exigence statistique (z de l'intervalle de Wilson) : plus c'est haut, moins
    /// l'adjoint conclut sur un petit nombre d'actions. 1.96 ≈ confiance de 95 %.
    /// </summary>
    public double Confiance { get; init; } = 1.96;

    // Flanc faible
    public int FlancEntreesMinimum { get; init; } = 8;
    public double FlancPartMinimum { get; init; } = 0.5;

    /// <summary>La part du couloir doit être au-dessus de ce seuil même dans le pire cas (borne basse).</summary>
    public double FlancPartBorneBasse { get; init; } = 0.36;

    // Joueur en difficulté
    // (les taux maximums s'appliquent à la borne haute : « même dans le meilleur cas, il est sous ce taux »)
    public int JoueurDuelsMinimum { get; init; } = 8;
    public double JoueurDuelsTauxMaximum { get; init; } = 0.45;
    public int JoueurPassesMinimum { get; init; } = 15;
    public double JoueurPassesTauxMaximum { get; init; } = 0.70;

    // Fatigue
    public double FatigueSeuil { get; init; } = 0.62;

    // Risque de deuxième jaune
    public int JauneDuelsMinimum { get; init; } = 4;

    // Profondeur exploitée
    public int ProfondeurMinimum { get; init; } = 4;
    public double LigneHaute { get; init; } = 40;

    // Pressing inefficace
    public int PressingMinimum { get; init; } = 20;
    public double PressingTauxMaximum { get; init; } = 0.27; // borne haute
    public double ConditionEquipeBasse { get; init; } = 0.75;

    // Espace entre les lignes
    public int EntreLignesMinimum { get; init; } = 8;

    // Domination stérile
    public double SterilePossessionMinimum { get; init; } = 0.58;
    public double SterileXgMaximum { get; init; } = 0.2;
    public int SterileEntreesMinimum { get; init; } = 6;

    public static ReglagesDiagnostic ParDefaut { get; } = new();
}
