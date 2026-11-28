using FM.GamePlugin;
using HarmonyLib;

namespace AdjointFM.Plugin;

/// <summary>
/// Espion v7 (version sûre) : le « pont » entre l'interface et le moteur de FM27.
/// L'interface n'envoie pas ses opérations une par une : elle les regroupe et les transmet
/// par paquets à GamePlugin.PerformChannelActions (une liste d'actions : créer un nœud,
/// lui donner une propriété, le relier à une donnée, écrire une valeur…).
/// On n'observe QUE cette fonction (sa seule entrée est une liste, comme pour l'espion des
/// consignes, qui fonctionne) : la première version, accrochée à six fonctions recevant des
/// structures, faisait planter FM au démarrage.
/// Quand un paquet contient une écriture de valeur, on note le paquet et la chaîne du nœud.
/// Ne modifie rien.
/// </summary>
internal static class EspionPont
{
    private static readonly Dictionary<ulong, ulong> Parents = new();
    private static readonly Dictionary<ulong, ulong> Proprietes = new();
    private static readonly Dictionary<ulong, ulong> Cibles = new();
    private static int _paquetsNotes;

    public static void Installer(Harmony harmony)
    {
        try
        {
            var methode = AccessTools.Method(typeof(GamePlugin), nameof(GamePlugin.PerformChannelActions));
            harmony.Patch(methode, prefix: new HarmonyMethod(typeof(EspionPont), nameof(AvantPaquet)));
            Plugin.Journal.LogInfo("Espion v7 (pont du jeu) installé.");
        }
        catch (Exception e)
        {
            Plugin.Journal.LogWarning($"Espion v7 non installé : {e.Message}");
        }
    }

    // Le nom du paramètre est celui de la méthode du jeu : « actions » (le second est ignoré).
    private static void AvantPaquet(Il2CppSystem.Collections.Generic.List<ChannelAction> actions)
    {
        try
        {
            if (actions == null)
                return;
            int n = actions.Count;
            List<ulong>? ecritures = null;
            for (int i = 0; i < n; i++)
            {
                var a = actions[i];
                switch (a.mode)
                {
                    case ChannelActionMode.AddNode: Parents[a.key] = a.additionalKey; break;
                    case ChannelActionMode.SetPropertyID: Proprietes[a.key] = a.additionalKey; break;
                    case ChannelActionMode.SetTarget: Cibles[a.key] = a.additionalKey; break;
                    case ChannelActionMode.RemoveNode:
                        Parents.Remove(a.key); Proprietes.Remove(a.key); Cibles.Remove(a.key);
                        break;
                    case ChannelActionMode.UpdateChannelData:
                        (ecritures ??= new List<ulong>()).Add(a.key);
                        break;
                }
            }
            if (ecritures == null || _paquetsNotes++ > 300)
                return;

            var lignes = new List<string> { $"{System.DateTime.Now:HH:mm:ss} PONT paquet de {n} actions, écriture(s) sur {string.Join(", ", ecritures)}" };
            for (int i = 0; i < n && i < 120; i++)
            {
                var a = actions[i];
                lignes.Add($"    {i}: {a.mode} clé={a.key} autre={a.additionalKey}");
            }
            foreach (var cle in ecritures)
            {
                lignes.Add($"    chaîne du nœud {cle} :");
                ulong courant = cle;
                for (int i = 0; i < 12 && courant != 0; i++)
                {
                    string prop = Proprietes.TryGetValue(courant, out var p) ? p.ToString() : "?";
                    string cible = Cibles.TryGetValue(courant, out var c) ? $" → donnée {c}" : "";
                    lignes.Add($"      {new string(' ', i * 2)}nœud {courant} propriété {prop}{cible}");
                    courant = Parents.TryGetValue(courant, out var parent) ? parent : 0;
                }
            }
            EspionConsignes.EcrireLigne(string.Join("\n", lignes));
        }
        catch (Exception e)
        {
            EspionConsignes.EcrireLigne($"PONT erreur : {e.Message}");
        }
    }
}
