using System.Text;
using BepInEx;
using FM.UI;
using HarmonyLib;
using SI.Core;
using SI.Interop;

namespace AdjointFM.Plugin;

/// <summary>
/// Mode espion (préparation des boutons « appliquer la consigne ») : note dans
/// BepInEx\AdjointFM-espion.txt ce que l'interface de FM27 envoie quand TU
/// modifies la tactique en match (consigne individuelle, mentalité, cri de bord
/// de terrain…). Ne modifie rien : il observe EventSubsystem.SendEvent.
/// Avec ce fichier, les boutons de l'adjoint pourront envoyer exactement la même chose.
/// </summary>
internal static class EspionConsignes
{
    private static readonly HashSet<string> TypesVus = new();
    private static StreamWriter? _fichier;

    public static void Installer()
    {
        try
        {
            _fichier = new StreamWriter(Path.Combine(Paths.BepInExRootPath, "AdjointFM-espion.txt"), append: true) { AutoFlush = true };
            _fichier.WriteLine($"# AdjointFM {Plugin.Version} — espion des consignes — {System.DateTime.Now:yyyy-MM-dd HH:mm}");
            var harmony = new Harmony("fr.adjointfm.espion");
            var cible = AccessTools.Method(typeof(EventSubsystem), nameof(EventSubsystem.SendEvent));
            harmony.Patch(cible, prefix: new HarmonyMethod(typeof(EspionConsignes), nameof(Avant)));
            Plugin.Journal.LogInfo("Espion des consignes installé (BepInEx\\AdjointFM-espion.txt).");
        }
        catch (Exception e)
        {
            Plugin.Journal.LogWarning($"Espion des consignes non installé : {e.Message}");
        }
    }

    // Le nom du paramètre doit être celui de la méthode du jeu : « evt ».
    private static void Avant(EventBase evt)
    {
        try
        {
            if (evt == null)
                return;
            string type = evt.GetIl2CppType().Name;

            // Chaque type d'événement est noté une fois (pour découvrir ceux qui servent en match).
            if (TypesVus.Add(type))
                Ecrire($"type vu : {type}");

            bool interessant = type.Contains("Tactic") || type.Contains("Shout") || type.Contains("Instruction")
                               || type.Contains("Substitut") || type.Contains("Mentality") || type.Contains("Role")
                               || type.Contains("Player");
            if (!interessant)
                return;

            var ligne = new StringBuilder($"{System.DateTime.Now:HH:mm:ss} {type}");
            if (evt.TryCast<ModifyTacticEvent>() is { } m)
                ligne.Append($" | Target={Reference(m.Target)} | Data={Valeur(m.Data)} | SecondaryData={Valeur(m.SecondaryData)} | Team={Valeur(m.Team)} | IsAddingSlot={m.IsAddingSlot}");
            if (evt.TryCast<QuickChangeTacticInstructionEvent>() is { } q)
                ligne.Append($" | TargetHandler={Reference(q.TargetHandler)} | Direction={q.Direction} | Data={Valeur(q.Data)}");
            if (evt.TryCast<TouchlineShoutEvent>() is { } t)
                ligne.Append($" | Target={Reference(t.Target)} | Data={Valeur(t.Data)}");
            Ecrire(ligne.ToString());
        }
        catch (Exception)
        {
            // L'espion ne doit jamais gêner le jeu.
        }
    }

    private static string Reference(InteropReference? r)
    {
        if (r == null)
            return "null";
        var morceaux = new List<string>();
        try
        {
            var ids = r.m_id;
            if (ids != null)
                for (int i = 0; i < ids.Count; i++)
                    morceaux.Add($"{ids[i].ID}={ids[i].Value}");
        }
        catch (Exception)
        {
            morceaux.Add("?");
        }
        return $"{r.GetIl2CppType().Name}[{string.Join(",", morceaux)}]";
    }

    private static string Valeur(TypedValue? v)
    {
        if (v == null)
            return "null";
        try
        {
            var objet = v.Get();
            string typeObjet = objet == null ? "null" : objet.GetIl2CppType().Name;
            string texte = v.AsString();
            if (objet?.TryCast<InteropReference>() is { } reference)
                texte = Reference(reference);
            return $"{texte} ({typeObjet})";
        }
        catch (Exception e)
        {
            return $"? ({e.Message})";
        }
    }

    private static void Ecrire(string ligne)
    {
        try { _fichier?.WriteLine(ligne); } catch (Exception) { }
    }
}
