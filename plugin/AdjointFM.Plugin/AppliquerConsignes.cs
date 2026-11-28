using AdjointFM.Core.Consignes;
using FM.GamePlugin;
using FM.UI;
using SI.Bindable;
using SI.Core;
using SI.Interop;

namespace AdjointFM.Plugin;

/// <summary>
/// Le bouton « Appliquer » : envoie à FM27 exactement l'ordre que son interface
/// envoie quand tu changes la consigne toi-même (relevé avec l'espion) :
///   1. « je modifie la tactique » (EventFmxMakingTacticalChanges) ;
///   2. la consigne d'équipe (EventFmxSetTacticTeamInstruction, {consigne, choix}) ;
///   3. « confirmer les changements » (EventFmxConfirmTacticalChanges) ;
///   4. « écran tactique fermé » (EventFmxTacticsScreenClosed).
/// Rien n'est envoyé sans un clic de ta part.
/// </summary>
internal static class AppliquerConsignes
{
    // Les numéros des champs de la consigne d'équipe (relevés avec l'espion).
    private const uint ChampConsigne = 1970170212;
    private const uint ChampChoix = 1886680684;

    /// <summary>Le système d'événements du jeu (vu passer par l'espion).</summary>
    internal static EventSubsystem? Evenements { get; set; }

    /// <summary>La tactique du match en cours, vue passer dans un ordre de l'interface (secours).</summary>
    internal static InteropReference? TactiqueVue { get; set; }

    /// <summary>Applique la consigne ; renvoie une phrase pour l'application (réussite ou raison de l'échec).</summary>
    public static string Appliquer(ConsigneFM consigne)
    {
        try
        {
            if (Evenements == null)
                return "Pas encore prêt : FM n'a encore envoyé aucun ordre. Réessaie dans quelques secondes.";
            var tactique = Tactique();
            if (tactique == null)
                return "Tactique du match introuvable. Ouvre une fois l'écran Tactique pendant le match, puis réessaie.";

            switch (consigne.Genre)
            {
                case "equipe":
                    Envoyer(InteropEventIDs.EventFmxMakingTacticalChanges, tactique, TypedValue.Null);
                    var donnees = new DynamicReference();
                    donnees[ChampConsigne] = Nombre(consigne.Id);
                    donnees[ChampChoix] = Nombre(consigne.Valeur);
                    Envoyer(InteropEventIDs.EventFmxSetTacticTeamInstruction, tactique, TypedValue.Create<DynamicReference>(donnees));
                    Envoyer(InteropEventIDs.EventFmxConfirmTacticalChanges, tactique, TypedValue.Create(true));
                    Envoyer(InteropEventIDs.EventFmxTacticsScreenClosed, tactique, TypedValue.Null);
                    Plugin.Journal.LogInfo($"Consigne appliquée : {consigne.Libelle} ({consigne.Id}/{consigne.Valeur}).");
                    return $"Envoyé à FM : {consigne.Libelle}. Vérifie dans l'écran Tactique.";
                default:
                    return $"Ce type de consigne ne s'applique pas encore tout seul : {consigne.Libelle}.";
            }
        }
        catch (Exception e)
        {
            Plugin.Journal.LogWarning($"Consigne non appliquée ({consigne.Libelle}) : {e}");
            return $"FM a refusé la consigne ({e.Message}).";
        }
    }

    private static InteropReference? Tactique()
    {
        try
        {
            var ecran = LecteurFM.EcranActuel;
            var reference = ecran?.m_tacticReference ?? ecran?.m_sessionTacticReference;
            if (reference != null)
                return reference;
        }
        catch (Exception)
        {
            // On essaie la tactique vue passer.
        }
        return TactiqueVue;
    }

    private static void Envoyer(InteropEventIDs id, InteropReference cible, TypedValue donnees)
    {
        var ordre = new EventToPlugin { ID = id, Target = cible, DataToSend = donnees };
        Evenements!.SendEvent(ordre);
    }

    /// <summary>Un nombre au format du jeu (DynamicNumber), sinon un entier simple.</summary>
    private static TypedValue Nombre(int valeur)
    {
        try
        {
            return TypedValue.CreateValueType(DynamicNumber.Create(valeur));
        }
        catch (Exception)
        {
            return TypedValue.Create(valeur);
        }
    }
}
