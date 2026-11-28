using AdjointFM.Core.Match;

namespace AdjointFM.Core.Simulation;

/// <summary>Scénarios de référence pour tester les détecteurs et les diagnostics.</summary>
public static class Scenarios
{
    private static Dictionary<string, double> Forme(params (string Poste, double Valeur)[] formes) =>
        formes.ToDictionary(f => f.Poste, f => f.Valeur);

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
    /// en 4-2-3-1 et devient nettement plus offensif, surtout côté droit (notre gauche).
    /// </summary>
    public static ScenarioMatch RemontadeAdverse { get; } = new()
    {
        Nom = "Remontada adverse",
        Description = "On mène 1-0, Dupont (DG) est averti. À la 58e, l'adversaire fait entrer Silva (AD), " +
                      "passe en 4-2-3-1 et attaque surtout sur notre côté gauche.",
        NomNous = "FC Nous",
        NomAdversaire = "Atlético Rival",
        FormationNous = "4-4-2",
        FormationAdversaire = "4-4-2",
        Actions = new ActionScenario[]
        {
            new Marquer(30, Camp.Nous),
            new Avertir(41, Camp.Nous, "DG"),
            new Remplacer(58, Camp.Adversaire, "AD", "Silva"),
            new ChangerFormation(58, Camp.Adversaire, "4-2-3-1"),
            new ChangerProfil(58, Camp.Adversaire, p => p with
            {
                TirsParMinute = 0.25, XgParTir = 0.12, EntreesParMinute = 0.8,
                PoidsPossession = 1.5, ForceDuels = 1.3,
                RepartitionAttaques = new ParCouloir(0.10, 0.20, 0.70),
                FormeParPoste = Forme(("AD", 2.5)),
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

    /// <summary>On presse très haut toute la première période, sans rien récupérer, et l'équipe s'épuise.</summary>
    public static ScenarioMatch PressingEpuisant { get; } = new()
    {
        Nom = "Pressing épuisant",
        Description = "On presse très haut depuis le coup d'envoi, mais l'adversaire ressort facilement et on s'épuise.",
        NomNous = "FC Nous",
        NomAdversaire = "Atlético Rival",
        ProfilNous = new ProfilJeu
        {
            PressingsParMinute = 3.0, ReussitePressing = 0.12, Usure = 1.5, Pressing = 55, LigneDefensive = 42,
        },
    };

    /// <summary>Notre ligne est haute et l'adversaire joue systématiquement dans notre dos.</summary>
    public static ScenarioMatch ProfondeurAdverse { get; } = new()
    {
        Nom = "Ils jouent dans notre dos",
        Description = "On défend haut ; à partir de la 20e, l'adversaire multiplie les ballons dans notre dos.",
        NomNous = "FC Nous",
        NomAdversaire = "Atlético Rival",
        ProfilNous = new ProfilJeu { LigneDefensive = 45 },
        Actions = new ActionScenario[]
        {
            new ChangerProfil(20, Camp.Adversaire, p => p with { PassesDansLeDosParMinute = 0.4 }),
        },
    };

    /// <summary>Leur meneur reçoit tous les ballons entre nos lignes.</summary>
    public static ScenarioMatch EspaceEntreLignes { get; } = new()
    {
        Nom = "Trop d'espace entre nos lignes",
        Description = "À partir de la 30e, Castro (MC adverse) décroche et reçoit entre notre milieu et notre défense.",
        NomNous = "FC Nous",
        NomAdversaire = "Atlético Rival",
        Actions = new ActionScenario[]
        {
            new ChangerProfil(30, Camp.Adversaire, p => p with
            {
                ReceptionsEntreLignesParMinute = 0.8, ReceveurPrincipal = "MC1",
            }),
        },
    };

    /// <summary>On a le ballon mais on ne se crée rien.</summary>
    public static ScenarioMatch DominationSterile { get; } = new()
    {
        Nom = "Domination stérile",
        Description = "On a largement le ballon et on arrive dans le dernier tiers, mais on ne frappe presque jamais.",
        NomNous = "FC Nous",
        NomAdversaire = "Atlético Rival",
        ProfilNous = new ProfilJeu
        {
            PoidsPossession = 2.0, EntreesParMinute = 0.7, TirsParMinute = 0.04, XgParTir = 0.06,
        },
    };

    /// <summary>Notre milieu de terrain passe à côté de son match.</summary>
    public static ScenarioMatch JoueurDansLeDur { get; } = new()
    {
        Nom = "Un joueur dans le dur",
        Description = "Lambert (MC) est à côté de la plaque : il perd ses duels et rate ses passes.",
        NomNous = "FC Nous",
        NomAdversaire = "Atlético Rival",
        ProfilNous = new ProfilJeu { FormeParPoste = Forme(("MC2", 0.25)) },
    };

    /// <summary>On gagne largement, mais un de nos milieux passe complètement à côté.</summary>
    public static ScenarioMatch LargeVictoire { get; } = new()
    {
        Nom = "Large victoire, un joueur à la ramasse",
        Description = "On mène 3-0 à l'heure de jeu, Mercier (BU) est intenable, mais Lambert (MC) passe à côté. " +
                      "En face, leur défenseur central Molina est averti.",
        NomNous = "FC Nous",
        NomAdversaire = "Atlético Rival",
        ProfilNous = new ProfilJeu
        {
            PoidsPossession = 1.4, TirsParMinute = 0.18, ForceDuels = 1.15,
            FormeParPoste = Forme(("MC2", 0.35), ("BU", 2.2)),
        },
        Actions = new ActionScenario[]
        {
            new Marquer(12, Camp.Nous),
            new Marquer(34, Camp.Nous),
            new Avertir(40, Camp.Adversaire, "DC2"),
            new Marquer(58, Camp.Nous),
        },
    };

    public static IReadOnlyList<ScenarioMatch> Tous { get; } = new[]
    {
        Equilibre, LargeVictoire, RemontadeAdverse, AdversaireRecule,
        PressingEpuisant, ProfondeurAdverse, EspaceEntreLignes, DominationSterile, JoueurDansLeDur,
    };
}
