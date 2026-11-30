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
    /// <param name="appliquer">Bouton « Appliquer » : envoie la consigne au jeu, puis rappelle avec le résultat.</param>
    public Control Construire(MessageAdjoint m, IBrush couleur, bool afficherQualite, Action? fermer = null,
        Action<AdjointFM.Core.Consignes.ConsigneFM, Action<string>>? appliquer = null)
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
            var vueNous = new StackPanel { Spacing = 8 };
            if (m.Verdict != null)
                vueNous.Children.Add(new TextBlock { Text = m.Verdict, FontSize = 17, FontWeight = FontWeight.Bold });
            if (!string.IsNullOrWhiteSpace(m.Accroche))
                vueNous.Children.Add(Texte(m.Accroche!, 14));
            if (m.Stats.Count > 0)
                vueNous.Children.Add(Statistiques(m.Stats));
            if (m.Joueurs.Count > 0)
                vueNous.Children.Add(ListeJoueurs(m.Joueurs));
            if (m.ForcesNous.Count + m.FaiblessesNous.Count > 0)
                vueNous.Children.Add(ForcesFaiblesses("Nous", m.ForcesNous, m.FaiblessesNous));
            if (m.Conseil != null)
                vueNous.Children.Add(Conseil(m.Conseil, couleur, m.Actions.Count > 0));
            foreach (var action in m.Actions)
                vueNous.Children.Add(BoutonAppliquer(action, couleur, appliquer));
            foreach (var s in m.Suggestions.Where(s => s != m.Conseil).Take(2))
                vueNous.Children.Add(Texte("→ " + s, 12, TexteDiscret));
            contenu.Children.Add(vueNous);

            // La même chose vue de l'équipe adverse (bouton en haut à droite).
            bool aUneVueEux = m.JoueursAdverses.Count + m.ForcesEux.Count + m.FaiblessesEux.Count > 0;
            if (aUneVueEux)
            {
                var vueEux = new StackPanel { Spacing = 8, IsVisible = false };
                vueEux.Children.Add(new TextBlock { Text = "L'adversaire", FontSize = 17, FontWeight = FontWeight.Bold });
                if (m.JoueursAdverses.Count > 0)
                    vueEux.Children.Add(ListeJoueurs(m.JoueursAdverses));
                else
                    vueEux.Children.Add(Texte("Pas assez d'actions pour juger leurs joueurs.", 13, TexteDiscret));
                if (m.ForcesEux.Count + m.FaiblessesEux.Count > 0)
                    vueEux.Children.Add(ForcesFaiblesses("Eux", m.ForcesEux, m.FaiblessesEux));
                contenu.Children.Add(vueEux);

                var bascule = new Button
                {
                    Content = "Voir eux ⇄",
                    FontSize = 11,
                    Padding = new Thickness(8, 2),
                    MinHeight = 0,
                    Margin = new Thickness(0, 0, 4, 0),
                    VerticalAlignment = VerticalAlignment.Top,
                };
                bascule.Click += (_, _) =>
                {
                    vueEux.IsVisible = !vueEux.IsVisible;
                    vueNous.IsVisible = !vueEux.IsVisible;
                    bascule.Content = vueEux.IsVisible ? "Voir nous ⇄" : "Voir eux ⇄";
                };
                entete.Children.Insert(fermer != null ? 1 : 0, Ancrer(bascule, Dock.Right));
            }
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
                // Format invariant : avec la virgule française (« 0,51* »), la barre ne s'affichait pas.
                ColumnDefinitions = new ColumnDefinitions(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0:0.###}*,{1:0.###}*", Math.Max(0.02, partNous), Math.Max(0.02, 1 - partNous))),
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

    /// <summary>Forces (vert) et faiblesses (rouge) d'une équipe.</summary>
    private static Control ForcesFaiblesses(string equipe, IReadOnlyList<string> forces, IReadOnlyList<string> faiblesses)
    {
        var panneau = new StackPanel { Spacing = 3 };
        panneau.Children.Add(new TextBlock
        {
            Text = $"FORCES ET FAIBLESSES ({equipe.ToUpperInvariant()})",
            FontSize = 10,
            FontWeight = FontWeight.Bold,
            Foreground = TexteDiscret,
            Margin = new Thickness(0, 4, 0, 0),
        });
        foreach (var f in forces)
            panneau.Children.Add(Texte("＋ " + f, 13, Brush.Parse("#4ADE80")));
        foreach (var f in faiblesses)
            panneau.Children.Add(Texte("－ " + f, 13, Brush.Parse("#F87171")));
        return panneau;
    }

    /// <summary>Le bouton « Appliquer » d'une consigne, et la ligne qui dit ce que FM en a fait.</summary>
    internal static Control BoutonAppliquer(AdjointFM.Core.Consignes.ConsigneFM consigne, IBrush couleur,
        Action<AdjointFM.Core.Consignes.ConsigneFM, Action<string>>? appliquer)
    {
        var bouton = new Button
        {
            Content = $"Appliquer : {consigne.Libelle}",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Background = couleur,
            Foreground = Brushes.White,
            Padding = new Thickness(12, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
            IsEnabled = appliquer != null,
        };
        ToolTip.SetTip(bouton, "L'adjoint change cette consigne d'équipe dans FM (comme si tu cliquais toi-même).");
        var resultat = new TextBlock { FontSize = 12, Foreground = TexteDiscret, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        bouton.Click += (_, _) =>
        {
            bouton.IsEnabled = false;
            bouton.Content = "Envoi à FM…";
            appliquer?.Invoke(consigne, texte =>
            {
                resultat.Text = texte;
                resultat.IsVisible = true;
                bouton.Content = texte.StartsWith("Envoyé") ? $"✓ {consigne.Libelle}" : $"Réessayer : {consigne.Libelle}";
                bouton.IsEnabled = !texte.StartsWith("Envoyé");
            });
        };
        return new StackPanel { Spacing = 4, Children = { bouton, resultat } };
    }

    private static Control Conseil(string conseil, IBrush couleur, bool applicable = false) => new Border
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
                // Tant que le bouton « Appliquer » n'existe pas, on le dit clairement.
                new TextBlock
                {
                    Text = applicable ? "L'adjoint peut le faire pour toi : bouton ci-dessous."
                                      : "À faire toi-même dans FM (Tactique / consignes du joueur).",
                    FontSize = 11, Opacity = 0.6, TextWrapping = TextWrapping.Wrap,
                },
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

    /// <summary>Le fichier du visage (facepack), pour la page du rapport ; null si absent.</summary>
    public string? Chemin(string id)
    {
        lock (_verrou)
            return _chemins.TryGetValue(id, out var chemin) ? chemin : null;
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
