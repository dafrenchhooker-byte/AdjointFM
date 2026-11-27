using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Match;

namespace AdjointFM.Plugin;

/// <summary>
/// Le seul fichier qui dépend des classes internes de FM27.
///
/// ⚠️ PAS ENCORE ÉCRIT : il faut d'abord savoir comment FM27 range ses données
/// (classes du match, des équipes, des joueurs, de l'adjoint, de la pause).
/// C'est ce que produit l'explorateur au premier lancement :
///     BepInEx\AdjointFM-exploration.txt
/// Une fois ce fichier analysé, chaque méthode ci-dessous sera remplie.
/// En attendant, LireEtat() renvoie null : le plugin se charge, se connecte à
/// l'application, mais n'envoie aucun match.
/// </summary>
internal static class LecteurFM
{
    /// <summary>
    /// L'état du match en cours, ou null si aucun match n'est joué.
    /// À remplir : minute, score, formations, stats cumulées (tirs, xG, possession,
    /// entrées dans le dernier tiers par couloir, duels, passes, pressing…),
    /// comportement (hauteur de ligne, pressing, joueurs projetés), joueurs
    /// (poste, condition, carton, duels, passes, note) et événements.
    /// </summary>
    public static EtatMatch? LireEtat()
    {
        // TODO (après exploration) : trouver l'objet « match en cours » et le convertir.
        return null;
    }

    /// <summary>Les attributs de l'adjoint de ton club (notes de 1 à 20), sa date d'arrivée, ses matchs.</summary>
    public static ProfilAdjoint? LireAdjoint()
    {
        // TODO (après exploration) : staff du club → adjoint → attributs.
        return null;
    }

    /// <summary>La date dans la partie (pas celle de ton PC).</summary>
    public static DateTime? LireDateDuJeu()
    {
        // TODO (après exploration).
        return null;
    }

    /// <summary>Met le match en pause (true) ou le relance (false). Renvoie false si impossible.</summary>
    public static bool MettreEnPause(bool pause)
    {
        // TODO (après exploration) : méthode de pause du moteur de match.
        // En attendant, l'application peut utiliser la pause « Clavier » (touche Espace).
        Plugin.Journal.LogWarning("Pause via le plugin pas encore disponible : utilise MethodePause = Clavier dans adjoint.json.");
        return false;
    }
}
