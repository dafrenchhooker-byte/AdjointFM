using System.Text.Encodings.Web;
using System.Text.Json;
using MesComptes.Core.Classement;
using MesComptes.Core.Import;
using MesComptes.Core.Modele;

namespace MesComptes.Core;

public sealed class Compte
{
    public required string Nom { get; init; }
    public decimal? Solde { get; set; }
    public DateOnly? DateSolde { get; set; }
    public List<string> Titulaires { get; set; } = [];
}

public sealed class Donnees
{
    public List<Operation> Operations { get; set; } = [];
    public List<Compte> Comptes { get; set; } = [];
    public ReglagesOllama Ollama { get; set; } = new();
    /// <summary>Montant mensuel prévu, par catégorie de dépense.</summary>
    public Dictionary<string, decimal> Budgets { get; set; } = [];
    public List<Categorie> MesCategories { get; set; } = [];
    /// <summary>Ce que l'utilisateur veut mettre de côté chaque mois.</summary>
    public decimal Objectif { get; set; }
    /// <summary>Couleurs choisies : « fixe », « courante », « plaisir », « aucune », « accent » ou « cat:Nom ».</summary>
    public Dictionary<string, string> Couleurs { get; set; } = [];
    /// <summary>Argent reçu fin du mois d'avant, saisi à la main quand ce relevé manque (« 2026-11 » → montant).</summary>
    public Dictionary<string, decimal> Reports { get; set; } = [];
    /// <summary>Dernier changement fait par l'utilisateur (heure universelle), pour comparer deux PC.</summary>
    public DateTime? Modifie { get; set; }
}

public sealed record BilanImport(string Fichier, int Lues, int Nouvelles, IReadOnlyList<string> Avertissements, string? Erreur = null);

/// <summary>
/// Les données de l'utilisateur, dans un seul fichier JSON sur son ordinateur.
/// Chaque changement est enregistré aussitôt ; la version d'avant est gardée en .bak.
/// </summary>
public sealed class Depot
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly string _chemin;

    public Donnees Donnees { get; private set; }

    /// <summary>Les catégories d'origine et celles de l'utilisateur, chacune suivie de ses sous-catégories.</summary>
    public IReadOnlyList<Categorie> ToutesCategories
    {
        get
        {
            var sous = Donnees.MesCategories.Where(c => c.Parent is not null).ToLookup(c => c.Parent);
            return [.. Categories.Toutes.Concat(Donnees.MesCategories.Where(c => c.Parent is null)).SelectMany(c => sous[c.Nom].Prepend(c))];
        }
    }
    private Categorie? Chercher(string nom) => ToutesCategories.FirstOrDefault(c => string.Equals(c.Nom, nom, StringComparison.OrdinalIgnoreCase));

    public void Budget(string categorie, decimal montant)
    {
        if (Chercher(categorie) is not { Type: not TypeCategorie.Interne } c) throw new ArgumentException("Un budget porte sur une dépense ou un revenu.");
        if (montant > 0) Donnees.Budgets[c.Nom] = Math.Round(montant, 2);
        else Donnees.Budgets.Remove(c.Nom);
        Enregistrer();
    }

    public void Objectif(decimal montant)
    {
        Donnees.Objectif = Math.Clamp(Math.Round(montant, 2), 0, 1_000_000);
        Enregistrer();
    }

    /// <summary>Une couleur nulle redonne celle d'origine ; une clé nulle les redonne toutes.</summary>
    public void Couleur(string? cle, string? couleur)
    {
        if (cle is null) Donnees.Couleurs.Clear();
        else if (cle is not ("fixe" or "courante" or "plaisir" or "aucune" or "accent") && !(cle.StartsWith("cat:") && Chercher(cle[4..]) is not null))
            throw new ArgumentException("Couleur inconnue.");
        else if (couleur is null) Donnees.Couleurs.Remove(cle);
        else if (System.Text.RegularExpressions.Regex.IsMatch(couleur, @"\A#[0-9a-fA-F]{6}\z")) Donnees.Couleurs[cle] = couleur.ToLowerInvariant();
        else throw new ArgumentException("Couleur invalide.");
        Enregistrer();
    }

    public void Report(string mois, decimal montant)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(mois, @"\A\d{4}-(0[1-9]|1[0-2])\z")) throw new ArgumentException("Mois invalide.");
        if (montant is < 0 or > 1_000_000) throw new ArgumentException("Montant invalide.");
        if (montant > 0) Donnees.Reports[mois] = Math.Round(montant, 2);
        else Donnees.Reports.Remove(mois);
        Enregistrer();
    }

    /// <param name="parent">Non nul : une sous-catégorie, qui suit le type de sa catégorie.</param>
    /// <returns>Le nom complet de la catégorie créée.</returns>
    public string AjouterCategorie(string nom, TypeCategorie type, Nature nature, string? parent = null)
    {
        Categorie nouvelle;
        if (parent is null) nouvelle = Principale(nom, type, nature);
        else
        {
            if (Chercher(parent) is not { Parent: null } p) throw new ArgumentException("Choisis la catégorie qui la contient.");
            nouvelle = p with { Nom = p.Nom + Categorie.Separateur + NomValide(nom) };
        }
        RefuserDoublon(nouvelle.Nom);
        Donnees.MesCategories.Add(nouvelle);
        Enregistrer();
        return nouvelle.Nom;
    }

    /// <summary>Change le nom, et le type d'une catégorie principale. Opérations, budgets, couleurs et sous-catégories suivent.</summary>
    public string ModifierCategorie(string ancien, string nom, TypeCategorie type, Nature nature)
    {
        var c = Mienne(ancien);
        var nouvelle = c.Parent is { } parent ? c with { Nom = parent + Categorie.Separateur + NomValide(nom) } : Principale(nom, type, nature);
        if (!nouvelle.Nom.Equals(c.Nom, StringComparison.OrdinalIgnoreCase)) RefuserDoublon(nouvelle.Nom);

        string Suivre(string n) => n == c.Nom ? nouvelle.Nom : n.StartsWith(c.Nom + Categorie.Separateur, StringComparison.Ordinal) ? nouvelle.Nom + n[c.Nom.Length..] : n;
        Donnees.MesCategories = [.. Donnees.MesCategories.Select(x => Suivre(x.Nom) is var n && Categorie.Contient(c.Nom, x.Nom) ? nouvelle with { Nom = n } : x)];
        Donnees.Budgets = Donnees.Budgets.ToDictionary(b => Suivre(b.Key), b => b.Value);
        Donnees.Couleurs = Donnees.Couleurs.ToDictionary(x => x.Key.StartsWith("cat:") ? "cat:" + Suivre(x.Key[4..]) : x.Key, x => x.Value);
        foreach (var o in Donnees.Operations) if (o.Categorie is not null) o.Categorie = Suivre(o.Categorie);
        if (nouvelle.Type == TypeCategorie.Interne) // ni dépense ni revenu : rien à prévoir
            foreach (var cle in Donnees.Budgets.Keys.Where(k => Categorie.Contient(nouvelle.Nom, k)).ToList()) Donnees.Budgets.Remove(cle);
        Enregistrer();
        return nouvelle.Nom;
    }

    /// <summary>
    /// Les opérations d'une sous-catégorie reviennent dans sa catégorie ; celles d'une catégorie repassent par les règles.
    /// </summary>
    public void SupprimerCategorie(string nom)
    {
        var c = Mienne(nom);
        foreach (var x in Donnees.MesCategories.Where(x => Categorie.Contient(c.Nom, x.Nom)).ToList())
        {
            Donnees.MesCategories.Remove(x);
            Donnees.Budgets.Remove(x.Nom);
            Donnees.Couleurs.Remove("cat:" + x.Nom);
        }
        foreach (var o in Donnees.Operations.Where(o => Categorie.Contient(c.Nom, o.Categorie)))
            if (c.Parent is not null) o.Categorie = c.Parent;
            else (o.Categorie, o.Source, o.Exception) = (null, SourceCategorie.Aucune, false);
        Reclasser();
        Enregistrer();
    }

    private Categorie Mienne(string nom) =>
        Donnees.MesCategories.FirstOrDefault(c => c.Nom == nom) ?? throw new ArgumentException("Seules tes propres catégories peuvent être changées.");

    private static Categorie Principale(string nom, TypeCategorie type, Nature nature)
    {
        if (!Enum.IsDefined(type) || !Enum.IsDefined(nature) || (type == TypeCategorie.Depense && nature == Nature.Aucune)) throw new ArgumentException("Choisis le type.");
        return new(NomValide(nom), type, type == TypeCategorie.Depense ? nature : Nature.Aucune);
    }

    private static string NomValide(string nom)
    {
        nom = Texte.Aplatir(nom);
        if (nom.Length is 0 or > 40 || nom.Contains('›')) throw new ArgumentException("Donne un nom de 1 à 40 caractères, sans « › ».");
        return nom;
    }

    private void RefuserDoublon(string nom)
    {
        if (Chercher(nom) is not null || nom.Equals(Categories.AClasser, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException($"« {nom} » existe déjà.");
    }

    public Depot(string chemin)
    {
        _chemin = chemin;
        Donnees = File.Exists(chemin)
            ? JsonSerializer.Deserialize<Donnees>(File.ReadAllText(chemin), Json) ?? new()
            : new();
        Donnees.Modifie ??= File.Exists(chemin) ? File.GetLastWriteTimeUtc(chemin) : DateTime.UnixEpoch;
        Reclasser(); // une nouvelle version de l'application apporte de nouvelles règles
    }

    public BilanImport Importer(string nomFichier, byte[] contenu)
    {
        ReleveLu releve;
        try { releve = LecteurReleve.Lire(nomFichier, contenu); }
        catch (Exception e) when (e is FormatException or InvalidDataException or IOException or ArgumentException)
        {
            return new(nomFichier, 0, 0, [], e.Message);
        }

        var connues = Donnees.Operations.ToDictionary(o => o.Id);
        var nouvelles = 0;
        foreach (var op in releve.Operations)
        {
            if (connues.TryGetValue(op.Id, out var ancienne))
            {
                // La banque a pu compléter le libellé depuis le dernier export.
                if (op.Libelle.Length > ancienne.Libelle.Length) ancienne.Libelle = op.Libelle;
                continue;
            }
            Donnees.Operations.Add(op);
            nouvelles++;
        }
        Donnees.Operations = [.. Donnees.Operations.OrderByDescending(o => o.Date)];

        var compte = Donnees.Comptes.FirstOrDefault(c => c.Nom == releve.Compte);
        if (compte is null) Donnees.Comptes.Add(compte = new Compte { Nom = releve.Compte });
        if (releve.Titulaires.Count > 0) compte.Titulaires = [.. releve.Titulaires];
        if (releve.Solde is not null && (compte.DateSolde is null || releve.DateSolde >= compte.DateSolde))
            (compte.Solde, compte.DateSolde) = (releve.Solde, releve.DateSolde);

        Reclasser();
        Enregistrer();
        return new(nomFichier, releve.Operations.Count, nouvelles, releve.Avertissements);
    }

    /// <param name="memeCommercant">Applique aussi le choix à toutes les opérations du même commerçant.</param>
    /// <returns>Le nombre d'opérations changées.</returns>
    public int Classer(string id, string categorie, bool memeCommercant)
    {
        if (Chercher(categorie) is null) throw new ArgumentException($"Catégorie inconnue : {categorie}");
        var op = Trouver(id);
        var cibles = memeCommercant && op.Lu.Cle.Length > 0
            ? Donnees.Operations.Where(o => o.CleMemoire == op.CleMemoire && (o == op || !o.Exception)).ToList()
            : [op];
        foreach (var o in cibles) (o.Categorie, o.Source, o.Exception) = (categorie, SourceCategorie.Manuel, !memeCommercant);
        Enregistrer();
        return cibles.Count;
    }

    public Operation Trouver(string id) =>
        Donnees.Operations.FirstOrDefault(o => o.Id == id) ?? throw new ArgumentException("Opération introuvable.");

    public void ToutEffacer()
    {
        Donnees = new Donnees { Ollama = Donnees.Ollama, Budgets = Donnees.Budgets, Objectif = Donnees.Objectif, Couleurs = Donnees.Couleurs, MesCategories = Donnees.MesCategories };
        Enregistrer();
        File.Delete(_chemin + ".bak");
    }

    public string Copier() => JsonSerializer.Serialize(Donnees, Json);

    /// <summary>
    /// Remplace tout par les comptes d'un autre PC. Ceux d'ici sont gardés à côté (les cinq dernières fois).
    /// Le réglage de l'IA reste celui de ce PC.
    /// </summary>
    public void Remplacer(string copie)
    {
        Donnees recues;
        try { recues = JsonSerializer.Deserialize<Donnees>(copie, Json) ?? throw new JsonException(); }
        catch (JsonException) { throw new ArgumentException("Les comptes reçus sont illisibles. Rien n'a été changé."); }
        if (File.Exists(_chemin))
        {
            var debut = Path.ChangeExtension(Path.GetFullPath(_chemin), null) + ".avant-synchro-";
            File.Copy(_chemin, $"{debut}{DateTime.Now:yyyyMMdd-HHmmss-fff}.json", overwrite: true);
            foreach (var vieux in Directory.GetFiles(Path.GetDirectoryName(debut)!, Path.GetFileName(debut) + "*.json").OrderDescending().Skip(5)) File.Delete(vieux);
        }
        recues.Ollama = Donnees.Ollama;
        recues.Modifie ??= DateTime.UtcNow;
        Donnees = recues;
        Reclasser();
        Enregistrer(dater: false); // même date des deux côtés : les deux PC sont à jour
    }

    private void Reclasser()
    {
        LecteurLibelle.Harmoniser(Donnees.Operations);
        ServiceClassement.ClasserParRegles(Donnees.Operations, Donnees.Comptes.SelectMany(c => c.Titulaires).ToHashSet());
    }

    /// <summary>Écrit à côté puis remplace : une coupure en plein enregistrement ne perd rien.</summary>
    /// <param name="dater">Faux si les comptes eux-mêmes n'ont pas changé.</param>
    public void Enregistrer(bool dater = true)
    {
        if (dater) Donnees.Modifie = DateTime.UtcNow;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_chemin))!);
        var temporaire = _chemin + ".tmp";
        File.WriteAllText(temporaire, JsonSerializer.Serialize(Donnees, Json));
        if (File.Exists(_chemin)) File.Copy(_chemin, _chemin + ".bak", overwrite: true);
        File.Move(temporaire, _chemin, overwrite: true);
    }
}
