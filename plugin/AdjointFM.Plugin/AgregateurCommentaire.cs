using AdjointFM.Core.Match;

namespace AdjointFM.Plugin;

/// <summary>Un événement de commentaire de FM27, réduit à ce dont l'adjoint a besoin.</summary>
/// <param name="Nom">Nom de l'événement dans le jeu (« EventShotVolley », « EventYellowCard »…).</param>
/// <param name="Joueurs">Identifiants des joueurs concernés (0 ou moins = aucun).</param>
/// <param name="Exterieur">Pour chaque joueur : true s'il joue pour l'équipe à l'extérieur.</param>
public sealed record EvenementBrut(int TimeSlice, string Nom, int[] Joueurs, bool[] Exterieur)
{
    public bool AJoueur(int i) => i < Joueurs.Length && Joueurs[i] > 0;

    /// <summary>Équipe du joueur i : 0 = domicile, 1 = extérieur, -1 = inconnue.</summary>
    public int Equipe(int i) => AJoueur(i) ? (i < Exterieur.Length && Exterieur[i] ? 1 : 0) : -1;
}

/// <summary>
/// Reconstitue les statistiques du match à partir du flux de commentaires de
/// FM27 (le jeu y décrit chaque action : passes, tirs, duels, cartons, changements
/// tactiques…). Ne dépend ni de Unity ni du jeu : testable seul.
///
/// Approximations (à affiner avec de vrais matchs) :
///  - xG estimé selon le type de tir ;
///  - possession estimée par la part des actions de chaque équipe ;
///  - attitude : FM annonce « passe en mode offensif / défensif » dans le
///    commentaire ; on la traduit en comportement (ligne, pressing, joueurs projetés).
/// </summary>
public sealed class AgregateurCommentaire
{
    private readonly Equipe[] _equipes = { new(), new() };
    private readonly Dictionary<int, Joueur> _joueurs = new();
    private readonly List<(int Equipe, EvenementMatch Brouillon)> _evenements = new();
    private (int Equipe, int JoueurId)? _dernierePasse;

    /// <summary>Événements non reconnus (pour améliorer la classification).</summary>
    public Dictionary<string, int> NonClasses { get; } = new();

    public int NombreTraites { get; private set; }

    public void Ajouter(EvenementBrut e, int minute)
    {
        NombreTraites++;
        string n = e.Nom;
        int equipe = e.Equipe(0);
        if (equipe >= 0)
            _equipes[equipe].Actions++;

        // --- Tirs ---
        if (EstTir(n) && equipe >= 0)
        {
            _equipes[equipe].Tirs++;
            double xg = XgEstime(n);
            _equipes[equipe].Xg += xg;
            _equipes[equipe].XgParCouloir = _equipes[equipe].XgParCouloir.Plus(_equipes[equipe].DernierCouloir, xg);
            return;
        }
        if (EstArret(n) && equipe >= 0)
        {
            _equipes[1 - equipe].TirsCadres++; // le gardien (joueur 1) arrête un tir de l'autre équipe
            return;
        }
        if (n == "EventGoalScored" && equipe >= 0)
        {
            _equipes[equipe].TirsCadres++;
            return;
        }

        // --- Zones : entrée dans le dernier tiers, par couloir ---
        if (n is "EventInLeftAttack" or "EventInCentralAttack" or "EventInRightAttack" && equipe >= 0)
        {
            var c = n == "EventInLeftAttack" ? Couloir.Gauche : n == "EventInRightAttack" ? Couloir.Droite : Couloir.Axe;
            _equipes[equipe].DernierCouloir = c;
            _equipes[equipe].Entrees = _equipes[equipe].Entrees.Plus(c, 1);
            return;
        }
        if (n.StartsWith("EventIn", StringComparison.Ordinal) && (n.EndsWith("Defence") || n.EndsWith("Midfield")))
            return;

        // --- Passes ---
        if (EstPasse(n) && equipe >= 0)
        {
            _equipes[equipe].PassesTentees++;
            _equipes[equipe].PassesReussies++; // corrigé si interceptée juste après
            var j = JoueurDe(e, 0);
            j.PassesTentees++;
            j.PassesReussies++;
            _dernierePasse = (equipe, e.Joueurs[0]);
            if (n.Contains("Through") || n.StartsWith("EventPassToRunOnto", StringComparison.Ordinal))
                _equipes[equipe].BallonsVersLaProfondeur++;
            return;
        }
        if (EstInterception(n) && equipe >= 0)
        {
            if (_dernierePasse is { } p && p.Equipe != equipe)
            {
                _equipes[p.Equipe].PassesReussies--;
                if (_joueurs.TryGetValue(p.JoueurId, out var passeur)) passeur.PassesReussies--;
            }
            _dernierePasse = null;
            return;
        }
        if (n == "EventPlayerOverhitsPass" && equipe >= 0)
        {
            if (_dernierePasse is { } p && p.Equipe == equipe)
            {
                _equipes[equipe].PassesReussies--;
                if (_joueurs.TryGetValue(p.JoueurId, out var passeur)) passeur.PassesReussies--;
            }
            _dernierePasse = null;
            return;
        }

        // --- Ballons dans le dos de la défense ---
        if (n is "EventCleanThrough" or "EventBreaksTheOffsideTrap" or "EventGreatThroughBall" && equipe >= 0)
        {
            _equipes[equipe].PassesDansLeDos++;
            return;
        }

        // --- Réceptions entre les lignes ---
        if (n is "EventFindsAGap" or "EventFindsAGapGreatFirstTouch" && equipe >= 0)
        {
            _equipes[equipe].ReceptionsEntreLignes++;
            JoueurDe(e, 0).ReceptionsEntreLignes++;
            return;
        }

        // --- Duels : le joueur 1 gagne contre le joueur 2 ---
        if (EstDuelGagne(n) && equipe >= 0)
        {
            _equipes[equipe].DuelsGagnes++;
            _equipes[0].DuelsDisputes++;
            _equipes[1].DuelsDisputes++;
            var gagnant = JoueurDe(e, 0);
            gagnant.DuelsGagnes++;
            gagnant.DuelsDisputes++;
            if (e.AJoueur(1) && e.Equipe(1) != equipe)
                JoueurDe(e, 1).DuelsDisputes++;
            return;
        }

        // --- Cartons ---
        if (n == "EventYellowCard" && equipe >= 0)
        {
            JoueurDe(e, 0).CartonJaune = true;
            _evenements.Add((equipe, new EvenementMatch(minute, TypeEvenement.CartonJaune, Camp.Nous, e.Joueurs[0].ToString())));
            return;
        }
        if (n is "EventSecondYellowCard" or "EventSentOff" or "EventSentOffForProfessionalFoul" or "EventSentOffForDeliberateHandball" && equipe >= 0)
        {
            JoueurDe(e, 0).EnJeu = false;
            _evenements.Add((equipe, new EvenementMatch(minute, TypeEvenement.CartonRouge, Camp.Nous, e.Joueurs[0].ToString())));
            return;
        }

        // --- Remplacements (joueur 1 sort, joueur 2 entre ; par paires si double) ---
        if (n is "EventSubstitution" or "EventDoubleSubstitution" or "EventReplacingInjuredPlayer" && equipe >= 0)
        {
            for (int i = 0; i + 1 < e.Joueurs.Length; i += 2)
            {
                if (!e.AJoueur(i) || !e.AJoueur(i + 1)) break;
                JoueurDe(e, i).EnJeu = false;
                JoueurDe(e, i + 1).EnJeu = true;
                _evenements.Add((e.Equipe(i), new EvenementMatch(minute, TypeEvenement.Remplacement, Camp.Nous,
                    e.Joueurs[i].ToString(), e.Joueurs[i + 1].ToString())));
            }
            return;
        }

        // --- Changements tactiques annoncés par le commentaire ---
        if (n == "EventChangeFormation" && equipe >= 0)
        {
            _equipes[equipe].NumeroFormation++;
            return;
        }
        int? attitude = n switch
        {
            "EventGoneAttackingStyle" or "EventGoneAttackingStyleNow" => 1,
            "EventGoneDefensiveStyle" or "EventGoneDefensiveStyleFromAttacking"
                or "EventGoneDefensiveStyleFromAttackingButNotWinning" or "EventSittingBack" => -1,
            "EventGoneNormalStyle" or "EventGoneNormalStyleFromDefensive" or "EventGoneNormalStyleFromAttacking" => 0,
            _ => null,
        };
        if (attitude.HasValue && equipe >= 0)
        {
            _equipes[equipe].Attitude = attitude.Value;
            return;
        }

        if (n.StartsWith("EventFoul", StringComparison.Ordinal) && equipe >= 0)
        {
            _equipes[equipe].Fautes++;
            return;
        }

        NonClasses[n] = NonClasses.TryGetValue(n, out int k) ? k + 1 : 1;
    }

    /// <summary>Photo de l'état du match, vue depuis notre équipe.</summary>
    public EtatMatch Photo(string matchId, int minute, string minuteAffichee, int butsDomicile, int butsExterieur, bool nousExterieur)
    {
        int nous = nousExterieur ? 1 : 0, adv = 1 - nous;
        Camp CampDe(int equipe) => equipe == nous ? Camp.Nous : Camp.Adversaire;

        return new EtatMatch
        {
            MatchId = matchId,
            Minute = minute,
            MinuteAffichee = minuteAffichee,
            Nous = PhotoEquipe(nous, "Nous", nousExterieur ? butsExterieur : butsDomicile),
            Adversaire = PhotoEquipe(adv, "Adversaire", nousExterieur ? butsDomicile : butsExterieur),
            Evenements = _evenements.Select(x => x.Brouillon with { Camp = CampDe(x.Equipe) }).ToArray(),
        };
    }

    private EtatEquipe PhotoEquipe(int i, string nom, int score)
    {
        var e = _equipes[i];
        return new EtatEquipe
        {
            Nom = nom,
            Score = score,
            // FM n'annonce pas le nom du nouveau système dans le commentaire : « #n » = n-ième système.
            Formation = $"#{e.NumeroFormation}",
            Stats = new StatsEquipe
            {
                Tirs = e.Tirs,
                TirsCadres = e.TirsCadres,
                Xg = e.Xg,
                EntreesDernierTiers = (int)e.Entrees.Total,
                EntreesParCouloir = e.Entrees,
                XgParCouloir = e.XgParCouloir,
                DuelsGagnes = e.DuelsGagnes,
                DuelsDisputes = e.DuelsDisputes,
                // Approximation : une action ≈ une seconde de possession.
                PossessionSecondes = e.Actions,
                PassesTentees = e.PassesTentees,
                PassesReussies = Math.Max(0, e.PassesReussies),
                PassesDansLeDos = e.PassesDansLeDos,
                ReceptionsEntreLignes = e.ReceptionsEntreLignes,
            },
            Comportement = new ComportementEquipe
            {
                HauteurLigneDefensive = 38 + 7 * e.Attitude,
                HauteurPressing = 45 + 6 * e.Attitude,
                JoueursProjetes = 4 + 1.3 * e.Attitude,
            },
            Joueurs = _joueurs.Values.Where(j => j.Equipe == i).Select(j => j.Photo()).ToArray(),
        };
    }

    private Joueur JoueurDe(EvenementBrut e, int i)
    {
        int id = e.Joueurs[i];
        if (!_joueurs.TryGetValue(id, out var j))
            _joueurs[id] = j = new Joueur(id, Math.Max(0, e.Equipe(i)));
        return j;
    }

    // ------------------------------------------------------------ classement

    private static readonly string[] IssuesDeTir =
    {
        "Wide", "Over", "Clips", "Hits", "Deflected", "SideNetting", "DistanceGoal", "DistanceUnlucky",
    };

    public static bool EstTir(string n) =>
        n is "EventDefaultShot" or "EventTakePenalty" ||
        (n.StartsWith("EventShot", StringComparison.Ordinal) && !n.StartsWith("EventShootingPlayer", StringComparison.Ordinal)
         && !IssuesDeTir.Any(n.Contains));

    public static double XgEstime(string n) =>
        n == "EventTakePenalty" ? 0.76
        : n.Contains("MadeSure") ? 0.35
        : n.Contains("FromDistance") ? 0.03
        : n.Contains("FromAngle") ? 0.05
        : n.Contains("FreeKick") ? 0.06
        : n.Contains("Header") ? 0.09
        : n.Contains("Chip") || n.Contains("Lob") ? 0.15
        : n.Contains("Volley") ? 0.07
        : n.Contains("Hope") ? 0.03
        : 0.10;

    public static bool EstArret(string n) =>
        n.StartsWith("EventGoodSave", StringComparison.Ordinal) || n.StartsWith("EventGreatSave", StringComparison.Ordinal) ||
        n is "EventGoalkeeperParry" or "EventGoalkeeperHeld" or "EventGoalkeeperBlock" or "EventGoalkeeperPunch"
            or "EventGoalkeeperTippedWide" or "EventSavesPenalty" or "EventSaveSecondAttempt";

    public static bool EstPasse(string n) =>
        (n.StartsWith("EventPass", StringComparison.Ordinal) && !n.StartsWith("EventPassBackToKeeper", StringComparison.Ordinal)
                                                             && !n.StartsWith("EventPassLongBackToKeeper", StringComparison.Ordinal))
        || n.StartsWith("EventLongBall", StringComparison.Ordinal)
        || n.StartsWith("EventCross", StringComparison.Ordinal) && n != "EventCrossesHalfwayLine"
        || n.StartsWith("EventHeadedPass", StringComparison.Ordinal)
        || n.StartsWith("EventAttemptPass", StringComparison.Ordinal)
        || n is "EventOneTwoPass" or "EventSquarePassInArea";

    public static bool EstInterception(string n) =>
        n is "EventGoodIntercept" or "EventInterceptThroughBall" or "EventScatterIntercept" or "EventSemiIntercept";

    public static bool EstDuelGagne(string n) =>
        n is "EventPerfectSlideTackle" or "EventPerfectBlockTackle" or "EventWinsBlockTackle" or "EventSavingTackle"
            or "EventTakeOnOpponent" or "EventRunPastOpponent" or "EventRunPastOpponentWithPace" or "EventTurnOpponent"
            or "EventWinsJumpforball" or "EventWinsJumpforballNotWithHeight" or "EventWinsBallInAirAndClears"
            or "EventHoldOffOpponent" or "EventWinsJumpforballAgainstKeeper";

    // ---------------------------------------------------------------- états

    private sealed class Equipe
    {
        public int Actions, Tirs, TirsCadres, DuelsGagnes, DuelsDisputes, PassesTentees, PassesReussies;
        public int PassesDansLeDos, ReceptionsEntreLignes, BallonsVersLaProfondeur, Fautes, NumeroFormation = 1, Attitude;
        public double Xg;
        public ParCouloir Entrees = new(), XgParCouloir = new();
        public Couloir DernierCouloir = Couloir.Axe;
    }

    private sealed class Joueur
    {
        public Joueur(int id, int equipe) { Id = id; Equipe = equipe; }
        public int Id { get; }
        public int Equipe { get; }
        public bool EnJeu = true, CartonJaune;
        public int DuelsGagnes, DuelsDisputes, PassesTentees, PassesReussies, ReceptionsEntreLignes;

        public EtatJoueur Photo() => new()
        {
            Id = Id.ToString(),
            Nom = "", // le nom viendra des données du jeu (FM.UI) dans une prochaine version
            EnJeu = EnJeu,
            CartonJaune = CartonJaune,
            DuelsGagnes = DuelsGagnes,
            DuelsDisputes = DuelsDisputes,
            PassesTentees = PassesTentees,
            PassesReussies = Math.Max(0, PassesReussies),
            ReceptionsEntreLignes = ReceptionsEntreLignes,
        };
    }
}
