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
/// Pas encore lus (version 2, il faut FM.UI.dll intact) : noms et postes des
/// joueurs, condition physique, notes, attributs de l'adjoint, date de la partie.
/// </summary>
internal static class LecteurFM
{
    private static FMMatchUIComponent? _ecranDeMatch;
    private static string? _identifiantEcran;
    private static float _prochaineRecherche;
    private static Session? _session;

    private sealed class Session
    {
        public Session(string matchId) => MatchId = matchId;
        public string MatchId { get; }
        public AgregateurCommentaire Agregateur { get; } = new();
        public int ProchainIndex;
        public int DerniereHorloge = int.MinValue;
        public int Minute = -1;
        public EtatMatch? Dernier;
        public StreamWriter? Journal;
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
        if (ralenti || !ecran.IsInLiveMatchPlayback())
            return s.Dernier;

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
        s.Dernier = s.Agregateur.Photo(matchId, Math.Max(0, s.Minute), horloge.ToString(),
            frame.HomeGoals, frame.AwayGoals, nousExterieur);
        return s.Dernier;
    }

    /// <summary>Pas encore lu (version 2).</summary>
    public static ProfilAdjoint? LireAdjoint() => null;

    /// <summary>Pas encore lu (version 2).</summary>
    public static DateTime? LireDateDuJeu() => null;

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
