using AdjointFM.Core.Adjoint;

namespace AdjointFM.Tests;

public class FiabiliteTests
{
    private static readonly DateTime Aujourdhui = new(2027, 2, 15);
    private readonly ModeleFiabilite _modele = new();

    private static ProfilAdjoint Adjoint(int note, int joursAuClub = 730, int matchs = 90) => new()
    {
        TacticalKnowledge = note, JudgingPlayerAbility = note,
        CoachingTactical = note, CoachingTechnical = note, CoachingFitness = note,
        CoachingMental = note, ManManagement = note,
        DateArrivee = Aujourdhui.AddDays(-joursAuClub), MatchsEnsemble = matchs,
    };

    private Dictionary<QualitePerception, int> Repartition(ProfilAdjoint a, Difficulte d, int n = 20_000)
    {
        var compte = Enum.GetValues(typeof(QualitePerception)).Cast<QualitePerception>().ToDictionary(q => q, _ => 0);
        for (int i = 0; i < n; i++)
            compte[_modele.Tirer(a, Domaine.Tactique, d, Aujourdhui, (ulong)i * 7919UL + 1).Qualite]++;
        return compte;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(11)]
    [InlineData(20)]
    public void Les_probabilites_font_toujours_100_pourcent(double note)
    {
        var p = _modele.ProbabilitesPour(note);
        Assert.Equal(1.0, p.Parfaite + p.JusteMaisTardive + p.Vague + p.CauseSecondaire + p.Ratee, 9);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(11)]
    public void Meme_un_adjoint_moyen_ou_faible_peut_etre_parfait(int note)
    {
        var r = Repartition(Adjoint(note), Difficulte.Moyen);
        Assert.True(r[QualitePerception.Parfaite] > 0.2 * 20_000);
    }

    [Fact]
    public void Un_meilleur_adjoint_est_plus_souvent_parfait()
    {
        int elite = Repartition(Adjoint(18), Difficulte.Moyen)[QualitePerception.Parfaite];
        int moyen = Repartition(Adjoint(11), Difficulte.Moyen)[QualitePerception.Parfaite];
        int faible = Repartition(Adjoint(6), Difficulte.Moyen)[QualitePerception.Parfaite];
        Assert.True(elite > moyen && moyen > faible);
    }

    [Fact]
    public void Un_evenement_evident_est_mieux_vu_qu_un_evenement_subtil()
    {
        var a = Adjoint(8);
        Assert.True(_modele.NoteEffective(a, Domaine.Tactique, Difficulte.Evident, Aujourdhui)
                    > _modele.NoteEffective(a, Domaine.Tactique, Difficulte.Subtil, Aujourdhui));
    }

    [Fact]
    public void Un_adjoint_qui_vient_d_arriver_est_moins_fiable()
    {
        double installe = _modele.NoteEffective(Adjoint(15), Domaine.Tactique, Difficulte.Moyen, Aujourdhui);
        double nouveau = _modele.NoteEffective(Adjoint(15, joursAuClub: 5, matchs: 0), Domaine.Tactique, Difficulte.Moyen, Aujourdhui);
        // De « découvre le groupe » (-3) à « par cœur » (+1) : presque 4 points d'écart.
        Assert.InRange(installe - nouveau, 3.5, 4.0);
    }

    [Fact]
    public void Le_tirage_est_deterministe_pour_un_meme_match()
    {
        var a = Adjoint(11);
        ulong graine = GenerateurDeterministe.Graine("match-42", "constat-7");
        var p1 = _modele.Tirer(a, Domaine.Tactique, Difficulte.Moyen, Aujourdhui, graine);
        var p2 = _modele.Tirer(a, Domaine.Tactique, Difficulte.Moyen, Aujourdhui, graine);
        Assert.Equal(p1, p2);
    }

    [Fact]
    public void Une_info_parfaite_arrive_quasi_immediatement()
    {
        var a = Adjoint(6);
        for (ulong g = 1; g < 5_000; g++)
        {
            var p = _modele.Tirer(a, Domaine.Tactique, Difficulte.Moyen, Aujourdhui, g);
            if (p.Qualite == QualitePerception.Parfaite)
                Assert.InRange(p.RetardMinutes, 0, 1);
        }
    }
}
