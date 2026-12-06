using System.Text;
using BepInEx;
using FM.UI;
using HarmonyLib;
using Il2CppInterop.Runtime;
using SI.Bindable;
using SI.Core;
using SI.Interop;
using UnityEngine;
using UnityEngine.UIElements;

namespace AdjointFM.Plugin;

/// <summary>
/// Espion v9 (centre de données) : quand FM affiche une carte de chaleur, une carte des passes,
/// les positions moyennes, les zones d'action ou la courbe des xG, on note ce qu'il dessine dans
/// BepInEx\AdjointFM-centre-donnees.txt. Lecture seule : rien n'est modifié dans le jeu.
///
/// Trois choses :
///  1. Les composants de dessin du centre de données (au moment où FM les dessine), avec les données
///     voisines de la carte de chaleur (pour savoir de quelle équipe ou de quel joueur elle parle).
///     Les listes sont notées en entier.
///  2. Hors match, chaque fiche ou liste écrite pour l'interface (centre de données de la saison),
///     une fois par emplacement.
///  3. La lecture utile : en match, les xG, zones, passes et positions sont transmis à LecteurCentre.
/// </summary>
internal static class EspionCentreDeDonnees
{
    private static StreamWriter? _fichier;
    private static int _lignes;
    private const int MaxLignes = 4000;
    private static int _lignesSaison;
    private const int MaxLignesSaison = 3000, MaxParVue = 60, MaxCaracteres = 6000;
    private static readonly Dictionary<ulong, (int Fois, float Prochain)> ClesVues = new();
    private static readonly Dictionary<IntPtr, float> ProchaineLecture = new();
    private static readonly Dictionary<string, int> NotesParVue = new();
    private static readonly Dictionary<IntPtr, bool> ClassesUtiles = new();

    // Les derniers composants affichés : relus régulièrement par LecteurCentre (Relire).
    private static FMXGMatchStoryChart? _xg;
    private static FMActionZonesPanel? _zones;
    private static FMPassMapPanel? _passes;
    private static FMAveragePositionsMap? _positions;

    /// <summary>Le dernier « Bindings » vu (pour relire la donnée liée à un composant).</summary>
    internal static Bindings? DernieresLiaisons;

    /// <summary>La minute du match en direct (-1 hors match) : notée sur chaque relevé pour suivre l'évolution.</summary>
    internal static volatile int MinuteDuMatch = -1;

    private static readonly Dictionary<IntPtr, float> ProchainRelevé = new();
    private static readonly HashSet<string> DejaNotes = new();

    public static void Installer(Harmony harmony)
    {
        try
        {
            if (Plugin.Espions)
            {
                _fichier = new StreamWriter(Path.Combine(Paths.BepInExRootPath, "AdjointFM-centre-donnees.txt"), append: true) { AutoFlush = true };
                _fichier.WriteLine($"# AdjointFM {Plugin.Version} — espion du centre de données — {System.DateTime.Now:yyyy-MM-dd HH:mm}");
            }
            if (Plugin.Espions) // la carte de chaleur n'est pas encore décodée : relevée seulement pour la recherche
                Accrocher(harmony, typeof(FMHeatMap), nameof(FMHeatMap.OnGenerateVisualContent), nameof(ApresCarteDeChaleur));
            Accrocher(harmony, typeof(FMPassMapPanel), nameof(FMPassMapPanel.OnGenerateVisualContent), nameof(ApresCarteDesPasses));
            Accrocher(harmony, typeof(FMAveragePositionsMap), nameof(FMAveragePositionsMap.OnGenerateVisualContent), nameof(ApresPositionsMoyennes));
            Accrocher(harmony, typeof(FMActionZonesPanel), nameof(FMActionZonesPanel.OnGenerateVisualContent), nameof(ApresZonesDAction));
            Accrocher(harmony, typeof(FMXGMatchStoryChart), nameof(FMXGMatchStoryChart.ConfigureDatapointVisualElements), nameof(ApresCourbeXg));
            Plugin.Journal.LogInfo(Plugin.Espions ? "Espion du centre de données installé (BepInEx\\AdjointFM-centre-donnees.txt)." : "Lecture du centre de données installée (espions coupés).");
        }
        catch (Exception e)
        {
            Plugin.Journal.LogWarning($"Espion du centre de données non installé : {e.Message}");
        }
    }

    private static void Accrocher(Harmony harmony, Type type, string methode, string apres)
    {
        try
        {
            var cible = AccessTools.Method(type, methode);
            if (cible == null)
            {
                Ecrire($"(pas de méthode {type.Name}.{methode})");
                return;
            }
            harmony.Patch(cible, postfix: new HarmonyMethod(typeof(EspionCentreDeDonnees), apres));
        }
        catch (Exception e)
        {
            Ecrire($"(accroche {type.Name}.{methode} impossible : {e.Message})");
        }
    }

    // ------------------------------------------------------------------ 1. les composants de dessin

    /// <summary>Un composant redessiné souvent : au plus un relevé toutes les 3 secondes, et seulement s'il a changé.</summary>
    private static bool Pret(Il2CppSystem.Object composant)
    {
        if (!Plugin.Espions || _lignes >= MaxLignes)
            return false;
        var cle = composant.Pointer;
        float maintenant = Time.unscaledTime;
        if (ProchainRelevé.TryGetValue(cle, out float prochain) && maintenant < prochain)
            return false;
        ProchainRelevé[cle] = maintenant + 3f; // en match, la carte est relevée à nouveau dès qu'elle change
        return true;
    }

    private static void ApresCarteDeChaleur(FMHeatMap __instance)
    {
        try
        {
            if (!Pret(__instance)) return;
            int lignes = __instance.m_gridCellsAlongLength, colonnes = __instance.m_gridCellsAcrossWidth;
            var texte = new StringBuilder();
            texte.Append($"CARTE DE CHALEUR {lignes}x{colonnes} | donnée = {Liee(__instance.m_bindingDataKey.m_key)}");
            texte.Append(Voisins(__instance.m_bindingDataKey.m_key));
            if (lignes > 0 && colonnes > 0 && lignes <= 128 && colonnes <= 128)
            {
                texte.Append("\n    grille (longueur x largeur, intensité 0-1) :");
                for (int l = 0; l < lignes; l++)
                {
                    texte.Append("\n    ");
                    for (int c = 0; c < colonnes; c++)
                        texte.Append(__instance.GetCellIntensity(l, c, lignes, colonnes).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)).Append(' ');
                }
            }
            Noter(texte.ToString());
        }
        catch (Exception e) { Noter($"CARTE DE CHALEUR erreur : {e.Message}"); }
    }

    private static void ApresCarteDesPasses(FMPassMapPanel __instance)
    {
        try
        {
            _passes = __instance;
            if (PeutLire(__instance)) LecteurCentre.Passes(Valeur(__instance.m_bindingDataKey.m_key));
            if (!Pret(__instance)) return;
            var texte = new StringBuilder($"CARTE DES PASSES | donnée = {Liee(__instance.m_bindingDataKey.m_key)}");
            var points = __instance.m_playerDataPoints;
            if (points != null)
                for (int i = 0; i < points.Length; i++)
                {
                    var p = points[i];
                    if (p == null) continue;
                    texte.Append($"\n    joueur {i} : visible={p.Visible} position=({p.Position.x:0.###};{p.Position.y:0.###}) fiche={Decrire(p.DataRef, 0)}");
                    var passes = p.Passes;
                    if (passes != null)
                        for (int k = 0; k < passes.Count; k++)
                        {
                            var passe = passes[k];
                            texte.Append($"\n        → joueur {passe.ReceiverIndex} : couleur={passe.ColourScale:0.###} flèche={passe.ArrowScale:0.###}");
                        }
                }
            Noter(texte.ToString());
        }
        catch (Exception e) { Noter($"CARTE DES PASSES erreur : {e.Message}"); }
    }

    private static void ApresPositionsMoyennes(FMAveragePositionsMap __instance)
    {
        try
        {
            _positions = __instance;
            if (PeutLire(__instance)) LecteurCentre.Positions(Valeur(__instance.m_bindingDataKey.m_key));
            if (!Pret(__instance)) return;
            var texte = new StringBuilder($"POSITIONS MOYENNES | donnée = {Liee(__instance.m_bindingDataKey.m_key)}");
            var points = __instance.m_playerDataPoints;
            if (points != null)
                for (int i = 0; i < points.Length; i++)
                {
                    var p = points[i];
                    if (p == null) continue;
                    texte.Append($"\n    joueur {i} : visible={p.Visible} position=({p.Position.x:0.###};{p.Position.y:0.###}) fiche={Decrire(p.DataRef, 0)}");
                }
            Noter(texte.ToString());
        }
        catch (Exception e) { Noter($"POSITIONS MOYENNES erreur : {e.Message}"); }
    }

    private static void ApresZonesDAction(FMActionZonesPanel __instance)
    {
        try
        {
            _zones = __instance;
            if (PeutLire(__instance)) LecteurCentre.Zones(Valeur(__instance.m_bindingDataKey.m_key));
            if (!Pret(__instance)) return;
            Noter($"ZONES D'ACTION | donnée = {Liee(__instance.m_bindingDataKey.m_key)}" +
                  $"\n    domicile = {Decrire(__instance.m_homeDataRef, 0)}\n    extérieur = {Decrire(__instance.m_awayDataRef, 0)}");
        }
        catch (Exception e) { Noter($"ZONES D'ACTION erreur : {e.Message}"); }
    }

    private static void ApresCourbeXg(FMXGMatchStoryChart __instance)
    {
        try
        {
            _xg = __instance;
            if (PeutLire(__instance)) LecteurCentre.Xg(Valeur(__instance.m_xgDatasetKey.m_key));
            if (!Pret(__instance)) return;
            Noter($"COURBE DES XG | donnée = {Liee(__instance.m_xgDatasetKey.m_key)}");
        }
        catch (Exception e) { Noter($"COURBE DES XG erreur : {e.Message}"); }
    }

    /// <summary>
    /// Appelé par le plugin toutes les deux secondes : relit la donnée des composants encore affichés
    /// et la transmet à LecteurCentre (qui ne garde que ce qui concerne le match en cours).
    /// </summary>
    internal static void Relire()
    {
        try
        {
            if (Affiche(_xg)) LecteurCentre.Xg(Valeur(_xg!.m_xgDatasetKey.m_key));
            if (Affiche(_zones)) LecteurCentre.Zones(Valeur(_zones!.m_bindingDataKey.m_key));
            if (Affiche(_passes)) LecteurCentre.Passes(Valeur(_passes!.m_bindingDataKey.m_key));
            if (Affiche(_positions)) LecteurCentre.Positions(Valeur(_positions!.m_bindingDataKey.m_key));
        }
        catch (Exception)
        {
            // Jamais gêner le jeu.
        }
    }

    /// <summary>Nouveau match : on oublie les composants du match précédent.</summary>
    internal static void OublierComposants()
    {
        _xg = null;
        _zones = null;
        _passes = null;
        _positions = null;
    }

    /// <summary>Lecture pour l'adjoint : au plus une fois par seconde et par composant.</summary>
    private static bool PeutLire(Il2CppSystem.Object composant)
    {
        float maintenant = Time.unscaledTime;
        if (ProchaineLecture.TryGetValue(composant.Pointer, out float prochaine) && maintenant < prochaine)
            return false;
        ProchaineLecture[composant.Pointer] = maintenant + 1f;
        return true;
    }

    private static bool Affiche(VisualElement? composant)
    {
        try { return composant != null && composant.panel != null; }
        catch (Exception) { return false; }
    }

    private static TypedValue? Valeur(ulong cle)
    {
        var liaisons = DernieresLiaisons;
        if (cle == 0 || liaisons?.m_nodes == null || !liaisons.m_nodes.TryGetValue(cle, out var noeud) || noeud == null)
            return null;
        return noeud.Value;
    }

    /// <summary>Les données voisines de la carte de chaleur (parent et grand-parent) : de qui parle-t-elle ?</summary>
    private static string Voisins(ulong cle)
    {
        try
        {
            var liaisons = DernieresLiaisons;
            if (cle == 0 || liaisons?.m_nodes == null || !liaisons.m_nodes.TryGetValue(cle, out var noeud) || noeud == null)
                return "";
            var texte = new StringBuilder();
            var parent = noeud.Parent;
            for (int niveau = 1; niveau <= 2 && parent != null; niveau++, parent = parent.Parent)
            {
                texte.Append($"\n    voisins niveau {niveau} ({Chemin(parent)}) :");
                int n = 0;
                for (var enfant = parent.FirstChild; enfant != null && n < 40; enfant = enfant.NextSibling, n++)
                {
                    if (enfant.Pointer == noeud.Pointer) continue;
                    string valeur = Decrire(enfant.Value, 3);
                    if (valeur.Length > 1500) valeur = valeur.Substring(0, 1500) + " …";
                    texte.Append($"\n        {enfant.Name} = {valeur}");
                }
            }
            return texte.ToString();
        }
        catch (Exception e)
        {
            return $"\n    voisins : ? ({e.Message})";
        }
    }

    /// <summary>La donnée que l'interface a liée à ce composant (relue dans les liaisons de FM).</summary>
    private static string Liee(ulong cle)
    {
        try
        {
            var liaisons = DernieresLiaisons;
            if (cle == 0 || liaisons?.m_nodes == null || !liaisons.m_nodes.TryGetValue(cle, out var noeud) || noeud == null)
                return $"(clé {cle} introuvable)";
            return $"{Chemin(noeud)} = {Decrire(noeud.Value, 0)}";
        }
        catch (Exception e)
        {
            return $"? ({e.Message})";
        }
    }

    // ------------------------------------------------------------------ 2. le centre de données de la saison

    /// <summary>
    /// Appelé par l'espion des écritures (Bindings.SetInternal). Hors match, chaque fiche ou liste
    /// écrite pour l'interface est notée une fois par emplacement (au plus 60 par écran, 3000 en tout),
    /// pour décoder les pages « saison » du centre de données.
    /// </summary>
    internal static void ObserverEcriture(Bindings liaisons, ulong cle, TypedValue? valeur)
    {
        DernieresLiaisons = liaisons;
        if (!Plugin.Espions || MinuteDuMatch >= 0 || _lignesSaison >= MaxLignesSaison || valeur == null)
            return;
        // Un même emplacement sert à plusieurs pages : noté au plus 3 fois, à 5 secondes d'intervalle.
        float maintenant = Time.unscaledTime;
        if (ClesVues.TryGetValue(cle, out var vu) && (vu.Fois >= 3 || maintenant < vu.Prochain))
            return;
        try
        {
            var objet = valeur.Get();
            if (objet == null)
                return;
            // Seules les fiches et les listes nous intéressent (le type de chaque classe n'est examiné qu'une fois).
            IntPtr classe = IL2CPP.il2cpp_object_get_class(objet.Pointer);
            if (!ClassesUtiles.TryGetValue(classe, out bool utile))
            {
                utile = objet.TryCast<Record>() != null || objet.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>() != null;
                ClassesUtiles[classe] = utile;
            }
            ClesVues[cle] = (vu.Fois + 1, maintenant + 5f);
            if (!utile || liaisons.m_nodes == null || !liaisons.m_nodes.TryGetValue(cle, out var noeud) || noeud == null)
                return;
            string chemin = Chemin(noeud);
            var morceaux = chemin.Split('/');
            string vue = string.Join("/", morceaux.Take(Math.Min(3, morceaux.Length)));
            NotesParVue.TryGetValue(vue, out int deja);
            if (deja >= MaxParVue)
                return;
            string description = Decrire(valeur, 0);
            if (description.Length < 40)
                return; // fiche vide ou presque
            NotesParVue[vue] = deja + 1;
            if (description.Length > MaxCaracteres)
                description = description.Substring(0, MaxCaracteres) + " …(coupé)";
            if (DejaNotes.Add(chemin + description))
            {
                Ecrire($"{System.DateTime.Now:HH:mm:ss} SAISON | {chemin} = {description}");
                _lignesSaison++;
            }
        }
        catch (Exception)
        {
            // Jamais gêner le jeu.
        }
    }

    // ------------------------------------------------------------------ description des valeurs

    private static string Chemin(Bindings.Node noeud)
    {
        var morceaux = new List<string>();
        for (int i = 0; noeud != null && i < 30; i++, noeud = noeud.Parent)
            morceaux.Add(string.IsNullOrEmpty(noeud.Name) ? "·" : noeud.Name);
        morceaux.Reverse();
        return string.Join("/", morceaux);
    }

    private static string Decrire(TypedValue? v, int profondeur)
    {
        if (v == null)
            return "null";
        try
        {
            var objet = v.Get();
            if (objet == null)
                return v.AsString() ?? "null";
            return Decrire(objet, profondeur, v);
        }
        catch (Exception e)
        {
            return $"? ({e.Message})";
        }
    }

    private static string Decrire(Il2CppSystem.Object? objet, int profondeur, TypedValue? brut = null)
    {
        if (objet == null)
            return "null";
        try
        {
            string type = objet.GetIl2CppType().Name;
            if (profondeur > 6)
                return $"… ({type})";
            if (objet.TryCast<Record>() is { } fiche)
            {
                var morceaux = new List<string>();
                foreach (var paire in fiche)
                {
                    string description = "";
                    try { description = DynamicReference.GetPropertyDescriptionInternal(paire.Key); } catch (Exception) { }
                    morceaux.Add($"{paire.Key}{(string.IsNullOrEmpty(description) ? "" : $" ({description})")}={Decrire(paire.Value, profondeur + 1)}");
                    if (morceaux.Count >= 60) { morceaux.Add("…"); break; }
                }
                return $"{type}{{{string.Join("; ", morceaux)}}}";
            }
            if (objet.TryCast<InteropReference>() is { } reference)
                return EspionConsignes.DecrireReference(reference);
            if (objet.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>() is { } liste)
            {
                var morceaux = new List<string>();
                for (int i = 0; i < liste.Count && i < 200; i++)
                    morceaux.Add(Decrire(liste[i], profondeur + 1));
                return $"[{liste.Count} : {string.Join(" | ", morceaux)}{(liste.Count > 200 ? " | …" : "")}]";
            }
            if (objet.TryCast<Il2CppSystem.Collections.IEnumerable>() is { } enumerable && type != "String")
            {
                var morceaux = new List<string>();
                var e = enumerable.GetEnumerator();
                int n = 0;
                while (e.MoveNext() && n < 80)
                {
                    morceaux.Add(Decrire(e.Current, profondeur + 1));
                    n++;
                }
                return $"{type}[{string.Join(" | ", morceaux)}{(n >= 80 ? " | …" : "")}]";
            }
            return $"{brut?.AsString() ?? objet.ToString()} ({type})";
        }
        catch (Exception e)
        {
            return $"? ({e.Message})";
        }
    }

    private static void Noter(string texte)
    {
        // Le même contenu n'est noté qu'une fois (FM redessine souvent).
        if (!DejaNotes.Add(texte))
            return;
        int minute = MinuteDuMatch;
        Ecrire($"{System.DateTime.Now:HH:mm:ss}{(minute >= 0 ? $" [match {minute}']" : "")} {texte}");
        _lignes++;
    }

    private static void Ecrire(string ligne)
    {
        try { _fichier?.WriteLine(ligne); } catch (Exception) { }
    }
}
