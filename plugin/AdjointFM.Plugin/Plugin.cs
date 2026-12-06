using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using AdjointFM.Core.Match;
using AdjointFM.Protocole;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using UnityEngine;

namespace AdjointFM.Plugin;

/// <summary>
/// Point d'entrée BepInEx. Au chargement :
/// ajoute un composant qui, pendant les matchs, envoie l'état du match à
///     l'application de l'adjoint et applique les pauses qu'elle demande.
/// </summary>
[BepInPlugin(Identifiant, "AdjointFM", Version)]
public sealed class Plugin : BasePlugin
{
    public const string Identifiant = "fr.adjointfm.plugin";
    public const string Version = "0.9.3";

    internal static ManualLogSource Journal { get; private set; } = null!;

    /// <summary>
    /// Les relevés de recherche (fichiers AdjointFM-espion.txt, -centre-donnees.txt, -classement.txt).
    /// Coupés par défaut ; à rallumer dans BepInEx\config\fr.adjointfm.plugin.cfg (Espions = true) pour les tests.
    /// </summary>
    internal static bool Espions { get; private set; }

    public override void Load()
    {
        Journal = Log;
        Espions = Config.Bind("Recherche", "Espions", false,
            "true : le mod note ce qu'il lit dans FM (AdjointFM-espion.txt, AdjointFM-centre-donnees.txt, AdjointFM-classement.txt) pour les tests. false : rien n'est noté.").Value;
        // L'exploration des classes du jeu n'est plus nécessaire (faite à partir du dossier interop).
        // Pour la relancer après une mise à jour de FM27 :
        // Explorateur.LancerEnArrierePlan(Path.Combine(Paths.BepInExRootPath, "AdjointFM-exploration.txt"));
        AddComponent<ComportementAdjoint>();
        EspionConsignes.Installer();
        Log.LogInfo($"AdjointFM {Version} chargé{(Espions ? " (espions allumés)" : "")}.");
    }
}

/// <summary>Tourne dans la boucle de Unity, sur le fil principal du jeu.</summary>
public sealed class ComportementAdjoint : MonoBehaviour
{
    private ClientCompagnon? _client;
    private static ClientCompagnon? _clientActuel;
    private float _prochaineLecture;
    private int _derniereMinute = -1;
    private bool _finEnvoyee;
    private string? _matchId;
    private string? _dernierMatchId;
    private float _prochainCentre;
    private bool _erreurSignalee;

    public ComportementAdjoint(IntPtr pointeur) : base(pointeur) { }

    private void Start()
    {
        _client = new ClientCompagnon(ProtocoleJson.PortParDefaut);
        _client.Demarrer();
        _clientActuel = _client;
        BulleEnJeu.QuandAppliquer = Appliquer;
        AgregateurCommentaire.PosteDe = AppliquerConsignes.PosteDe;
    }

    private void Update()
    {
        if (_client == null)
            return;

        // Ordres de l'application (pause / reprise).
        while (_client.Recus.TryDequeue(out var ordre))
        {
            if (ordre.Type == "pause") LecteurFM.MettreEnPause(true);
            else if (ordre.Type == "reprise") LecteurFM.MettreEnPause(false);
            else if (ordre.Type == "basculer") LecteurFM.Basculer();
            else if (ordre.Type == "inverser") LecteurFM.InverserEquipes();
            else if (ordre.Type == "bulle") BulleEnJeu.Afficher(ordre);
            else if (ordre.Type == "fermer-bulle") BulleEnJeu.Fermer();
            else if (ordre.Type == "appliquer" && ordre.Actions is { Count: > 0 } actions) Appliquer(actions[0]);
        }

        // La bulle de l'adjoint dans le jeu (affichage, durée).
        BulleEnJeu.Actualiser(LecteurFM.EcranActuel);

        // Lecture du match 4 fois par seconde (temps réel, même si le jeu est en pause).
        if (Time.unscaledTime < _prochaineLecture)
            return;
        _prochaineLecture = Time.unscaledTime + 0.25f;

        EtatMatch? etat;
        try
        {
            etat = LecteurFM.LireEtat();
        }
        catch (Exception e)
        {
            if (!_erreurSignalee)
                Plugin.Journal.LogError($"Lecture du match impossible : {e}");
            _erreurSignalee = true;
            return;
        }

        // L'espion du centre de données note la minute du match sur chaque relevé.
        EspionCentreDeDonnees.MinuteDuMatch = etat == null ? -1 : etat.Minute;

        if (etat != null && etat.MatchId != _dernierMatchId)
        {
            // Nouveau match : le classement d'avant le coup d'envoi est figé.
            LecteurCentre.NouveauMatch();
            EspionCentreDeDonnees.OublierComposants();
        }
        EnvoyerCentre(etat);

        if (etat == null)
        {
            if (_matchId != null)
                _client.Envoyer(new MessageProtocole { Type = "fin", MatchId = _matchId });
            _matchId = null;
            return;
        }

        if (etat.MatchId != _matchId)
        {
            _matchId = etat.MatchId;
            _dernierMatchId = etat.MatchId;
            _derniereMinute = -1;
            _finEnvoyee = false;
            AppliquerConsignes.NouveauMatch();
            _client.Envoyer(new MessageProtocole
            {
                Type = "debut",
                MatchId = etat.MatchId,
                Date = LecteurFM.LireDateDuJeu(),
                Adjoint = LecteurFM.LireAdjoint(),
                Texte = $"AdjointFM {Plugin.Version}",
            });
        }

        // Une nouvelle minute, ou le coup de sifflet final (qui arrive sans changer de minute).
        if (etat.Minute > _derniereMinute || (etat.Termine && !_finEnvoyee))
        {
            _derniereMinute = Math.Max(_derniereMinute, etat.Minute);
            _finEnvoyee = etat.Termine;
            _client.Envoyer(new MessageProtocole { Type = "etat", Etat = etat, Date = LecteurFM.LireDateDuJeu() });
        }
    }

    /// <summary>
    /// Toutes les deux secondes : ce que le centre de données de FM a montré pour ce match (classement,
    /// xG, zones d'action, passes, positions) part vers l'application. Après le coup de sifflet, on continue
    /// pour le dernier match (la carte des passes s'ouvre souvent après le match).
    /// </summary>
    private void EnvoyerCentre(EtatMatch? etat)
    {
        if (Time.unscaledTime < _prochainCentre)
            return;
        _prochainCentre = Time.unscaledTime + 2f;
        try
        {
            if (etat != null)
            {
                LecteurCentre.Domicile = etat.Domicile;
                LecteurCentre.NomNous = etat.Nous.Nom;
                LecteurCentre.NomEux = etat.Adversaire.Nom;
                LecteurCentre.Equipes(etat.Nous.Joueurs.Select(j => j.Id), etat.Adversaire.Joueurs.Select(j => j.Id));
            }
            EspionCentreDeDonnees.Relire();
            string? match = etat?.MatchId ?? _dernierMatchId;
            if (match != null && LecteurCentre.Prendre() is { } centre)
                _client.Envoyer(new MessageProtocole { Type = "centre", MatchId = match, Centre = centre });
        }
        catch (Exception e)
        {
            Plugin.Journal.LogWarning($"Centre de données : {e.Message}");
        }
    }

    /// <summary>Bouton « Appliquer » (dans l'application ou dans la bulle) : on l'envoie à FM et on répond.</summary>
    private static void Appliquer(AdjointFM.Core.Consignes.ConsigneFM consigne)
    {
        string resultat = AppliquerConsignes.Appliquer(consigne);
        _clientActuel?.Envoyer(new MessageProtocole { Type = "resultat", Titre = consigne.Libelle, Texte = resultat });
    }

    private void OnDestroy() => _client?.Dispose();
}

/// <summary>
/// Connexion à l'application de l'adjoint (127.0.0.1). Se reconnecte toute
/// seule si l'application est lancée après le jeu. Ne bloque jamais le jeu.
/// </summary>
internal sealed class ClientCompagnon : IDisposable
{
    private readonly int _port;
    private readonly CancellationTokenSource _arret = new();
    private readonly BlockingCollection<string> _aEnvoyer = new(boundedCapacity: 500);

    public ClientCompagnon(int port) => _port = port;

    public ConcurrentQueue<MessageProtocole> Recus { get; } = new();

    public void Demarrer() => new Thread(Boucle) { IsBackground = true, Name = "AdjointFM" }.Start();

    /// <summary>Si l'application n'est pas là, le message est simplement perdu.</summary>
    public void Envoyer(MessageProtocole message) => _aEnvoyer.TryAdd(ProtocoleJson.Ecrire(message));

    private void Boucle()
    {
        while (!_arret.IsCancellationRequested)
        {
            try
            {
                using var client = new TcpClient();
                client.Connect("127.0.0.1", _port);
                Plugin.Journal.LogInfo("Connecté à l'application de l'adjoint.");
                var flux = client.GetStream();
                using var ecrivain = new StreamWriter(flux, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                using var lecteur = new StreamReader(flux, Encoding.UTF8);

                var lecture = new Thread(() =>
                {
                    try
                    {
                        string? ligne;
                        while ((ligne = lecteur.ReadLine()) != null)
                            if (ProtocoleJson.Lire(ligne) is { } m)
                                Recus.Enqueue(m);
                    }
                    catch (Exception)
                    {
                        // Connexion fermée.
                    }
                }) { IsBackground = true };
                lecture.Start();

                while (!_arret.IsCancellationRequested && client.Connected && lecture.IsAlive)
                {
                    if (_aEnvoyer.TryTake(out var ligne, 500, _arret.Token))
                        ecrivain.WriteLine(ligne);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                // Application pas encore lancée : on vide la file et on réessaie.
                while (_aEnvoyer.TryTake(out _)) { }
            }
            Thread.Sleep(2000);
        }
    }

    public void Dispose() => _arret.Cancel();
}
