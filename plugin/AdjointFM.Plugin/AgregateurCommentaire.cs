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

    /// <summary>
    /// Équipe concernée par un événement d'équipe sans joueur (« doit résister à la pression »,
    /// « contre-attaque »…) : le jeu la code dans le premier emplacement.
    /// </summary>
    public int EquipeDeLEvenement => Exterieur.Length > 0 && Exterieur[0] ? 1 : 0;
}

/// <summary>Un joueur de la feuille de match (lu dans la composition du jeu).</summary>
/// <param name="Equipe">0 = domicile, 1 = extérieur.</param>
/// <param name="Titulaire">Sur le terrain au coup d'envoi (sinon remplaçant).</param>
public sealed record FicheEffectif(int Id, string Nom, int Numero, int Equipe, bool Gardien, bool Titulaire);

/// <summary>
/// Reconstitue les statistiques du match, par équipe et par joueur, à partir du
/// flux de commentaires de FM27 (le jeu y décrit chaque action). Ne dépend ni
/// de Unity ni du jeu : testable seul.
///
/// Approximations (à affiner avec de vrais matchs) :
///  - xG estimé selon le type de tir ;
///  - possession estimée par la part des actions de chaque équipe ;
///  - attitude : FM annonce « passe en mode offensif / défensif » dans le
///    commentaire ; on la traduit en comportement (ligne, pressing, joueurs projetés).
/// </summary>
public sealed class AgregateurCommentaire
{
    /// <summary>Nombre d'événements pendant lesquels une passe peut encore devenir « clé » ou « décisive ».</summary>
    private const int FenetrePasse = 6;

    private readonly Equipe[] _equipes = { new(), new() };
    private readonly Dictionary<int, Joueur> _joueurs = new();
    private readonly List<(int Equipe, EvenementMatch Brouillon)> _evenements = new();
    private (int Equipe, int JoueurId)? _dernierePasse;
    private readonly (int JoueurId, int Numero)?[] _passeRecente = new (int, int)?[2];
    private readonly (int JoueurId, int PasseurId, int Numero)?[] _dernierTir = new (int, int, int)?[2];
    private int _numero;

    private readonly int[] _butsLus = new int[2];

    /// <summary>
    /// true si le jeu code les équipes à l'inverse de ce qu'on suppose (domicile/extérieur).
    /// Corrigé automatiquement à chaque but (VerifierAvecLeScore) ou à la main depuis l'application.
    /// </summary>
    public bool EquipesInversees { get; set; }

    /// <summary>
    /// Compare les buts lus dans le commentaire au score officiel du jeu. S'ils
    /// correspondent à l'envers, les équipes sont inversées. Renvoie true si
    /// l'inversion vient de changer.
    /// </summary>
    public bool VerifierAvecLeScore(int butsDomicile, int butsExterieur)
    {
        if (butsDomicile == butsExterieur || _butsLus[0] + _butsLus[1] != butsDomicile + butsExterieur)
            return false;
        bool inverse = _butsLus[0] == butsExterieur && _butsLus[1] == butsDomicile;
        bool normal = _butsLus[0] == butsDomicile && _butsLus[1] == butsExterieur;
        if (!(inverse || normal) || inverse == EquipesInversees)
            return false;
        EquipesInversees = inverse;
        return true;
    }

    /// <summary>Événements non reconnus (pour améliorer la classification).</summary>
    public Dictionary<string, int> NonClasses { get; } = new();

    public int NombreTraites { get; private set; }

    /// <summary>La feuille de match : noms, numéros, gardiens, titulaires.</summary>
    public void DefinirEffectif(IEnumerable<FicheEffectif> effectif)
    {
        foreach (var f in effectif)
        {
            if (!_joueurs.TryGetValue(f.Id, out var j))
                _joueurs[f.Id] = j = new Joueur(f.Id, f.Equipe);
            j.Nom = f.Nom;
            j.Numero = f.Numero;
            j.Gardien = f.Gardien;
            j.Equipe = f.Equipe;
            if (f.Titulaire && j.Debut == null)
                j.Debut = 0;
        }
    }

    /// <summary>
    /// Le coup de sifflet final : FM le commente (« EventFullTime… », « EventTeamHadBetterOfMatch… »,
    /// relevés dans de vrais matchs). Avant, la 90e minute peut encore durer plusieurs minutes.
    /// </summary>
    public bool Termine { get; private set; }

    /// <summary>Noms, couleurs et compétition (lus dans FM par le plugin) ; vides si inconnus.</summary>
    public string NomDomicile { get; set; } = "";
    public string NomExterieur { get; set; } = "";
    public string Competition { get; set; } = "";
    public string[] CouleursDomicile { get; set; } = { "", "" };
    public string[] CouleursExterieur { get; set; } = { "", "" };

    public static bool EstFinDeMatch(string nom) =>
        nom.StartsWith("EventFullTime") || nom.Contains("HadBetterOfMatch") || nom.Contains("FinalWhistle")
        || nom.StartsWith("EventEndOfMatch") || nom.StartsWith("EventMatchEnd");

    public void Ajouter(EvenementBrut e, int minute)
    {
        NombreTraites++;
        _numero++;
        string n = e.Nom;
        if (EstFinDeMatch(n))
            Termine = true;
        int equipe = e.Equipe(0);
        if (equipe >= 0)
            _equipes[equipe].Actions++;
        if (e.AJoueur(0))
            JoueurDe(e, 0, minute);

        // Les commentaires « au passé » racontent une action déjà décrite (ralentis) : on les ignore.
        if (n.EndsWith("PastTense", StringComparison.Ordinal))
            return;

        // --- Qualité des occasions, telle que le jeu la juge (après le tir) ---
        if (n is "EventSilentClearCutChance" or "EventSilentHalfChance")
        {
            int eq = equipe >= 0 ? equipe : e.EquipeDeLEvenement;
            bool franche = n == "EventSilentClearCutChance";
            if (franche) _equipes[eq].OccasionsFranches++; else _equipes[eq].DemiOccasions++;
            // Le xG du dernier tir est corrigé : une occasion franche vaut bien plus qu'un tir quelconque.
            double bonus = franche ? 0.25 : 0.05;
            _equipes[eq].Xg += bonus;
            _equipes[eq].XgParCouloir = _equipes[eq].XgParCouloir.Plus(_equipes[eq].DernierCouloir, bonus);
            return;
        }
        if (n == "EventTeamOnCounter")
        {
            _equipes[e.EquipeDeLEvenement].ContreAttaques++;
            return;
        }
        if (n == "EventTeamHavingToWithstandPressure")
        {
            _equipes[e.EquipeDeLEvenement].SousPression++;
            return;
        }

        // --- Tirs ---
        if (EstTir(n) && equipe >= 0)
        {
            var tireur = JoueurDe(e, 0, minute);
            tireur.Tirs++;
            _equipes[equipe].Tirs++;
            double xg = XgEstime(n);
            _equipes[equipe].Xg += xg;
            _equipes[equipe].XgParCouloir = _equipes[equipe].XgParCouloir.Plus(_equipes[equipe].DernierCouloir, xg);

            // La passe juste avant, d'un coéquipier, est une passe clé.
            int passeur = 0;
            if (_passeRecente[equipe] is { } p && p.JoueurId != tireur.Id && _numero - p.Numero <= FenetrePasse)
            {
                passeur = p.JoueurId;
                if (_joueurs.TryGetValue(passeur, out var jp)) jp.PassesCles++;
            }
            _passeRecente[equipe] = null;
            _dernierTir[equipe] = (tireur.Id, passeur, _numero);
            return;
        }
        if (EstArret(n) && equipe >= 0)
        {
            JoueurDe(e, 0, minute).Arrets++;
            _equipes[1 - equipe].TirsCadres++; // le gardien (joueur 1) arrête un tir de l'autre équipe
            if (_dernierTir[1 - equipe] is { } t && _joueurs.TryGetValue(t.JoueurId, out var tireur))
                tireur.TirsCadres++;
            return;
        }
        if (n == "EventGoalScored" && equipe >= 0)
        {
            _butsLus[equipe]++;
            _equipes[equipe].TirsCadres++;
            var buteur = JoueurDe(e, 0, minute);
            buteur.Buts++;
            buteur.TirsCadres++;
            if (_dernierTir[equipe] is { } t && t.JoueurId == buteur.Id && t.PasseurId > 0
                && _joueurs.TryGetValue(t.PasseurId, out var passeur))
                passeur.PassesDecisives++;
            _evenements.Add((equipe, new EvenementMatch(minute, TypeEvenement.But, Camp.Nous, buteur.Id.ToString())));
            return;
        }
        if (n == "EventOwnGoal" && equipe >= 0)
        {
            _butsLus[1 - equipe]++;
            JoueurDe(e, 0, minute).Erreurs += 2;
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
        // Centres, ballons dans la surface, débordements, corners : l'équipe est dans le dernier tiers.
        // (Les vrais « EventIn…Attack » sont rares dans le commentaire.) Pas de « return » : un centre est aussi une passe.
        if (EntreeDernierTiers(n) is { } couloirEntree && equipe >= 0)
        {
            _equipes[equipe].DernierCouloir = couloirEntree;
            _equipes[equipe].Entrees = _equipes[equipe].Entrees.Plus(couloirEntree, 1);
        }

        // --- Passes ---
        if (EstPasse(n) && equipe >= 0)
        {
            _equipes[equipe].PassesTentees++;
            _equipes[equipe].PassesReussies++; // corrigé si interceptée juste après
            var j = JoueurDe(e, 0, minute);
            j.PassesTentees++;
            j.PassesReussies++;
            _dernierePasse = (equipe, j.Id);
            _passeRecente[equipe] = (j.Id, _numero);
            if (n.Contains("Through") || n.StartsWith("EventPassToRunOnto", StringComparison.Ordinal))
                _equipes[equipe].BallonsVersLaProfondeur++;
            return;
        }
        if (EstInterception(n) && equipe >= 0)
        {
            JoueurDe(e, 0, minute).Interceptions++;
            if (_dernierePasse is { } p && p.Equipe != equipe)
            {
                _equipes[p.Equipe].PassesReussies--;
                if (_joueurs.TryGetValue(p.JoueurId, out var passeur)) passeur.PassesReussies--;
                _passeRecente[p.Equipe] = null;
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
            JoueurDe(e, 0, minute).ReceptionsEntreLignes++;
            return;
        }

        // --- Duels : le joueur 1 gagne contre le joueur 2 ---
        if (EstDuelGagne(n) && equipe >= 0)
        {
            _equipes[equipe].DuelsGagnes++;
            _equipes[0].DuelsDisputes++;
            _equipes[1].DuelsDisputes++;
            var gagnant = JoueurDe(e, 0, minute);
            gagnant.DuelsGagnes++;
            gagnant.DuelsDisputes++;
            if (EstDribble(n))
                gagnant.DribblesReussis++;
            if (e.AJoueur(1) && e.Equipe(1) != e.Equipe(0))
                JoueurDe(e, 1, minute).DuelsDisputes++;
            return;
        }

        // --- Erreurs et occasions manquées ---
        if (EstOccasionManquee(n) && equipe >= 0)
        {
            JoueurDe(e, 0, minute).OccasionsManquees++;
            return;
        }
        if (EstErreur(n) && equipe >= 0)
        {
            JoueurDe(e, 0, minute).Erreurs++;
            return;
        }

        // --- Cartons ---
        if (n == "EventYellowCard" && equipe >= 0)
        {
            JoueurDe(e, 0, minute).CartonJaune = true;
            _evenements.Add((equipe, new EvenementMatch(minute, TypeEvenement.CartonJaune, Camp.Nous, e.Joueurs[0].ToString())));
            return;
        }
        if (n is "EventSecondYellowCard" or "EventSentOff" or "EventSentOffForProfessionalFoul" or "EventSentOffForDeliberateHandball" && equipe >= 0)
        {
            var exclu = JoueurDe(e, 0, minute);
            exclu.CartonRouge = true;
            exclu.Fin = minute;
            _evenements.Add((equipe, new EvenementMatch(minute, TypeEvenement.CartonRouge, Camp.Nous, e.Joueurs[0].ToString())));
            return;
        }

        // --- Remplacements (dans FM27 : joueur 1 ENTRE, joueur 2 SORT ; par paires si double).
        //     Vérifié sur un vrai match : le buteur de la 50e apparaissait en 2e position à la 68e. ---
        if (n is "EventSubstitution" or "EventDoubleSubstitution" or "EventReplacingInjuredPlayer" && equipe >= 0)
        {
            for (int i = 0; i + 1 < e.Joueurs.Length; i += 2)
            {
                if (!e.AJoueur(i) || !e.AJoueur(i + 1)) break;
                var entrant = JoueurDe(e, i, minute);
                var sortant = JoueurDe(e, i + 1, minute);
                sortant.Fin = minute;
                entrant.Debut = minute;
                entrant.Fin = null;
                _evenements.Add((sortant.Equipe, new EvenementMatch(minute, TypeEvenement.Remplacement, Camp.Nous,
                    sortant.Id.ToString(), entrant.Id.ToString())));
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
            if (_equipes[equipe].Attitude != attitude.Value)
                _evenements.Add((equipe, new EvenementMatch(minute, TypeEvenement.ChangementAttitude, Camp.Nous,
                    Valeur: attitude.Value)));
            _equipes[equipe].Attitude = attitude.Value;
            return;
        }

        if ((n.StartsWith("EventFoul", StringComparison.Ordinal) || n == "EventHandBall") && equipe >= 0)
        {
            _equipes[equipe].Fautes++;
            JoueurDe(e, 0, minute).Fautes++;
            return;
        }

        if (EstRecuperation(n) && equipe >= 0)
        {
            JoueurDe(e, 0, minute).Interceptions++;
            return;
        }
        if (n == "EventFailedTackleAfterFallingForSkillMove" && equipe >= 0)
        {
            // Le joueur 1 s'est fait éliminer par le joueur 2.
            JoueurDe(e, 0, minute).DuelsDisputes++;
            _equipes[0].DuelsDisputes++;
            _equipes[1].DuelsDisputes++;
            if (e.AJoueur(1) && e.Equipe(1) != equipe)
            {
                var dribbleur = JoueurDe(e, 1, minute);
                dribbleur.DuelsGagnes++;
                dribbleur.DuelsDisputes++;
                dribbleur.DribblesReussis++;
                _equipes[e.Equipe(1)].DuelsGagnes++;
            }
            return;
        }

        NonClasses[n] = NonClasses.TryGetValue(n, out int k) ? k + 1 : 1;
    }

    /// <summary>Photo de l'état du match, vue depuis notre équipe.</summary>
    private string Nom(bool exterieur, string parDefaut)
    {
        string nom = exterieur ? NomExterieur : NomDomicile;
        return string.IsNullOrWhiteSpace(nom) ? parDefaut : nom;
    }

    private string[] Couleurs(bool exterieur) => exterieur ? CouleursExterieur : CouleursDomicile;

    public EtatMatch Photo(string matchId, int minute, string minuteAffichee, int butsDomicile, int butsExterieur, bool nousExterieur)
    {
        // Index interne de notre équipe (corrigé si le jeu code les équipes à l'envers).
        int nous = nousExterieur ^ EquipesInversees ? 1 : 0, adv = 1 - nous;
        Camp CampDe(int equipe) => equipe == nous ? Camp.Nous : Camp.Adversaire;

        return new EtatMatch
        {
            MatchId = matchId,
            Minute = minute,
            MinuteAffichee = minuteAffichee,
            Termine = Termine,
            Competition = Competition,
            Domicile = !nousExterieur,
            Nous = PhotoEquipe(nous, Nom(nousExterieur, "Nous"), nousExterieur ? butsExterieur : butsDomicile, minute)
                with { Couleur = Couleurs(nousExterieur)[0], CouleurSecondaire = Couleurs(nousExterieur)[1] },
            Adversaire = PhotoEquipe(adv, Nom(!nousExterieur, "Adversaire"), nousExterieur ? butsDomicile : butsExterieur, minute)
                with { Couleur = Couleurs(!nousExterieur)[0], CouleurSecondaire = Couleurs(!nousExterieur)[1] },
            Evenements = _evenements.Select(x => x.Brouillon with { Camp = CampDe(x.Equipe) }).ToArray(),
        };
    }

    private EtatEquipe PhotoEquipe(int i, string nom, int score, int minute)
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
                // Approximation : la possession suit le nombre de passes tentées.
                PossessionSecondes = e.PassesTentees + 0.1 * e.Actions,
                OccasionsFranches = e.OccasionsFranches,
                DemiOccasions = e.DemiOccasions,
                ContreAttaques = e.ContreAttaques,
                PhasesSousPression = e.SousPression,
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
            Joueurs = _joueurs.Values.Where(j => j.Equipe == i).Select(j => j.Photo(minute)).ToArray(),
        };
    }

    private Joueur JoueurDe(EvenementBrut e, int i, int minute)
    {
        int id = e.Joueurs[i];
        if (!_joueurs.TryGetValue(id, out var j))
            _joueurs[id] = j = new Joueur(id, Math.Max(0, e.Equipe(i)));
        else if (e.Equipe(i) >= 0)
            j.Equipe = e.Equipe(i); // l'événement fait foi pour l'équipe
        // Un joueur qui agit est sur le terrain (s'il n'était pas dans la feuille de match).
        if (j.Debut == null && !EstRemplacement(e.Nom))
            j.Debut = minute;
        return j;
    }

    private static bool EstRemplacement(string n) =>
        n is "EventSubstitution" or "EventDoubleSubstitution" or "EventReplacingInjuredPlayer";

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
            or "EventGoalkeeperTippedWide" or "EventGoalkeeperTippedOver" or "EventSavesPenalty" or "EventSaveSecondAttempt";

    public static bool EstPasse(string n) =>
        (n.StartsWith("EventPass", StringComparison.Ordinal) && !n.StartsWith("EventPassBackToKeeper", StringComparison.Ordinal)
                                                             && !n.StartsWith("EventPassLongBackToKeeper", StringComparison.Ordinal))
        || n.StartsWith("EventLongBall", StringComparison.Ordinal)
        || n.StartsWith("EventCross", StringComparison.Ordinal) && n != "EventCrossesHalfwayLine"
        || n.StartsWith("EventHeadedPass", StringComparison.Ordinal)
        || n.StartsWith("EventAttemptPass", StringComparison.Ordinal)
        || n is "EventOneTwoPass" or "EventSquarePassInArea" or "EventHeaderPass" or "EventGoalkeeperThrowPass"
            or "EventPassIt" or "EventCrossIt";

    public static bool EstInterception(string n) =>
        n is "EventGoodIntercept" or "EventInterceptThroughBall" or "EventScatterIntercept" or "EventSemiIntercept";

    public static bool EstDuelGagne(string n) =>
        n is "EventPerfectSlideTackle" or "EventPerfectBlockTackle" or "EventWinsBlockTackle" or "EventSavingTackle"
            or "EventTakeOnOpponent" or "EventRunPastOpponent" or "EventRunPastOpponentWithPace" or "EventTurnOpponent"
            or "EventWinsJumpforball" or "EventWinsJumpforballNotWithHeight" or "EventWinsBallInAirAndClears"
            or "EventHoldOffOpponent" or "EventWinsJumpforballAgainstKeeper" or "EventWinsJumpforballWithHeight"
            or "EventKeyChallenge" or "EventCreateSpaceWithSkillMove"
            || n.StartsWith("EventPlayBallAheadAndRunOntoWithSkillMove", StringComparison.Ordinal);

    public static bool EstDribble(string n) =>
        n is "EventTakeOnOpponent" or "EventRunPastOpponent" or "EventRunPastOpponentWithPace" or "EventTurnOpponent"
            or "EventCreateSpaceWithSkillMove"
        || n.StartsWith("EventPlayBallAheadAndRunOntoWithSkillMove", StringComparison.Ordinal);

    /// <summary>Dégagements, ballons contrés : le joueur récupère ou écarte le danger.</summary>
    public static bool EstRecuperation(string n) =>
        n.StartsWith("EventClearBall", StringComparison.Ordinal) && n != "EventClearBallBehind"
        || n is "EventHeadClear" or "EventBlockShot" or "EventBlockShotHeader" or "EventPickUpFreeBall"
            or "EventWinsBallInAirAndClears";

    /// <summary>Le couloir d'une action dans le dernier tiers (centre, ballon dans la surface, corner…), sinon null.</summary>
    public static Couloir? EntreeDernierTiers(string n)
    {
        bool dansLeDernierTiers =
            n.StartsWith("EventCross", StringComparison.Ordinal) && n != "EventCrossesHalfwayLine"
            || n.Contains("IntoArea") || n is "EventFindsAGap" or "EventFindsAGapGreatFirstTouch" or "EventPromisingPosition"
                or "EventGetsToTheByline" or "EventBringsBallIntoArea" or "EventCutsInside" or "EventTakeCorner"
                or "EventRunWithBallInDangerArea" or "EventLooseBallInArea";
        if (!dansLeDernierTiers)
            return null;
        if (n.Contains("Left")) return Couloir.Gauche;
        if (n.Contains("Right")) return Couloir.Droite;
        return Couloir.Axe;
    }

    public static bool EstOccasionManquee(string n) =>
        n is "EventMissedEasyChanceClose" or "EventMissedEasyChanceNotClose" or "EventMissedHatTrickEasyChance"
            or "EventSoloGoalMissed" or "EventGreatGoalMissed" or "EventMissedPenalty" or "EventMissedHeader";

    public static bool EstErreur(string n) =>
        n is "EventLoseControlOfBall" or "EventLoseControlOfBallSnow" or "EventBadPassBackToKeeper"
            or "EventBadPassLongBackToKeeper" or "EventBadHeaderBackToKeeper" or "EventPoorHeadClear"
            or "EventBadPassInOwnArea" or "EventGiftCornerStraightToOpp" or "EventGoalieSpillsBall"
            or "EventMissedInterception";

    // ---------------------------------------------------------------- états

    private sealed class Equipe
    {
        public int Actions, Tirs, TirsCadres, DuelsGagnes, DuelsDisputes, PassesTentees, PassesReussies;
        public int PassesDansLeDos, ReceptionsEntreLignes, BallonsVersLaProfondeur, Fautes, NumeroFormation = 1, Attitude;
        public int OccasionsFranches, DemiOccasions, ContreAttaques, SousPression;
        public double Xg;
        public ParCouloir Entrees = new(), XgParCouloir = new();
        public Couloir DernierCouloir = Couloir.Axe;
    }

    /// <summary>Le poste d'un joueur (identifiant FM), appris dans les fiches de la tactique ; null si inconnu.</summary>
    public static Func<string, string?>? PosteDe { get; set; }

    private sealed class Joueur
    {
        public Joueur(int id, int equipe) { Id = id; Equipe = equipe; }
        public int Id { get; }
        public int Equipe;
        public string Nom = "";
        public int Numero;
        public bool Gardien, CartonJaune, CartonRouge;
        public int? Debut, Fin;
        public int DuelsGagnes, DuelsDisputes, PassesTentees, PassesReussies, ReceptionsEntreLignes;
        public int Buts, Tirs, TirsCadres, PassesDecisives, PassesCles, DribblesReussis, Interceptions;
        public int Fautes, OccasionsManquees, Erreurs, Arrets;

        public EtatJoueur Photo(int minute) => new()
        {
            Id = Id.ToString(),
            Nom = Nom,
            Numero = Numero,
            Poste = Gardien ? "GB" : (PosteDe?.Invoke(Id.ToString()) ?? ""),
            EnJeu = Debut != null && Fin == null,
            MinutesJouees = Debut == null ? 0 : Math.Max(0, (Fin ?? minute) - Debut.Value),
            CartonJaune = CartonJaune,
            CartonRouge = CartonRouge,
            DuelsGagnes = DuelsGagnes,
            DuelsDisputes = DuelsDisputes,
            PassesTentees = PassesTentees,
            PassesReussies = Math.Max(0, PassesReussies),
            ReceptionsEntreLignes = ReceptionsEntreLignes,
            Buts = Buts,
            Tirs = Tirs,
            TirsCadres = TirsCadres,
            PassesDecisives = PassesDecisives,
            PassesCles = PassesCles,
            DribblesReussis = DribblesReussis,
            Interceptions = Interceptions,
            Fautes = Fautes,
            OccasionsManquees = OccasionsManquees,
            Erreurs = Erreurs,
            Arrets = Arrets,
        };
    }
}
