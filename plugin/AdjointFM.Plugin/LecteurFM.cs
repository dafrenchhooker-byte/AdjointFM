using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Match;
using BepInEx;
using FM.Match;
using Il2CppInterop.Runtime;

namespace AdjointFM.Plugin;

/// <summary>
/// Le seul fichier qui touche aux classes internes de FM27 (version 1).
///
/// Ce qu'on lit, trouvé dans les assemblages du jeu :
///  - FMMatchUIComponent : le composant de l'écran de match ;
///  - m_currentMatchFrame : horloge (ClockMinutes), score (HomeGoals/AwayGoals),
///    mode de lecture (replay ou non) et la liste des événements de commentaire ;
///  - m_matchUIState.m_humanFixtureTeam : si on joue à domicile ou à l'extérieur ;
///  - TogglePlayPause(bool) : pause / reprise du match.
/// Les statistiques sont reconstituées à partir des commentaires (AgregateurCommentaire).
///
/// Feuille de match : m_controller.Setup.Entities (nom, numéro, équipe, gardien).
/// Pas encore lus : postes, condition physique, notes du jeu, attributs de
/// l'adjoint, date de la partie.
/// </summary>
internal static class LecteurFM
{
    private static FMMatchUIComponent? _ecranDeMatch;

    /// <summary>L'écran de match en cours (null hors match), pour la bulle.</summary>
    public static FMMatchUIComponent? EcranActuel =>
        _ecranDeMatch != null && !_ecranDeMatch.WasCollected ? _ecranDeMatch : null;
    private static string? _identifiantEcran;
    private static float _prochaineRecherche;
    private static Session? _session;

    private sealed class Session
    {
        public bool CouleursLues;
        public Session(string matchId) => MatchId = matchId;
        public string MatchId { get; }
        public AgregateurCommentaire Agregateur { get; } = new();
        public int ProchainIndex;
        public int DerniereHorloge = int.MinValue;
        public int Minute = -1;
        public EtatMatch? Dernier;
        public StreamWriter? Journal;
        public bool EffectifLu;
        public bool CoteAnnonce;
    }

    /// <summary>L'état du match en cours, ou null s'il n'y a pas d'écran de match.</summary>
    public static EtatMatch? LireEtat()
    {
        var ecran = EcranDeMatch();
        if (ecran == null)
        {
            FermerJournal();
            _session = null;
            return null;
        }

        var frame = ecran.m_currentMatchFrame;
        if (frame == null)
            return _session?.Dernier;

        string matchId = IdentifiantMatch(ecran);
        if (_session == null || _session.MatchId != matchId)
        {
            FermerJournal();
            _session = new Session(matchId) { Journal = OuvrirJournal(matchId) };
        }
        var s = _session;

        // Pendant un ralenti ou hors du direct (mi-temps, causerie…), on garde le dernier état.
        bool ralenti = frame.CurrentPlaybackMode is MatchPlaybackMode.Replay or MatchPlaybackMode.ReplaySlowMo
            or MatchPlaybackMode.ReplaySuperSlowMo or MatchPlaybackMode.ReplayStopped;
        if (ralenti || !EnDirect(ecran))
            return s.Dernier;

        // La feuille de match (noms, numéros, gardiens), dès qu'elle est disponible.
        if (!s.EffectifLu)
            s.EffectifLu = LireEffectif(ecran, s.Agregateur, s.Journal);

        // Noms, compétition et couleurs des deux équipes.
        if (_domicile != null)
        {
            s.Agregateur.NomDomicile = _domicile;
            s.Agregateur.NomExterieur = _exterieur ?? "";
            s.Agregateur.Competition = _competition ?? "";
        }
        if (!s.CouleursLues)
        {
            var setup = ecran.m_controller?.Setup;
            if (setup != null)
            {
                s.Agregateur.CouleursDomicile = CouleursKit(setup.HomeCrowdKits);
                s.Agregateur.CouleursExterieur = CouleursKit(setup.AwayCrowdKits);
                s.CouleursLues = s.Agregateur.CouleursDomicile[0].Length > 0;
            }
        }

        // Minute toujours croissante : +1 à chaque changement de l'horloge du jeu
        // (le temps additionnel et la reprise de la 2e mi-temps ne la font pas reculer).
        int horloge = frame.ClockMinutes;
        if (horloge != s.DerniereHorloge)
        {
            s.DerniereHorloge = horloge;
            s.Minute++;
        }

        // Événements jusqu'à l'instant affiché (le moteur calcule parfois en avance :
        // on ne regarde jamais le futur).
        var liste = frame.CommentaryEvents;
        if (liste != null)
        {
            if (s.ProchainIndex > liste.Count)
                s.ProchainIndex = liste.Count;
            int maintenant = frame.CurrentTimeSlice;
            while (s.ProchainIndex < liste.Count)
            {
                var evenement = liste[s.ProchainIndex];
                if (evenement == null)
                {
                    s.ProchainIndex++;
                    continue;
                }
                if (evenement.TimeSlice > maintenant)
                    break;
                var brut = Convertir(evenement);
                s.Agregateur.Ajouter(brut, Math.Max(0, s.Minute));
                s.Journal?.WriteLine($"{s.Minute};{brut.TimeSlice};{brut.Nom};{string.Join(",", brut.Joueurs)};" +
                                     string.Concat(brut.Exterieur.Select(x => x ? 'E' : 'D')));
                s.ProchainIndex++;
            }
        }

        bool nousExterieur = ecran.m_matchUIState?.m_humanFixtureTeam?.Value == FixtureTeam.Away;
        if (s.Minute == 0 && !s.CoteAnnonce)
        {
            s.CoteAnnonce = true;
            Plugin.Journal.LogInfo($"On joue {(nousExterieur ? "à l'extérieur" : "à domicile")}.");
        }
        if (s.Agregateur.VerifierAvecLeScore(frame.HomeGoals, frame.AwayGoals))
            Plugin.Journal.LogWarning($"Équipes {(s.Agregateur.EquipesInversees ? "inversées" : "remises à l'endroit")} " +
                                      "d'après le score (le commentaire codait domicile/extérieur à l'envers).");
        s.Dernier = s.Agregateur.Photo(matchId, Math.Max(0, s.Minute), horloge.ToString(),
            frame.HomeGoals, frame.AwayGoals, nousExterieur);
        return s.Dernier;
    }

    /// <summary>
    /// Le match est-il en direct ? Pendant le chargement, le jeu lui-même lève une
    /// erreur dans IsInLiveMatchPlayback : on considère alors que non.
    /// </summary>
    private static bool EnDirect(FMMatchUIComponent ecran)
    {
        try
        {
            return ecran.IsInLiveMatchPlayback();
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Pas encore lu (version suivante).</summary>
    public static ProfilAdjoint? LireAdjoint() => null;

    /// <summary>
    /// Lit la composition du match (m_controller.Setup.Entities) : nom affiché,
    /// numéro, équipe, gardien, titulaire ou remplaçant. Renvoie false si elle
    /// n'est pas encore prête (on réessaiera).
    /// </summary>
    private static bool LireEffectif(FMMatchUIComponent ecran, AgregateurCommentaire agregateur, StreamWriter? journal)
    {
        try
        {
            var entites = ecran.m_controller?.Setup?.Entities;
            if (entites == null || entites.Length == 0)
                return false;

            var effectif = new List<FicheEffectif>();
            for (int i = 0; i < entites.Length; i++)
            {
                var e = entites[i];
                if (e.kind != SI.Match.EntityKind.Player || e.uniqueID <= 0)
                    continue;
                string nom = Texte(e.billboardName);
                if (nom.Length == 0) nom = Texte(e.shirtName);
                effectif.Add(new FicheEffectif(
                    e.uniqueID, nom, e.shirtNumber, e.teamIndex == 1 ? 1 : 0,
                    Gardien: e.isWearingGoalKeeperKit, Titulaire: !e.isWearingTracksuit));
            }
            if (effectif.Count == 0)
                return false;
            agregateur.DefinirEffectif(effectif);
            // Les noms dans le journal : pour rejouer le match plus tard avec les vrais joueurs.
            foreach (var f in effectif)
                journal?.WriteLine($"# joueur;{f.Id};{f.Nom};{f.Numero};{(f.Equipe == 1 ? "E" : "D")};{(f.Gardien ? 1 : 0)};{(f.Titulaire ? 1 : 0)}");
            Plugin.Journal.LogInfo($"Feuille de match lue : {effectif.Count} joueurs.");
            return true;
        }
        catch (Exception e)
        {
            Plugin.Journal.LogWarning($"Feuille de match illisible : {e.Message}");
            return true; // on n'insiste pas : l'adjoint fonctionnera sans les noms
        }
    }

    private static string Texte(SI.Marshalling.BlittableString s)
    {
        try
        {
            string? t = s;
            return t?.Trim() ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }

    /// <summary>Pas encore lu (version 2).</summary>
    /// <summary>La date du match dans le jeu (lue dans la fiche du match), sinon null.</summary>
    public static DateTime? LireDateDuJeu() => _dateDuJeu;

    // ------------------------------------------------------------ fiche du match (noms, compétition, date)

    private const uint ChampLibelleMatch = 1464423249;
    private static string? _domicile, _exterieur, _competition;
    private static DateTime? _dateDuJeu;

    /// <summary>
    /// FM écrit au coup d'envoi une fiche du match dont le libellé est
    /// « FC Emmen vs FC Den Bosch - Keuken Kampioen Divisie - 1/11/2026 » (relevé avec l'espion) :
    /// les vrais noms (domicile, extérieur), la compétition et la date dans le jeu.
    /// </summary>
    internal static void ObserverFicheDuMatch(SI.Core.Record fiche)
    {
        try
        {
            if (!LireLibelle(fiche))
                foreach (var paire in fiche)
                    if (paire.Value?.Get()?.TryCast<SI.Core.Record>() is { } sous && LireLibelle(sous))
                        break;
            RechercheClassement.Observer(fiche);
            LecteurCentre.ObserverFiche(fiche);
        }
        catch (Exception)
        {
            // Jamais gêner le jeu.
        }
    }

    private static bool LireLibelle(SI.Core.Record fiche)
    {
        if (!fiche.ContainsKey(ChampLibelleMatch))
            return false;
        string texte = fiche[ChampLibelleMatch]?.AsString() ?? "";
        int vs = texte.IndexOf(" vs ", StringComparison.Ordinal);
        if (vs <= 0)
            return false;
        var morceaux = texte[(vs + 4)..].Split(" - ");
        string domicile = texte[..vs].Trim(), exterieur = morceaux[0].Trim();
        if (domicile == _domicile && exterieur == _exterieur)
            return true;
        _domicile = domicile;
        _exterieur = exterieur;
        _competition = morceaux.Length > 1 ? morceaux[1].Trim() : "";
        if (morceaux.Length > 2 && DateTime.TryParse(morceaux[^1].Trim(), System.Globalization.CultureInfo.GetCultureInfo("fr-FR"),
                System.Globalization.DateTimeStyles.None, out var date))
            _dateDuJeu = date;
        Plugin.Journal.LogInfo($"Match : {_domicile} - {_exterieur} ({_competition}, {_dateDuJeu?.ToString("dd/MM/yyyy") ?? "date inconnue"}).");
        return true;
    }

    /// <summary>Couleurs des maillots (configuration du match) : « #RRGGBB » fond et motif.</summary>
    private static string[] CouleursKit(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<SI.Match.CrowdKitSetup>? kits)
    {
        try
        {
            if (kits == null || kits.Length == 0)
                return new[] { "", "" };
            var k = kits[0];
            return new[] { Hex(k.shirtBackgroundColor), Hex(k.shirtForegroundColor) };
        }
        catch (Exception)
        {
            return new[] { "", "" };
        }
    }

    private static string Hex(UnityEngine.Color c) =>
        $"#{(int)Math.Round(Math.Clamp(c.r, 0, 1) * 255):X2}{(int)Math.Round(Math.Clamp(c.g, 0, 1) * 255):X2}{(int)Math.Round(Math.Clamp(c.b, 0, 1) * 255):X2}";

    /// <summary>Correction manuelle depuis l'application : on échange nous et l'adversaire.</summary>
    public static void InverserEquipes()
    {
        if (_session == null)
            return;
        _session.Agregateur.EquipesInversees = !_session.Agregateur.EquipesInversees;
        Plugin.Journal.LogWarning($"Équipes inversées à la main ({_session.Agregateur.EquipesInversees}).");
    }

    /// <summary>Met le match en pause (true) ou le relance (false), comme le bouton du jeu.</summary>
    public static bool MettreEnPause(bool pause)
    {
        var ecran = EcranDeMatch();
        if (ecran == null)
            return false;
        try
        {
            ecran.TogglePlayPause(!pause, false);
            return true;
        }
        catch (Exception e)
        {
            Plugin.Journal.LogError($"Pause impossible : {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Lecture / pause, exactement comme la barre espace dans FM (l'événement du jeu
    /// MatchTogglePlayPauseEvent) : demandé par la barre espace dans l'application.
    /// </summary>
    public static bool Basculer()
    {
        var ecran = EcranDeMatch();
        if (ecran == null)
            return false;
        try
        {
            var evt = new FM.Match.MatchTogglePlayPauseEvent();
            if (AppliquerConsignes.Evenements != null)
                AppliquerConsignes.Evenements.SendEvent(evt);
            else
                ecran.OnTogglePlayPause(evt);
            return true;
        }
        catch (Exception e)
        {
            Plugin.Journal.LogError($"Lecture/pause impossible : {e.Message}");
            return false;
        }
    }

    /// <summary>Événements jamais classés (journal de diagnostic, pour améliorer la lecture).</summary>
    public static IReadOnlyDictionary<string, int>? NonClasses => _session?.Agregateur.NonClasses;

    // ----------------------------------------------------------------------

    /// <summary>
    /// Journal brut des événements (BepInEx\AdjointFM-matchs) : sert à affiner la
    /// lecture du commentaire et à recalibrer les seuils avec de vrais matchs.
    /// </summary>
    private static StreamWriter? OuvrirJournal(string matchId)
    {
        try
        {
            string dossier = Path.Combine(Paths.BepInExRootPath, "AdjointFM-matchs");
            Directory.CreateDirectory(dossier);
            var journal = new StreamWriter(Path.Combine(dossier, $"{DateTime.Now:yyyyMMdd-HHmmss}-{matchId}.txt")) { AutoFlush = true };
            journal.WriteLine("minute;timeslice;evenement;joueurs;equipes(D=domicile,E=exterieur)");
            return journal;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void FermerJournal()
    {
        var s = _session;
        if (s?.Journal == null)
            return;
        try
        {
            s.Journal.WriteLine("# Événements non classés : " +
                string.Join(", ", s.Agregateur.NonClasses.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
            s.Journal.Dispose();
        }
        catch (Exception)
        {
            // Rien de grave.
        }
        s.Journal = null;
    }

    private static FMMatchUIComponent? EcranDeMatch()
    {
        if (_ecranDeMatch != null && !_ecranDeMatch.WasCollected && _ecranDeMatch.isActiveAndEnabled)
            return _ecranDeMatch;

        _ecranDeMatch = null;
        if (UnityEngine.Time.unscaledTime < _prochaineRecherche)
            return null;
        _prochaineRecherche = UnityEngine.Time.unscaledTime + 1f;

        var objet = UnityEngine.Object.FindFirstObjectByType(Il2CppType.Of<FMMatchUIComponent>());
        _ecranDeMatch = objet?.TryCast<FMMatchUIComponent>();
        _identifiantEcran = null;
        if (_ecranDeMatch != null)
            Plugin.Journal.LogInfo("Écran de match trouvé.");
        return _ecranDeMatch;
    }

    private static string IdentifiantMatch(FMMatchUIComponent ecran)
    {
        // Calculé une fois par écran de match (un nouveau match = un nouvel écran).
        return _identifiantEcran ??= CalculerIdentifiant(ecran);
    }

    private static string CalculerIdentifiant(FMMatchUIComponent ecran)
    {
        try
        {
            var controleur = ecran.m_controller;
            if (controleur?.MatchInterface != null)
                return $"fm-{controleur.MatchInterface.GetMatchUniqueIds(controleur.MatchHandle).matchUniqueId}";
        }
        catch (Exception)
        {
            // On se rabat sur l'identifiant de l'objet ci-dessous.
        }
        return $"fm-ui-{ecran.GetInstanceID()}";
    }

    private static EvenementBrut Convertir(MatchCommentaryEvent e)
    {
        var ids = e.PlayerUniqueIDs;
        int n = ids?.Length ?? 0;
        var joueurs = new int[n];
        var exterieur = new bool[n];
        int equipes = (byte)(sbyte)e.PlayerTeams; // bit i = le joueur i joue à l'extérieur
        for (int i = 0; i < n; i++)
        {
            joueurs[i] = ids![i];
            exterieur[i] = (equipes & (1 << i)) != 0;
        }
        return new EvenementBrut(e.TimeSlice, e.CommentaryEventID.ToString(), joueurs, exterieur);
    }
}
