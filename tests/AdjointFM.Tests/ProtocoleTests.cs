using System.Text.Json;
using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Detection;
using AdjointFM.Core.Diagnostics;
using AdjointFM.Core.Match;
using AdjointFM.Core.Simulation;
using AdjointFM.Protocole;

namespace AdjointFM.Tests;

public class ProtocoleTests
{
    [Fact]
    public void Un_etat_de_match_fait_l_aller_retour_en_json_sans_perte()
    {
        var etat = GenerateurMatch.Jouer(Scenarios.RemontadeAdverse, 3, "m-42").First(e => e.Minute == 70);
        var ligne = ProtocoleJson.Ecrire(new MessageProtocole { Type = "etat", Etat = etat, Date = new DateTime(2027, 3, 1) });

        Assert.DoesNotContain("\n", ligne);
        var relu = ProtocoleJson.Lire(ligne);

        Assert.NotNull(relu?.Etat);
        // Même contenu une fois réécrit.
        Assert.Equal(ligne, ProtocoleJson.Ecrire(relu!));
        Assert.Equal(etat.Adversaire.Stats.EntreesParCouloir, relu!.Etat!.Adversaire.Stats.EntreesParCouloir);
        Assert.Equal(etat.Nous.Joueurs.Count, relu.Etat.Nous.Joueurs.Count);
        Assert.Contains(relu.Etat.Evenements, e => e.Type == TypeEvenement.Remplacement && e.Camp == Camp.Adversaire);
    }

    [Fact]
    public void Un_match_relu_depuis_le_json_donne_les_memes_detections()
    {
        var etats = GenerateurMatch.Jouer(Scenarios.RemontadeAdverse, 5, "m-5").ToList();
        var relus = etats.Select(e => ProtocoleJson.Lire(ProtocoleJson.Ecrire(new MessageProtocole { Type = "etat", Etat = e }))!.Etat!);

        var direct = new MoteurDetection();
        var viaJson = new MoteurDetection();
        Assert.Equal(
            etats.SelectMany(direct.Analyser).Select(c => c.Id),
            relus.SelectMany(viaJson.Analyser).Select(c => c.Id));
    }

    [Fact]
    public void Une_ligne_invalide_est_ignoree()
    {
        Assert.Null(ProtocoleJson.Lire("pas du json"));
        Assert.Equal("pause", ProtocoleJson.Lire(ProtocoleJson.Ecrire(MessageProtocole.Pause))!.Type);
    }

    [Fact]
    public void Les_reglages_se_sauvegardent_et_se_relisent()
    {
        var options = new JsonSerializerOptions(ProtocoleJson.Options) { WriteIndented = true };
        var fiabilite = new ReglagesFiabilite { RetardFaibleMax = 15, ParfaiteNoteMax = 0.9 };
        var relu = JsonSerializer.Deserialize<ReglagesFiabilite>(JsonSerializer.Serialize(fiabilite, options), options)!;
        Assert.Equal(fiabilite, relu);

        var detection = new ReglagesDetection { BasculeSeuilEntree = 0.8 };
        Assert.Equal(detection, JsonSerializer.Deserialize<ReglagesDetection>(JsonSerializer.Serialize(detection, options), options));

        var diagnostic = new ReglagesDiagnostic { Confiance = 2.5 };
        Assert.Equal(diagnostic, JsonSerializer.Deserialize<ReglagesDiagnostic>(JsonSerializer.Serialize(diagnostic, options), options));
    }
}
