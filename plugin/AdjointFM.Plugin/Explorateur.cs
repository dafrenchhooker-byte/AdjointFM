using System.Reflection;
using System.Text;
using BepInEx;

namespace AdjointFM.Plugin;

/// <summary>
/// Écrit la « carte » des classes de FM27 qui peuvent nous intéresser (match,
/// équipes, joueurs, staff, tactique, pause…), avec leurs champs et propriétés.
/// Ce fichier sert à écrire LecteurFM. Il ne lit aucune donnée de partie et ne
/// modifie rien : il liste seulement des noms de classes.
/// </summary>
internal static class Explorateur
{
    private static readonly string[] MotsCles =
    {
        "Match", "Fixture", "Game", "Tactic", "Formation", "Mentality", "Team", "Club", "Squad",
        "Player", "Person", "Staff", "Assistant", "Coach", "Stat", "Score", "Goal", "Substitut",
        "Shout", "Pause", "Speed", "Clock", "Time", "Possession", "Pitch", "Highlight", "Commentary",
        "Event", "Rating", "Condition", "Fitness", "Card", "Duel", "Pass", "Pressing", "Press",
    };

    private static readonly string[] AssemblagesIgnores =
    {
        "System", "Microsoft", "mscorlib", "netstandard", "Il2Cppmscorlib", "Il2CppSystem", "Mono.",
        "BepInEx", "Il2CppInterop", "HarmonyX", "0Harmony", "MonoMod", "AsmResolver", "Iced", "SemanticVersioning",
        "AdjointFM", "UnityEngine", "Unity.", "Cpp2IL", "LibCpp2IL", "StableNameDotNet", "WasmDisassembler",
    };

    public static void LancerEnArrierePlan(string chemin) =>
        new Thread(() => Ecrire(chemin)) { IsBackground = true, Name = "AdjointFM-exploration" }.Start();

    private static void Ecrire(string chemin)
    {
        try
        {
            var sortie = new StringBuilder();
            sortie.AppendLine($"# AdjointFM {Plugin.Version} — carte des classes du jeu ({DateTime.Now:yyyy-MM-dd HH:mm})");
            sortie.AppendLine();

            var assemblages = ChargerAssemblagesDuJeu().ToList();
            sortie.AppendLine("## Assemblages");
            foreach (var a in assemblages)
                sortie.AppendLine($"- {a.GetName().Name} ({Types(a).Length} types)");
            sortie.AppendLine();

            int retenus = 0;
            foreach (var a in assemblages)
            {
                foreach (var type in Types(a).Where(EstInteressant).OrderBy(t => t.FullName))
                {
                    retenus++;
                    sortie.AppendLine($"## {type.FullName}  [{a.GetName().Name}]" +
                                      (type.BaseType != null ? $" : {type.BaseType.Name}" : ""));
                    foreach (var membre in Membres(type).Take(80))
                        sortie.AppendLine("    " + membre);
                    sortie.AppendLine();
                }
            }

            sortie.Insert(0, $"# {retenus} classes retenues\n");
            File.WriteAllText(chemin, sortie.ToString());
            Plugin.Journal.LogInfo($"Carte des classes écrite : {chemin} ({retenus} classes).");
        }
        catch (Exception e)
        {
            Plugin.Journal.LogError($"Exploration impossible : {e}");
        }
    }

    private static IEnumerable<Assembly> ChargerAssemblagesDuJeu()
    {
        string dossier = Path.Combine(Paths.BepInExRootPath, "interop");
        var vus = new HashSet<string>();
        if (Directory.Exists(dossier))
        {
            foreach (var fichier in Directory.GetFiles(dossier, "*.dll"))
            {
                string nom = Path.GetFileNameWithoutExtension(fichier);
                if (AssemblagesIgnores.Any(nom.StartsWith))
                    continue;
                Assembly? a = null;
                try { a = Assembly.LoadFrom(fichier); }
                catch (Exception) { /* assemblage illisible : on passe */ }
                if (a != null && vus.Add(nom))
                    yield return a;
            }
        }
    }

    private static Type[] Types(Assembly a)
    {
        try { return a.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null).ToArray()!; }
        catch (Exception) { return Array.Empty<Type>(); }
    }

    private static bool EstInteressant(Type t) =>
        t.FullName != null && !t.FullName.Contains("<") &&
        MotsCles.Any(m => t.Name.Contains(m, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> Membres(Type type)
    {
        const BindingFlags Drapeaux = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        IEnumerable<string> proprietes, methodes;
        try
        {
            proprietes = type.GetProperties(Drapeaux)
                .Where(p => p.Name != "ObjectClass" && p.Name != "Pointer" && p.Name != "WasCollected")
                .Select(p => $"prop   {Nom(p.PropertyType)} {p.Name}");
        }
        catch (Exception) { proprietes = Array.Empty<string>(); }

        try
        {
            methodes = type.GetMethods(Drapeaux)
                .Where(m => !m.IsSpecialName && !m.Name.StartsWith("_") && m.DeclaringType == type)
                .Select(m => $"method {Nom(m.ReturnType)} {m.Name}({string.Join(", ", m.GetParameters().Select(p => Nom(p.ParameterType)))})")
                .Distinct();
        }
        catch (Exception) { methodes = Array.Empty<string>(); }

        return proprietes.Concat(methodes);
    }

    private static string Nom(Type t) =>
        t.IsGenericType
            ? $"{t.Name.Split('`')[0]}<{string.Join(", ", t.GetGenericArguments().Select(Nom))}>"
            : t.Name;
}
