namespace AdjointFM.Core.Match;

/// <summary>Notre équipe ou l'adversaire.</summary>
public enum Camp
{
    Nous,
    Adversaire,
}

/// <summary>
/// Photo du match à une minute donnée. Le plugin BepInEx en produira une par
/// minute de jeu ; le simulateur en génère pour les tests.
/// </summary>
public sealed record EtatMatch
{
    public string MatchId { get; init; } = "";

    /// <summary>
    /// Minutes de jeu écoulées, toujours croissantes (le temps additionnel
    /// continue de compter : 45+2 devient 47, puis la 2e mi-temps reprend à 48).
    /// </summary>
    public int Minute { get; init; }

    /// <summary>Minute telle qu'affichée dans le jeu (« 45+2 »), pour les messages.</summary>
    public string MinuteAffichee { get; init; } = "";

    public EtatEquipe Nous { get; init; } = new();
    public EtatEquipe Adversaire { get; init; } = new();

    /// <summary>Tous les événements depuis le coup d'envoi.</summary>
    public IReadOnlyList<EvenementMatch> Evenements { get; init; } = Array.Empty<EvenementMatch>();

    public EtatEquipe Equipe(Camp camp) => camp == Camp.Nous ? Nous : Adversaire;
}

public sealed record EtatEquipe
{
    public string Nom { get; init; } = "";
    public int Score { get; init; }

    /// <summary>Formation affichée par le jeu, par exemple « 4-2-3-1 ».</summary>
    public string Formation { get; init; } = "";

    /// <summary>Statistiques cumulées depuis le coup d'envoi.</summary>
    public StatsEquipe Stats { get; init; } = new();

    /// <summary>Comportement observé pendant la dernière minute.</summary>
    public ComportementEquipe Comportement { get; init; } = new();

    public IReadOnlyList<EtatJoueur> Joueurs { get; init; } = Array.Empty<EtatJoueur>();
}

/// <summary>Statistiques cumulées : les détecteurs font des différences entre deux minutes.</summary>
public sealed record StatsEquipe
{
    public int Tirs { get; init; }
    public int TirsCadres { get; init; }
    public double Xg { get; init; }

    /// <summary>Nombre de fois où l'équipe entre dans le dernier tiers adverse avec le ballon.</summary>
    public int EntreesDernierTiers { get; init; }

    public int DuelsGagnes { get; init; }
    public int DuelsDisputes { get; init; }

    /// <summary>Temps de possession cumulé, en secondes.</summary>
    public double PossessionSecondes { get; init; }
}

/// <summary>
/// Ce qu'on voit de l'attitude d'une équipe depuis le banc.
/// Distances en mètres depuis sa propre ligne de but (terrain de 105 m).
/// </summary>
public sealed record ComportementEquipe
{
    /// <summary>Hauteur moyenne de la ligne défensive.</summary>
    public double HauteurLigneDefensive { get; init; }

    /// <summary>Hauteur moyenne où l'équipe presse le porteur du ballon.</summary>
    public double HauteurPressing { get; init; }

    /// <summary>Nombre moyen de joueurs devant le ballon quand l'équipe attaque.</summary>
    public double JoueursProjetes { get; init; }
}

public sealed record EtatJoueur
{
    public string Id { get; init; } = "";
    public string Nom { get; init; } = "";

    /// <summary>Poste occupé : « DG », « MC », « AD »…</summary>
    public string Poste { get; init; } = "";

    public bool EnJeu { get; init; } = true;

    /// <summary>Condition physique de 0 à 1.</summary>
    public double Condition { get; init; } = 1;

    public bool CartonJaune { get; init; }
    public int DuelsGagnes { get; init; }
    public int DuelsDisputes { get; init; }
    public int PassesReussies { get; init; }
    public int PassesTentees { get; init; }

    /// <summary>Note de match affichée par le jeu (0 si pas encore notée).</summary>
    public double Note { get; init; }
}
