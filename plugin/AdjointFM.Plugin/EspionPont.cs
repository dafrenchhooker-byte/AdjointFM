using FM.GamePlugin;
using HarmonyLib;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Core;
using SI.Interop;

namespace AdjointFM.Plugin;

/// <summary>
/// Espion v7 : le « pont » entre l'interface et le moteur de FM27 (GameInteropSubsystem).
/// Pour écrire une propriété (mentalité, cible du marquage, curseur…), l'interface :
///   1. déclare une donnée (AddData / SetData : par exemple la tactique du match) ;
///   2. crée des nœuds rattachés à des propriétés de cette donnée (AddNode / SetTarget) ;
///   3. écrit la valeur (UpdateChannelData).
/// L'espion garde en mémoire, sans rien écrire, qui est le parent de quel nœud et vers
/// quelle donnée il pointe ; à chaque écriture de valeur, il note la chaîne complète
/// (nœud → parents → données). C'est cette suite que l'adjoint pourra rejouer.
/// Ne modifie rien.
/// </summary>
internal static class EspionPont
{
    /// <summary>Le pont du jeu (pour rejouer plus tard la même suite).</summary>
    internal static GameInteropSubsystem? Pont { get; private set; }

    private static readonly Dictionary<ulong, (ulong Parent, string Propriete)> Noeuds = new();
    private static readonly Dictionary<ulong, ulong> Cibles = new();
    private static readonly Dictionary<ulong, string> Donnees = new();
    private static int _ecritures;

    public static void Installer(Harmony harmony)
    {
        var type = typeof(GameInteropSubsystem);
        void Patcher(string methode, string prefixe)
        {
            try
            {
                harmony.Patch(AccessTools.Method(type, methode), prefix: new HarmonyMethod(typeof(EspionPont), prefixe));
            }
            catch (Exception e)
            {
                Plugin.Journal.LogWarning($"Espion v7 : {methode} non suivi ({e.Message}).");
            }
        }
        Patcher(nameof(GameInteropSubsystem.AddNode), nameof(AvantAddNode));
        Patcher(nameof(GameInteropSubsystem.RemoveNode), nameof(AvantRemoveNode));
        Patcher(nameof(GameInteropSubsystem.SetTarget), nameof(AvantSetTarget));
        Patcher(nameof(GameInteropSubsystem.SetData), nameof(AvantSetData));
        Patcher(nameof(GameInteropSubsystem.ReleaseData), nameof(AvantReleaseData));
        Patcher(nameof(GameInteropSubsystem.UpdateChannelData), nameof(AvantUpdateChannelData));
        Plugin.Journal.LogInfo("Espion v7 (pont du jeu) installé.");
    }

    // Les noms des paramètres sont ceux des méthodes du jeu.
    private static void AvantAddNode(GameInteropSubsystem __instance, Bindings.Key key, Bindings.Key parentKey, PropertyID property)
    {
        try
        {
            Pont ??= __instance;
            Noeuds[key.m_key] = (parentKey.m_key, property.ToString());
        }
        catch (Exception) { }
    }

    private static void AvantRemoveNode(Bindings.Key key)
    {
        try { Noeuds.Remove(key.m_key); Cibles.Remove(key.m_key); } catch (Exception) { }
    }

    private static void AvantSetTarget(Bindings.Key key, Bindings.DataKey targetKey)
    {
        try { Cibles[key.m_key] = targetKey.m_key; } catch (Exception) { }
    }

    private static void AvantSetData(Bindings.DataKey key, TypedValue value)
    {
        try
        {
            // On ne garde que les références (tactique, joueur…), pas tout l'affichage.
            if (value?.Get()?.TryCast<InteropReference>() is { } r)
                Donnees[key.m_key] = EspionConsignes.DecrireReference(r);
        }
        catch (Exception) { }
    }

    private static void AvantReleaseData(Bindings.DataKey key)
    {
        try { Donnees.Remove(key.m_key); } catch (Exception) { }
    }

    private static void AvantUpdateChannelData(GameInteropSubsystem __instance, Bindings.Key key, TypedValue data)
    {
        try
        {
            Pont ??= __instance;
            if (_ecritures++ > 400)
                return;
            var lignes = new List<string>
            {
                $"{System.DateTime.Now:HH:mm:ss} PONT écriture nœud {key.m_key} = {EspionConsignes.DecrireValeur(data)}",
            };
            ulong courant = key.m_key;
            for (int i = 0; i < 12 && courant != 0; i++)
            {
                string propriete = Noeuds.TryGetValue(courant, out var n) ? n.Propriete : "?";
                string cible = Cibles.TryGetValue(courant, out var d)
                    ? $" → donnée {d} = {(Donnees.TryGetValue(d, out var v) ? v : "?")}"
                    : "";
                lignes.Add($"    {new string(' ', i * 2)}nœud {courant} [{propriete}]{cible}");
                courant = Noeuds.TryGetValue(courant, out var p) ? p.Parent : 0;
            }
            EspionConsignes.EcrireLigne(string.Join("\n", lignes));
        }
        catch (Exception e)
        {
            EspionConsignes.EcrireLigne($"PONT erreur : {e.Message}");
        }
    }
}
