using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Messages;
using AdjointFM.Core.Pilotage;
using AdjointFM.Core.Simulation;

namespace AdjointFM.Tests;

public class AdjointEnMatchTests
{
    private static readonly DateTime Date = new(2027, 2, 15);

    private static ProfilAdjoint Adjoint(int note) => new()
    {
        Nom = $"Adjoint {note}",
        TacticalKnowledge = note, JudgingPlayerAbility = note,
        CoachingTactical = note, CoachingTechnical = note, CoachingFitness = note,
        CoachingMental = note, ManManagement = note,
        DateArrivee = Date.AddYears(-2), MatchsEnsemble = 90,
    };

    private static List<(int Minute, ReactionAdjoint Reaction)> Jouer(
        ScenarioMatch scenario, int note, ulong graine, ReglagesAdjoint? reglages = null)
    {
        var adjoint = new AdjointEnMatch(Adjoint(note), Date, $"test-{graine}", reglages);
        return GenerateurMatch.Jouer(scenario, graine)
            .Select(e => (e.Minute, adjoint.Minute(e)))
            .Where(x => x.Item2.Messages.Count > 0)
            .ToList();
    }

    private static IEnumerable<ulong> Graines(int n) => Enumerable.Range(1, n).Select(i => (ulong)i * 2203UL);

    [Fact]
    public void Un_bon_adjoint_reagit_au_changement_adverse_dans_la_remontada()
    {
        int reussites = Graines(50).Count(g =>
            Jouer(Scenarios.RemontadeAdverse, 17, g)
                .Any(x => x.Minute is >= 58 and <= 66 && x.Reaction.Messages.Any(m =>
                    m.Texte.Contains("Silva") || m.Texte.Contains("4-2-3-1") || m.Titre.Contains("attitude"))));
        Assert.True(reussites >= 45, $"Réaction dans seulement {reussites}/50 matchs");
    }

    [Fact]
    public void Un_adjoint_faible_reagit_en_moyenne_plus_tard()
    {
        double Moyenne(int note) => Graines(80)
            .Select(g => Jouer(Scenarios.RemontadeAdverse, note, g)
                .Where(x => x.Minute >= 58)
                .SelectMany(x => x.Reaction.Messages.Where(m => m.ConstatId?.StartsWith("attitude") == true).Select(_ => x.Minute))
                .DefaultIfEmpty(95).First())
            .Average();

        Assert.True(Moyenne(5) > Moyenne(18) + 1, $"Faible : {Moyenne(5):0.0}', élite : {Moyenne(18):0.0}'");
    }

    [Fact]
    public void Peu_de_pauses_dans_un_match_equilibre()
    {
        double pauses = Graines(50)
            .Average(g => Jouer(Scenarios.Equilibre, 14, g).Count(x => x.Reaction.MettreEnPause));
        Assert.True(pauses <= 1.0, $"{pauses:0.00} pause(s) par match équilibré");
    }

    [Theory]
    [InlineData(Sensibilite.Discret)]
    [InlineData(Sensibilite.Normal)]
    [InlineData(Sensibilite.Bavard)]
    public void Les_limites_de_pauses_sont_respectees(Sensibilite sensibilite)
    {
        var reglages = ReglagesAdjoint.Pour(sensibilite);
        foreach (var g in Graines(30))
        {
            var pauses = Jouer(Scenarios.RemontadeAdverse, 12, g, reglages)
                .Where(x => x.Reaction.MettreEnPause).Select(x => x.Minute).ToList();

            Assert.True(pauses.Count(m => m <= 45) <= reglages.PausesMaxParMiTemps);
            Assert.True(pauses.Count(m => m > 45) <= reglages.PausesMaxParMiTemps);
        }
    }

    [Fact]
    public void En_mode_discret_seul_l_urgent_met_en_pause()
    {
        foreach (var g in Graines(30))
            foreach (var (_, reaction) in Jouer(Scenarios.RemontadeAdverse, 12, g, ReglagesAdjoint.Pour(Sensibilite.Discret)))
                if (reaction.MettreEnPause)
                    Assert.Contains(reaction.Messages, m => m.Priorite == PrioriteMessage.Urgent);
    }

    [Fact]
    public void Un_remplacement_simple_ne_met_pas_en_pause_a_lui_seul()
    {
        foreach (var g in Graines(30))
            foreach (var (_, reaction) in Jouer(Scenarios.RemontadeAdverse, 15, g))
                if (reaction.MettreEnPause)
                    Assert.Contains(reaction.Messages, m => m.Priorite >= PrioriteMessage.Important);
    }

    [Fact]
    public void Meme_match_memes_messages()
    {
        var a = Jouer(Scenarios.RemontadeAdverse, 11, 7).SelectMany(x => x.Reaction.Messages).Select(m => m.Texte);
        var b = Jouer(Scenarios.RemontadeAdverse, 11, 7).SelectMany(x => x.Reaction.Messages).Select(m => m.Texte);
        Assert.Equal(a, b);
    }

    [Fact]
    public void Les_messages_sont_propres()
    {
        var messages = Scenarios.Tous
            .SelectMany(s => Graines(5).SelectMany(g => new[] { 6, 11, 18 }.SelectMany(n => Jouer(s, n, g))))
            .SelectMany(x => x.Reaction.Messages)
            .ToList();

        Assert.NotEmpty(messages);
        Assert.All(messages, m =>
        {
            Assert.False(string.IsNullOrWhiteSpace(m.Titre));
            Assert.False(string.IsNullOrWhiteSpace(m.Texte));
            Assert.DoesNotContain("que il", m.Texte);
            Assert.DoesNotContain("que on", m.Texte);
            Assert.DoesNotContain("Coach, Ils", m.Texte);
            Assert.DoesNotContain(" ?", m.Texte.Replace(" ? ", "")); // pas de détail manquant (« ? »)
            Assert.DoesNotContain("..", m.Texte);
        });
    }

    [Fact]
    public void Un_adjoint_vague_ne_donne_pas_de_chiffres()
    {
        var vagues = Graines(40)
            .SelectMany(g => Jouer(Scenarios.RemontadeAdverse, 6, g))
            .SelectMany(x => x.Reaction.Messages)
            .Where(m => m.Qualite == QualitePerception.Vague && !m.Id.StartsWith("bilan"))
            .ToList();

        Assert.NotEmpty(vagues);
        // Il peut nommer les joueurs (sinon on ne sait pas de qui il parle), mais sans chiffres ni notes.
        Assert.All(vagues, m =>
        {
            Assert.False(m.Texte.Any(char.IsDigit), m.Texte);
            Assert.All(m.Joueurs, j => Assert.Null(j.Note));
        });
    }
}
