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

    // Consigne individuelle : {poste dans la composition, groupe de consignes, avec le ballon}.
    private const uint ChampPoste = 1414752632;
    private const uint ChampGroupe = 1449616730;
    private const uint ChampAvecBallon = 1265792339;

    // Fiche de poste affichée par FM : {poste, …, joueur du match = MatchPlayerReference{…, identifiant}}.
    private const uint ChampJoueurDuMatch = 1699237446;
    private const uint IdentifiantJoueurDuMatch = 1970170212;

    /// <summary>Identifiant FM du joueur → son poste dans la composition (0 à 10), appris en regardant FM.</summary>
    private static readonly Dictionary<string, int> Postes = new();

    /// <summary>Identifiant FM du joueur → son poste en clair (« DC », « MC »…), d'après le code de FM.</summary>
    private static readonly Dictionary<string, string> PostesEnClair = new();
    private const uint ChampCodePoste = 1349481321;

    public static string? PosteDe(string joueurId) => PostesEnClair.TryGetValue(joueurId, out var p) ? p : null;

    /// <summary>
    /// Appelé par l'espion pour chaque donnée écrite par l'interface : si c'est une fiche de poste
    /// (« tactic-positions »), on note quel joueur occupe quel poste. FM les réécrit régulièrement,
    /// donc les remplacements sont suivis.
    /// </summary>
    internal static void Observer(TypedValue? valeur)
    {
        try
        {
            if (valeur?.Get()?.TryCast<Record>() is not { } fiche)
                return;
            LecteurFM.ObserverFicheDuMatch(fiche);
            if (!fiche.ContainsKey(ChampPoste) || !fiche.ContainsKey(ChampJoueurDuMatch))
                return;
            if (fiche[ChampJoueurDuMatch]?.Get()?.TryCast<InteropReference>() is not { } joueur || joueur.m_id == null)
                return;
            for (int i = 0; i < joueur.m_id.Count; i++)
                if (joueur.m_id[i].ID == IdentifiantJoueurDuMatch)
                {
                    if (!int.TryParse(fiche[ChampPoste].AsString(), out int poste)) return;
                    string id = joueur.m_id[i].Value.ToString();
                    if (!Postes.TryGetValue(id, out int ancien) || ancien != poste)
                        Plugin.Journal.LogInfo($"Consignes : joueur {id} au poste {poste}.");
                    Postes[id] = poste;
                    if (fiche.ContainsKey(ChampCodePoste) && long.TryParse(fiche[ChampCodePoste].AsString(), out long code)
                        && AdjointFM.Core.Match.Postes.DepuisCodeFM(code) is { Length: > 0 } enClair)
                        PostesEnClair[id] = enClair;
                }
        }
        catch (Exception)
        {
            // Jamais gêner le jeu.
        }
    }

    public static void NouveauMatch()
    {
        Postes.Clear();
        PostesEnClair.Clear();
    }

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
                case "joueur":
                    if (consigne.JoueurId == null || !Postes.TryGetValue(consigne.JoueurId, out int poste))
                        return "Je ne sais pas encore à quel poste il joue. Ouvre une fois l'écran Tactique du match, puis réessaie.";
                    var consigneJoueur = new DynamicReference();
                    consigneJoueur[ChampPoste] = Nombre(poste);
                    consigneJoueur[ChampGroupe] = Nombre(consigne.Id);
                    consigneJoueur[ChampAvecBallon] = TypedValue.Create(consigne.EnPossession);
                    // Même suite que l'écran Tactique : modifier, changer d'un cran, confirmer.
                    Envoyer(InteropEventIDs.EventFmxMakingTacticalChanges, tactique, TypedValue.Null);
                    // Un ordre par cran (le marquage individuel demande deux crans depuis « Normal »).
                    for (int cran = 0; cran < Math.Max(1, Math.Abs(consigne.Valeur)); cran++)
                        Envoyer(consigne.Valeur < 0 ? InteropEventIDs.EventFmxQuickChangePlayerInstructionDecrement
                                                    : InteropEventIDs.EventFmxQuickChangePlayerInstructionIncrement,
                            tactique, TypedValue.Create<DynamicReference>(consigneJoueur));
                    Envoyer(InteropEventIDs.EventFmxConfirmTacticalChanges, tactique, TypedValue.Create(true));
                    Envoyer(InteropEventIDs.EventFmxTacticsScreenClosed, tactique, TypedValue.Null);
                    Plugin.Journal.LogInfo($"Consigne appliquée : {consigne.Libelle} (poste {poste}, groupe {consigne.Id}, {consigne.Valeur:+0;-0}).");
                    if (consigne.Id == 14)
                        return $"Envoyé à FM : {consigne.Libelle}. Dernière étape dans FM : ouvre sa fiche " +
                               "(Consignes individuelles → Sans le ballon → Marquage individuel) et choisis l'adversaire dans la liste.";
                    return $"Envoyé à FM : {consigne.Libelle}. Vérifie dans ses consignes individuelles.";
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
