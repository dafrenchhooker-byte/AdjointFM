using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Match;
using AdjointFM.Core.Messages;
using AdjointFM.Core.Pilotage;
using AdjointFM.Core.Simulation;
using AdjointFM.Core.Suivi;
using AdjointFM.Protocole;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace AdjointFM.Compagnon;

/// <summary>
/// La fenêtre de l'adjoint, toujours au premier plan. Deux sources possibles :
/// un match simulé (démo, sans le jeu) ou FM27 via le plugin.
/// </summary>
public sealed class FenetreAdjoint : Window
{
    private static readonly IBrush Fond = Brush.Parse("#16181D");
    private static readonly IBrush FondCarte = Brush.Parse("#20232B");
    private static readonly IBrush TexteDiscret = Brush.Parse("#9AA0AA");
    private static readonly IBrush CouleurInfo = Brush.Parse("#4C8BF5");
    private static readonly IBrush CouleurImportant = Brush.Parse("#F5A524");
    private static readonly IBrush CouleurUrgent = Brush.Parse("#E5484D");

    private readonly ConfigurationCompagnon _config;
    private readonly ServeurJeu _serveur = new();

    private readonly ComboBox _choixSource = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _choixScenario = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _choixSensibilite = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumericUpDown _noteDemo = new() { Minimum = 1, Maximum = 20, Increment = 1, FormatString = "0" };
    private readonly Button _boutonDemarrer = new() { Content = "Démarrer", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _optionsDemo = new() { Spacing = 6 };
    private readonly TextBlock _tableau = new() { FontSize = 22, FontWeight = FontWeight.Bold, Text = "—" };
    private readonly TextBlock _statut = new() { Foreground = TexteDiscret, TextWrapping = TextWrapping.Wrap };
    private readonly Border _banniere = new();
    private readonly Expander _panneauReglages = new() { Header = "Réglages", IsExpanded = true, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _messages = new() { Spacing = 8 };

    private AdjointEnMatch? _adjoint;
    private string? _matchId;
    private int _derniereMinute = -1;
    private DispatcherTimer? _horlogeDemo;
    private IEnumerator<EtatMatch>? _matchDemo;
    private StreamWriter? _enregistrement;
    private readonly MemoireJoueurs _memoire = MemoireFichier.Charger();

    /// <summary>L'historique de tous les matchs (historique.json) : la matière de l'adjoint d'après-match.</summary>
    private readonly HistoriqueMatchs _historique = HistoriqueFichier.Charger();

    // Le mode « Après-match » : le plan du prochain match, la page de débrief, la vue de l'application.
    private readonly PlanDuMatch _plan = PlanDuMatch.Charger();
    private readonly ServeurDebrief _serveurDebrief;
    private readonly VueApresMatch _vueApres;
    private readonly Control _vueMatch;
    private readonly Button _modeMatch = new() { Content = "En match", Padding = new Thickness(14, 6), FontWeight = FontWeight.SemiBold };
    private readonly Button _modeApres = new() { Content = "Après-match", Padding = new Thickness(14, 6), FontWeight = FontWeight.SemiBold };
    private readonly StackPanel _planEnMatch = new() { Spacing = 6 };
    private readonly List<ConseilDonne> _conseilsDuMatch = new();
    private readonly List<string> _consignesAppliquees = new();

    /// <summary>Le panneau de fin de match, avec le bouton « Passer au prochain match ».</summary>
    private readonly Border _finDeMatch = new();
    private readonly TextBlock _finTexte = new() { TextWrapping = TextWrapping.Wrap, FontSize = 14 };
    private readonly TextBlock _finTitre = new() { FontSize = 17, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap };
    private readonly Visages _visages = new();
    private readonly CarteMessage _cartes;
    private EtatMatch? _dernierEtat;
    private DateTime _dateDuMatch = DateTime.Today;
    private bool _matchDuJeu;
    private ProfilAdjoint? _profilActuel;

    public FenetreAdjoint(ConfigurationCompagnon config, bool ouvrirApresMatch = false)
    {
        _config = config;
        _cartes = new CarteMessage(_visages);
        _visages.IndexerEnArrierePlan(_config.DossierVisages);
        Title = "Adjoint FM";
        try
        {
            Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://AdjointFM/Assets/adjoint-256.png")));
        }
        catch (Exception)
        {
            // Sans icône, la fenêtre marche quand même.
        }
        Width = 460;
        Height = 760;
        MinWidth = 360;
        Topmost = true;
        Background = Fond;

        _choixSource.ItemsSource = new[] { "Démo (sans le jeu)", "FM27 (plugin)" };
        _choixSource.SelectedIndex = _config.DemarrerEnDemo ? 0 : 1; // FM27 par défaut
        _optionsDemo.IsVisible = _config.DemarrerEnDemo;
        _choixSource.SelectionChanged += (_, _) =>
        {
            _optionsDemo.IsVisible = _choixSource.SelectedIndex == 0;
            _config.DemarrerEnDemo = _choixSource.SelectedIndex == 0;
            _config.Sauvegarder();
        };

        _choixScenario.ItemsSource = Scenarios.Tous.Select(s => s.Nom).ToList();
        _choixScenario.SelectedIndex = 1;

        _choixSensibilite.ItemsSource = new[] { "Discret (pause si urgent)", "Normal", "Bavard" };
        _choixSensibilite.SelectedIndex = (int)_config.Sensibilite;
        _choixSensibilite.SelectionChanged += (_, _) =>
        {
            _config.Sensibilite = (Sensibilite)Math.Max(0, _choixSensibilite.SelectedIndex);
            _config.Sauvegarder();
        };

        _noteDemo.Value = _config.NoteAdjointDemo;
        _boutonDemarrer.Click += (_, _) => Demarrer();

        _optionsDemo.Children.Add(Etiquette("Scénario"));
        _optionsDemo.Children.Add(_choixScenario);
        _optionsDemo.Children.Add(Etiquette("Note de l'adjoint (1 à 20)"));
        _optionsDemo.Children.Add(_noteDemo);

        var reprendre = new Button { Content = "Reprendre le match", HorizontalAlignment = HorizontalAlignment.Right };
        reprendre.Click += (_, _) => Reprendre();
        var prochain = new Button
        {
            Content = "Passer au prochain match  →",
            FontWeight = FontWeight.Bold,
            Padding = new Thickness(14, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        prochain.Click += (_, _) => PasserAuProchainMatch();
        var voirDebrief = new Button { Content = "Voir le débrief", Padding = new Thickness(14, 8) };
        voirDebrief.Click += (_, _) => { MemoriserLeMatch(); _vueApres.Actualiser(); ChangerDeMode(apres: true); };
        _finDeMatch.Background = Brush.Parse("#1F2A3D");
        _finDeMatch.BorderBrush = Brush.Parse("#3B82F6");
        _finDeMatch.BorderThickness = new Thickness(0, 0, 0, 3);
        _finDeMatch.CornerRadius = new CornerRadius(8);
        _finDeMatch.Padding = new Thickness(14, 12);
        _finDeMatch.IsVisible = false;
        _finDeMatch.Child = new StackPanel
        {
            Spacing = 8,
            Children = { _finTitre, _finTexte, new WrapPanel { Children = { prochain, new Border { Width = 8 }, voirDebrief } } },
        };

        _banniere.Background = CouleurUrgent;
        _banniere.CornerRadius = new CornerRadius(6);
        _banniere.Padding = new Thickness(10);
        _banniere.IsVisible = false;
        _banniere.Child = new DockPanel
        {
            Children =
            {
                Ancrer(reprendre, Dock.Right),
                new TextBlock
                {
                    Text = "⏸  L'adjoint a mis le match en pause",
                    FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                },
            },
        };

        var opacite = new Slider { Minimum = 0.3, Maximum = 1.0, Value = Math.Clamp(_config.Opacite, 0.3, 1.0) };
        Opacity = opacite.Value;
        opacite.PropertyChanged += (_, e) =>
        {
            if (e.Property != Slider.ValueProperty) return;
            Opacity = opacite.Value;
            _config.Opacite = Math.Round(opacite.Value, 2);
            _config.Sauvegarder();
        };

        var bulle = new CheckBox
        {
            Content = "Afficher aussi les messages dans le jeu (bulle)",
            IsChecked = _config.BulleDansLeJeu,
        };
        bulle.IsCheckedChanged += (_, _) =>
        {
            _config.BulleDansLeJeu = bulle.IsChecked == true;
            _config.Sauvegarder();
            if (!_config.BulleDansLeJeu && _matchDuJeu)
                _serveur.Envoyer(new MessageProtocole { Type = "fermer-bulle" });
        };

        var inverser = new Button { Content = "Inverser les équipes (si l'adjoint confond nous et eux)", HorizontalAlignment = HorizontalAlignment.Stretch };
        inverser.Click += (_, _) => InverserEquipes();

        var reglages = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                Etiquette("Source"), _choixSource,
                _optionsDemo,
                Etiquette("Sensibilité"), _choixSensibilite,
                Etiquette("Transparence de la fenêtre"), opacite,
                ReglagesMonAdjoint(),
                bulle,
                _boutonDemarrer,
                inverser,
            },
        };

        _panneauReglages.Content = reglages;
        var haut = new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(14, 14, 14, 6),
            Children =
            {
                _panneauReglages,
                _tableau,
                _finDeMatch,
                _banniere,
            },
        };

        haut.Children.Insert(2, _planEnMatch);
        _vueMatch = new DockPanel
        {
            Children =
            {
                Ancrer(haut, Dock.Top),
                new ScrollViewer { Padding = new Thickness(14, 0, 14, 0), Content = _messages },
            },
        };

        _serveurDebrief = new ServeurDebrief(_plan, _visages);
        _serveurDebrief.Demarrer();
        _vueApres = new VueApresMatch(_historique, _plan, _serveurDebrief, NiveauDuMatch, AdjointDuMatch);
        _vueApres.Racine.IsVisible = false;
        _plan.Change += () => Dispatcher.UIThread.Post(AfficherPlanEnMatch);
        _modeMatch.Click += (_, _) => ChangerDeMode(apres: false);
        _modeApres.Click += (_, _) => ChangerDeMode(apres: true);

        var barreModes = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(14, 12, 14, 0),
            Children = { _modeMatch, _modeApres },
        };
        Content = new DockPanel
        {
            Children =
            {
                Ancrer(barreModes, Dock.Top),
                Ancrer(new Border { Padding = new Thickness(14, 6, 14, 10), Child = _statut }, Dock.Bottom),
                new Panel { Children = { _vueMatch, _vueApres.Racine } },
            },
        };

        _serveur.MessageRecu += (message, ligne) => Dispatcher.UIThread.Post(() => RecevoirDuJeu(message, ligne));
        _serveur.ConnexionChangee += connecte => Dispatcher.UIThread.Post(() =>
            _statut.Text = connecte ? "FM27 connecté." : "En attente de FM27 (le plugin doit être installé)…");

        _statut.Text = "Choisis une source puis « Démarrer ».";

        // Les matchs déjà joués (enregistrements de l'application) rejoignent l'historique.
        int importes = ImportMatchs.Importer(_historique, _memoire, _config.ProfilDeMonAdjoint);
        if (importes > 0)
            HistoriqueFichier.Sauvegarder(_historique);
        _vueApres.Actualiser();
        AfficherPlanEnMatch();
        ChangerDeMode(apres: ouvrirApresMatch);

        // Barre espace dans l'application = barre espace dans FM (lecture / pause du match).
        // Interceptée avant les boutons (sinon l'espace « clique » le bouton qui a le focus).
        AddHandler(KeyDownEvent, ToucheEspace, RoutingStrategies.Tunnel);

        // FM27 est la source par défaut : on se met tout de suite en attente du jeu.
        if (!_config.DemarrerEnDemo)
            Dispatcher.UIThread.Post(Demarrer);

        Closed += (_, _) =>
        {
            // Fermer l'application en fin de match ne perd pas le match.
            if (_dernierEtat != null && (_dernierEtat.Termine || _dernierEtat.Minute >= 85))
                MemoriserLeMatch();
            _serveurDebrief.Dispose();
            _serveur.Dispose();
            _enregistrement?.Dispose();
        };
    }

    // ------------------------------------------------------------ démarrage

    private void Demarrer()
    {
        ArreterDemo();
        _messages.Children.Clear();
        _banniere.IsVisible = false;
        _panneauReglages.IsExpanded = false;

        if (_choixSource.SelectedIndex == 0)
            DemarrerDemo();
        else
            AttendreLeJeu();
    }

    private void DemarrerDemo()
    {
        var scenario = Scenarios.Tous[Math.Max(0, _choixScenario.SelectedIndex)];
        int note = (int)(_noteDemo.Value ?? 12);
        _config.NoteAdjointDemo = note;
        _config.Sauvegarder();

        var date = DateTime.Today;
        _matchId = $"demo-{DateTime.Now.Ticks}";
        _adjoint = NouvelAdjoint(ConfigurationCompagnon.ProfilUniforme($"Adjoint ({note})", note, date), date, _matchId, memoire: null);
        _matchDuJeu = false;
        _derniereMinute = -1;
        _matchDemo = GenerateurMatch.Jouer(scenario, (ulong)DateTime.Now.Ticks, _matchId).GetEnumerator();

        _horlogeDemo = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.0 / Math.Max(0.1, _config.MinutesDeJeuParSeconde)) };
        _horlogeDemo.Tick += (_, _) => MinuteDemo();
        _horlogeDemo.Start();
        _statut.Text = $"Démo : « {scenario.Nom} ». {scenario.Description}";
    }

    private void MinuteDemo()
    {
        if (_matchDemo == null || !_matchDemo.MoveNext())
        {
            ArreterDemo();
            _statut.Text = "Fin du match (démo).";
            return;
        }
        Traiter(_matchDemo.Current);
    }

    private void ArreterDemo()
    {
        _horlogeDemo?.Stop();
        _horlogeDemo = null;
    }

    private void AttendreLeJeu()
    {
        try
        {
            _serveur.Demarrer(_config.Port);
            _statut.Text = "En attente de FM27 (le plugin doit être installé)…";
        }
        catch (Exception e)
        {
            _statut.Text = $"Impossible d'écouter le port {_config.Port} : {e.Message}";
        }
    }

    // --------------------------------------------------------- données du jeu

    private void RecevoirDuJeu(MessageProtocole message, string ligne)
    {
        switch (message.Type)
        {
            case "debut":
                var date = message.Date ?? DateTime.Today;
                var profil = _config.ProfilDeMonAdjoint(date); // l'adjoint saisi dans les réglages
                NouveauMatchDuJeu(message.MatchId ?? $"fm-{DateTime.Now.Ticks}", profil, date);
                _statut.Text = $"Match en cours. Adjoint : {profil.Nom}.";
                break;

            case "etat" when message.Etat != null:
                if (_adjoint == null || message.Etat.MatchId != _matchId)
                {
                    var aujourdhui = message.Date ?? DateTime.Today;
                    NouveauMatchDuJeu(message.Etat.MatchId,
                        _config.ProfilDeMonAdjoint(aujourdhui), aujourdhui);
                }
                Traiter(AvecCentre(message.Etat));
                break;

            case "centre" when message.Centre != null && !string.IsNullOrEmpty(message.MatchId):
                RecevoirCentre(message.MatchId!, message.Centre);
                break;

            case "resultat":
                ResultatConsigne(message);
                break;

            case "fin":
                var resume = MemoriserLeMatch();
                if (resume != null)
                    AfficherFinDeMatch(resume);
                _statut.Text = $"Fin du match. Mémoire : {_memoire.Joueurs.Count} joueurs suivis, {_historique.Matchs.Count} matchs dans l'historique.";
                _enregistrement?.Dispose();
                _enregistrement = null;
                break;
        }

        if (_config.EnregistrerMatchs && _enregistrement != null)
            _enregistrement.WriteLine(ligne);
    }

    /// <summary>Ce que le centre de données de FM a montré, par match (classement, xG, zones, passes).</summary>
    private readonly Dictionary<string, AdjointFM.Core.Centre.DonneesCentre> _centres = new();

    private EtatMatch AvecCentre(EtatMatch etat) =>
        _centres.TryGetValue(etat.MatchId, out var centre) ? etat with { Centre = Redresse(centre, etat) } : etat;

    private static AdjointFM.Core.Centre.DonneesCentre Redresse(AdjointFM.Core.Centre.DonneesCentre centre, EtatMatch etat) =>
        centre.Redresser(etat.Nous.Joueurs.Select(j => j.Numero), etat.Adversaire.Joueurs.Select(j => j.Numero));

    /// <summary>
    /// Le plugin a lu du nouveau dans le centre de données : on le garde pour l'adjoint en match et,
    /// si le match est déjà dans l'historique (carte des passes ouverte après le match), on l'y ajoute.
    /// </summary>
    private void RecevoirCentre(string matchId, AdjointFM.Core.Centre.DonneesCentre recu)
    {
        var centre = (_centres.TryGetValue(matchId, out var ancien) ? ancien : new AdjointFM.Core.Centre.DonneesCentre()).Avec(recu);
        _centres[matchId] = centre;
        if (_dernierEtat != null && _dernierEtat.MatchId == matchId)
        {
            _dernierEtat = AvecCentre(_dernierEtat);
            return;
        }
        var deja = _historique.Matchs.FirstOrDefault(m => m.MatchId == matchId);
        if (deja != null && _historique.AjouterCentre(matchId, centre.Redresser(
                deja.Joueurs.Where(j => j.Camp == Camp.Nous).Select(j => j.Numero),
                deja.Joueurs.Where(j => j.Camp == Camp.Adversaire).Select(j => j.Numero))))
        {
            HistoriqueFichier.Sauvegarder(_historique);
            _vueApres.Actualiser();
        }
    }

    private void NouveauMatchDuJeu(string matchId, ProfilAdjoint profil, DateTime date)
    {
        // Un match précédent sans « fin » (jeu fermé) mais presque terminé : on le garde quand même.
        if (_dernierEtat != null && _dernierEtat.Minute >= 85)
            MemoriserLeMatch();
        _matchId = matchId;
        _dateDuMatch = date;
        _matchDuJeu = true;
        _dernierEtat = null;
        _profilActuel = profil;
        _adjoint = NouvelAdjoint(profil, date, matchId, _memoire);
        _derniereMinute = -1;
        _messages.Children.Clear();
        _conseilsDuMatch.Clear();
        _consignesAppliquees.Clear();
        _finDeMatch.IsVisible = false;

        _enregistrement?.Dispose();
        _enregistrement = null;
        if (_config.EnregistrerMatchs)
        {
            try
            {
                string dossier = Path.Combine(AppContext.BaseDirectory, "matchs");
                Directory.CreateDirectory(dossier);
                string nom = string.Concat(matchId.Where(c => char.IsLetterOrDigit(c) || c == '-'));
                _enregistrement = new StreamWriter(Path.Combine(dossier, $"{DateTime.Now:yyyyMMdd-HHmmss}-{nom}.jsonl")) { AutoFlush = true };
            }
            catch (Exception)
            {
                _enregistrement = null;
            }
        }
    }

    /// <summary>
    /// L'adjoint confond les deux équipes : on demande au plugin d'échanger, et
    /// l'adjoint repart de zéro pour ce match (son historique était à l'envers).
    /// </summary>
    private void InverserEquipes()
    {
        if (!_matchDuJeu || _adjoint == null || _matchId == null)
        {
            _statut.Text = "L'inversion ne sert que pendant un match de FM27.";
            return;
        }
        _serveur.Envoyer(MessageProtocole.Inverser);
        var profil = _profilActuel ?? _config.ProfilDeMonAdjoint(_dateDuMatch);
        _adjoint = NouvelAdjoint(profil, _dateDuMatch, _matchId, _memoire);
        _derniereMinute = -1;
        _statut.Text = "Équipes inversées : l'adjoint reprend son analyse.";
    }

    /// <summary>
    /// Le texte de la bulle dans le jeu : explicite (qui, sa note, pourquoi), sans être un pavé.
    /// </summary>
    private static string TexteCourt(MessageAdjoint m)
    {
        static string Note(JoueurCite j) => j.Note is { } n ? $" ({n.ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"))})" : "";
        static string Pourquoi(JoueurCite j) => j.Details.Count > 0 ? " : " + string.Join(", ", j.Details) : "";

        var morceaux = new List<string>();
        if (m.Verdict != null)
            morceaux.Add(m.Verdict + ".");
        if (m.Joueurs.Count == 1 && m.Verdict == null)
        {
            // Un seul joueur : son nom, sa note et ce qui la justifie, puis l'explication.
            var j = m.Joueurs[0];
            morceaux.Add($"{j.Nom}{Note(j)}{Pourquoi(j)}.");
            if (!string.IsNullOrWhiteSpace(m.Accroche)) morceaux.Add(m.Accroche!);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(m.Accroche)) morceaux.Add(m.Accroche!);
            foreach (var groupe in m.Joueurs.GroupBy(j => j.Groupe))
            {
                string noms = string.Join(", ", groupe.Select(j => j.Nom + Note(j)));
                morceaux.Add(groupe.Key.Length > 0 ? $"{groupe.Key} : {noms}." : noms + ".");
            }
        }
        return morceaux.Count > 0 ? string.Join(" ", morceaux) : m.Texte;
    }

    private AdjointEnMatch NouvelAdjoint(ProfilAdjoint profil, DateTime date, string matchId, MemoireJoueurs? memoire) =>
        new(profil, date, matchId, ReglagesAdjoint.Pour(_config.Sensibilite),
            _config.Detection, _config.Diagnostic, _config.Fiabilite, memoire);

    /// <summary>Garde les performances du match dans la mémoire de l'adjoint (matchs du jeu seulement).</summary>
    /// <summary>
    /// Range le match dans la mémoire des joueurs (memoire.json) et dans l'historique
    /// des matchs (historique.json). Une seule fois par match.
    /// </summary>
    private ResumeMatch? MemoriserLeMatch()
    {
        if (!_matchDuJeu || _dernierEtat == null)
            return null;
        _memoire.EnregistrerMatch(_dernierEtat, _dateDuMatch);
        MemoireFichier.Sauvegarder(_memoire);
        var resume = _historique.Enregistrer(_dernierEtat, _dateDuMatch, _conseilsDuMatch, _consignesAppliquees, _profilActuel);
        HistoriqueFichier.Sauvegarder(_historique);
        _dernierEtat = null;
        _vueApres.Actualiser();
        return resume;
    }

    // ------------------------------------------------------------ modes et plan

    private static readonly IBrush ModeActif = Brush.Parse("#3B82F6");

    private void ChangerDeMode(bool apres)
    {
        _vueMatch.IsVisible = !apres;
        _vueApres.Racine.IsVisible = apres;
        _modeMatch.Background = apres ? Brushes.Transparent : ModeActif;
        _modeApres.Background = apres ? ModeActif : Brushes.Transparent;
        if (apres)
            _vueApres.Actualiser();
    }

    /// <summary>Le niveau de l'adjoint du match (ses attributs lus dans FM, sinon la note des réglages).</summary>
    private AdjointFM.Core.ApresMatch.NiveauAdjoint NiveauDuMatch(ResumeMatch m) =>
        AdjointFM.Core.ApresMatch.AdjointApresMatch.NiveauDe(
            AdjointDuMatch(m));

    /// <summary>
    /// L'adjoint d'un match : celui enregistré avec le match, sauf les anciens matchs
    /// (adjoint générique, avant les réglages) qui prennent l'adjoint actuel.
    /// </summary>
    private ProfilAdjoint AdjointDuMatch(ResumeMatch m) =>
        m.Adjoint != null && m.Adjoint.Nom != "Adjoint" ? m.Adjoint : _config.ProfilDeMonAdjoint(m.Date);

    /// <summary>En match : le plan préparé au débrief, avec « Appliquer » pour les consignes.</summary>
    private void AfficherPlanEnMatch()
    {
        _planEnMatch.Children.Clear();
        var elements = _plan.Elements;
        if (elements.Count == 0)
            return;
        var pile = new StackPanel { Spacing = 6 };
        pile.Children.Add(new TextBlock { Text = "PLAN DU MATCH (préparé au débrief)", Foreground = TexteDiscret, FontSize = 11, FontWeight = FontWeight.Bold });
        foreach (var e in elements)
        {
            if (e.Consigne != null)
                pile.Children.Add(CarteMessage.BoutonAppliquer(e.Consigne, CouleurInfo, Appliquer));
            else
                pile.Children.Add(new TextBlock { Text = $"• {e.Quoi}", TextWrapping = TextWrapping.Wrap, FontSize = 13 });
        }
        _planEnMatch.Children.Add(new Expander
        {
            Header = $"Plan du match · {elements.Count} élément{(elements.Count > 1 ? "s" : "")}",
            IsExpanded = true,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = pile,
        });
    }

    private void AfficherCoupDeSifflet(EtatMatch etat)
    {
        if (!_matchDuJeu || _finDeMatch.IsVisible)
            return;
        var resume = MemoriserLeMatch();
        if (resume != null)
            AfficherFinDeMatch(resume);
    }

    private void AfficherFinDeMatch(ResumeMatch m)
    {
        _finTitre.Text = $"{m.Resultat} · {m.Nous} {m.ButsPour}-{m.ButsContre} {m.Adversaire}";
        var meilleur = m.Joueurs.Where(j => j.Camp == Camp.Nous && j.Fiable).OrderByDescending(j => j.Note).FirstOrDefault();
        _finTexte.Text =
            $"Match gardé en mémoire ({_historique.Matchs.Count} dans l'historique) : {m.Joueurs.Count(j => j.Camp == Camp.Nous)} joueurs suivis, " +
            $"{m.Conseils.Count} conseils de l'adjoint, {m.ConsignesAppliquees.Count} consigne(s) appliquée(s)." +
            (meilleur != null ? $"\nHomme du match pour l'adjoint : {meilleur.Nom} ({meilleur.Note:0.0})." : "");
        _finDeMatch.IsVisible = true;
    }

    /// <summary>Le bouton « Passer au prochain match » : on range ce match et on repart à zéro.</summary>
    private void PasserAuProchainMatch()
    {
        var resume = MemoriserLeMatch(); // si le jeu n'a pas encore envoyé « fin »
        if (resume != null)
            _statut.Text = $"Match gardé en mémoire ({_historique.Matchs.Count} dans l'historique).";
        _messages.Children.Clear();
        _conseilsDuMatch.Clear();
        _consignesAppliquees.Clear();
        _enAttente.Clear();
        _finDeMatch.IsVisible = false;
        _banniere.IsVisible = false;
        _derniereMinute = -1;
        _adjoint = null;
        _matchId = null;
        _tableau.Text = "En attente du prochain match…";
        if (_matchDuJeu) _serveur.Envoyer(new MessageProtocole { Type = "fermer-bulle" });
    }

    // ------------------------------------------------------------ l'adjoint

    private void Traiter(EtatMatch etat)
    {
        // Le coup de sifflet final arrive sans nouvelle minute : on l'affiche quand même.
        if (_adjoint != null && etat.Termine && etat.Minute <= _derniereMinute)
        {
            _dernierEtat = etat;
            AfficherCoupDeSifflet(etat);
            return;
        }
        if (_adjoint == null || etat.Minute <= _derniereMinute)
            return; // le jeu peut renvoyer plusieurs fois la même minute
        _derniereMinute = etat.Minute;
        _dernierEtat = etat;

        string minute = string.IsNullOrEmpty(etat.MinuteAffichee) ? etat.Minute.ToString() : etat.MinuteAffichee;
        _tableau.Text = $"{minute}'   {etat.Nous.Nom} {etat.Nous.Score} - {etat.Adversaire.Score} {etat.Adversaire.Nom}";

        var reaction = _adjoint.Minute(etat);
        foreach (var message in reaction.Messages.Reverse())
            _messages.Children.Insert(0, Carte(message));
        foreach (var message in reaction.Messages)
            _conseilsDuMatch.Add(new ConseilDonne(message.Minute, message.Titre, message.Accroche ?? message.Texte,
                message.Joueurs.FirstOrDefault()?.Nom, message.Conseil));

        // Coup de sifflet final (entendu dans le commentaire) : le récap et « Passer au prochain match ».
        if (etat.Termine)
            AfficherCoupDeSifflet(etat);

        // La même bulle dans le jeu (si le plugin le permet).
        if (_matchDuJeu && _config.BulleDansLeJeu)
            foreach (var message in reaction.Messages)
                _serveur.Envoyer(new MessageProtocole
                {
                    Type = "bulle",
                    // Le titre dit de qui on parle quand il n'y a qu'un joueur.
                    Titre = message.Joueurs.Count == 1 && message.Verdict == null
                        ? $"{message.Titre} : {message.Joueurs[0].Nom} · {message.Minute}'"
                        : $"{message.Titre} · {message.Minute}'",
                    Texte = TexteCourt(message),
                    Priorite = message.Priorite.ToString(),
                    Suggestions = message.Conseil != null ? new[] { message.Conseil } : message.Suggestions.Take(1).ToArray(),
                    Actions = message.Actions.Count > 0 ? message.Actions : null,
                });

        if (reaction.MettreEnPause)
            MettreEnPause();
    }

    private void MettreEnPause()
    {
        _banniere.IsVisible = true;
        if (_config.Son)
            PauseClavier.Bip();

        if (_horlogeDemo != null)
        {
            _horlogeDemo.Stop();
            return;
        }

        switch (_config.MethodePause)
        {
            case MethodePause.Plugin:
                if (!_serveur.Envoyer(MessageProtocole.Pause))
                    _statut.Text = "Impossible d'envoyer la pause au jeu.";
                break;
            case MethodePause.Clavier:
                if (!PauseClavier.AppuyerSurEspace(_config.ProcessusJeu))
                    _statut.Text = $"Fenêtre du jeu (« {_config.ProcessusJeu} ») introuvable pour la pause.";
                break;
        }
    }

    /// <summary>
    /// « Mon adjoint » : ses attributs comme sur sa fiche dans FM. Ils décident de ce qu'il voit
    /// en match et de ce qu'il ose dire au débrief. À changer quand tu changes d'adjoint.
    /// </summary>
    private Control ReglagesMonAdjoint()
    {
        var a = _config.Adjoint();
        var niveau = new TextBlock { Foreground = TexteDiscret, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        void Enregistrer()
        {
            _config.Sauvegarder();
            var n = AdjointFM.Core.ApresMatch.AdjointApresMatch.NiveauDe(a.Profil(DateTime.Today));
            niveau.Text = $"Niveau au débrief : {VueApresMatch.NomNiveau(n)} (d'après notions tactiques, évaluation joueurs et tactique).";
            _vueApres?.Actualiser();
        }

        var nom = new TextBox { Text = a.Nom, Watermark = "Nom de ton adjoint" };
        nom.LostFocus += (_, _) => { a.Nom = nom.Text ?? ""; Enregistrer(); };

        var grille = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,Auto") };
        int ligne = 0;
        void Attribut(string libelle, Func<int> lire, Action<int> ecrire, int max = 20)
        {
            grille.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var texte = new TextBlock { Text = libelle, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
            var valeur = new NumericUpDown
            {
                Minimum = max == 20 ? 1 : 0, Maximum = max, Increment = 1, Value = lire(), FormatString = "0",
                Width = 110, ClipValueToMinMax = true,
            };
            valeur.ValueChanged += (_, e) =>
            {
                if (e.NewValue is decimal v) { ecrire((int)v); Enregistrer(); }
            };
            Grid.SetRow(texte, ligne); Grid.SetColumn(texte, 0);
            Grid.SetRow(valeur, ligne); Grid.SetColumn(valeur, 2); valeur.Margin = new Thickness(0, 2);
            grille.Children.Add(texte); grille.Children.Add(valeur);
            ligne++;
        }
        void Rubrique(string titre)
        {
            grille.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var t = new TextBlock { Text = titre.ToUpperInvariant(), Foreground = TexteDiscret, FontSize = 11, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 8, 0, 2) };
            Grid.SetRow(t, ligne); Grid.SetColumnSpan(t, 3);
            grille.Children.Add(t);
            ligne++;
        }
        Rubrique("Connaissances");
        Attribut("Notions tactiques", () => a.NotionsTactiques, v => a.NotionsTactiques = v);
        Attribut("Évaluation joueurs", () => a.EvaluationJoueurs, v => a.EvaluationJoueurs = v);
        Rubrique("Attributs de préparateur");
        Attribut("Tactique", () => a.Tactique, v => a.Tactique = v);
        Attribut("Technique", () => a.Technique, v => a.Technique = v);
        Attribut("Préparation physique", () => a.PreparationPhysique, v => a.PreparationPhysique = v);
        Rubrique("Attributs mentaux");
        Attribut("Capacité à motiver", () => a.CapaciteAMotiver, v => a.CapaciteAMotiver = v);
        Attribut("Détermination", () => a.Determination, v => a.Determination = v);
        Attribut("Gestion des personnes", () => a.GestionDesPersonnes, v => a.GestionDesPersonnes = v);
        Rubrique("Au club");
        Attribut("Saisons ensemble", () => a.SaisonsEnsemble, v => a.SaisonsEnsemble = v, max: 30);

        var n0 = AdjointFM.Core.ApresMatch.AdjointApresMatch.NiveauDe(a.Profil(DateTime.Today));
        niveau.Text = $"Niveau au débrief : {VueApresMatch.NomNiveau(n0)} (d'après notions tactiques, évaluation joueurs et tactique).";
        return new Expander
        {
            Header = "Mon adjoint (attributs de sa fiche FM)",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock { Text = "Recopie sa fiche FM (Personnel → ton adjoint → onglet Entraînement). Change-les si tu changes d'adjoint : les anciens matchs gardent celui de leur époque.", Foreground = TexteDiscret, FontSize = 12, TextWrapping = TextWrapping.Wrap },
                    nom, grille, niveau,
                },
            },
        };
    }

    private void ToucheEspace(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || e.KeyModifiers != KeyModifiers.None)
            return;
        // Dans une zone de saisie, l'espace reste un espace.
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox)
            return;
        if (!_matchDuJeu)
            return;
        e.Handled = true;
        if (_banniere.IsVisible)
            Reprendre(); // l'adjoint avait mis en pause : on relance (et on ferme son bandeau)
        else
            _serveur.Envoyer(new MessageProtocole { Type = "basculer" });
    }

    private void Reprendre()
    {
        _banniere.IsVisible = false;
        if (_horlogeDemo != null)
        {
            _horlogeDemo.Start();
            return;
        }

        switch (_config.MethodePause)
        {
            case MethodePause.Plugin:
                _serveur.Envoyer(MessageProtocole.Reprise);
                break;
            case MethodePause.Clavier:
                PauseClavier.AppuyerSurEspace(_config.ProcessusJeu);
                break;
        }
    }

    // ------------------------------------------------------------- affichage

    /// <summary>Une bulle de l'adjoint : sa photo à gauche, la fiche du message à droite.</summary>
    private Control Carte(MessageAdjoint message)
    {
        var couleur = message.Priorite switch
        {
            PrioriteMessage.Urgent => CouleurUrgent,
            PrioriteMessage.Important => CouleurImportant,
            _ => CouleurInfo,
        };
        var ligne = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 12, 0) };
        ligne.Children.Add(Ancrer(Avatar(couleur), Dock.Left));
        ligne.Children.Add(_cartes.Construire(message, couleur, _config.AfficherQualite,
            fermer: () => _messages.Children.Remove(ligne),
            appliquer: Appliquer));
        // Un clic sur le message ferme aussi la bulle affichée dans le jeu.
        ligne.PointerPressed += (_, _) =>
        {
            if (_matchDuJeu) _serveur.Envoyer(new MessageProtocole { Type = "fermer-bulle" });
        };
        return ligne;
    }

    /// <summary>Les boutons « Appliquer » qui attendent la réponse du jeu, par consigne.</summary>
    private readonly Dictionary<string, List<Action<string>>> _enAttente = new();

    private void Appliquer(AdjointFM.Core.Consignes.ConsigneFM consigne, Action<string> resultat)
    {
        if (!_matchDuJeu || !_serveur.Envoyer(new MessageProtocole { Type = "appliquer", Actions = new[] { consigne } }))
        {
            resultat("Pas de match FM27 connecté : rien n'a été envoyé.");
            return;
        }
        if (!_enAttente.TryGetValue(consigne.Libelle, out var liste))
            _enAttente[consigne.Libelle] = liste = new List<Action<string>>();
        liste.Add(resultat);
    }

    /// <summary>La réponse du plugin après une consigne (envoyée d'ici ou depuis la bulle du jeu).</summary>
    private void ResultatConsigne(MessageProtocole message)
    {
        string texte = message.Texte ?? "";
        _statut.Text = texte;
        if (texte.StartsWith("Envoyé") && message.Titre != null)
            _consignesAppliquees.Add(message.Titre);
        if (message.Titre != null && _enAttente.Remove(message.Titre, out var liste))
            foreach (var rappel in liste)
                rappel(texte);
    }

    private Bitmap? _photoAdjoint;
    private bool _photoCherchee;

    /// <summary>La photo de l'adjoint (« adjoint.png » à côté de l'application), sinon un rond avec l'initiale.</summary>
    private Control Avatar(IBrush couleur)
    {
        if (!_photoCherchee)
        {
            _photoCherchee = true;
            try
            {
                string chemin = Path.Combine(AppContext.BaseDirectory, "adjoint.png");
                if (File.Exists(chemin))
                    _photoAdjoint = new Bitmap(chemin);
            }
            catch (Exception)
            {
                _photoAdjoint = null;
            }
        }

        var rond = new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(23),
            Margin = new Thickness(0, 2, 10, 0),
            VerticalAlignment = VerticalAlignment.Top,
            ClipToBounds = true,
        };
        if (_photoAdjoint != null)
        {
            rond.Background = new ImageBrush(_photoAdjoint) { Stretch = Stretch.UniformToFill };
        }
        else
        {
            rond.Background = couleur;
            rond.Child = new TextBlock
            {
                Text = "A", FontSize = 22, FontWeight = FontWeight.Bold,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
        }
        return rond;
    }

    private static TextBlock Etiquette(string texte) => new() { Text = texte, Foreground = TexteDiscret, FontSize = 12 };

    private static Control Ancrer(Control controle, Dock cote)
    {
        DockPanel.SetDock(controle, cote);
        return controle;
    }
}
