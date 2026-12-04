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
/// Espion v8 (centre de données) : quand FM affiche une carte de chaleur, une carte des passes,
/// les positions moyennes, les zones d'action ou la courbe des xG, on note ce qu'il dessine dans
/// BepInEx\AdjointFM-centre-donnees.txt. Lecture seule : rien n'est modifié dans le jeu.
///
/// Deux relevés :
///  1. Les composants de dessin du centre de données (au moment où FM les dessine) : la grille de
///     la carte de chaleur, la position et les passes de chaque joueur, les zones d'action, les xG.
///  2. Hors match en direct, toute donnée écrite pour l'interface dont le type parle d'analyse
///     (HeatMap, PassMap, Xg, ActionZone…), au plus quelques fois par chemin.
/// </summary>
internal static class EspionCentreDeDonnees
{
    private static StreamWriter? _fichier;
    private static int _lignes;
    private const int MaxLignes = 4000;

    /// <summary>Le dernier « Bindings » vu (pour relire la donnée liée à un composant).</summary>
    internal static Bindings? DernieresLiaisons;

    /// <summary>La minute du match en direct (-1 hors match) : notée sur chaque relevé pour suivre l'évolution.</summary>
    internal static volatile int MinuteDuMatch = -1;

    private static readonly Dictionary<IntPtr, float> ProchainRelevé = new();
    private static readonly HashSet<string> DejaNotes = new();
    private static readonly Dictionary<IntPtr, bool> TypesAnalyse = new();
    private static readonly Dictionary<string, int> NotesParChemin = new();
    private static readonly Dictionary<string, float> DernierParChemin = new();

    private static readonly string[] MotsAnalyse =
    {
        "HeatMap", "PassMap", "AveragePosition", "ActionZone", "ShotMap", "Xg", "XG", "Analysis",
        "Visualisation", "Visulisation", "DataHub", "MatchStat", "PlayerStat", "TeamStat", "Polygon", "Segment",
    };

    public static void Installer(Harmony harmony)
    {
        try
        {
            _fichier = new StreamWriter(Path.Combine(Paths.BepInExRootPath, "AdjointFM-centre-donnees.txt"), append: true) { AutoFlush = true };
            _fichier.WriteLine($"# AdjointFM {Plugin.Version} — espion du centre de données — {System.DateTime.Now:yyyy-MM-dd HH:mm}");
            Accrocher(harmony, typeof(FMHeatMap), nameof(FMHeatMap.OnGenerateVisualContent), nameof(ApresCarteDeChaleur));
            Accrocher(harmony, typeof(FMPassMapPanel), nameof(FMPassMapPanel.OnGenerateVisualContent), nameof(ApresCarteDesPasses));
            Accrocher(harmony, typeof(FMAveragePositionsMap), nameof(FMAveragePositionsMap.OnGenerateVisualContent), nameof(ApresPositionsMoyennes));
            Accrocher(harmony, typeof(FMActionZonesPanel), nameof(FMActionZonesPanel.OnGenerateVisualContent), nameof(ApresZonesDAction));
            Accrocher(harmony, typeof(FMXGMatchStoryChart), nameof(FMXGMatchStoryChart.ConfigureDatapointVisualElements), nameof(ApresCourbeXg));
            Plugin.Journal.LogInfo("Espion du centre de données installé (BepInEx\\AdjointFM-centre-donnees.txt).");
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
        if (_lignes >= MaxLignes)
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
            if (lignes > 0 && colonnes > 0 && lignes <= 64 && colonnes <= 64)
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
            if (!Pret(__instance)) return;
            Noter($"COURBE DES XG | donnée = {Liee(__instance.m_xgDatasetKey.m_key)}");
        }
        catch (Exception e) { Noter($"COURBE DES XG erreur : {e.Message}"); }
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

    // ------------------------------------------------------------------ 2. les données d'analyse écrites pour l'interface

    /// <summary>
    /// Appelé par l'espion des écritures (Bindings.SetInternal), en match comme hors match. Chaque
    /// chemin est noté au plus 20 fois, et pas plus d'une fois toutes les 30 secondes (pour suivre
    /// l'évolution pendant le match sans ralentir le jeu).
    /// </summary>
    internal static void ObserverEcriture(Bindings liaisons, ulong cle, TypedValue? valeur)
    {
        DernieresLiaisons = liaisons;
        if (_lignes >= MaxLignes || valeur == null)
            return;
        try
        {
            var objet = valeur.Get();
            if (objet == null)
                return;
            // Le type de chaque classe n'est examiné qu'une fois (FM écrit beaucoup de données).
            IntPtr classe = IL2CPP.il2cpp_object_get_class(objet.Pointer);
            if (!TypesAnalyse.TryGetValue(classe, out bool analyse))
            {
                string nom = objet.GetIl2CppType().Name;
                analyse = MotsAnalyse.Any(m => nom.Contains(m, StringComparison.Ordinal));
                TypesAnalyse[classe] = analyse;
            }
            if (!analyse)
                return;
            string type = objet.GetIl2CppType().Name;
            string chemin = liaisons.m_nodes != null && liaisons.m_nodes.TryGetValue(cle, out var noeud) && noeud != null ? Chemin(noeud) : $"clé {cle}";
            NotesParChemin.TryGetValue(chemin, out int deja);
            float maintenant = Time.unscaledTime;
            if (deja >= 20 || (DernierParChemin.TryGetValue(chemin, out float dernier) && maintenant - dernier < 30f))
                return;
            NotesParChemin[chemin] = deja + 1;
            DernierParChemin[chemin] = maintenant;
            Noter($"DONNÉE {type} | {chemin} = {Decrire(valeur, 0)}");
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
                for (int i = 0; i < liste.Count && i < 80; i++)
                    morceaux.Add(Decrire(liste[i], profondeur + 1));
                return $"[{liste.Count} : {string.Join(" | ", morceaux)}{(liste.Count > 80 ? " | …" : "")}]";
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
