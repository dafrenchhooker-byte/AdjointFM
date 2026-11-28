using AdjointFM.Protocole;
using FM.Match;
using UnityEngine;
using UnityEngine.UIElements;

namespace AdjointFM.Plugin;

/// <summary>
/// La bulle de l'adjoint dessinée DANS FM27, en bas à gauche de l'écran de match.
///
/// Elle utilise UI Toolkit, le système d'interface du jeu lui-même (le premier
/// essai avec IMGUI a échoué : FM27 l'a retiré de sa version compilée). La bulle
/// est ajoutée à la racine de l'interface de l'écran de match. À la moindre
/// erreur, elle se désactive ; l'application AdjointFM continue d'afficher tout.
/// Elle reste affichée jusqu'à un clic dessus (ou sur le message dans l'application).
/// </summary>
internal static class BulleEnJeu
{
    private sealed record Bulle(string Titre, string Texte, string[] Suggestions, string Priorite, float Duree,
        AdjointFM.Core.Consignes.ConsigneFM? Action);

    /// <summary>Appelé quand on clique sur « Appliquer » dans la bulle.</summary>
    public static Action<AdjointFM.Core.Consignes.ConsigneFM>? QuandAppliquer { get; set; }

    private static Label? _bouton;

    private static readonly Queue<Bulle> File = new();
    private static Bulle? _actuelle;
    private static float _finActuelle;
    private static bool _desactivee;

    /// <summary>La bulle reste affichée jusqu'à un clic dessus (sinon : disparaît après quelques secondes).</summary>
    public static bool JusquAuClic { get; set; } = true;

    private static VisualElement? _cadre, _bandeau, _suggestions;
    private static Label? _titre, _texte;

    /// <summary>Appelé depuis la boucle du jeu quand l'application envoie une bulle.</summary>
    public static void Afficher(MessageProtocole message)
    {
        if (_desactivee || string.IsNullOrWhiteSpace(message.Texte))
            return;
        string texte = message.Texte!;
        var suggestions = message.Suggestions?.Take(2).ToArray() ?? Array.Empty<string>();
        float duree = Mathf.Clamp(6f + (texte.Length + suggestions.Sum(s => s.Length)) / 22f, 7f, 22f);
        while (File.Count >= 5) File.Dequeue(); // on garde les plus récentes
        File.Enqueue(new Bulle(message.Titre ?? "Adjoint", texte, suggestions, message.Priorite ?? "Info", duree,
            message.Actions?.FirstOrDefault()));
    }

    /// <summary>À appeler à chaque image (Update), avec l'écran de match s'il existe.</summary>
    public static void Actualiser(FMMatchUIComponent? ecran)
    {
        if (_desactivee)
            return;
        try
        {
            float maintenant = Time.unscaledTime;
            if (_actuelle != null)
            {
                bool clic = ClicSurLaBulle(out bool surLeBouton);
                if (clic && surLeBouton && _actuelle.Action != null)
                {
                    var action = _actuelle.Action;
                    try { QuandAppliquer?.Invoke(action); }
                    catch (Exception e) { Plugin.Journal.LogWarning($"Bouton Appliquer : {e.Message}"); }
                }
                bool expiree = !JusquAuClic && maintenant > _finActuelle;
                if (!clic && !expiree)
                {
                    if (_titre != null && File.Count > 0)
                        _titre.text = $"{_actuelle.Titre}   (+{File.Count})";
                    return;
                }
            }

            _actuelle = File.Count > 0 ? File.Dequeue() : null;
            if (_actuelle == null)
            {
                if (_cadre != null) _cadre.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                return;
            }
            if (ecran == null || !Preparer(ecran))
            {
                _actuelle = null; // pas d'écran de match : on n'affiche pas
                return;
            }
            _finActuelle = maintenant + _actuelle.Duree;
            Remplir(_actuelle);
        }
        catch (Exception e)
        {
            _desactivee = true;
            Plugin.Journal.LogWarning($"Bulle dans le jeu désactivée (non prise en charge) : {e.Message}");
        }
    }

    /// <summary>Crée la bulle et l'accroche à la racine de l'interface de l'écran de match.</summary>
    private static bool Preparer(FMMatchUIComponent ecran)
    {
        if (_cadre != null && _cadre.panel != null)
            return true;

        // On cherche un vrai texte de l'écran de match : il porte la police et le thème du jeu.
        var arbre = ecran.m_matchHeader?.panel?.visualTree
                    ?? ecran.m_matchOverviewRoot?.panel?.visualTree
                    ?? ecran.m_fullscreenMatchSimulationRoot?.panel?.visualTree;
        if (arbre == null)
            return false;
        _modele = ChercherUnTexte(ecran.m_matchHeader, 0) ?? ChercherUnTexte(arbre, 0);

        // La bulle va DANS le conteneur racine du document qui contient ce texte (c'est lui qui
        // porte le thème, donc la police), et non au-dessus de lui (sinon : aucun texte affiché).
        VisualElement racine = arbre;
        if (_modele != null)
        {
            VisualElement courant = _modele;
            while (courant.parent != null && courant.parent != arbre)
                courant = courant.parent;
            if (courant.parent == arbre)
                racine = courant;
        }
        Plugin.Journal.LogInfo($"Bulle : texte modèle « {(_modele?.text ?? "aucun")} », accrochée à « {racine.name} » ({racine.GetType().Name}).");

        _cadre = new VisualElement { name = "AdjointFM-bulle", pickingMode = PickingMode.Position };
        Style(_cadre, s =>
        {
            s.position = new StyleEnum<Position>(Position.Absolute);
            // En haut à gauche, sous le bandeau du match (en bas, elle cachait l'effectif).
            s.left = new StyleLength(24f);
            s.top = new StyleLength(110f);
            s.width = new StyleLength(560f);
            s.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            s.backgroundColor = new StyleColor(new Color(0.09f, 0.10f, 0.12f, 0.93f));
            s.borderTopLeftRadius = new StyleLength(14f);
            s.borderTopRightRadius = new StyleLength(14f);
            s.borderBottomRightRadius = new StyleLength(14f);
            s.borderBottomLeftRadius = new StyleLength(4f);
            s.paddingTop = new StyleLength(12f);
            s.paddingBottom = new StyleLength(12f);
            s.paddingLeft = new StyleLength(12f);
            s.paddingRight = new StyleLength(16f);
        });

        // Le rond de l'adjoint (couleur selon l'importance du message).
        _bandeau = new VisualElement { pickingMode = PickingMode.Ignore };
        Style(_bandeau, s =>
        {
            s.width = new StyleLength(52f);
            s.height = new StyleLength(52f);
            s.flexShrink = new StyleFloat(0f);
            s.borderTopLeftRadius = new StyleLength(26f);
            s.borderTopRightRadius = new StyleLength(26f);
            s.borderBottomLeftRadius = new StyleLength(26f);
            s.borderBottomRightRadius = new StyleLength(26f);
            s.marginRight = new StyleLength(12f);
            s.justifyContent = new StyleEnum<Justify>(Justify.Center);
            s.alignItems = new StyleEnum<Align>(Align.Center);
        });
        var initiale = new Label("A") { pickingMode = PickingMode.Ignore };
        Style(initiale, s =>
        {
            s.fontSize = new StyleLength(24f);
            s.color = new StyleColor(Color.white);
            s.unityFontStyleAndWeight = new StyleEnum<FontStyle>(FontStyle.Bold);
        });
        _bandeau.Add(initiale);

        var colonne = new VisualElement { pickingMode = PickingMode.Ignore };
        Style(colonne, s => s.flexGrow = new StyleFloat(1f));
        Style(colonne, s => s.flexShrink = new StyleFloat(1f));

        _titre = new Label { pickingMode = PickingMode.Ignore };
        Style(_titre, s =>
        {
            s.fontSize = new StyleLength(17f);
            s.unityFontStyleAndWeight = new StyleEnum<FontStyle>(FontStyle.Bold);
            s.marginBottom = new StyleLength(4f);
        });
        _texte = new Label { pickingMode = PickingMode.Ignore };
        Style(_texte, s =>
        {
            s.fontSize = new StyleLength(15f);
            s.color = new StyleColor(new Color(0.93f, 0.94f, 0.96f, 1f));
            s.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
        });
        _suggestions = new VisualElement { pickingMode = PickingMode.Ignore };
        Style(_suggestions, s => s.marginTop = new StyleLength(6f));

        colonne.Add(_titre);
        colonne.Add(_texte);
        colonne.Add(_suggestions);
        _cadre.Add(_bandeau);
        _cadre.Add(colonne);
        racine.Add(_cadre);
        _racine = arbre;
        CopierLaPolice(new VisualElement?[] { _cadre, _titre, _texte, initiale });
        Plugin.Journal.LogInfo("Bulle de l'adjoint ajoutée à l'écran de match.");
        return true;
    }

    private static VisualElement? _racine;

    /// <summary>Ferme la bulle affichée (depuis un clic dans le jeu ou dans l'application).</summary>
    public static void Fermer() => _forcerFermeture = true;
    private static bool _forcerFermeture;

    /// <summary>
    /// Les textes de FM reçoivent leur police par les styles du jeu ; notre bulle,
    /// accrochée à la racine, n'en a pas (d'où un rond sans lettre). On copie la
    /// police d'un vrai texte de l'écran de match. Elle est héritée par nos textes.
    /// </summary>
    private static TextElement? _modele;

    private static void CopierLaPolice(IEnumerable<VisualElement?> elements)
    {
        if (_modele == null)
        {
            Plugin.Journal.LogWarning("Bulle : aucun texte du jeu trouvé pour copier la police.");
            return;
        }
        try
        {
            var police = _modele.resolvedStyle.unityFontDefinition;
            var ancienne = _modele.resolvedStyle.unityFont;
            int ok = 0;
            foreach (var e in elements.Where(x => x != null))
            {
                Style(e!, s => s.unityFontDefinition = new StyleFontDefinition(police));
                if (ancienne != null)
                    Style(e!, s => s.unityFont = new StyleFont(ancienne));
                ok++;
            }
            Plugin.Journal.LogInfo($"Bulle : police du jeu copiée sur {ok} éléments " +
                                   $"(police : {(police.fontAsset != null ? police.fontAsset.name : "?")}, " +
                                   $"ancienne : {(ancienne != null ? ancienne.name : "aucune")}).");
        }
        catch (Exception e)
        {
            Plugin.Journal.LogWarning($"Bulle : police non copiée ({e.Message}).");
        }
    }

    /// <summary>
    /// Un texte affiché par le jeu. FM27 n'utilise pas Label mais son propre type SIText
    /// (dérivé de TextElement) : on cherche donc n'importe quel TextElement non vide,
    /// de préférence un qui a bien une police.
    /// </summary>
    private static TextElement? ChercherUnTexte(VisualElement? element, int profondeur)
    {
        TextElement? secours = null;
        return Chercher(element, profondeur, ref secours) ?? secours;
    }

    private static TextElement? Chercher(VisualElement? element, int profondeur, ref TextElement? secours)
    {
        if (element == null || profondeur > 60)
            return null;
        var texte = element.TryCast<TextElement>();
        if (texte != null && !string.IsNullOrEmpty(texte.text) && texte.resolvedStyle.display != DisplayStyle.None)
        {
            try
            {
                var police = texte.resolvedStyle.unityFontDefinition;
                if (police.fontAsset != null || police.font != null || texte.resolvedStyle.unityFont != null)
                    return texte;
            }
            catch (Exception)
            {
                // On garde ce texte comme solution de secours.
            }
            secours ??= texte;
        }
        for (int i = 0; i < element.childCount; i++)
        {
            var trouve = Chercher(element.ElementAt(i), profondeur + 1, ref secours);
            if (trouve != null)
                return trouve;
        }
        return null;
    }

    /// <summary>Un clic gauche sur la bulle (lu avec l'Input System du jeu) ?</summary>
    private static bool ClicSurLaBulle(out bool surLeBouton)
    {
        surLeBouton = false;
        if (_forcerFermeture)
        {
            _forcerFermeture = false;
            return true;
        }
        try
        {
            var souris = UnityEngine.InputSystem.Mouse.current;
            if (souris == null || _cadre == null || _racine == null || !souris.leftButton.wasPressedThisFrame)
                return false;
            var ecranPos = souris.position.ReadValue();
            // Coordonnées de l'écran (origine en bas) → coordonnées de l'interface (origine en haut, mise à l'échelle).
            float echelle = Screen.width > 0 ? _racine.worldBound.width / Screen.width : 1f;
            var p = new Vector2(ecranPos.x * echelle, (Screen.height - ecranPos.y) * echelle);
            surLeBouton = _bouton != null && _bouton.resolvedStyle.display != DisplayStyle.None && _bouton.worldBound.Contains(p);
            return _cadre.worldBound.Contains(p);
        }
        catch (Exception)
        {
            // Pas de souris lisible : la bulle se fermera au clic dans l'application.
            return false;
        }
    }

    private static void Remplir(Bulle b)
    {
        var couleur = b.Priorite == "Urgent" ? new Color(0.90f, 0.28f, 0.30f, 1f)
            : b.Priorite == "Important" ? new Color(0.96f, 0.65f, 0.14f, 1f)
            : new Color(0.30f, 0.55f, 0.96f, 1f);

        _titre!.text = b.Titre;
        Style(_titre, s => s.color = new StyleColor(couleur));
        Style(_bandeau!, s => s.backgroundColor = new StyleColor(couleur));
        _texte!.text = b.Texte;

        _suggestions!.Clear();
        foreach (var suggestion in b.Suggestions)
        {
            var ligne = new Label("→ " + suggestion) { pickingMode = PickingMode.Ignore };
            if (_modele != null)
                Style(ligne, s => s.unityFontDefinition = new StyleFontDefinition(_modele.resolvedStyle.unityFontDefinition));
            Style(ligne, s =>
            {
                s.fontSize = new StyleLength(13f);
                s.color = new StyleColor(new Color(0.68f, 0.71f, 0.76f, 1f));
                s.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            });
            _suggestions.Add(ligne);
        }

        // Le bouton « Appliquer » (seulement si l'adjoint sait appliquer la consigne).
        if (_bouton == null)
        {
            _bouton = new Label { pickingMode = PickingMode.Ignore };
            if (_modele != null)
                Style(_bouton, s => s.unityFontDefinition = new StyleFontDefinition(_modele.resolvedStyle.unityFontDefinition));
            Style(_bouton, s =>
            {
                s.fontSize = new StyleLength(14f);
                s.color = new StyleColor(Color.white);
                s.marginTop = new StyleLength(8f);
                s.paddingTop = new StyleLength(6f);
                s.paddingBottom = new StyleLength(6f);
                s.paddingLeft = new StyleLength(12f);
                s.paddingRight = new StyleLength(12f);
                s.alignSelf = new StyleEnum<Align>(Align.FlexStart);
                s.borderTopLeftRadius = new StyleLength(6f);
                s.borderTopRightRadius = new StyleLength(6f);
                s.borderBottomLeftRadius = new StyleLength(6f);
                s.borderBottomRightRadius = new StyleLength(6f);
                s.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            });
        }
        _suggestions.Add(_bouton);
        if (b.Action != null)
        {
            _bouton.text = $"✔ Appliquer : {b.Action.Libelle}";
            Style(_bouton, s => s.backgroundColor = new StyleColor(couleur));
            Style(_bouton, s => s.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex));
        }
        else
            Style(_bouton, s => s.display = new StyleEnum<DisplayStyle>(DisplayStyle.None));

        _cadre!.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
        _cadre.BringToFront();
    }

    /// <summary>
    /// Applique un style ; si une propriété n'existe pas dans la version compilée du
    /// jeu, on l'ignore (la bulle sera juste un peu moins jolie) au lieu de tout couper.
    /// </summary>
    private static void Style(VisualElement element, Action<IStyle> appliquer)
    {
        try
        {
            appliquer(element.style);
        }
        catch (Exception e)
        {
            Plugin.Journal.LogWarning($"Bulle : style ignoré ({e.Message}).");
        }
    }
}
