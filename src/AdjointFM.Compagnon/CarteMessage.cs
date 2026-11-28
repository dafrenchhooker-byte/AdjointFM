using AdjointFM.Core.Messages;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AdjointFM.Compagnon;

/// <summary>
/// Met en forme un message de l'adjoint en fiche lisible : phrase d'accroche,
/// stats nous/eux en barres, pastilles de joueurs (visage, nom, note), conseil
/// mis en avant. Le texte complet ne sert qu'en dernier recours.
/// </summary>
public sealed class CarteMessage
{
    private static readonly IBrush FondCarte = Brush.Parse("#20232B");
    private static readonly IBrush FondConseil = Brush.Parse("#262A33");
    private static readonly IBrush TexteDiscret = Brush.Parse("#9AA0AA");
    private static readonly IBrush Nous = Brush.Parse("#3B82F6");
    private static readonly IBrush Eux = Brush.Parse("#6B7280");

    private readonly Visages _visages;

    public CarteMessage(Visages visages) => _visages = visages;

    /// <param name="fermer">Action de la petite croix (supprimer le message), ou null.</param>
    public Control Construire(MessageAdjoint m, IBrush couleur, bool afficherQualite, Action? fermer = null)
    {
        var contenu = new StackPanel { Spacing = 8 };

        var entete = new DockPanel();
        if (fermer != null)
        {
            var croix = new Button
            {
                Content = "×",
                FontSize = 16,
                Padding = new Thickness(6, 0),
                MinHeight = 0,
                Background = Brushes.Transparent,
                Foreground = TexteDiscret,
                VerticalAlignment = VerticalAlignment.Top,
            };
            ToolTip.SetTip(croix, "Supprimer ce message");
            croix.Click += (_, _) => fermer();
            entete.Children.Add(Ancrer(croix, Dock.Right));
        }
        entete.Children.Add(new TextBlock
        {
            Text = $"{m.Titre}  ·  {m.Minute}'",
            FontWeight = FontWeight.Bold,
            Foreground = couleur,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
        });
        contenu.Children.Add(entete);

        bool structure = m.Verdict != null || m.Accroche != null || m.Stats.Count > 0 || m.Joueurs.Count > 0;
        if (!structure)
        {
            contenu.Children.Add(Texte(m.Texte, 14));
            foreach (var s in m.Suggestions)
                contenu.Children.Add(Texte("→ " + s, 12, TexteDiscret));
        }
        else
        {
            if (m.Verdict != null)
                contenu.Children.Add(new TextBlock { Text = m.Verdict, FontSize = 17, FontWeight = FontWeight.Bold });
            if (!string.IsNullOrWhiteSpace(m.Accroche))
                contenu.Children.Add(Texte(m.Accroche!, 14));
            if (m.Stats.Count > 0)
                contenu.Children.Add(Statistiques(m.Stats));
            if (m.Joueurs.Count > 0)
                contenu.Children.Add(ListeJoueurs(m.Joueurs));
            if (m.Conseil != null)
                contenu.Children.Add(Conseil(m.Conseil, couleur));
            foreach (var s in m.Suggestions.Where(s => s != m.Conseil).Take(2))
                contenu.Children.Add(Texte("→ " + s, 12, TexteDiscret));
        }

        if (afficherQualite)
            contenu.Children.Add(Texte($"[{m.Qualite}]", 11, TexteDiscret));

        return new Border
        {
            Background = FondCarte,
            BorderBrush = couleur,
            BorderThickness = new Thickness(0, 0, 0, 3),
            CornerRadius = new CornerRadius(14, 14, 14, 4),
            Padding = new Thickness(12, 10),
            Child = contenu,
        };
    }

    // ------------------------------------------------------------- morceaux

    private static TextBlock Texte(string texte, double taille, IBrush? couleur = null) => new()
    {
        Text = texte,
        FontSize = taille,
        TextWrapping = TextWrapping.Wrap,
        Foreground = couleur ?? Brushes.White,
    };

    /// <summary>Une ligne par stat : valeur nous | barre | valeur eux, et le libellé au-dessus.</summary>
    private static Control Statistiques(IReadOnlyList<StatComparee> stats)
    {
        var panneau = new StackPanel { Spacing = 6 };
        foreach (var s in stats)
        {
            string nous = s.Pourcentage ? $"{Math.Round(s.Nous * 100)} %" : Format(s.Nous);
            string eux = s.Pourcentage ? $"{Math.Round(s.Eux * 100)} %" : Format(s.Eux);
            double total = s.Nous + s.Eux;
            double partNous = total > 0 ? s.Nous / total : 0.5;

            var barre = new Grid
            {
                Height = 6,
                VerticalAlignment = VerticalAlignment.Center,
                ColumnDefinitions = new ColumnDefinitions($"{Math.Max(0.02, partNous):0.###}*,{Math.Max(0.02, 1 - partNous):0.###}*"),
            };
            var gauche = new Border { Background = Nous, CornerRadius = new CornerRadius(3, 0, 0, 3), Margin = new Thickness(0, 0, 1, 0) };
            var droite = new Border { Background = Eux, CornerRadius = new CornerRadius(0, 3, 3, 0) };
            Grid.SetColumn(droite, 1);
            barre.Children.Add(gauche);
            barre.Children.Add(droite);

            var ligne = new Grid { ColumnDefinitions = new ColumnDefinitions("48,*,48") };
            var tNous = new TextBlock { Text = nous, FontWeight = FontWeight.Bold, FontSize = 13 };
            var tEux = new TextBlock { Text = eux, FontSize = 13, Foreground = TexteDiscret, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(barre, 1);
            Grid.SetColumn(tEux, 2);
            ligne.Children.Add(tNous);
            ligne.Children.Add(barre);
            ligne.Children.Add(tEux);

            panneau.Children.Add(new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = s.Libelle, FontSize = 11, Foreground = TexteDiscret, HorizontalAlignment = HorizontalAlignment.Center },
                    ligne,
                },
            });
        }
        return panneau;
    }

    private static string Format(double v) =>
        Math.Abs(v - Math.Round(v)) < 0.001 ? $"{v:0}" : v.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));

    /// <summary>Les joueurs, rangés par rubrique (« En forme », « En dessous »…).</summary>
    private Control ListeJoueurs(IReadOnlyList<JoueurCite> joueurs)
    {
        var panneau = new StackPanel { Spacing = 6 };
        foreach (var groupe in joueurs.GroupBy(j => j.Groupe))
        {
            if (groupe.Key.Length > 0)
                panneau.Children.Add(new TextBlock
                {
                    Text = groupe.Key.ToUpperInvariant(),
                    FontSize = 10,
                    FontWeight = FontWeight.Bold,
                    Foreground = TexteDiscret,
                    Margin = new Thickness(0, 4, 0, 0),
                });
            foreach (var j in groupe)
                panneau.Children.Add(Joueur(j));
        }
        return panneau;
    }

    private Control Joueur(JoueurCite j)
    {
        var ligne = new DockPanel();

        ligne.Children.Add(Ancrer(Avatar(j), Dock.Left));

        var badge = new Border
        {
            Background = CouleurNote(j.Note),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            Child = new TextBlock
            {
                Text = j.Note is { } n ? n.ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) : "–",
                FontWeight = FontWeight.Bold,
                FontSize = 13,
            },
        };
        ligne.Children.Add(Ancrer(badge, Dock.Right));

        var nom = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        string carton = j.Tonalite == Tonalite.Averti ? "  🟨" : "";
        nom.Children.Add(new TextBlock { Text = j.Nom + carton, FontWeight = FontWeight.SemiBold, FontSize = 14 });
        if (j.Details.Count > 0)
            nom.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", j.Details),
                FontSize = 12,
                Foreground = TexteDiscret,
                TextWrapping = TextWrapping.Wrap,
            });
        ligne.Children.Add(nom);
        return ligne;
    }

    /// <summary>Le visage du joueur (facepack de FM), sinon un rond avec son numéro.</summary>
    private Control Avatar(JoueurCite j)
    {
        var rond = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(18),
            ClipToBounds = true,
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (_visages.Chercher(j.Id) is { } visage)
        {
            rond.Background = new ImageBrush(visage) { Stretch = Stretch.UniformToFill };
            return rond;
        }

        rond.Background = j.Tonalite switch
        {
            Tonalite.Bon => Brush.Parse("#1F6F43"),
            Tonalite.Mauvais => Brush.Parse("#7A2E31"),
            Tonalite.Averti => Brush.Parse("#7A6418"),
            Tonalite.Danger => Brush.Parse("#4B3A78"),
            _ => Brush.Parse("#3A3F4B"),
        };
        string marque = j.Numero > 0 ? j.Numero.ToString()
            : string.Concat(j.Nom.Split(' ', '.').Where(x => x.Length > 0).Take(2).Select(x => x[0]));
        rond.Child = new TextBlock
        {
            Text = marque,
            FontWeight = FontWeight.Bold,
            FontSize = 14,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        return rond;
    }

    private static IBrush CouleurNote(double? note) => note switch
    {
        null => Brush.Parse("#3A3F4B"),
        >= 7.5 => Brush.Parse("#2EA043"),
        >= 6.9 => Brush.Parse("#3F8F6B"),
        <= 6.2 => Brush.Parse("#D64545"),
        <= 6.6 => Brush.Parse("#C77D1A"),
        _ => Brush.Parse("#4B5563"),
    };

    private static Control Conseil(string conseil, IBrush couleur) => new Border
    {
        Background = FondConseil,
        BorderBrush = couleur,
        BorderThickness = new Thickness(3, 0, 0, 0),
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(10, 6),
        Child = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = "CONSEIL", FontSize = 10, FontWeight = FontWeight.Bold, Foreground = couleur },
                new TextBlock { Text = conseil, FontSize = 14, TextWrapping = TextWrapping.Wrap },
            },
        },
    };

    private static Control Ancrer(Control c, Dock d)
    {
        DockPanel.SetDock(c, d);
        return c;
    }
}

/// <summary>
/// Les visages des joueurs, pris dans les facepacks installés pour FM (dossier
/// « graphics » de Football Manager dans Documents). Les fichiers y portent
/// l'identifiant unique du joueur (ex. 93143783.png), le même que lit le plugin.
/// Rien n'est téléchargé.
/// </summary>
public sealed class Visages
{
    private readonly Dictionary<string, string> _chemins = new();
    private readonly Dictionary<string, Bitmap?> _images = new();
    private readonly object _verrou = new();

    public int Nombre { get { lock (_verrou) return _chemins.Count; } }

    /// <summary>Indexe les visages en arrière-plan (peut prendre quelques secondes avec un gros facepack).</summary>
    public void IndexerEnArrierePlan(string? dossierPersonnalise) => Task.Run(() =>
    {
        foreach (var racine in Racines(dossierPersonnalise))
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(racine, "*.png", SearchOption.AllDirectories))
                {
                    string nom = Path.GetFileNameWithoutExtension(f);
                    if (nom.Length >= 4 && nom.All(char.IsDigit))
                        lock (_verrou) _chemins.TryAdd(nom, f);
                }
            }
            catch (Exception)
            {
                // Dossier inaccessible : on passe au suivant.
            }
        }
    });

    private static IEnumerable<string> Racines(string? personnalise)
    {
        if (!string.IsNullOrWhiteSpace(personnalise) && Directory.Exists(personnalise))
            yield return personnalise!;
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string si = Path.Combine(documents, "Sports Interactive");
        if (!Directory.Exists(si))
            yield break;
        foreach (var fm in Directory.GetDirectories(si, "Football Manager*"))
        {
            string graphics = Path.Combine(fm, "graphics");
            if (Directory.Exists(graphics))
                yield return graphics;
        }
    }

    public Bitmap? Chercher(string id)
    {
        lock (_verrou)
        {
            if (_images.TryGetValue(id, out var deja))
                return deja;
            Bitmap? image = null;
            if (_chemins.TryGetValue(id, out var chemin))
            {
                try { image = new Bitmap(chemin); }
                catch (Exception) { image = null; }
            }
            _images[id] = image;
            return image;
        }
    }
}
