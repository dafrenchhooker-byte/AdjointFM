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

    /// <summary>Les catégories d'origine et celles de l'utilisateur.</summary>
    public IReadOnlyList<Categorie> ToutesCategories => [.. Categories.Toutes, .. Donnees.MesCategories];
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

    public void AjouterCategorie(string nom, Nature nature)
    {
        nom = Texte.Aplatir(nom);
        if (nom.Length is 0 or > 40) throw new ArgumentException("Donne un nom de 1 à 40 caractères.");
        if (nature is Nature.Aucune || !Enum.IsDefined(nature)) throw new ArgumentException("Choisis le type de dépense.");
        if (Chercher(nom) is not null || nom.Equals(Categories.AClasser, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"« {nom} » existe déjà.");
        Donnees.MesCategories.Add(new Categorie(nom, TypeCategorie.Depense, nature));
        Enregistrer();
    }

    /// <summary>Les opérations de la catégorie supprimée repassent par les règles.</summary>
    public void SupprimerCategorie(string nom)
    {
        if (Donnees.MesCategories.RemoveAll(c => c.Nom == nom) == 0) throw new ArgumentException("Seules tes propres catégories peuvent être supprimées.");
        Donnees.Budgets.Remove(nom);
        Donnees.Couleurs.Remove("cat:" + nom);
        foreach (var o in Donnees.Operations.Where(o => o.Categorie == nom))
            (o.Categorie, o.Source, o.Exception) = (null, SourceCategorie.Aucune, false);
        Reclasser();
        Enregistrer();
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
