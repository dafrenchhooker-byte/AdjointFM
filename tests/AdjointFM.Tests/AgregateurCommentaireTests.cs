using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Detection;
using AdjointFM.Core.Match;
using AdjointFM.Core.Pilotage;
using AdjointFM.Plugin;

namespace AdjointFM.Tests;

/// <summary>Interprétation du flux de commentaires de FM27 (noms d'événements réels du jeu).</summary>
public class AgregateurCommentaireTests
{
    // Joueurs : 1xx à domicile, 2xx à l'extérieur.
    private static EvenementBrut E(string nom, params int[] joueurs) =>
        new(0, nom, joueurs, joueurs.Select(j => j >= 200).ToArray());

    [Fact]
    public void Tirs_xg_et_tirs_cadres()
    {
        var a = new AgregateurCommentaire();
        a.Ajouter(E("EventInRightAttack", 210), 10);
        a.Ajouter(E("EventShotVolleyLeftFoot", 210), 10);
        a.Ajouter(E("EventShotWide", 210), 10);              // issue du tir : pas un 2e tir
        a.Ajouter(E("EventShotFromDistanceLowDrive", 211), 11);
        a.Ajouter(E("EventGoodSaveHeld", 101), 11);           // le gardien à domicile arrête

        var etat = a.Photo("m", 11, "11", 0, 0, nousExterieur: false);
        var adv = etat.Adversaire.Stats;
        Assert.Equal(2, adv.Tirs);
        Assert.Equal(1, adv.TirsCadres);
        Assert.Equal(0.10, adv.Xg, 2);
        // Les deux tirs suivent l'entrée côté droit (le couloir est retenu jusqu'à la zone suivante).
        Assert.Equal(0.10, adv.XgParCouloir.Droite, 2);
        Assert.Equal(0, etat.Nous.Stats.Tirs);
    }

    [Fact]
    public void Le_point_de_vue_change_selon_qu_on_joue_a_domicile_ou_a_l_exterieur()
    {
        var a = new AgregateurCommentaire();
        a.Ajouter(E("EventShotHeader", 105), 5);

        Assert.Equal(1, a.Photo("m", 5, "5", 1, 0, nousExterieur: false).Nous.Stats.Tirs);
        var exterieur = a.Photo("m", 5, "5", 1, 0, nousExterieur: true);
        Assert.Equal(1, exterieur.Adversaire.Stats.Tirs);
        Assert.Equal(1, exterieur.Adversaire.Score);
        Assert.Equal(0, exterieur.Nous.Score);
    }

    [Fact]
    public void Passes_interceptees_et_duels()
    {
        var a = new AgregateurCommentaire();
        a.Ajouter(E("EventPassShortForward", 104), 3);
        a.Ajouter(E("EventPassMediumLeftWing", 104), 3);
        a.Ajouter(E("EventGoodIntercept", 207), 3);           // la 2e passe est interceptée
        a.Ajouter(E("EventTakeOnOpponent", 209, 102), 4);     // 209 élimine 102

        var etat = a.Photo("m", 4, "4", 0, 0, nousExterieur: false);
        Assert.Equal(2, etat.Nous.Stats.PassesTentees);
        Assert.Equal(1, etat.Nous.Stats.PassesReussies);
        Assert.Equal(1, etat.Adversaire.Stats.DuelsGagnes);
        Assert.Equal(1, etat.Nous.Stats.DuelsDisputes);
        var passeur = etat.Nous.Joueurs.Single(j => j.Id == "104");
        Assert.Equal(1, passeur.PassesReussies);
        Assert.Equal(1, etat.Nous.Joueurs.Single(j => j.Id == "102").DuelsDisputes);
    }

    [Fact]
    public void Remplacement_cartons_et_attitude()
    {
        var a = new AgregateurCommentaire();
        a.Ajouter(E("EventYellowCard", 203), 30);
        a.Ajouter(E("EventSubstitution", 215, 208), 58); // FM : l'entrant d'abord
        a.Ajouter(E("EventGoneAttackingStyle", 201), 58);
        a.Ajouter(E("EventChangeFormation", 201), 58);

        var etat = a.Photo("m", 58, "58", 1, 0, nousExterieur: false);
        Assert.Contains(etat.Evenements, e => e.Type == TypeEvenement.CartonJaune && e.Camp == Camp.Adversaire);
        var remplacement = Assert.Single(etat.Evenements, e => e.Type == TypeEvenement.Remplacement);
        Assert.Equal(("208", "215"), (remplacement.JoueurId, remplacement.JoueurEntrantId));
        Assert.Equal(Camp.Adversaire, remplacement.Camp);
        Assert.True(etat.Adversaire.Comportement.HauteurLigneDefensive > etat.Nous.Comportement.HauteurLigneDefensive);
        Assert.Equal("#2", etat.Adversaire.Formation);
    }

    [Fact]
    public void Les_evenements_inconnus_sont_comptes_pour_ameliorer_la_lecture()
    {
        var a = new AgregateurCommentaire();
        a.Ajouter(E("EventTeamChant", 101), 1);
        a.Ajouter(E("EventTeamChant", 101), 2);
        Assert.Equal(2, a.NonClasses["EventTeamChant"]);
    }

    [Fact]
    public void L_adjoint_comprend_un_match_lu_dans_le_commentaire_sans_noms_de_joueurs()
    {
        // L'adversaire (extérieur) change, passe en mode offensif et prend le dessus.
        var a = new AgregateurCommentaire();
        var adjoint = new AdjointEnMatch(new ProfilAdjoint { Nom = "Test", TacticalKnowledge = 18, CoachingTactical = 18,
            DateArrivee = new DateTime(2025, 1, 1), MatchsEnsemble = 60 }, new DateTime(2027, 1, 1), "m");
        var messages = new List<string>();

        for (int minute = 0; minute <= 80; minute++)
        {
            if (minute == 58)
            {
                a.Ajouter(E("EventSubstitution", 215, 208), minute);
                a.Ajouter(E("EventChangeFormation", 201), minute);
                a.Ajouter(E("EventGoneAttackingStyle", 201), minute);
            }
            bool eux = minute >= 58;
            a.Ajouter(E("EventPassShortForward", eux ? 205 : 105), minute);
            a.Ajouter(E(minute % 2 == 0 ? "EventPassShortForward" : "EventPassMediumLeft", minute % 3 == 0 ? 106 : 206), minute);
            if (eux && minute % 2 == 0) a.Ajouter(E("EventInRightAttack", 209), minute);
            if (eux && minute % 4 == 0) a.Ajouter(E("EventShotLowDrive", 209), minute);

            var reaction = adjoint.Minute(a.Photo("m", minute, minute.ToString(), 1, 0, nousExterieur: false));
            messages.AddRange(reaction.Messages.Select(m => m.Texte));
        }

        Assert.Contains(messages, m => m.Contains("changement"));
        Assert.Contains(messages, m => m.Contains("système") || m.Contains("dispositif"));
        Assert.DoesNotContain(messages, m => m.Contains("#") || m.Contains("()") || m.Contains(" ?"));
    }
}
