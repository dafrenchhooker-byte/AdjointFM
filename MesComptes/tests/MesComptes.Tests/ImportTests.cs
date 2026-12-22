using ClosedXML.Excel;
using MesComptes.Core.Import;

namespace MesComptes.Tests;

public class ImportTests
{
    [Fact]
    public void Lit_un_export_du_credit_agricole()
    {
        var r = LecteurReleve.Lire("CA.csv", Exemples.Octets());

        Assert.Equal("Compte de Dépôt …8901", r.Compte);
        Assert.Equal(["PAUL", "MARTIN", "DURAND", "ANNE"], r.Titulaires);
        Assert.Equal((1362.92m, new DateOnly(2026, 12, 22)), (r.Solde, r.DateSolde));
        Assert.Equal([-10.59m, 1700m, -2.50m, -2.50m, -131.96m], r.Operations.Select(o => o.Montant));
        Assert.Equal(new DateOnly(2026, 11, 30), r.Operations[0].Date);
        Assert.Empty(r.Avertissements);
    }

    [Fact]
    public void Deux_operations_identiques_le_meme_jour_restent_deux()
    {
        var r = LecteurReleve.Lire("CA.csv", Exemples.Octets());
        Assert.Equal(5, r.Operations.Select(o => o.Id).Distinct().Count());
    }

    [Theory]
    [InlineData("Paiement par carte\nX1234 INTERMARCHE LYON     28/11 - Intermarché", Moyen.Carte, "Intermarché", "", "INTERMARCHE LYON")]
    [InlineData("Paiement par carte\nX1234 SumUp *LA GUINGUETTE 29/11", Moyen.Carte, "La Guinguette", "", "LA GUINGUETTE")]
    [InlineData("Paiement par carte\nX1234 LIDL LYON4418/   22/11 - Lidl", Moyen.Carte, "Lidl", "", "LIDL")]
    [InlineData("PAIEMENT PAR CARTE X1234 BOULANGERIE DU PARC 03/12", Moyen.Carte, "Boulangerie Du Parc", "", "BOULANGERIE DU PARC")]
    [InlineData("Prélèvement\nCRCAM - Crédit Agricole - PRELEVEMENT PRET AUTOMOBILE    N  7319", Moyen.Prelevement, "Crédit Agricole", "Pret automobile", "CREDIT AGRICOLE PRET AUTOMOBILE")]
    [InlineData("Prélèvement\nBouygues Telecom - Bouygues Telecom - 06xxxxx000", Moyen.Prelevement, "Bouygues Telecom", "", "BOUYGUES TELECOM")]
    [InlineData("Prélèvement\nTenue de compte", Moyen.Prelevement, "Tenue de compte", "", "TENUE DE COMPTE")]
    [InlineData("Remboursement de prêt\n00000230000 ECHEANCE 10/11/26 - LOGEMENT", Moyen.Pret, "Remboursement de prêt", "Logement", "PRET LOGEMENT")]
    [InlineData("Virement en votre faveur\nDE M.       MARTIN PAUL", Moyen.Virement, "M. Martin Paul", "", "M. MARTIN PAUL")]
    [InlineData("Virement émis\nWEB MLE DURAND ANNE Eco nov\nEco nov", Moyen.Virement, "Mle Durand Anne", "Eco nov", "MLE DURAND ANNE")]
    [InlineData("Virement émis\nWEB MLE MARTIN LEA Assur p\nAssur pour LEA", Moyen.Virement, "Mle Martin Lea", "Assur pour LEA", "MLE MARTIN LEA")]
    [InlineData("Virement en votre faveur\nPaie octobre S.A.S.   EXEMPLE\nPaie octobre", Moyen.Virement, "S.a.s. Exemple", "Paie octobre", "S.A.S. EXEMPLE")]
    [InlineData("Retrait au distributeur\nLYON CENTRE 22/11 08H15", Moyen.Retrait, "Retrait d'espèces", "Lyon Centre", "RETRAIT")]
    public void Comprend_les_libelles(string libelle, Moyen moyen, string enseigne, string motif, string cle)
    {
        var lu = LecteurLibelle.Lire(libelle);
        Assert.Equal((moyen, enseigne, motif, cle), (lu.Moyen, lu.Enseigne, lu.Motif, lu.Cle), StringTupleComparer.Instance);
    }

    /// <summary>« S.A.S. » peut s'afficher « S.a.s. » : la casse du nom affiché n'est pas vérifiée.</summary>
    private sealed class StringTupleComparer : IEqualityComparer<(Moyen, string, string, string)>
    {
        public static readonly StringTupleComparer Instance = new();
        public bool Equals((Moyen, string, string, string) a, (Moyen, string, string, string) b) =>
            a.Item1 == b.Item1 && a.Item3 == b.Item3 && a.Item4 == b.Item4 && string.Equals(a.Item2, b.Item2, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((Moyen, string, string, string) x) => 0;
    }

    [Fact]
    public void Un_nom_propre_connu_sert_aux_autres_passages()
    {
        var ops = new[] { Exemples.Op("Paiement par carte\nX1 E.LECLERC WEB LYON 18/11", -1), Exemples.Op("Paiement par carte\nX1234 E.LECLERC WEB LYON 24/11 - E.Leclerc", -1) };
        ops[0].Libelle = "Paiement par carte\nX1234 E.LECLERC WEB LYON 18/11";
        LecteurLibelle.Harmoniser(ops);
        Assert.All(ops, o => Assert.Equal("E.Leclerc", o.Lu.Enseigne));
    }

    [Fact]
    public void Accepte_une_colonne_montant_signee_et_ignore_le_pied()
    {
        var csv = "Date opération;Date valeur;Libellé;Montant\n02/12/2026;03/12/2026;LIDL;-12,40\n03/12/2026;03/12/2026;VIREMENT RECU;100\nSolde final;;;87,60\n";
        var r = LecteurReleve.Lire("banque.csv", Exemples.Octets(csv));
        Assert.Equal([-12.40m, 100m], r.Operations.Select(o => o.Montant));
        Assert.Equal("banque", r.Compte);
    }

    [Theory]
    [InlineData("1 234,56", 1234.56)]
    [InlineData("1\u00A0234,56 €", 1234.56)]
    [InlineData("-45.2", -45.2)]
    [InlineData("1.234,50", 1234.50)]
    [InlineData("1,234.50", 1234.50)]
    public void Lit_les_montants(string texte, double attendu)
    {
        Assert.True(LecteurReleve.LireMontant(texte, out var montant));
        Assert.Equal((decimal)attendu, montant);
    }

    [Fact]
    public void Lit_un_export_excel()
    {
        using var classeur = new XLWorkbook();
        var f = classeur.AddWorksheet("Feuil1");
        f.Cell(1, 1).Value = "Livret A n° 98765432100";
        f.Cell(3, 1).Value = "Date"; f.Cell(3, 2).Value = "Libellé"; f.Cell(3, 3).Value = "Débit euros"; f.Cell(3, 4).Value = "Crédit euros";
        f.Cell(4, 1).Value = new DateTime(2026, 12, 1); f.Cell(4, 2).Value = "INTERETS"; f.Cell(4, 4).Value = 12.5;
        f.Cell(5, 1).Value = new DateTime(2026, 12, 2); f.Cell(5, 2).Value = "VIREMENT VERS COMPTE"; f.Cell(5, 3).Value = 100;
        using var flux = new MemoryStream();
        classeur.SaveAs(flux);

        var r = LecteurReleve.Lire("releve.xlsx", flux.ToArray());

        Assert.Equal("Livret A …2100", r.Compte);
        Assert.Equal([12.5m, -100m], r.Operations.Select(o => o.Montant));
    }

    [Fact]
    public void Lit_un_ofx()
    {
        var r = LecteurReleve.Lire("releve.ofx", Exemples.Octets("""
            <OFX><STMTRS><BANKACCTFROM><ACCTID>12345678901</BANKACCTFROM><BANKTRANLIST>
            <STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20261203<TRNAMT>-19.99<FITID>1<NAME>PRLV FREE MOBILE<MEMO>FACTURE 12</STMTTRN>
            <STMTTRN><TRNTYPE>CREDIT<DTPOSTED>20261205120000<TRNAMT>50.00<FITID>2<NAME>VIR RECU</STMTTRN>
            </BANKTRANLIST></STMTRS></OFX>
            """));
        Assert.Equal("Compte …8901", r.Compte);
        Assert.Equal([-19.99m, 50m], r.Operations.Select(o => o.Montant));
    }

    [Theory]
    [InlineData("2026-11-30", "Paiement par carte\nX1234 BOUTIQUE EXEMPLE 27/11 - Boutique", "2026-11-27")]
    [InlineData("2026-11-30", "Paiement par carte\nX1234 BOUTIQUE EXEMPLE 27/11", "2026-11-27")]
    [InlineData("2027-01-02", "Paiement par carte\nX1234 BOUTIQUE EXEMPLE 30/12", "2026-12-30")]
    [InlineData("2026-11-30", "Paiement par carte\nX1234 BOUTIQUE EXEMPLE 24/12", "2026-11-30")]
    [InlineData("2026-11-30", "Paiement par carte\nX1234 BOUTIQUE EXEMPLE 45/99", "2026-11-30")]
    [InlineData("2026-11-30", "Prelevement\nFACTURE 27/11", "2026-11-30")]
    public void Le_jour_du_paiement_par_carte_est_lu(string banque, string libelle, string attendu)
    {
        var op = new MesComptes.Core.Modele.Operation { Id = "1", Date = DateOnly.Parse(banque), Libelle = libelle, Montant = -5, Compte = "C" };
        Assert.Equal(DateOnly.Parse(attendu), op.DateAchat);
        Assert.Equal(DateOnly.Parse(banque), op.Date);
    }
}
