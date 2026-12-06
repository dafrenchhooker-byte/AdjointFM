using BepInEx;
using SI.Core;
using SI.Interop;

namespace AdjointFM.Plugin;

/// <summary>
/// Relevé ciblé (en vue d'afficher le classement des deux équipes au moment du match) :
/// note dans BepInEx\AdjointFM-classement.txt les fiches que l'interface écrit et qui
/// contiennent une équipe (TeamReference) avec des petits nombres (rang, points…).
/// Au plus 300 fiches différentes ; ne modifie rien.
/// </summary>
internal static class RechercheClassement
{
    private static StreamWriter? _fichier;
    private static readonly HashSet<string> Vues = new();
    private static int _notes;

    public static void Observer(Record fiche)
    {
        if (!Plugin.Espions || _notes >= 300)
            return;
        try
        {
            bool equipe = false, nombre = false;
            foreach (var paire in fiche)
            {
                var objet = paire.Value?.Get();
                if (objet == null) continue;
                string type = objet.GetIl2CppType().Name;
                if (type == "TeamReference") equipe = true;
                else if (type == "DynamicNumber" && double.TryParse(paire.Value!.AsString(), out double v) && v >= 1 && v <= 120) nombre = true;
            }
            if (!equipe || !nombre)
                return;
            string contenu = EspionConsignes.DecrireValeur(TypedValue.Create<Record>(fiche));
            string forme = string.Join(",", fiche.Keys);
            if (!Vues.Add(forme + "|" + contenu))
                return;
            _fichier ??= new StreamWriter(Path.Combine(Paths.BepInExRootPath, "AdjointFM-classement.txt"), append: true) { AutoFlush = true };
            _fichier.WriteLine($"{System.DateTime.Now:HH:mm:ss} {contenu}");
            _notes++;
        }
        catch (Exception)
        {
            // Jamais gêner le jeu.
        }
    }
}
