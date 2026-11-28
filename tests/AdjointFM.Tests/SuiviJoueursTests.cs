using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Diagnostics;
using AdjointFM.Core.Match;
using AdjointFM.Core.Messages;
using Messages = AdjointFM.Core.Messages;
using AdjointFM.Core.Pilotage;
using AdjointFM.Core.Simulation;
using AdjointFM.Core.Suivi;
using AdjointFM.Plugin;

namespace AdjointFM.Tests;

public class SuiviJoueursTests
{
    private static EvenementBrut E(string nom, params int[] joueurs) =>
        new(0, nom, joueurs, joueurs.Select(j => j >= 200).ToArray());

    private static AgregateurCommentaire AvecEffectif()
    {
        var a = new AgregateurCommentaire();
        a.DefinirEffectif(new[]
        {
            new FicheEffectif(101, "Leroy", 1, 0, Gardien: true, Titulaire: true),
            new FicheEffectif(108, "Lambert", 8, 0, false, true),
            new FicheEffectif(110, "Mercier", 9, 0, false, true),
            new FicheEffectif(120, "Lefèvre", 14, 0, false, Titulaire: false),
            new FicheEffectif(209, "Silva", 7, 1, false, true),
        });
        return a;
    }

    [Fact]
    public void Noms_numeros_passe_cle_passe_decisive_et_but()
    {
        var a = AvecEffectif();
        a.Ajouter(E("EventPassShortIntoArea", 108), 20);
        a.Ajouter(E("EventShotLowDrive", 110), 20);
        a.Ajouter(E("EventGoalScored", 110), 20);

        var nous = a.Photo("m", 20, "20", 1, 0, nousExterieur: false).Nous;
        var lambert = nous.Joueurs.Single(j => j.Nom == "Lambert");
        var mercier = nous.Joueurs.Single(j => j.Nom == "Mercier");
        Assert.Equal(8, lambert.Numero);
        Assert.Equal((1, 1), (lambert.PassesCles, lambert.PassesDecisives));
        Assert.Equal((1, 1, 1), (mercier.Buts, mercier.Tirs, mercier.TirsCadres));
        Assert.Equal(20, mercier.MinutesJouees);
        Assert.Equal("GB", nous.Joueurs.Single(j => j.Nom == "Leroy").Poste);
    }

    [Fact]
    public void Fautes_erreurs_occasions_et_remplacant()
    {
        var a = AvecEffectif();
        a.Ajouter(E("EventFoulTrip", 108), 10);
        a.Ajouter(E("EventFoulTripPastTense", 108), 10);   // ralenti : ne compte pas deux fois
        a.Ajouter(E("EventLoseControlOfBall", 108), 12);
        a.Ajouter(E("EventMissedEasyChanceClose", 110), 15);
        a.Ajouter(E("EventSubstitution", 120, 108), 60); // FM : l'entrant d'abord

        var nous = a.Photo("m", 70, "70", 0, 0, nousExterieur: false).Nous;
        var lambert = nous.Joueurs.Single(j => j.Nom == "Lambert");
        var entrant = nous.Joueurs.Single(j => j.Nom == "Lefèvre");
        Assert.Equal((1, 1, false, 60), (lambert.Fautes, lambert.Erreurs, lambert.EnJeu, lambert.MinutesJouees));
        Assert.Equal((true, 10), (entrant.EnJeu, entrant.MinutesJouees));
        Assert.Equal(1, nous.Joueurs.Single(j => j.Nom == "Mercier").OccasionsManquees);
    }

    [Fact]
    public void La_note_recompense_le_decisif_et_sanctionne_les_erreurs()
    {
        var bon = new EtatJoueur { Nom = "A", Buts = 1, PassesCles = 2, DribblesReussis = 3, PassesTentees = 20, PassesReussies = 18, MinutesJouees = 45 };
        var mauvais = new EtatJoueur { Nom = "B", Erreurs = 2, OccasionsManquees = 1, PassesTentees = 20, PassesReussies = 11, Fautes = 3, MinutesJouees = 45 };
        var eb = Evaluateur.Evaluer(bon, Camp.Nous);
        var em = Evaluateur.Evaluer(mauvais, Camp.Nous);

        Assert.True(eb.Note > 7.5 && em.Note < 5.5, $"{eb.Note} / {em.Note}");
        Assert.Equal("but", eb.Positifs[0].Libelle);
        Assert.Contains("ballons perdus", em.ResumeNegatifs());
        Assert.True(eb.Fiable && em.Fiable);
        Assert.False(Evaluateur.Evaluer(new EtatJoueur { Nom = "C", MinutesJouees = 5, PassesTentees = 2 }, Camp.Nous).Fiable);
    }

    [Fact]
    public void Meme_en_gagnant_3_0_le_joueur_a_la_ramasse_est_signale()
    {
        int signale = 0;
        for (ulong g = 1; g <= 40; g++)
        {
            var historique = new HistoriqueMatch();
            foreach (var etat in GenerateurMatch.Jouer(Scenarios.LargeVictoire, g * 7717))
            {
                historique.Ajouter(etat);
                if (etat.Minute == 65) break;
            }
            Assert.True(historique.Actuel.Nous.Score >= 3);
            if (new MoteurDiagnostic().Analyser(historique)
                .Any(d => d.Type == TypeProbleme.JoueurEnDifficulte && d.Details.GetValueOrDefault("joueur") == "Lambert"))
                signale++;
        }
        Assert.True(signale >= 30, $"Lambert signalé dans {signale}/40 matchs");
    }

    [Fact]
    public void L_adjoint_fait_le_point_et_parle_des_joueurs_sans_mettre_en_pause_pour_rien()
    {
        var date = new DateTime(2027, 2, 15);
        var adjoint = new AdjointEnMatch(new ProfilAdjoint
        {
            Nom = "A", TacticalKnowledge = 18, JudgingPlayerAbility = 18, CoachingTactical = 18, CoachingTechnical = 18,
            CoachingMental = 18, ManManagement = 18, CoachingFitness = 18, DateArrivee = date.AddYears(-2), MatchsEnsemble = 90,
        }, date, "m-bilan");

        var reactions = GenerateurMatch.Jouer(Scenarios.LargeVictoire, 11).Select(adjoint.Minute).ToList();
        var messages = reactions.SelectMany(r => r.Messages).ToList();

        Assert.Equal(5, messages.Count(m => m.Id.StartsWith("bilan")));
        Assert.All(messages.Where(m => m.Id.StartsWith("bilan")), m => Assert.Equal(PrioriteMessage.Info, m.Priorite));
        Assert.Contains(messages, m => m.Texte.Contains("Lambert"));
        Assert.Contains(messages, m => m.Texte.Contains("Mercier"));
        Assert.True(reactions.Count(r => r.MettreEnPause) <= 4);
    }

    [Fact]
    public void La_memoire_se_souvient_des_series()
    {
        var memoire = new MemoireJoueurs();
        EtatMatch Fin(string id, double noteVoulue) => new()
        {
            MatchId = id,
            Nous = new EtatEquipe
            {
                Nom = "Nous",
                Joueurs = new[]
                {
                    new EtatJoueur { Id = "8", Nom = "Lambert", MinutesJouees = 90, PassesTentees = 30,
                                     PassesReussies = noteVoulue < 6 ? 15 : 28, Erreurs = noteVoulue < 6 ? 2 : 0,
                                     PassesCles = noteVoulue >= 7.5 ? 4 : 0, Buts = noteVoulue >= 7.5 ? 1 : 0 },
                },
            },
            Adversaire = new EtatEquipe
            {
                Nom = "Rival",
                Joueurs = new[] { new EtatJoueur { Id = "77", Nom = "Silva", MinutesJouees = 90, Buts = 2, Tirs = 5, TirsCadres = 3, PassesTentees = 20, PassesReussies = 17 } },
            },
        };

        memoire.EnregistrerMatch(Fin("m1", 5.5), new DateTime(2027, 1, 1));
        memoire.EnregistrerMatch(Fin("m2", 5.5), new DateTime(2027, 1, 8));
        memoire.EnregistrerMatch(Fin("m2", 5.5), new DateTime(2027, 1, 8)); // une seule fois par match

        Assert.Equal(2, memoire.Joueurs["8"].Matchs.Count);
        Assert.Equal("C'est son 3e match difficile de suite.", memoire.Tendance("8", "m3"));
        Assert.StartsWith("Il nous avait déjà fait mal la dernière fois (2 buts", memoire.Tendance("77", "m3"));
        Assert.Null(memoire.Tendance("inconnu", "m3"));
    }
}

public class MomentsFortsTests
{
    private static EvenementBrut E(string nom, params int[] joueurs) =>
        new(0, nom, joueurs, joueurs.Select(j => j >= 200).ToArray());

    private static AdjointEnMatch Adjoint() => new(new ProfilAdjoint
    {
        Nom = "A", TacticalKnowledge = 20, JudgingPlayerAbility = 20, CoachingTactical = 20, CoachingTechnical = 20,
        CoachingMental = 20, ManManagement = 20, CoachingFitness = 20,
        DateArrivee = new DateTime(2025, 1, 1), MatchsEnsemble = 90,
    }, new DateTime(2027, 1, 1), "m-moments");

    [Fact]
    public void Attitude_annoncee_par_le_commentaire_signalee_tout_de_suite()
    {
        var a = new AgregateurCommentaire();
        var adjoint = Adjoint();
        var messages = new List<(int Minute, string Titre)>();
        for (int minute = 0; minute <= 20; minute++)
        {
            if (minute == 11) a.Ajouter(E("EventSittingBack", 205), minute);
            a.Ajouter(E("EventPassShortForward", 105), minute);
            var r = adjoint.Minute(a.Photo("m", minute, minute.ToString(), 0, 0, nousExterieur: false));
            messages.AddRange(r.Messages.Select(m => (minute, m.Titre)));
        }
        var annonce = Assert.Single(messages, m => m.Titre == "L'adversaire change d'attitude");
        Assert.InRange(annonce.Minute, 11, 12);
    }

    [Fact]
    public void Carton_jaune_d_un_joueur_en_difficulte_signale_avec_sa_note()
    {
        var a = new AgregateurCommentaire();
        a.DefinirEffectif(new[] { new FicheEffectif(104, "Dupont", 3, 0, false, true) });
        var adjoint = Adjoint();
        var messages = new List<Messages.MessageAdjoint>();
        for (int minute = 0; minute <= 40; minute++)
        {
            a.Ajouter(E(minute % 3 == 0 ? "EventLoseControlOfBall" : "EventPassShortForward", 104), minute);
            if (minute is 8 or 15) a.Ajouter(E("EventFoulTrip", 104), minute);
            // Après la 30e : avant, l'adjoint ne propose pas encore de changement pour un averti.
            if (minute == 35) a.Ajouter(E("EventYellowCard", 104), minute);
            messages.AddRange(adjoint.Minute(a.Photo("m", minute, minute.ToString(), 0, 0, false)).Messages);
        }
        var carton = Assert.Single(messages, m => m.Titre == "Carton jaune chez nous");
        Assert.Equal(35, carton.Minute);
        Assert.Contains("Dupont vient de prendre un jaune", carton.Texte);
        Assert.Contains(carton.Suggestions, s => s.Contains("deuxième carton"));
        Assert.Equal(Messages.PrioriteMessage.Important, carton.Priorite);
    }

    [Fact]
    public void Equipes_inversees_corrigees_grace_au_score()
    {
        var a = new AgregateurCommentaire();
        // Le commentaire attribue le but à « l'extérieur » alors que le jeu affiche 1-0 pour le domicile.
        a.Ajouter(E("EventShotLowDrive", 205), 10);
        a.Ajouter(E("EventGoalScored", 205), 10);
        Assert.True(a.VerifierAvecLeScore(1, 0));
        Assert.True(a.EquipesInversees);
        var etat = a.Photo("m", 10, "10", 1, 0, nousExterieur: false);
        Assert.Equal(1, etat.Nous.Stats.Tirs);
        Assert.Equal(1, etat.Nous.Score);
        Assert.False(a.VerifierAvecLeScore(1, 0)); // déjà corrigé
    }
}
