using AdjointFM.Protocole;
using UnityEngine;

namespace AdjointFM.Plugin;

/// <summary>
/// La bulle de l'adjoint dessinée directement dans FM27 (IMGUI de Unity), en bas
/// à gauche de l'écran. Expérimental : à la moindre erreur, elle se désactive et
/// l'application AdjointFM reste là pour afficher les messages.
///
/// Photo de l'adjoint : déposer une image « adjoint.png » dans
/// BepInEx\plugins\AdjointFM (sinon, un rond avec l'initiale).
/// </summary>
internal static class BulleEnJeu
{
    private sealed record Bulle(string Titre, string Texte, string[] Suggestions, string Priorite, float Duree);

    private static readonly Queue<Bulle> File = new();
    private static readonly object Verrou = new();
    private static Bulle? _actuelle;
    private static float _finActuelle;
    private static bool _desactivee;
    private static bool _stylesPrets;

    private static GUIStyle? _styleTitre, _styleTexte, _styleSuggestion, _styleInitiale;
    private static Texture2D? _fond, _info, _important, _urgent, _photo;

    /// <summary>Appelé depuis la boucle du jeu quand l'application envoie une bulle.</summary>
    public static void Afficher(MessageProtocole message)
    {
        if (_desactivee || string.IsNullOrWhiteSpace(message.Texte))
            return;
        string texte = message.Texte!;
        var suggestions = message.Suggestions?.Take(2).ToArray() ?? Array.Empty<string>();
        float duree = Mathf.Clamp(6f + (texte.Length + suggestions.Sum(s => s.Length)) / 22f, 7f, 22f);
        lock (Verrou)
        {
            // Pas plus de 3 bulles en attente : on garde les plus récentes.
            while (File.Count >= 3) File.Dequeue();
            File.Enqueue(new Bulle(message.Titre ?? "Adjoint", texte, suggestions, message.Priorite ?? "Info", duree));
        }
    }

    /// <summary>À appeler depuis OnGUI.</summary>
    public static void Dessiner()
    {
        if (_desactivee)
            return;
        try
        {
            float maintenant = Time.unscaledTime;
            if (_actuelle == null || maintenant > _finActuelle)
            {
                lock (Verrou)
                    _actuelle = File.Count > 0 ? File.Dequeue() : null;
                if (_actuelle != null)
                    _finActuelle = maintenant + _actuelle.Duree;
            }
            if (_actuelle == null)
                return;

            PreparerStyles();
            var b = _actuelle;

            float largeur = Mathf.Min(620f, Screen.width * 0.42f);
            const float marge = 14f, avatar = 64f;
            float largeurTexte = largeur - avatar - 3 * marge;

            var titre = new GUIContent(b.Titre);
            var texte = new GUIContent(b.Texte);
            float hauteur = marge + 24f + _styleTexte!.CalcHeight(texte, largeurTexte) + 6f;
            foreach (var s in b.Suggestions)
                hauteur += _styleSuggestion!.CalcHeight(new GUIContent("→ " + s), largeurTexte) + 2f;
            hauteur = Mathf.Max(hauteur + marge, avatar + 2 * marge);

            float x = 24f, y = Screen.height - hauteur - 150f;
            var cadre = new Rect(x, y, largeur, hauteur);

            GUI.DrawTexture(cadre, _fond);
            GUI.DrawTexture(new Rect(x, y, 6f, hauteur), CouleurDe(b.Priorite));

            var rectAvatar = new Rect(x + marge + 4f, y + marge, avatar, avatar);
            if (_photo != null)
                GUI.DrawTexture(rectAvatar, _photo);
            else
            {
                GUI.DrawTexture(rectAvatar, CouleurDe(b.Priorite));
                GUI.Label(rectAvatar, "A", _styleInitiale);
            }

            float tx = x + avatar + 2 * marge + 4f, ty = y + marge;
            GUI.Label(new Rect(tx, ty, largeurTexte, 24f), titre, _styleTitre);
            ty += 24f;
            float h = _styleTexte.CalcHeight(texte, largeurTexte);
            GUI.Label(new Rect(tx, ty, largeurTexte, h), texte, _styleTexte);
            ty += h + 6f;
            foreach (var s in b.Suggestions)
            {
                var contenu = new GUIContent("→ " + s);
                float hs = _styleSuggestion!.CalcHeight(contenu, largeurTexte);
                GUI.Label(new Rect(tx, ty, largeurTexte, hs), contenu, _styleSuggestion);
                ty += hs + 2f;
            }
        }
        catch (Exception e)
        {
            _desactivee = true;
            Plugin.Journal.LogWarning($"Bulle dans le jeu désactivée (non prise en charge) : {e.Message}");
        }
    }

    private static Texture2D CouleurDe(string priorite) =>
        priorite == "Urgent" ? _urgent! : priorite == "Important" ? _important! : _info!;

    private static void PreparerStyles()
    {
        if (_stylesPrets)
            return;
        _fond = Uni(new Color(0.09f, 0.10f, 0.12f, 0.92f));
        _info = Uni(new Color(0.30f, 0.55f, 0.96f, 1f));
        _important = Uni(new Color(0.96f, 0.65f, 0.14f, 1f));
        _urgent = Uni(new Color(0.90f, 0.28f, 0.30f, 1f));

        _styleTitre = new GUIStyle { fontSize = 18, fontStyle = FontStyle.Bold, wordWrap = false };
        _styleTitre.normal.textColor = Color.white;
        _styleTexte = new GUIStyle { fontSize = 16, wordWrap = true, richText = false };
        _styleTexte.normal.textColor = new Color(0.93f, 0.94f, 0.96f, 1f);
        _styleSuggestion = new GUIStyle { fontSize = 14, wordWrap = true };
        _styleSuggestion.normal.textColor = new Color(0.68f, 0.71f, 0.76f, 1f);
        _styleInitiale = new GUIStyle { fontSize = 30, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        _styleInitiale.normal.textColor = Color.white;

        _photo = ChargerPhoto();
        _stylesPrets = true;
    }

    private static Texture2D Uni(Color couleur)
    {
        var t = new Texture2D(1, 1);
        t.SetPixel(0, 0, couleur);
        t.Apply();
        return t;
    }

    private static Texture2D? ChargerPhoto()
    {
        try
        {
            string chemin = Path.Combine(Path.GetDirectoryName(typeof(BulleEnJeu).Assembly.Location) ?? "", "adjoint.png");
            if (!System.IO.File.Exists(chemin))
                return null;
            var t = new Texture2D(2, 2);
            return ImageConversion.LoadImage(t, System.IO.File.ReadAllBytes(chemin)) ? t : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
