using AdjointFM.Core.Match;

namespace AdjointFM.Core.Simulation;

/// <summary>Scénarios de référence pour tester les détecteurs.</summary>
public static class Scenarios
{
    /// <summary>Match équilibré, sans aucun changement : rien ne doit se déclencher (ou presque).</summary>
    public static ScenarioMatch Equilibre { get; } = new()
    {
        Nom = "Match équilibré",
        Description = "Deux équipes de même niveau, aucun changement : sert à mesurer les fausses alertes.",
        NomNous = "FC Nous",
        NomAdversaire = "Atlético Rival",
    };

    /// <summary>
    /// On mène 1-0. À la 58e, l'adversaire fait entrer un ailier rapide, passe
    /// en 4-2-3-1 et devient nettement plus offensif. Le match bascule.
    /// </summary>
    public static ScenarioMatch RemontadeAdverse { get; } = new()
    {
        Nom = "Remontada adverse",
        Description = "On mène 1-0. À la 58e, l'adversaire fait entrer Silva (AD), passe en 4-2-3-1 et pousse.",
        NomNous = "FC Nous",
        NomAdversaire = "Atlético Rival",
        FormationNous = "4-4-2",
        FormationAdversaire = "4-4-2",
        Actions = new ActionScenario[]
        {
            new Marquer(30, Camp.Nous),
            new Remplacer(58, Camp.Adversaire, "AD", "Silva"),
            new ChangerFormation(58, Camp.Adversaire, "4-2-3-1"),
            new ChangerProfil(58, Camp.Adversaire, p => p with
            {
                TirsParMinute = 0.25, XgParTir = 0.12, EntreesParMinute = 0.8,
                PoidsPossession = 1.5, ForceDuels = 1.3,
                LigneDefensive = 45, Pressing = 51, JoueursProjetes = 5.5,
            }),
            new ChangerProfil(58, Camp.Nous, p => p with
            {
                TirsParMinute = 0.07, EntreesParMinute = 0.3, LigneDefensive = 33,
            }),
            new Marquer(71, Camp.Adversaire),
        },
    };

    /// <summary>
    /// On est mené 0-1. À la 65e, l'adversaire recule pour défendre son score
    /// (bloc bas) : on prend le dessus.
    /// </summary>
    public static ScenarioMatch AdversaireRecule { get; } = new()
    {
        Nom = "L'adversaire défend son avance",
        Description = "On est mené 0-1. À la 65e, l'adversaire fait entrer un défenseur et recule en bloc bas.",
        NomNous = "FC Nous",
        NomAdversaire = "Atlético Rival",
        Actions = new ActionScenario[]
        {
            new Marquer(22, Camp.Adversaire),
            new Remplacer(65, Camp.Adversaire, "BU", "Ferreira", PosteEntrant: "DC3"),
            new ChangerProfil(65, Camp.Adversaire, p => p with
            {
                TirsParMinute = 0.06, EntreesParMinute = 0.25, PoidsPossession = 0.6,
                LigneDefensive = 30, Pressing = 38, JoueursProjetes = 2.8,
            }),
            new ChangerProfil(65, Camp.Nous, p => p with
            {
                TirsParMinute = 0.22, EntreesParMinute = 0.8, ForceDuels = 1.2,
            }),
        },
    };

    public static IReadOnlyList<ScenarioMatch> Tous { get; } = new[] { Equilibre, RemontadeAdverse, AdversaireRecule };
}
