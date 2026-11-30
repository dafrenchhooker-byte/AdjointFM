using AdjointFM.Core.ApresMatch;
using AdjointFM.Core.Consignes;
using AdjointFM.Core.Suivi;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace AdjointFM.Compagnon;

/// <summary>
/// Le mode « Après-match » de l'application : la liste des matchs joués, le débrief de
/// l'adjoint (à son niveau), les propositions à retenir et le plan du prochain match.
/// Le débrief complet (graphiques, vestiaire) s'ouvre dans le navigateur.
/// </summary>
public sealed class VueApresMatch
{
    private static readonly IBrush FondCarte = Brush.Parse("#20232B");
    private static readonly IBrush FondPreuve = Brush.Parse("#262A33");
    private static readonly IBrush TexteDiscret = Brush.Parse("#9AA0AA");
    private static readonly IBrush Bleu = Brush.Parse("#3B82F6");
    private static readonly IBrush Vert = Brush.Parse("#34C17B");
    private static readonly IBrush Orange = Brush.Parse("#F5A524");
    private static readonly IBrush Rouge = Brush.Parse("#E5484D");

    private readonly HistoriqueMatchs _historique;
    private readonly PlanDuMatch _plan;
    private readonly ServeurDebrief _serveur;
    private readonly Func<ResumeMatch, NiveauAdjoint> _niveauDe;
    private readonly Func<ResumeMatch, AdjointFM.Core.Adjoint.ProfilAdjoint> _adjointDe;
    private readonly ComboBox _choixMatch = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _contenu = new() { Spacing = 10 };
    private readonly StackPanel _planListe = new() { Spacing = 6 };
    private List<ResumeMatch> _matchs = new();

    public Control Racine { get; }

    public VueApresMatch(HistoriqueMatchs historique, PlanDuMatch plan, ServeurDebrief serveur, Func<ResumeMatch, NiveauAdjoint> niveauDe,
        Func<ResumeMatch, AdjointFM.Core.Adjoint.ProfilAdjoint> adjointDe)
    {
        _adjointDe = adjointDe;
        _historique = historique;
        _plan = plan;
        _serveur = serveur;
        _niveauDe = niveauDe;
        _choixMatch.SelectionChanged += (_, _) => AfficherMatch();
        _plan.Change += () => Dispatcher.UIThread.Post(() => { AfficherPlan(); AfficherMatch(); });

        var colonne = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Etiquette("Match"), _choixMatch,
                _contenu,
                Titre("Plan du prochain match"),
                new TextBlock { Text = "Ce que tu as retenu. En match, les consignes ont leur bouton « Appliquer » en haut de la fenêtre.", Foreground = TexteDiscret, FontSize = 12, TextWrapping = TextWrapping.Wrap },
                _planListe,
            },
        };
        var defilement = new ScrollViewer
        {
            Padding = new Thickness(14, 4, 22, 14), // à droite : la place de la barre de défilement
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = colonne,
        };
        // La colonne ne dépasse jamais la largeur visible (sinon un texte long l'élargit et les fiches débordent).
        defilement.SizeChanged += (_, e) => colonne.MaxWidth = Math.Max(200, e.NewSize.Width - defilement.Padding.Left - defilement.Padding.Right);
        Racine = defilement;
    }

    /// <summary>Recharge la liste des matchs (après un match ou un import) et affiche le plus récent.</summary>
    public void Actualiser()
    {
        _matchs = _historique.Matchs.OrderByDescending(m => m.Date).ThenByDescending(m => m.MatchId).ToList();
        _choixMatch.ItemsSource = _matchs.Select(m => $"{m.Date:dd/MM} · {m.Nous} {m.ButsPour}-{m.ButsContre} {m.Adversaire}").ToList();
        _choixMatch.SelectedIndex = _matchs.Count > 0 ? 0 : -1;
        AfficherMatch();
        AfficherPlan();
    }

    private void AfficherMatch()
    {
        _contenu.Children.Clear();
        if (_matchs.Count == 0 || _choixMatch.SelectedIndex < 0)
        {
            _contenu.Children.Add(Carte(new TextBlock
            {
                Text = "Aucun match en mémoire pour l'instant.\nJoue un match avec l'application ouverte : à la fin, clique sur « Passer au prochain match » et le débrief apparaîtra ici.",
                TextWrapping = TextWrapping.Wrap, Foreground = TexteDiscret,
            }));
            return;
        }
        var match = _matchs[_choixMatch.SelectedIndex];
        var niveau = _niveauDe(match);
        DebriefApresMatch debrief;
        try
        {
            var adjoint = _adjointDe(match);
            debrief = AdjointApresMatch.Analyser(match, _historique.Matchs, niveau, adjoint.Nom, adjoint);
        }
        catch (Exception e)
        {
            _contenu.Children.Add(Carte(new TextBlock { Text = $"Débrief impossible pour ce match ({e.Message}).", TextWrapping = TextWrapping.Wrap, Foreground = TexteDiscret }));
            return;
        }
        string cle = AdjointApresMatch.Cle(niveau);

        // En-tête : résultat, niveau de l'adjoint, débrief complet.
        var ouvrir = new Button
        {
            Content = "Ouvrir le débrief complet  ↗",
            FontWeight = FontWeight.Bold, Background = Bleu, Foreground = Brushes.White, Padding = new Thickness(14, 8),
        };
        ToolTip.SetTip(ouvrir, "Graphiques, vestiaire, comparaison des niveaux d'adjoint : s'ouvre dans ton navigateur.");
        ouvrir.Click += (_, _) => _serveur.Ouvrir(debrief);
        _contenu.Children.Add(Carte(new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = $"{debrief.Resultat} · {match.Nous} {match.ButsPour}-{match.ButsContre} {match.Adversaire}", FontSize = 18, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap },
                new TextBlock
                {
                    Text = $"{debrief.NomAdjoint} · niveau {NomNiveau(niveau)} · {debrief.MatchsCompares} match{(debrief.MatchsCompares > 1 ? "s" : "")} comparé{(debrief.MatchsCompares > 1 ? "s" : "")}",
                    Foreground = TexteDiscret, FontSize = 12,
                },
                ouvrir,
            },
        }));

        var visibles = debrief.Constats.Where(c => c.VisiblePar(niveau) && c.Texte.ContainsKey(cle)).ToList();
        foreach (var c in visibles)
            _contenu.Children.Add(CarteConstat(c, cle, niveau));
        int caches = debrief.Constats.Count - visibles.Count;
        if (caches > 0)
            _contenu.Children.Add(new TextBlock
            {
                Text = $"{caches} remarque{(caches > 1 ? "s" : "")} que ton adjoint n'a pas vue{(caches > 1 ? "s" : "")} : le débrief complet montre ce qu'un adjoint plus fort aurait dit.",
                Foreground = TexteDiscret, FontSize = 12, TextWrapping = TextWrapping.Wrap,
            });
    }

    private Control CarteConstat(ConstatApresMatch c, string cle, NiveauAdjoint niveau)
    {
        var couleur = c.Sorte switch { "plus" => Vert, "moins" => Rouge, "surv" => Orange, _ => TexteDiscret };
        int f = c.Fiab.GetValueOrDefault(cle, 1);
        var pile = new StackPanel { Spacing = 6 };
        pile.Children.Add(new DockPanel
        {
            Children =
            {
                Ancrer(new TextBlock { Text = f == 3 ? "Sûr ●●●" : f == 2 ? "Probable ●●○" : "Impression ●○○", Foreground = TexteDiscret, FontSize = 11 }, Dock.Right),
                new TextBlock { Text = c.Libelle.ToUpperInvariant(), Foreground = couleur, FontWeight = FontWeight.Bold, FontSize = 12 },
            },
        });
        foreach (var t in c.Texte[cle])
            pile.Children.Add(new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, FontSize = 14 });

        if (niveau != NiveauAdjoint.Modeste)
            foreach (var p in c.Preuves.Where(p => niveau == NiveauAdjoint.Elite || !p.Elite).Take(3))
                pile.Children.Add(new DockPanel
                {
                    Children =
                    {
                        Ancrer(new TextBlock { Text = p.V, FontWeight = FontWeight.Bold, FontSize = 12 }, Dock.Right),
                        new TextBlock { Text = p.L, Foreground = TexteDiscret, FontSize = 12, TextWrapping = TextWrapping.Wrap },
                    },
                });

        if (niveau == NiveauAdjoint.Modeste)
        {
            if (c.Vague != null)
                pile.Children.Add(new TextBlock { Text = c.Vague, Foreground = TexteDiscret, FontStyle = FontStyle.Italic, FontSize = 13, TextWrapping = TextWrapping.Wrap });
        }
        else if (c.Propo != null)
        {
            bool retenu = _plan.Contient(c.Id);
            var retenir = new Button
            {
                Content = retenu ? "✓ Retenu" : "Retenir",
                Background = retenu ? Vert : Brushes.Transparent,
                Foreground = Brushes.White,
                BorderBrush = Vert, BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 4),
            };
            var propo = c.Propo;
            retenir.Click += (_, _) => _plan.Basculer(new ElementDuPlan(c.Id, propo.Genre, propo.Quoi, propo.Consigne));
            pile.Children.Add(new Border
            {
                Background = FondPreuve, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8),
                Child = new DockPanel
                {
                    Children =
                    {
                        Ancrer(retenir, Dock.Right),
                        new StackPanel
                        {
                            Spacing = 2,
                            Children =
                            {
                                new TextBlock { Text = (propo.Genre + (propo.Consigne != null ? " · applicable en match" : "")).ToUpperInvariant(), Foreground = TexteDiscret, FontSize = 10 },
                                new TextBlock { Text = propo.Quoi, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0) },
                            },
                        },
                    },
                },
            });
        }
        return new Border
        {
            Background = FondCarte, CornerRadius = new CornerRadius(10), Padding = new Thickness(12),
            BorderBrush = couleur, BorderThickness = new Thickness(3, 0, 0, 0), Child = pile,
        };
    }

    private void AfficherPlan()
    {
        _planListe.Children.Clear();
        var elements = _plan.Elements;
        if (elements.Count == 0)
        {
            _planListe.Children.Add(new TextBlock { Text = "Rien de retenu pour l'instant.", Foreground = TexteDiscret, FontSize = 13 });
            return;
        }
        foreach (var e in elements)
        {
            var retirer = new Button { Content = "×", Background = Brushes.Transparent, Foreground = TexteDiscret, Padding = new Thickness(6, 0) };
            ToolTip.SetTip(retirer, "Retirer du plan");
            retirer.Click += (_, _) => _plan.Retirer(e.Id);
            _planListe.Children.Add(Carte(new DockPanel
            {
                Children =
                {
                    Ancrer(retirer, Dock.Right),
                    new StackPanel
                    {
                        Children =
                        {
                            new TextBlock { Text = e.Genre.ToUpperInvariant(), Foreground = TexteDiscret, FontSize = 10 },
                            new TextBlock { Text = e.Quoi, TextWrapping = TextWrapping.Wrap },
                        },
                    },
                },
            }));
        }
    }

    public static string NomNiveau(NiveauAdjoint n) => n switch { NiveauAdjoint.Modeste => "modeste", NiveauAdjoint.Bon => "bon", _ => "élite" };

    private static Border Carte(Control enfant) => new() { Background = FondCarte, CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Child = enfant };
    private static TextBlock Etiquette(string t) => new() { Text = t, Foreground = TexteDiscret, FontSize = 12 };
    private static TextBlock Titre(string t) => new() { Text = t, FontSize = 16, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 8, 0, 0) };

    private static Control Ancrer(Control c, Dock d)
    {
        DockPanel.SetDock(c, d);
        return c;
    }
}
