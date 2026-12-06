using System.Text;
using BepInEx;
using FM.UI;
using HarmonyLib;
using SI.Core;
using SI.Bindable;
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
            if (Plugin.Espions)
            {
                _fichier = new StreamWriter(Path.Combine(Paths.BepInExRootPath, "AdjointFM-espion.txt"), append: true) { AutoFlush = true };
                _fichier.WriteLine($"# AdjointFM {Plugin.Version} — espion des consignes — {System.DateTime.Now:yyyy-MM-dd HH:mm}");
            }
            var harmony = new Harmony("fr.adjointfm.espion");
            var cible = AccessTools.Method(typeof(EventSubsystem), nameof(EventSubsystem.SendEvent));
            harmony.Patch(cible, prefix: new HarmonyMethod(typeof(EspionConsignes), nameof(Avant)));

            // v2 : FM modifie la tactique en écrivant directement une valeur dans ses données
            // (Bindings.SetInternal), pas par un événement. On note ces écritures quand elles
            // viennent de l'interface (option UpdateHandler = « transmettre au jeu »).
            var ecriture = AccessTools.Method(typeof(Bindings), nameof(Bindings.SetInternal));
            harmony.Patch(ecriture, prefix: new HarmonyMethod(typeof(EspionConsignes), nameof(AvantEcriture)));
            // v8 : le centre de données (cartes de chaleur, des passes, positions moyennes, xG…).
            EspionCentreDeDonnees.Installer(harmony);
            // Espions v6 (nœuds de la tactique) et v7 (pont du jeu) : recherches terminées, coupés
            // (ils alourdissaient FM et le fichier). Pour les relancer : EspionPont.Installer(harmony)
            // et RechercheV6 = true.
            Plugin.Journal.LogInfo(Plugin.Espions ? "Espion des consignes installé (BepInEx\\AdjointFM-espion.txt)." : "Lecture des consignes installée (espions coupés).");
        }
        catch (Exception e)
        {
            Plugin.Journal.LogWarning($"Espion des consignes non installé : {e.Message}");
        }
    }

    // Le nom du paramètre doit être celui de la méthode du jeu : « evt ».
    private static void Avant(EventSubsystem __instance, EventBase evt)
    {
        try
        {
            AppliquerConsignes.Evenements ??= __instance;
            if (evt == null)
                return;
            if (!Plugin.Espions)
            {
                // Sans espion : seulement ce qui sert au bouton « Appliquer ».
                if (evt.TryCast<FM.GamePlugin.EventToPlugin>() is { } o && o.Target != null && o.Target.GetIl2CppType().Name == "MatchTacticReference")
                    AppliquerConsignes.TactiqueVue = o.Target;
                return;
            }
            string type = evt.GetIl2CppType().Name;

            // Chaque type d'événement est noté une fois (pour découvrir ceux qui servent en match).
            if (TypesVus.Add(type))
                Ecrire($"type vu : {type}");

            // v3 : les ordres envoyés au moteur du jeu passent par EventToPlugin (identifiant + cible + valeur).
            if (evt.TryCast<FM.GamePlugin.EventToPlugin>() is { } ordre)
            {
                if (ordre.Target != null && ordre.Target.GetIl2CppType().Name == "MatchTacticReference")
                    AppliquerConsignes.TactiqueVue = ordre.Target;
                Ecrire($"{System.DateTime.Now:HH:mm:ss} ORDRE {ordre.ID} ({(uint)ordre.ID}) | Target={Reference(ordre.Target)} | Data={Valeur(ordre.DataToSend)}");
                return;
            }

            bool interessant = type.Contains("Tactic") || type.Contains("Shout") || type.Contains("Instruction")
                               || type.Contains("Substitut") || type.Contains("Mentality") || type.Contains("Role")
                               || type.Contains("Player") || type.Contains("Tweak");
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

    private static readonly Dictionary<string, int> EcrituresParChemin = new();
    private static readonly string[] MotsTactique =
        { "tactic", "instruction", "mentalit", "shout", "tweak", "role", "duty", "formation", "pi_", "consign",
        };

    /// <summary>v5 : fiches de joueurs du match déjà notées (une fois par joueur et par minute).</summary>
    private static readonly Dictionary<string, string> FichesJoueurs = new();

    // Noms des paramètres identiques à ceux du jeu : « key », « value », « flags ».
    private static void AvantEcriture(Bindings __instance, ref Bindings.Key key, TypedValue value, Bindings.SetFlags flags)
    {
        try
        {
            // v6 : tout ce qui s'écrit dans la tactique (« …/Tactic/… »), quelles que soient les options,
            // avec le nœud complet et ses voisins (pour le marquage individuel, les curseurs, la mentalité).
            if (RechercheV6 && key.m_key != 0 && SousTactique(__instance, key.m_key))
            {
                string cheminV6 = Chemin(__instance, key.m_key);
                if (cheminV6.Contains("/Tactic/") || cheminV6.EndsWith("/Tactic"))
                    DetaillerTactique(__instance, key.m_key, cheminV6, value, flags);
            }

            // v8 : données d'analyse du centre de données (hors match en direct uniquement).
            EspionCentreDeDonnees.ObserverEcriture(__instance, key.m_key, value);

            if (((int)flags & (int)Bindings.SetFlags.UpdateHandler) == 0)
                return;
            // Avant tout filtre : qui joue à quel poste (pour les consignes individuelles).
            AppliquerConsignes.Observer(value);
            if (!Plugin.Espions)
                return;
            // v3 : seulement ce qui touche à la tactique (le premier essai a été noyé sous l'affichage),
            // et au plus 5 fois par chemin.
            string chemin = Chemin(__instance, key.m_key);
            string bas = chemin.ToLowerInvariant();

            // v5 : toute fiche qui contient un joueur du match (MatchPlayerReference) est notée,
            // quel que soit son chemin : c'est là que se cachent sa condition et son poste.
            // (v5 : fiches des joueurs, abandonné avec la condition physique.)
            if (!MotsTactique.Any(bas.Contains))
                return;
            EcrituresParChemin.TryGetValue(chemin, out int deja);
            if (deja >= 5)
                return;
            EcrituresParChemin[chemin] = deja + 1;
            Ecrire($"{System.DateTime.Now:HH:mm:ss} ÉCRITURE {chemin} (clé {key.m_key}) = {Valeur(value)} [options {(int)flags}]");
        }
        catch (Exception)
        {
            // Jamais gêner le jeu.
        }
    }

    private static readonly Dictionary<string, int> DetailsParChemin = new();

    /// <summary>Espion v6 (détail des nœuds de la tactique) : désactivé, la recherche est faite.</summary>
    private const bool RechercheV6 = false;

    /// <summary>Test rapide (sans construire de texte) : le nœud ou un de ses parents s'appelle « Tactic » ?</summary>
    private static bool SousTactique(Bindings bindings, ulong cle)
    {
        try
        {
            var noeuds = bindings.m_nodes;
            if (noeuds == null || !noeuds.TryGetValue(cle, out var noeud))
                return false;
            for (int i = 0; noeud != null && i < 3; i++, noeud = noeud.Parent)
                if (noeud.m_name == "Tactic")
                    return true;
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>v6 : le nœud écrit, sa propriété, la donnée parente (la tactique) et tous ses voisins.</summary>
    private static void DetaillerTactique(Bindings bindings, ulong cle, string chemin, TypedValue value, Bindings.SetFlags flags)
    {
        try
        {
            DetailsParChemin.TryGetValue(chemin, out int deja);
            if (deja >= 8)
                return;
            DetailsParChemin[chemin] = deja + 1;

            var noeuds = bindings.m_nodes;
            if (noeuds == null || !noeuds.ContainsKey(cle))
                return;
            var noeud = noeuds[cle];
            var ligne = new StringBuilder();
            ligne.Append($"{System.DateTime.Now:HH:mm:ss} V6 {chemin} [options {(int)flags}] (bindings {bindings.GetHashCode()})");
            ligne.Append($"\n    valeur = {Valeur(value)}");
            ligne.Append($"\n    propriété = {Texte(() => noeud.PropID.ToString())} | donnée = {Texte(() => noeud.DataKey.ToString())} | drapeaux = {Texte(() => noeud.Flags.ToString())}");
            var parent = noeud.Parent;
            if (parent != null)
            {
                ligne.Append($"\n    parent « {parent.Name} » = {Texte(() => Valeur(parent.Value))} | propriété = {Texte(() => parent.PropID.ToString())}");
                int n = 0;
                for (var voisin = parent.FirstChild; voisin != null && n < 40; voisin = voisin.NextSibling, n++)
                    ligne.Append($"\n      · {voisin.Name} (propriété {Texte(() => voisin.PropID.ToString())}) = {Texte(() => Valeur(voisin.Value))}");
            }
            Ecrire(ligne.ToString());
        }
        catch (Exception e)
        {
            Ecrire($"V6 erreur : {e.Message}");
        }
    }

    private static string Texte(Func<string> lire)
    {
        try { return lire(); } catch (Exception e) { return $"? ({e.Message})"; }
    }

    private static void NoterFicheJoueur(string chemin, TypedValue value)
    {
        try
        {
            if (value?.Get()?.TryCast<Record>() is not { } fiche)
                return;
            string? joueur = null;
            foreach (var paire in fiche)
                if (paire.Value?.Get()?.TryCast<InteropReference>() is { } r && r.GetIl2CppType().Name == "MatchPlayerReference")
                    joueur = Reference(r);
            if (joueur == null)
                return;
            string contenu = Contenu(fiche, 1);
            string cle = joueur + "|" + chemin.Split('/').LastOrDefault();
            string moment = System.DateTime.Now.ToString("HH:mm");
            if (FichesJoueurs.TryGetValue(cle, out var deja) && deja == moment)
                return;
            FichesJoueurs[cle] = moment;
            Ecrire($"{System.DateTime.Now:HH:mm:ss} FICHE {chemin} = {contenu}");
        }
        catch (Exception)
        {
            // Jamais gêner le jeu.
        }
    }

    /// <summary>Le chemin complet d'une donnée (« match/tactique/joueurs/3/consignes… »), via les parents.</summary>
    private static string Chemin(Bindings bindings, ulong cle)
    {
        try
        {
            var noeuds = bindings.m_nodes;
            if (noeuds == null || !noeuds.ContainsKey(cle))
                return "?";
            var morceaux = new List<string>();
            var noeud = noeuds[cle];
            for (int i = 0; noeud != null && i < 30; i++)
            {
                morceaux.Add(string.IsNullOrEmpty(noeud.Name) ? "·" : noeud.Name);
                noeud = noeud.Parent;
            }
            morceaux.Reverse();
            return string.Join("/", morceaux);
        }
        catch (Exception)
        {
            return "?";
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

    private static string Valeur(TypedValue? v, int profondeur = 0)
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
            // v4 : le contenu des enregistrements (quel joueur, quelle consigne…).
            if (objet?.TryCast<Record>() is { } enregistrement && profondeur < 3)
                texte = Contenu(enregistrement, profondeur);
            return $"{texte} ({typeObjet})";
        }
        catch (Exception e)
        {
            return $"? ({e.Message})";
        }
    }

    /// <summary>Le contenu d'un enregistrement : « numéro (description) = valeur », récursivement.</summary>
    private static string Contenu(Record enregistrement, int profondeur)
    {
        var morceaux = new List<string>();
        try
        {
            foreach (var paire in enregistrement)
            {
                string description = "";
                try { description = DynamicReference.GetPropertyDescriptionInternal(paire.Key); } catch (Exception) { }
                morceaux.Add($"{paire.Key}{(string.IsNullOrEmpty(description) ? "" : $" ({description})")}={Valeur(paire.Value, profondeur + 1)}");
            }
        }
        catch (Exception e)
        {
            morceaux.Add($"? ({e.Message})");
        }
        return "{" + string.Join("; ", morceaux) + "}";
    }

    internal static string DecrireReference(InteropReference r) => Reference(r);
    internal static string DecrireValeur(TypedValue? v) => Valeur(v);
    internal static void EcrireLigne(string ligne) => Ecrire(ligne);

    private static void Ecrire(string ligne)
    {
        try { _fichier?.WriteLine(ligne); } catch (Exception) { }
    }
}
