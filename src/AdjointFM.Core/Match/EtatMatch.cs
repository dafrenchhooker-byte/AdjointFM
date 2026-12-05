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

    /// <summary>Coup de sifflet final entendu dans le commentaire (le match est vraiment terminé).</summary>
    public bool Termine { get; init; }

    /// <summary>La compétition (lue dans la fiche du match de FM), vide si inconnue.</summary>
    public string Competition { get; init; } = "";

    /// <summary>Joue-t-on à domicile ?</summary>
    public bool Domicile { get; init; } = true;

    public EtatEquipe Nous { get; init; } = new();
    public EtatEquipe Adversaire { get; init; } = new();

    /// <summary>Ce que le centre de données de FM a montré jusqu'ici (zones d'action, xG, classement), ou null.</summary>
    public AdjointFM.Core.Centre.DonneesCentre? Centre { get; init; }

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

    /// <summary>Couleurs du maillot (« #RRGGBB »), lues dans la configuration du match ; vides si inconnues.</summary>
    public string Couleur { get; init; } = "";
    public string CouleurSecondaire { get; init; } = "";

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

    /// <summary>
    /// Entrées dans le dernier tiers par couloir, du point de vue de l'équipe qui
    /// attaque : quand l'adversaire attaque sur SA droite, c'est NOTRE côté gauche.
    /// </summary>
    public ParCouloir EntreesParCouloir { get; init; } = new();

    /// <summary>xG par couloir, même convention.</summary>
    public ParCouloir XgParCouloir { get; init; } = new();

    public int PassesTentees { get; init; }
    public int PassesReussies { get; init; }

    /// <summary>Ballons joués avec succès dans le dos de la défense adverse.</summary>
    public int PassesDansLeDos { get; init; }

    /// <summary>Pressings sur le porteur adverse, et ceux qui ont récupéré le ballon.</summary>
    public int PressingsTentes { get; init; }
    public int PressingsReussis { get; init; }

    /// <summary>Ballons reçus entre la ligne de milieu et la défense adverses.</summary>
    public int ReceptionsEntreLignes { get; init; }

    /// <summary>Occasions franches et demi-occasions (telles que le jeu les qualifie).</summary>
    public int OccasionsFranches { get; init; }
    public int DemiOccasions { get; init; }

    /// <summary>Contre-attaques lancées.</summary>
    public int ContreAttaques { get; init; }

    /// <summary>Moments où le jeu signale que l'équipe doit résister à la pression adverse.</summary>
    public int PhasesSousPression { get; init; }

    /// <summary>Différence entre deux photos (ce qui s'est passé entre les deux).</summary>
    public StatsEquipe Moins(StatsEquipe avant) => new()
    {
        Tirs = Tirs - avant.Tirs,
        TirsCadres = TirsCadres - avant.TirsCadres,
        Xg = Xg - avant.Xg,
        EntreesDernierTiers = EntreesDernierTiers - avant.EntreesDernierTiers,
        DuelsGagnes = DuelsGagnes - avant.DuelsGagnes,
        DuelsDisputes = DuelsDisputes - avant.DuelsDisputes,
        PossessionSecondes = PossessionSecondes - avant.PossessionSecondes,
        EntreesParCouloir = EntreesParCouloir.Moins(avant.EntreesParCouloir),
        XgParCouloir = XgParCouloir.Moins(avant.XgParCouloir),
        PassesTentees = PassesTentees - avant.PassesTentees,
        PassesReussies = PassesReussies - avant.PassesReussies,
        PassesDansLeDos = PassesDansLeDos - avant.PassesDansLeDos,
        PressingsTentes = PressingsTentes - avant.PressingsTentes,
        PressingsReussis = PressingsReussis - avant.PressingsReussis,
        ReceptionsEntreLignes = ReceptionsEntreLignes - avant.ReceptionsEntreLignes,
        OccasionsFranches = OccasionsFranches - avant.OccasionsFranches,
        DemiOccasions = DemiOccasions - avant.DemiOccasions,
        ContreAttaques = ContreAttaques - avant.ContreAttaques,
        PhasesSousPression = PhasesSousPression - avant.PhasesSousPression,
    };
}

public enum Couloir
{
    Gauche,
    Axe,
    Droite,
}

/// <summary>Une valeur par couloir (gauche, axe, droite).</summary>
public sealed record ParCouloir(double Gauche = 0, double Axe = 0, double Droite = 0)
{
    public double Total => Gauche + Axe + Droite;

    public double this[Couloir c] => c switch
    {
        Couloir.Gauche => Gauche,
        Couloir.Axe => Axe,
        _ => Droite,
    };

    public ParCouloir Plus(Couloir c, double v) => c switch
    {
        Couloir.Gauche => this with { Gauche = Gauche + v },
        Couloir.Axe => this with { Axe = Axe + v },
        _ => this with { Droite = Droite + v },
    };

    public ParCouloir Moins(ParCouloir autre) =>
        new(Gauche - autre.Gauche, Axe - autre.Axe, Droite - autre.Droite);

    /// <summary>Le même couloir vu par l'autre équipe (sa droite = notre gauche).</summary>
    public static Couloir VuParLAutreEquipe(Couloir c) => c switch
    {
        Couloir.Gauche => Couloir.Droite,
        Couloir.Droite => Couloir.Gauche,
        _ => Couloir.Axe,
    };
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

    /// <summary>Ballons reçus entre les lignes adverses.</summary>
    public int ReceptionsEntreLignes { get; init; }

    /// <summary>Note de match affichée par le jeu (0 si pas encore notée).</summary>
    public double Note { get; init; }

    /// <summary>Numéro de maillot (0 si inconnu).</summary>
    public int Numero { get; init; }

    /// <summary>Minutes passées sur le terrain.</summary>
    public int MinutesJouees { get; init; }

    // --- Actions comptées pendant le match (lues dans le commentaire) ---
    public int Buts { get; init; }
    public int Tirs { get; init; }
    public int TirsCadres { get; init; }
    public int PassesDecisives { get; init; }

    /// <summary>Passes suivies d'un tir de son équipe.</summary>
    public int PassesCles { get; init; }

    public int DribblesReussis { get; init; }
    public int Interceptions { get; init; }
    public int Fautes { get; init; }
    public int OccasionsManquees { get; init; }

    /// <summary>Ballons perdus bêtement : mauvais contrôle, passe en retrait ratée, dégagement raté…</summary>
    public int Erreurs { get; init; }

    public int Arrets { get; init; }
    public bool CartonRouge { get; init; }

    /// <summary>Stats du joueur entre deux photos (condition, carton et note : valeurs actuelles).</summary>
    public EtatJoueur Moins(EtatJoueur? avant) => avant == null ? this : this with
    {
        DuelsGagnes = DuelsGagnes - avant.DuelsGagnes,
        DuelsDisputes = DuelsDisputes - avant.DuelsDisputes,
        PassesReussies = PassesReussies - avant.PassesReussies,
        PassesTentees = PassesTentees - avant.PassesTentees,
        ReceptionsEntreLignes = ReceptionsEntreLignes - avant.ReceptionsEntreLignes,
        MinutesJouees = MinutesJouees - avant.MinutesJouees,
        Buts = Buts - avant.Buts,
        Tirs = Tirs - avant.Tirs,
        TirsCadres = TirsCadres - avant.TirsCadres,
        PassesDecisives = PassesDecisives - avant.PassesDecisives,
        PassesCles = PassesCles - avant.PassesCles,
        DribblesReussis = DribblesReussis - avant.DribblesReussis,
        Interceptions = Interceptions - avant.Interceptions,
        Fautes = Fautes - avant.Fautes,
        OccasionsManquees = OccasionsManquees - avant.OccasionsManquees,
        Erreurs = Erreurs - avant.Erreurs,
        Arrets = Arrets - avant.Arrets,
    };
}

/// <summary>Informations déduites du poste d'un joueur.</summary>
public static class Postes
{
    /// <summary>
    /// Le poste d'après le code de FM27 (fiches de poste de la tactique, champ « position »).
    /// Un bit par poste (relevé le 28/11 sur une composition connue) ; les bits 2^20 et 2^21
    /// disent seulement si le joueur est à gauche ou à droite de l'axe.
    /// </summary>
    public static string DepuisCodeFM(long code)
    {
        long poste = code & ((1L << 20) - 1);
        return poste switch
        {
            1 => "GB",
            2 or 16 => "DC",
            4 => "DD",
            8 => "DG",
            32 => "DLD",
            64 => "DLG",
            128 => "MDC",
            256 => "MD",
            512 => "MG",
            1024 => "MC",
            2048 => "AD",
            4096 => "AG",
            8192 => "MO",
            16384 => "BT",
            _ => "",
        };
    }

    /// <summary>Couloir occupé, vu par l'équipe du joueur (null pour le gardien).</summary>
    public static Couloir? CouloirDe(string poste) => poste switch
    {
        "GB" => null,
        "DG" or "MG" or "AG" or "DLG" => Couloir.Gauche,
        "DD" or "MD" or "AD" or "DLD" => Couloir.Droite,
        _ => Couloir.Axe,
    };

    public static bool EstLateral(string poste) => poste is "DG" or "DD" or "DLG" or "DLD";
    public static bool EstCoteOffensif(string poste) => poste is "MG" or "AG" or "MD" or "AD";
    public static bool EstDefensif(string poste) => poste is "DG" or "DD" or "DC" or "DLG" or "DLD" or "MDC";

    public static string Ligne(string poste) => poste switch
    {
        "GB" => "gardien",
        "DG" or "DD" or "DC" or "DLG" or "DLD" => "défenseurs",
        "MDC" or "MC" or "MG" or "MD" or "MO" => "milieux",
        _ => "attaquants",
    };

    public static string NomCouloir(Couloir c) => c switch
    {
        Couloir.Gauche => "gauche",
        Couloir.Droite => "droit",
        _ => "axe",
    };
}
