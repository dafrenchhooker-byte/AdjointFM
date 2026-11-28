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
/// </summary>
internal static class BulleEnJeu
{
    private sealed record Bulle(string Titre, string Texte, string[] Suggestions, string Priorite, float Duree);

    private static readonly Queue<Bulle> File = new();
    private static Bulle? _actuelle;
    private static float _finActuelle;
    private static bool _desactivee;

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
        while (File.Count >= 3) File.Dequeue(); // on garde les plus récentes
        File.Enqueue(new Bulle(message.Titre ?? "Adjoint", texte, suggestions, message.Priorite ?? "Info", duree));
    }

    /// <summary>À appeler à chaque image (Update), avec l'écran de match s'il existe.</summary>
    public static void Actualiser(FMMatchUIComponent? ecran)
    {
        if (_desactivee)
            return;
        try
        {
            float maintenant = Time.unscaledTime;
            if (_actuelle != null && maintenant <= _finActuelle)
                return;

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

        VisualElement? racine = ecran.m_matchHeader?.panel?.visualTree
                                ?? ecran.m_matchOverviewRoot?.panel?.visualTree
                                ?? ecran.m_fullscreenMatchSimulationRoot?.panel?.visualTree;
        if (racine == null)
            return false;

        _cadre = new VisualElement { name = "AdjointFM-bulle", pickingMode = PickingMode.Ignore };
        Style(_cadre, s =>
        {
            s.position = new StyleEnum<Position>(Position.Absolute);
            s.left = new StyleLength(24f);
            s.bottom = new StyleLength(150f);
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
        Plugin.Journal.LogInfo("Bulle de l'adjoint ajoutée à l'écran de match.");
        return true;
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
            Style(ligne, s =>
            {
                s.fontSize = new StyleLength(13f);
                s.color = new StyleColor(new Color(0.68f, 0.71f, 0.76f, 1f));
                s.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            });
            _suggestions.Add(ligne);
        }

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
            Plugin.Journal.LogDebug($"Style ignoré : {e.Message}");
        }
    }
}
