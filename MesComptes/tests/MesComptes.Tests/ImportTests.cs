using System.Text;
using ClosedXML.Excel;
using MesComptes.Core.Import;
using Xunit;

namespace MesComptes.Tests;

public class ImportTests
{
    [Fact]
    public void Lit_un_export_du_credit_agricole()
    {
        var releve = LecteurReleve.LireTexte("releve.csv", Exemples.ReleveCA);

        Assert.Equal("Compte de Dépôt carte n° …8901", releve.Compte);
        Assert.Equal(4, releve.Operations.Count);

        var courses = releve.Operations[0];
        Assert.Equal(new DateOnly(2026, 12, 18), courses.Date);
        Assert.Equal(-54.32m, courses.Montant);
        Assert.Equal("PAIEMENT PAR CARTE X4521 CARREFOUR MARKET 17/12", courses.Libelle);

        Assert.Equal(2150m, releve.Operations[1].Montant);
    }

    [Fact]
    public void Deux_operations_identiques_le_meme_jour_restent_deux()
    {
        var releve = LecteurReleve.LireTexte("releve.csv", Exemples.ReleveCA);
        var cafes = releve.Operations.Where(o => o.Libelle.Contains("CAFE")).ToList();

        Assert.Equal(2, cafes.Count);
        Assert.Equal([1, 2], cafes.Select(c => c.Occurrence));
        Assert.NotEqual(cafes[0].Id, cafes[1].Id);
    }

    [Fact]
    public void Lit_le_windows_1252()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var octets = Encoding.GetEncoding(1252).GetBytes("Date;Libellé;Débit euros;Crédit euros;\r\n01/12/2026;CAFÉ;2,00;;\r\n");
        var texte = Csv.Decoder(octets);
        Assert.Contains("Libellé", texte);
        Assert.Contains("CAFÉ", texte);
    }

    [Fact]
    public void Accepte_une_colonne_montant_signee_et_ignore_le_pied()
    {
        var csv = "Date opération;Date valeur;Libellé;Montant\n02/12/2026;03/12/2026;LIDL;-12,40\n03/12/2026;03/12/2026;VIREMENT RECU;100\nSolde final;;;87,60\n";
        var releve = LecteurReleve.LireTexte("banque.csv", csv);

        Assert.Equal([-12.40m, 100m], releve.Operations.Select(o => o.Montant));
        Assert.Equal("banque", releve.Compte);
        Assert.Equal(new DateOnly(2026, 12, 2), releve.Operations[0].Date);
    }

    [Theory]
    [InlineData("1 234,56", 1234.56)]
    [InlineData("1\u00A0234,56 €", 1234.56)]
    [InlineData("-45.2", -45.2)]
    [InlineData("1.234,50", 1234.50)]
    [InlineData("1,234.50", 1234.50)]
    [InlineData("+3,10", 3.10)]
    public void Lit_les_montants(string texte, double attendu)
    {
        Assert.True(LecteurReleve.LireMontant(texte, out var montant));
        Assert.Equal((decimal)attendu, montant);
    }

    [Fact]
    public void Sans_entete_c_est_une_erreur_claire()
    {
        var e = Assert.Throws<FormatException>(() => LecteurReleve.LireTexte("n'importe.csv", "a;b;c\n1;2;3\n"));
        Assert.Contains("Date / Libellé", e.Message);
    }

    [Fact]
    public void Lit_un_export_excel()
    {
        using var dossier = new DossierTemporaire();
        var chemin = dossier.Fichier("releve.xlsx");
        using (var classeur = new XLWorkbook())
        {
            var f = classeur.AddWorksheet("Feuil1");
            f.Cell(1, 1).Value = "Livret A n° 98765432100";
            f.Cell(3, 1).Value = "Date"; f.Cell(3, 2).Value = "Libellé"; f.Cell(3, 3).Value = "Débit euros"; f.Cell(3, 4).Value = "Crédit euros";
            f.Cell(4, 1).Value = new DateTime(2026, 12, 1); f.Cell(4, 2).Value = "INTERETS"; f.Cell(4, 4).Value = 12.5;
            f.Cell(5, 1).Value = new DateTime(2026, 12, 2); f.Cell(5, 2).Value = "VIREMENT VERS COMPTE"; f.Cell(5, 3).Value = 100;
            classeur.SaveAs(chemin);
        }

        var releve = LecteurReleve.Lire(chemin);

        Assert.Equal("Livret A n° …2100", releve.Compte);
        Assert.Equal([12.5m, -100m], releve.Operations.Select(o => o.Montant));
        Assert.Equal(new DateOnly(2026, 12, 1), releve.Operations[0].Date);
    }

    [Fact]
    public void Lit_un_ofx()
    {
        using var dossier = new DossierTemporaire();
        var chemin = dossier.Ecrire("releve.ofx", """
            OFXHEADER:100
            <OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS><BANKACCTFROM><ACCTID>12345678901</BANKACCTFROM>
            <BANKTRANLIST>
            <STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20261203<TRNAMT>-19.99<FITID>1<NAME>PRLV FREE MOBILE<MEMO>FACTURE 12</STMTTRN>
            <STMTTRN><TRNTYPE>CREDIT<DTPOSTED>20261205120000<TRNAMT>50.00<FITID>2<NAME>VIR RECU</STMTTRN>
            </BANKTRANLIST></STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>
            """);

        var releve = LecteurReleve.Lire(chemin);

        Assert.Equal("Compte …8901", releve.Compte);
        Assert.Equal(2, releve.Operations.Count);
        Assert.Equal("PRLV FREE MOBILE FACTURE 12", releve.Operations[0].Libelle);
        Assert.Equal(-19.99m, releve.Operations[0].Montant);
        Assert.Equal(new DateOnly(2026, 12, 5), releve.Operations[1].Date);
    }

    [Fact]
    public void Fusionne_des_releves_qui_se_chevauchent()
    {
        using var dossier = new DossierTemporaire();
        Exemples.CopierDossier(Exemples.DossierExports, dossier.Chemin);

        var import = ImportDossier.Lire(dossier.Chemin);

        Assert.Empty(import.Erreurs);
        Assert.Equal(3, import.Releves.Count);
        // Le nom du sous-dossier l'emporte sur celui trouvé dans le fichier.
        Assert.Equal("Compte courant", import.Releves[0].Compte);
        Assert.Equal(73, import.Operations.Count);
        Assert.True(import.Doublons > 0);
        // Les deux cafés identiques du 20/11 sont gardés tous les deux.
        Assert.Equal(2, import.Operations.Count(o => o.Libelle.Contains("CAFE DE LA GARE")));
    }

    [Fact]
    public void Signale_les_fichiers_illisibles_sans_tout_arreter()
    {
        using var dossier = new DossierTemporaire();
        dossier.Ecrire("bon.csv", Exemples.ReleveCA);
        dossier.Ecrire("vieux.xls", "binaire");
        dossier.Ecrire("notes.csv", "rien;a;voir\n");

        var import = ImportDossier.Lire(dossier.Chemin);

        Assert.Equal(4, import.Operations.Count);
        Assert.Equal(2, import.Erreurs.Count);
        Assert.Contains(import.Erreurs, e => e.Contains(".xlsx"));
    }
}
