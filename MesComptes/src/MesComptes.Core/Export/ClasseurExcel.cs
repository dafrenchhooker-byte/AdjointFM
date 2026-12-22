using ClosedXML.Excel;
using MesComptes.Core.Modele;

namespace MesComptes.Core.Export;

/// <summary>
/// Le classeur Excel : il sert à la fois de résultat et de mémoire. À chaque passage, le programme
/// relit le classeur existant (opérations déjà vues, catégories corrigées à la main, cases « Pro »,
/// notes), y ajoute les nouvelles opérations et le réécrit.
///
/// La synthèse et les déplacements pro sont des formules : changer une catégorie dans Excel
/// met tout à jour aussitôt, sans relancer le programme.
/// </summary>
public static class ClasseurExcel
{
    public const string FeuilleSynthese = "Synthèse";
    public const string FeuilleOperations = "Opérations";
    public const string FeuilleDeplacements = "Déplacements pro";
    public const string FeuilleCategories = "Catégories";
    public const string FeuilleParametres = "Paramètres";

    // Colonnes de la feuille Opérations.
    private static readonly string[] Entetes = ["Date", "Compte", "Libellé", "Montant", "Catégorie", "Pro", "Note", "Source", "Id", "Catégorie auto"];
    private const int ColDate = 1, ColCompte = 2, ColLibelle = 3, ColMontant = 4, ColCategorie = 5, ColPro = 6, ColNote = 7, ColSource = 8, ColId = 9, ColAuto = 10;
    private const int LignesSaisie = 5000;

    private const string FormatMontant = "#,##0.00 \"€\";[Red]-#,##0.00 \"€\";\"–\"";
    private const string FormatMois = "mmm yyyy";
    private static readonly XLColor Accent = XLColor.FromHtml("#1F6F5C");
    private static readonly XLColor FondSection = XLColor.FromHtml("#E8F1EE");

    // Références utilisées par les formules.
    private const string RefDate = "'Opérations'!$A:$A";
    private const string RefCompte = "'Opérations'!$B:$B";
    private const string RefMontant = "'Opérations'!$D:$D";
    private const string RefCategorie = "'Opérations'!$E:$E";
    private const string RefPro = "'Opérations'!$F:$F";

    // ───────────────────────────── Lecture ─────────────────────────────

    /// <summary>
    /// Relit les opérations d'un classeur produit par ce programme. Une catégorie différente
    /// de la « Catégorie auto » a été corrigée à la main : elle devient définitive.
    /// Les lignes ajoutées à la main (sans Id) sont gardées aussi.
    /// </summary>
    public static List<Operation> Lire(string chemin)
    {
        using var classeur = new XLWorkbook(chemin);
        if (!classeur.TryGetWorksheet(FeuilleOperations, out var feuille))
            throw new InvalidDataException($"{Path.GetFileName(chemin)} : pas de feuille « {FeuilleOperations} ».");

        var colonnes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var cellule in feuille.Row(1).CellsUsed())
            colonnes[cellule.GetString().Trim()] = cellule.Address.ColumnNumber;
        int Col(string nom) => colonnes.TryGetValue(nom, out var c) ? c : -1;
        string Texte(IXLRow ligne, string nom) => Col(nom) is > 0 and var c ? ligne.Cell(c).GetFormattedString().Trim() : "";

        var operations = new List<Operation>();
        var derniere = feuille.LastRowUsed()?.RowNumber() ?? 1;
        for (var i = 2; i <= derniere; i++)
        {
            var ligne = feuille.Row(i);
            var celluleDate = ligne.Cell(Col("Date"));
            DateOnly date;
            if (celluleDate.Value.IsDateTime) date = DateOnly.FromDateTime(celluleDate.Value.GetDateTime());
            else if (celluleDate.Value.IsNumber) date = DateOnly.FromDateTime(DateTime.FromOADate(celluleDate.Value.GetNumber()));
            else if (!Import.LecteurReleve.LireDate(celluleDate.GetFormattedString(), out date)) continue;

            var celluleMontant = ligne.Cell(Col("Montant"));
            decimal montant;
            if (celluleMontant.Value.IsNumber) montant = Math.Round((decimal)celluleMontant.Value.GetNumber(), 2);
            else if (!Import.LecteurReleve.LireMontant(celluleMontant.GetString(), out montant)) continue;

            var categorie = NullSiVide(Texte(ligne, "Catégorie"));
            var auto = NullSiVide(Texte(ligne, "Catégorie auto"));
            var source = LireSource(Texte(ligne, "Source"));
            if (categorie is not null && categorie != Configuration.AClasser && (source == SourceCategorie.Aucune || !string.Equals(categorie, auto, StringComparison.OrdinalIgnoreCase)))
                source = SourceCategorie.Manuel;
            if (categorie is null || categorie == Configuration.AClasser) source = SourceCategorie.Aucune;

            operations.Add(new Operation
            {
                Id = Texte(ligne, "Id"),
                Date = date,
                Compte = NullSiVide(Texte(ligne, "Compte")) ?? "Saisie manuelle",
                Libelle = Texte(ligne, "Libellé"),
                Montant = montant,
                Categorie = categorie,
                CategorieAuto = auto,
                Source = source,
                Pro = Texte(ligne, "Pro").StartsWith("o", StringComparison.OrdinalIgnoreCase) || Texte(ligne, "Pro") == "1",
                Note = NullSiVide(Texte(ligne, "Note")),
            });
        }
        return operations;
    }

    private static string? NullSiVide(string s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static SourceCategorie LireSource(string texte) => Modele.Texte.Normaliser(texte) switch
    {
        "REGLE" => SourceCategorie.Regle,
        "MEMOIRE" => SourceCategorie.Memoire,
        "IA" => SourceCategorie.IA,
        "MANUEL" => SourceCategorie.Manuel,
        _ => SourceCategorie.Aucune,
    };

    public static string NomSource(SourceCategorie source) => source switch
    {
        SourceCategorie.Regle => "Règle",
        SourceCategorie.Memoire => "Mémoire",
        SourceCategorie.IA => "IA",
        SourceCategorie.Manuel => "Manuel",
        _ => "",
    };

    // ───────────────────────────── Écriture ─────────────────────────────

    public static void Ecrire(string chemin, IReadOnlyList<Operation> operations, Configuration config)
    {
        using var classeur = new XLWorkbook();
        var mois = ListeMois(operations);

        var synthese = classeur.AddWorksheet(FeuilleSynthese);
        var feuilleOps = classeur.AddWorksheet(FeuilleOperations);
        var deplacements = classeur.AddWorksheet(FeuilleDeplacements);
        var categories = classeur.AddWorksheet(FeuilleCategories);
        var parametres = classeur.AddWorksheet(FeuilleParametres);

        var plageCategories = EcrireCategories(categories, config);
        EcrireOperations(feuilleOps, operations, plageCategories);
        EcrireSynthese(synthese, operations, config, mois);
        EcrireParametres(parametres);
        EcrireDeplacements(deplacements, config, mois);

        classeur.FullCalculationOnLoad = true;
        synthese.SetTabActive();
        var dossier = Path.GetDirectoryName(Path.GetFullPath(chemin));
        if (!string.IsNullOrEmpty(dossier)) Directory.CreateDirectory(dossier);
        classeur.SaveAs(chemin);
    }

    /// <summary>Premier jour de chaque mois couvert par les opérations, dans l'ordre.</summary>
    private static List<DateTime> ListeMois(IReadOnlyList<Operation> operations)
    {
        if (operations.Count == 0) return [new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1)];
        var debut = operations.Min(o => o.Date);
        var fin = operations.Max(o => o.Date);
        var liste = new List<DateTime>();
        for (var m = new DateTime(debut.Year, debut.Month, 1); m <= new DateTime(fin.Year, fin.Month, 1); m = m.AddMonths(1))
            liste.Add(m);
        return liste;
    }

    private static IXLRange EcrireCategories(IXLWorksheet feuille, Configuration config)
    {
        feuille.Cell(1, 1).Value = "Catégorie";
        feuille.Cell(1, 2).Value = "Type";
        feuille.Cell(1, 3).Value = "Déplacement";
        var ligne = 2;
        foreach (var c in config.Categories)
        {
            feuille.Cell(ligne, 1).Value = c.Nom;
            feuille.Cell(ligne, 2).Value = c.Type switch { TypeCategorie.Revenu => "Revenu", TypeCategorie.Interne => "Interne", _ => "Dépense" };
            feuille.Cell(ligne, 3).Value = c.Deplacement ? "Oui" : "";
            ligne++;
        }
        feuille.Cell(ligne, 1).Value = Configuration.AClasser;
        feuille.Range(1, 1, ligne, 3).CreateTable("Categories").Theme = XLTableTheme.TableStyleLight9;
        feuille.Cell(ligne + 2, 1).Value = "Pour ajouter ou renommer une catégorie, modifie mescomptes.json puis relance l'analyse.";
        feuille.Cell(ligne + 2, 1).Style.Font.Italic = true;
        feuille.Columns(1, 3).AdjustToContents();
        return feuille.Range(2, 1, ligne, 1);
    }

    private static void EcrireOperations(IXLWorksheet feuille, IReadOnlyList<Operation> operations, IXLRange plageCategories)
    {
        for (var c = 0; c < Entetes.Length; c++) feuille.Cell(1, c + 1).Value = Entetes[c];

        var ligne = 2;
        foreach (var op in operations)
        {
            feuille.Cell(ligne, ColDate).Value = op.Date.ToDateTime(TimeOnly.MinValue);
            feuille.Cell(ligne, ColCompte).Value = op.Compte;
            feuille.Cell(ligne, ColLibelle).Value = op.Libelle;
            feuille.Cell(ligne, ColMontant).Value = op.Montant;
            feuille.Cell(ligne, ColCategorie).Value = op.Categorie ?? Configuration.AClasser;
            feuille.Cell(ligne, ColPro).Value = op.Pro ? "Oui" : "";
            feuille.Cell(ligne, ColNote).Value = op.Note ?? "";
            feuille.Cell(ligne, ColSource).Value = NomSource(op.Source);
            feuille.Cell(ligne, ColId).Value = op.Id;
            feuille.Cell(ligne, ColAuto).Value = op.CategorieAuto ?? "";
            ligne++;
        }

        var derniere = Math.Max(ligne - 1, 2);
        var table = feuille.Range(1, 1, derniere, Entetes.Length).CreateTable("Operations");
        table.Theme = XLTableTheme.TableStyleMedium2;
        table.ShowAutoFilter = true;

        feuille.Column(ColDate).Style.DateFormat.Format = "dd/mm/yyyy";
        feuille.Column(ColMontant).Style.NumberFormat.Format = FormatMontant;

        // Listes déroulantes, y compris sur des lignes vides pour la saisie à la main.
        var finSaisie = Math.Max(derniere, LignesSaisie);
        feuille.Range(2, ColCategorie, finSaisie, ColCategorie).CreateDataValidation().List(plageCategories, true);
        feuille.Range(2, ColPro, finSaisie, ColPro).CreateDataValidation().List("\"Oui,Non\"", true);

        // « À classer » en orange pour qu'on les voie.
        feuille.Range(2, ColCategorie, finSaisie, ColCategorie).AddConditionalFormat()
            .WhenEquals($"\"{Configuration.AClasser}\"").Fill.SetBackgroundColor(XLColor.FromHtml("#FCE4C4"));

        feuille.Column(ColDate).Width = 11;
        feuille.Column(ColCompte).Width = 20;
        feuille.Column(ColLibelle).Width = 60;
        feuille.Column(ColMontant).Width = 13;
        feuille.Column(ColCategorie).Width = 26;
        feuille.Column(ColPro).Width = 6;
        feuille.Column(ColNote).Width = 30;
        feuille.Column(ColSource).Width = 9;
        feuille.Column(ColId).Hide();
        feuille.Column(ColAuto).Hide();
        feuille.SheetView.FreezeRows(1);
    }

    /// <summary>
    /// En-têtes de mois : ligne <paramref name="ligne"/> le 1er du mois (affiché « déc. 2026 »),
    /// ligne suivante (masquée) le 1er du mois d'après, pour borner les SOMME.SI.ENS.
    /// Renvoie la colonne du total.
    /// </summary>
    private static int EcrireEnteteMois(IXLWorksheet feuille, int ligne, string titre, IReadOnlyList<DateTime> mois)
    {
        feuille.Cell(ligne, 1).Value = titre;
        for (var i = 0; i < mois.Count; i++)
        {
            var col = i + 2;
            feuille.Cell(ligne, col).Value = mois[i];
            feuille.Cell(ligne, col).Style.DateFormat.Format = FormatMois;
            var adresse = feuille.Cell(ligne, col).Address.ToStringRelative();
            feuille.Cell(ligne + 1, col).FormulaA1 = $"DATE(YEAR({adresse}),MONTH({adresse})+1,1)";
        }
        var colTotal = mois.Count + 2;
        feuille.Cell(ligne, colTotal).Value = "Total";
        feuille.Cell(ligne, colTotal + 1).Value = "Moyenne / mois";
        var entete = feuille.Range(ligne, 1, ligne, colTotal + 1);
        entete.Style.Font.Bold = true;
        entete.Style.Font.FontColor = XLColor.White;
        entete.Style.Fill.BackgroundColor = Accent;
        entete.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        feuille.Cell(ligne, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
        feuille.Row(ligne + 1).Hide();
        return colTotal;
    }

    /// <summary>Critère « date dans le mois de la colonne » pour SUMIFS.</summary>
    private static string CritereMois(IXLWorksheet feuille, int ligneEntete, int col)
    {
        var lettre = XLHelper.GetColumnLetterFromNumber(col);
        return $"{RefDate},\">=\"&{lettre}${ligneEntete},{RefDate},\"<\"&{lettre}${ligneEntete + 1}";
    }

    private static void LigneTotaux(IXLWorksheet feuille, int ligne, int colTotal, int nbMois)
    {
        var premier = feuille.Cell(ligne, 2).Address.ToStringRelative();
        var dernier = feuille.Cell(ligne, colTotal - 1).Address.ToStringRelative();
        feuille.Cell(ligne, colTotal).FormulaA1 = $"SUM({premier}:{dernier})";
        feuille.Cell(ligne, colTotal + 1).FormulaA1 = $"{feuille.Cell(ligne, colTotal).Address.ToStringRelative()}/{nbMois}";
        feuille.Range(ligne, 2, ligne, colTotal + 1).Style.NumberFormat.Format = FormatMontant;
    }

    private static void Section(IXLWorksheet feuille, int ligne, int colTotal, string titre)
    {
        feuille.Cell(ligne, 1).Value = titre;
        var plage = feuille.Range(ligne, 1, ligne, colTotal + 1);
        plage.Style.Font.Bold = true;
        plage.Style.Fill.BackgroundColor = FondSection;
    }

    private static void LigneTotal(IXLWorksheet feuille, int ligne, int colTotal, string titre, Func<int, string> formule)
    {
        feuille.Cell(ligne, 1).Value = titre;
        for (var col = 2; col < colTotal; col++) feuille.Cell(ligne, col).FormulaA1 = formule(col);
        LigneTotaux(feuille, ligne, colTotal, colTotal - 2);
        var plage = feuille.Range(ligne, 1, ligne, colTotal + 1);
        plage.Style.Font.Bold = true;
        plage.Style.Border.TopBorder = XLBorderStyleValues.Thin;
    }

    private static void EcrireSynthese(IXLWorksheet feuille, IReadOnlyList<Operation> operations, Configuration config, IReadOnlyList<DateTime> mois)
    {
        feuille.Cell(1, 1).Value = "Mes comptes — synthèse";
        feuille.Cell(1, 1).Style.Font.FontSize = 16;
        feuille.Cell(1, 1).Style.Font.Bold = true;
        feuille.Cell(2, 1).Value = operations.Count == 0
            ? "Aucune opération."
            : $"{operations.Count} opérations du {operations.Min(o => o.Date):dd/MM/yyyy} au {operations.Max(o => o.Date):dd/MM/yyyy}, mis à jour le {DateTime.Now:dd/MM/yyyy à HH:mm}. Dépenses en positif. Les montants se recalculent si tu changes une catégorie dans « Opérations ».";
        feuille.Cell(2, 1).Style.Font.Italic = true;

        const int ligneEntete = 4;
        var colTotal = EcrireEnteteMois(feuille, ligneEntete, "Catégorie", mois);
        var ligne = ligneEntete + 2;

        // Une ligne par catégorie : SOMME.SI.ENS sur la feuille Opérations.
        (int Debut, int Fin) Bloc(string titre, IEnumerable<string> noms, bool inverser)
        {
            Section(feuille, ligne++, colTotal, titre);
            var debut = ligne;
            foreach (var nom in noms)
            {
                feuille.Cell(ligne, 1).Value = nom;
                var refNom = $"$A{ligne}";
                for (var col = 2; col < colTotal; col++)
                    feuille.Cell(ligne, col).FormulaA1 = $"{(inverser ? "-" : "")}SUMIFS({RefMontant},{RefCategorie},{refNom},{CritereMois(feuille, ligneEntete, col)})";
                LigneTotaux(feuille, ligne, colTotal, mois.Count);
                ligne++;
            }
            return (debut, ligne - 1);
        }

        string SommeColonne(int col, int debut, int fin) =>
            $"SUM({feuille.Cell(debut, col).Address.ToStringRelative()}:{feuille.Cell(fin, col).Address.ToStringRelative()})";

        var depenses = Bloc("DÉPENSES", config.Categories.Where(c => c.Type == TypeCategorie.Depense).Select(c => c.Nom), inverser: true);
        LigneTotal(feuille, ligne++, colTotal, "Total dépenses", col => SommeColonne(col, depenses.Debut, depenses.Fin));
        ligne++;

        var revenus = Bloc("REVENUS", config.Categories.Where(c => c.Type == TypeCategorie.Revenu).Select(c => c.Nom), inverser: false);
        LigneTotal(feuille, ligne++, colTotal, "Total revenus", col => SommeColonne(col, revenus.Debut, revenus.Fin));
        ligne++;

        var internes = Bloc("ENTRE MES COMPTES (ni dépense ni revenu)", config.Categories.Where(c => c.Type == TypeCategorie.Interne).Select(c => c.Nom), inverser: false);
        ligne++;

        Bloc("À CLASSER", [Configuration.AClasser], inverser: false);
        feuille.Cell(ligne, 1).Value = "Nombre d'opérations à classer";
        for (var col = 2; col < colTotal; col++)
            feuille.Cell(ligne, col).FormulaA1 = $"COUNTIFS({RefCategorie},\"{Configuration.AClasser}\",{CritereMois(feuille, ligneEntete, col)})";
        feuille.Cell(ligne, colTotal).FormulaA1 = $"SUM({feuille.Cell(ligne, 2).Address.ToStringRelative()}:{feuille.Cell(ligne, colTotal - 1).Address.ToStringRelative()})";
        ligne += 2;

        // Solde réel : tout ce qui entre et sort, sauf les mouvements entre mes comptes.
        LigneTotal(feuille, ligne++, colTotal, "Solde du mois (entrées − sorties)", col =>
            $"SUMIFS({RefMontant},{CritereMois(feuille, ligneEntete, col)})" + (internes.Fin >= internes.Debut ? $"-{SommeColonne(col, internes.Debut, internes.Fin)}" : ""));
        feuille.Cell(ligne - 1, 1).CreateComment().AddText("Toutes les opérations du mois, y compris « À classer », sauf les mouvements entre tes comptes.");
        ligne++;

        var comptes = operations.Select(o => o.Compte).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        Section(feuille, ligne++, colTotal, "PAR COMPTE (entrées − sorties)");
        foreach (var compte in comptes)
        {
            feuille.Cell(ligne, 1).Value = compte;
            var refNom = $"$A{ligne}";
            for (var col = 2; col < colTotal; col++)
                feuille.Cell(ligne, col).FormulaA1 = $"SUMIFS({RefMontant},{RefCompte},{refNom},{CritereMois(feuille, ligneEntete, col)})";
            LigneTotaux(feuille, ligne, colTotal, mois.Count);
            ligne++;
        }

        // Barres de données sur les dépenses : on voit d'un coup d'œil où part l'argent.
        if (depenses.Fin >= depenses.Debut)
            feuille.Range(depenses.Debut, colTotal, depenses.Fin, colTotal).AddConditionalFormat().DataBar(XLColor.FromHtml("#7FB8A8")).LowestValue().HighestValue();

        feuille.Column(1).Width = 40;
        feuille.Columns(2, colTotal + 1).Width = 13;
        feuille.SheetView.FreezeRows(ligneEntete + 1);
        feuille.SheetView.FreezeColumns(1);
    }

    private static void EcrireParametres(IXLWorksheet feuille)
    {
        feuille.Cell(1, 1).Value = "Barème kilométrique — voitures";
        feuille.Cell(1, 1).Style.Font.Bold = true;
        feuille.Cell(1, 1).Style.Font.FontSize = 14;
        feuille.Cell(2, 1).Value = "Valeurs du barème fiscal publié pour les revenus 2024. À vérifier et mettre à jour chaque année sur impots.gouv.fr. Véhicule électrique : +20 %.";
        feuille.Cell(2, 1).Style.Font.Italic = true;

        string[] entetes = ["Puissance (CV)", "Jusqu'à 5 000 km : d ×", "5 001 à 20 000 km : d ×", "… + forfait", "Au-delà de 20 000 km : d ×"];
        for (var i = 0; i < entetes.Length; i++) feuille.Cell(4, i + 1).Value = entetes[i];
        object[][] bareme =
        [
            [3, 0.529, 0.316, 1065, 0.370],
            [4, 0.606, 0.340, 1330, 0.407],
            [5, 0.636, 0.357, 1395, 0.427],
            [6, 0.665, 0.374, 1457, 0.447],
            [7, 0.697, 0.394, 1515, 0.470],
        ];
        for (var l = 0; l < bareme.Length; l++)
            for (var c = 0; c < bareme[l].Length; c++)
                feuille.Cell(5 + l, c + 1).Value = XLCellValue.FromObject(bareme[l][c]);
        feuille.Cell(9, 6).Value = "(7 = 7 CV et plus)";
        feuille.Range(4, 1, 9, 5).CreateTable("Bareme").Theme = XLTableTheme.TableStyleLight9;
        feuille.Range(5, 2, 9, 3).Style.NumberFormat.Format = "0.000";
        feuille.Range(5, 5, 9, 5).Style.NumberFormat.Format = "0.000";
        feuille.Columns(1, 6).AdjustToContents();
    }

    private static void EcrireDeplacements(IXLWorksheet feuille, Configuration config, IReadOnlyList<DateTime> mois)
    {
        feuille.Cell(1, 1).Value = "Déplacements professionnels";
        feuille.Cell(1, 1).Style.Font.FontSize = 16;
        feuille.Cell(1, 1).Style.Font.Bold = true;
        feuille.Cell(2, 1).Value = "Dépenses comptées ici : celles marquées « Oui » dans la colonne Pro de la feuille Opérations.";
        feuille.Cell(2, 1).Style.Font.Italic = true;

        const int ligneEntete = 4;
        var colTotal = EcrireEnteteMois(feuille, ligneEntete, "Dépenses pro", mois);
        var ligne = ligneEntete + 2;
        var debut = ligne;
        foreach (var c in config.Categories.Where(c => c.Deplacement))
        {
            feuille.Cell(ligne, 1).Value = c.Nom;
            for (var col = 2; col < colTotal; col++)
                feuille.Cell(ligne, col).FormulaA1 = $"-SUMIFS({RefMontant},{RefCategorie},$A{ligne},{RefPro},\"Oui\",{CritereMois(feuille, ligneEntete, col)})";
            LigneTotaux(feuille, ligne, colTotal, mois.Count);
            ligne++;
        }
        var ligneTotal = ligne + 1;
        feuille.Cell(ligne, 1).Value = "Autres dépenses pro";
        for (var col = 2; col < colTotal; col++)
        {
            var c = feuille.Cell(ligneTotal, col).Address.ColumnLetter;
            feuille.Cell(ligne, col).FormulaA1 = ligne > debut ? $"{c}{ligneTotal}-SUM({c}{debut}:{c}{ligne - 1})" : $"{c}{ligneTotal}";
        }
        LigneTotaux(feuille, ligne, colTotal, mois.Count);
        ligne++;
        LigneTotal(feuille, ligne, colTotal, "Total dépenses pro", col => $"-SUMIFS({RefMontant},{RefPro},\"Oui\",{CritereMois(feuille, ligneEntete, col)})");
        ligne += 3;

        // Indemnités kilométriques : estimation à partir du journal des trajets ci-dessous.
        Section(feuille, ligne++, 3, "INDEMNITÉS KILOMÉTRIQUES (estimation)");
        var lignePuissance = ligne;
        feuille.Cell(ligne, 1).Value = "Puissance fiscale du véhicule (CV)";
        feuille.Cell(ligne, 2).Value = 5;
        feuille.Cell(ligne, 2).Style.Fill.BackgroundColor = XLColor.FromHtml("#FFF7D6");
        feuille.Cell(ligne, 2).CreateDataValidation().WholeNumber.Between(1, 50);
        ligne++;
        var ligneKm = ligne;
        var debutJournal = ligne + 5;
        var finJournal = debutJournal + 400;
        feuille.Cell(ligne, 1).Value = "Kilomètres pro (journal ci-dessous)";
        feuille.Cell(ligne, 2).FormulaA1 = $"SUM(E{debutJournal + 1}:E{finJournal})";
        ligne++;
        feuille.Cell(ligne, 1).Value = "Indemnités selon le barème (feuille Paramètres)";
        var cv = $"MIN(MAX($B${lignePuissance},3),7)";
        string Colonne(string lettre) => $"INDEX('{FeuilleParametres}'!${lettre}$5:${lettre}$9,MATCH({cv},'{FeuilleParametres}'!$A$5:$A$9,0))";
        var d = $"$B${ligneKm}";
        feuille.Cell(ligne, 2).FormulaA1 = $"IF({d}<=5000,{d}*{Colonne("B")},IF({d}<=20000,{d}*{Colonne("C")}+{Colonne("D")},{d}*{Colonne("E")}))";
        feuille.Cell(ligne, 2).Style.NumberFormat.Format = FormatMontant;
        feuille.Cell(ligne, 2).Style.Font.Bold = true;
        feuille.Cell(ligne, 3).Value = "Barème annuel : ne compte qu'une seule année de trajets à la fois.";
        feuille.Cell(ligne, 3).Style.Font.Italic = true;

        // Journal des trajets à remplir.
        Section(feuille, debutJournal - 1, 5, "JOURNAL DES TRAJETS PRO");
        string[] colonnes = ["Date", "Motif / client", "Départ", "Arrivée", "Km (aller-retour)", "Remarque"];
        for (var i = 0; i < colonnes.Length; i++) feuille.Cell(debutJournal, i + 1).Value = colonnes[i];
        var journal = feuille.Range(debutJournal, 1, debutJournal + 1, colonnes.Length).CreateTable("Trajets");
        journal.Theme = XLTableTheme.TableStyleLight9;
        feuille.Range(debutJournal + 1, 1, finJournal, 1).Style.DateFormat.Format = "dd/mm/yyyy";
        feuille.Range(debutJournal + 1, 5, finJournal, 5).Style.NumberFormat.Format = "#,##0";

        feuille.Column(1).Width = 44;
        feuille.Columns(2, colTotal + 1).Width = 14;
        feuille.Column(6).Width = Math.Max(feuille.Column(6).Width, 24);
    }
}
