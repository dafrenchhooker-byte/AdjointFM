using ClosedXML.Excel;
using MesComptes.Core;
using MesComptes.Core.Export;
using MesComptes.Core.Modele;
using Xunit;

namespace MesComptes.Tests;

public class ClasseurTests
{
    private static async Task<(DossierTemporaire Dossier, OptionsAnalyse Options, ResultatAnalyse Resultat)> AnalyserExemples()
    {
        var dossier = new DossierTemporaire();
        Exemples.CopierDossier(Exemples.DossierExports, dossier.Fichier("exports"));
        var options = new OptionsAnalyse
        {
            DossierExports = dossier.Fichier("exports"),
            Classeur = dossier.Fichier("MesComptes.xlsx"),
            FichierConfiguration = dossier.Fichier("mescomptes.json"),
            SansIA = true,
        };
        return (dossier, options, await Analyse.LancerAsync(options));
    }

    [Fact]
    public async Task L_analyse_produit_le_classeur_et_la_configuration()
    {
        var (dossier, options, resultat) = await AnalyserExemples();
        using var _ = dossier;

        Assert.True(resultat.ConfigurationCreee);
        Assert.True(File.Exists(options.FichierConfiguration));
        Assert.Equal(73, resultat.Operations.Count);
        Assert.Equal(73, resultat.Nouvelles);

        using var classeur = new XLWorkbook(options.Classeur);
        Assert.Equal(
            [ClasseurExcel.FeuilleSynthese, ClasseurExcel.FeuilleOperations, ClasseurExcel.FeuilleDeplacements, ClasseurExcel.FeuilleCategories, ClasseurExcel.FeuilleParametres],
            classeur.Worksheets.Select(f => f.Name));
        Assert.Equal(74, classeur.Worksheet(ClasseurExcel.FeuilleOperations).LastRowUsed()!.RowNumber());
    }

    [Fact]
    public async Task Les_formules_de_la_synthese_donnent_les_memes_chiffres_que_le_programme()
    {
        var (dossier, options, resultat) = await AnalyserExemples();
        using var _ = dossier;
        var attendu = Resume.ParMois(resultat.Operations, resultat.Configuration);

        using var classeur = new XLWorkbook(options.Classeur);
        var synthese = classeur.Worksheet(ClasseurExcel.FeuilleSynthese);
        decimal Valeur(string ligne, int mois)
        {
            var cellule = synthese.Column(1).CellsUsed().First(c => c.GetString() == ligne);
            return Math.Round((decimal)synthese.Cell(cellule.Address.RowNumber, mois + 2).Value.GetNumber(), 2);
        }

        for (var m = 0; m < attendu.Count; m++)
        {
            Assert.Equal(attendu[m].Depenses, Valeur("Total dépenses", m));
            Assert.Equal(attendu[m].Revenus, Valeur("Total revenus", m));
            Assert.Equal(attendu[m].Solde, Valeur("Solde du mois (entrées − sorties)", m));
        }
    }

    [Fact]
    public async Task Une_correction_faite_dans_Excel_survit_a_la_prochaine_analyse()
    {
        var (dossier, options, premier) = await AnalyserExemples();
        using var _ = dossier;

        // L'utilisateur corrige une ligne dans Excel, coche Pro, ajoute une note, et saisit une dépense en espèces.
        string idGarage;
        using (var classeur = new XLWorkbook(options.Classeur))
        {
            var feuille = classeur.Worksheet(ClasseurExcel.FeuilleOperations);
            var ligne = feuille.RowsUsed().First(r => r.Cell(3).GetString().Contains("GARAGE MARTIN"));
            ligne.Cell(5).Value = "Transports";
            ligne.Cell(6).Value = "Oui";
            ligne.Cell(7).Value = "vidange";
            idGarage = ligne.Cell(9).GetString();

            var peage = feuille.RowsUsed().First(r => r.Cell(3).GetString().Contains("SANEF"));
            peage.Cell(6).Value = "Oui";

            var nouvelle = feuille.LastRowUsed()!.RowNumber() + 1;
            feuille.Cell(nouvelle, 1).Value = new DateTime(2026, 12, 19);
            feuille.Cell(nouvelle, 3).Value = "Marché (espèces)";
            feuille.Cell(nouvelle, 4).Value = -12;
            feuille.Cell(nouvelle, 5).Value = "Courses";
            classeur.Save();
        }

        var second = await Analyse.LancerAsync(options);

        Assert.Equal(0, second.Nouvelles);
        Assert.Equal(premier.Operations.Count + 1, second.Operations.Count);
        var garage = second.Operations.First(o => o.Id == idGarage);
        Assert.Equal(("Transports", SourceCategorie.Manuel, true, "vidange"), (garage.Categorie, garage.Source, garage.Pro, garage.Note));
        // Les autres passages au même garage suivent la correction.
        Assert.All(second.Operations.Where(o => o.Libelle.Contains("GARAGE MARTIN") && o.Id != idGarage),
            o => Assert.Equal(("Transports", SourceCategorie.Memoire), (o.Categorie, o.Source)));
        Assert.Contains(second.Operations, o => o.Libelle == "Marché (espèces)" && o.Categorie == "Courses" && o.Source == SourceCategorie.Manuel);
        Assert.True(File.Exists(options.Classeur + ".bak"));

        // La feuille Déplacements pro additionne les lignes cochées.
        using var classeur2 = new XLWorkbook(options.Classeur);
        var depl = classeur2.Worksheet(ClasseurExcel.FeuilleDeplacements);
        var total = depl.Column(1).CellsUsed().First(c => c.GetString() == "Total dépenses pro");
        var colTotal = depl.Row(4).CellsUsed().First(c => c.GetString() == "Total").Address.ColumnNumber;
        var attendu = -second.Operations.Where(o => o.Pro).Sum(o => o.Montant);
        Assert.Equal(attendu, Math.Round((decimal)depl.Cell(total.Address.RowNumber, colTotal).Value.GetNumber(), 2));
    }

    [Fact]
    public async Task Les_indemnites_kilometriques_suivent_le_bareme()
    {
        var (dossier, options, _) = await AnalyserExemples();
        using var __ = dossier;

        using var classeur = new XLWorkbook(options.Classeur);
        var feuille = classeur.Worksheet(ClasseurExcel.FeuilleDeplacements);
        var titre = feuille.Column(1).CellsUsed().First(c => c.GetString() == "JOURNAL DES TRAJETS PRO").Address.RowNumber;
        feuille.Cell(titre + 2, 5).Value = 3000;
        feuille.Cell(titre + 3, 5).Value = 4000; // 7 000 km en tout, 5 CV par défaut
        var ik = feuille.Column(1).CellsUsed().First(c => c.GetString().StartsWith("Indemnités selon")).Address.RowNumber;

        Assert.Equal(7000 * 0.357 + 1395, Math.Round(feuille.Cell(ik, 2).Value.GetNumber(), 2), 2);
    }

    [Fact]
    public async Task Un_classeur_ouvert_dans_Excel_donne_un_message_clair()
    {
        if (!OperatingSystem.IsWindows()) return; // le verrouillage de fichier est propre à Windows
        var (dossier, options, _) = await AnalyserExemples();
        using var __ = dossier;
        using var verrou = File.Open(options.Classeur, FileMode.Open, FileAccess.Read, FileShare.None);
        var e = await Assert.ThrowsAsync<IOException>(() => Analyse.LancerAsync(options));
        Assert.Contains("ouvert dans Excel", e.Message);
    }
}
