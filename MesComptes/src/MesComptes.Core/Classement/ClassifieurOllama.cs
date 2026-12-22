using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MesComptes.Core.Modele;

namespace MesComptes.Core.Classement;

/// <summary>Une opération à faire classer par l'IA.</summary>
public sealed record DemandeClassement(string Libelle, decimal Montant);

/// <summary>Une opération déjà classée, montrée à l'IA comme exemple.</summary>
public sealed record ExempleClassement(string Libelle, decimal Montant, string Categorie);

public interface IClassifieurIA
{
    /// <summary>
    /// Renvoie, pour chaque demande, une catégorie de la liste ou null si l'IA n'a rien
    /// proposé de valable.
    /// </summary>
    Task<IReadOnlyList<string?>> ClasserAsync(
        IReadOnlyList<DemandeClassement> demandes,
        IReadOnlyList<Categorie> categories,
        IReadOnlyList<ExempleClassement> exemples,
        CancellationToken annulation = default);
}

/// <summary>
/// Classement par un modèle local servi par Ollama (http://localhost:11434). Rien ne sort
/// de l'ordinateur : seuls les libellés et les montants sont envoyés, et seulement à Ollama.
/// La réponse est contrainte par un schéma JSON qui n'autorise que les catégories connues.
/// </summary>
public sealed class ClassifieurOllama : IClassifieurIA
{
    private readonly HttpClient _http;
    private readonly ReglagesOllama _reglages;
    private string? _modele;

    public ClassifieurOllama(HttpClient http, ReglagesOllama reglages)
    {
        _http = http;
        _reglages = reglages;
        _http.BaseAddress ??= new Uri(reglages.Adresse.TrimEnd('/') + "/");
        _http.Timeout = TimeSpan.FromSeconds(reglages.DelaiSecondes);
    }

    /// <summary>Le modèle effectivement utilisé, une fois résolu.</summary>
    public string? Modele => _modele;

    /// <summary>Les modèles installés dans Ollama. Lève HttpRequestException si Ollama ne répond pas.</summary>
    public async Task<IReadOnlyList<string>> ListerModelesAsync(CancellationToken annulation = default)
    {
        var reponse = await _http.GetFromJsonAsync<JsonObject>("api/tags", annulation)
            ?? throw new HttpRequestException("Réponse vide d'Ollama.");
        return reponse["models"]?.AsArray()
            .Select(m => m?["name"]?.GetValue<string>())
            .OfType<string>()
            .ToList() ?? [];
    }

    /// <summary>Le modèle réglé, ou le premier Qwen, sinon Llama, sinon le premier installé.</summary>
    public async Task<string> ResoudreModeleAsync(CancellationToken annulation = default)
    {
        if (_modele is not null) return _modele;
        if (!string.IsNullOrWhiteSpace(_reglages.Modele)) return _modele = _reglages.Modele;
        var modeles = await ListerModelesAsync(annulation);
        _modele = ChoisirModele(modeles)
            ?? throw new InvalidOperationException("Aucun modèle installé dans Ollama. Exemple : ollama pull qwen2.5:7b");
        return _modele;
    }

    public static string? ChoisirModele(IReadOnlyList<string> modeles) =>
        modeles.FirstOrDefault(m => m.Contains("qwen", StringComparison.OrdinalIgnoreCase) && !m.Contains("embed", StringComparison.OrdinalIgnoreCase))
        ?? modeles.FirstOrDefault(m => m.Contains("llama", StringComparison.OrdinalIgnoreCase) && !m.Contains("embed", StringComparison.OrdinalIgnoreCase))
        ?? modeles.FirstOrDefault(m => !m.Contains("embed", StringComparison.OrdinalIgnoreCase));

    public async Task<IReadOnlyList<string?>> ClasserAsync(
        IReadOnlyList<DemandeClassement> demandes,
        IReadOnlyList<Categorie> categories,
        IReadOnlyList<ExempleClassement> exemples,
        CancellationToken annulation = default)
    {
        var resultats = new string?[demandes.Count];
        if (demandes.Count == 0) return resultats;
        var modele = await ResoudreModeleAsync(annulation);
        var noms = categories.Select(c => c.Nom).ToList();
        var taille = Math.Max(1, _reglages.TailleLot);

        for (var debut = 0; debut < demandes.Count; debut += taille)
        {
            var lot = demandes.Skip(debut).Take(taille).ToList();
            var requete = new JsonObject
            {
                ["model"] = modele,
                ["stream"] = false,
                ["format"] = Schema(noms),
                ["options"] = new JsonObject { ["temperature"] = 0 },
                ["messages"] = new JsonArray
                {
                    new JsonObject { ["role"] = "system", ["content"] = ConsigneSysteme(categories, exemples) },
                    new JsonObject { ["role"] = "user", ["content"] = Question(lot) },
                },
            };
            using var reponse = await _http.PostAsync("api/chat",
                new StringContent(requete.ToJsonString(), Encoding.UTF8, "application/json"), annulation);
            reponse.EnsureSuccessStatusCode();
            var corps = await reponse.Content.ReadFromJsonAsync<JsonObject>(annulation);
            var contenu = corps?["message"]?["content"]?.GetValue<string>() ?? "";
            foreach (var (n, categorie) in Lire(contenu))
            {
                if (n < 1 || n > lot.Count) continue;
                var connue = noms.FirstOrDefault(c => string.Equals(c, categorie?.Trim(), StringComparison.OrdinalIgnoreCase));
                if (connue is not null) resultats[debut + n - 1] = connue;
            }
        }
        return resultats;
    }

    /// <summary>Une réponse libre à partir d'un contexte et de la conversation.</summary>
    public async Task<string> DiscuterAsync(string contexte, IReadOnlyList<Message> messages, CancellationToken annulation = default)
    {
        var liste = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = contexte } };
        foreach (var m in messages) liste.Add(new JsonObject { ["role"] = m.Role, ["content"] = m.Contenu });
        var requete = new JsonObject
        {
            ["model"] = await ResoudreModeleAsync(annulation),
            ["stream"] = false,
            // Sans cela, Ollama ne lit que le début d'un long contexte.
            ["options"] = new JsonObject { ["temperature"] = 0.2, ["num_ctx"] = 16384 },
            ["messages"] = liste,
        };
        using var reponse = await _http.PostAsync("api/chat", new StringContent(requete.ToJsonString(), Encoding.UTF8, "application/json"), annulation);
        reponse.EnsureSuccessStatusCode();
        var corps = await reponse.Content.ReadFromJsonAsync<JsonObject>(annulation);
        var texte = corps?["message"]?["content"]?.GetValue<string>() ?? "";
        var fin = texte.LastIndexOf("</think>", StringComparison.Ordinal);
        return (fin >= 0 ? texte[(fin + 8)..] : texte).Trim();
    }

    internal static string ConsigneSysteme(IReadOnlyList<Categorie> categories, IReadOnlyList<ExempleClassement> exemples)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Tu classes des opérations bancaires françaises (relevés du Crédit Agricole) dans des catégories de budget.");
        sb.AppendLine("Montant négatif = dépense, positif = argent reçu. Un paiement par carte porte un numéro de carte, le nom du commerçant (souvent coupé), parfois la ville et une date : seul le commerçant compte.");
        sb.AppendLine("Choisis exactement une catégorie de la liste. En cas de vrai doute, choisis « Divers » pour une dépense et « Autres revenus » pour une rentrée d'argent.");
        sb.AppendLine();
        sb.AppendLine("Catégories :");
        foreach (var c in categories)
            sb.AppendLine($"- {c.Nom} ({c.Type switch { TypeCategorie.Revenu => "rentrée d'argent", TypeCategorie.Interne => "mouvement entre comptes de la même personne", _ => "dépense" }})");
        if (exemples.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Exemples déjà classés par l'utilisateur :");
            foreach (var e in exemples)
                sb.AppendLine($"- « {e.Libelle} » ({e.Montant:0.00}) → {e.Categorie}");
        }
        sb.AppendLine();
        sb.AppendLine("Réponds en JSON : {\"resultats\": [{\"n\": numéro, \"categorie\": \"...\"}]}, une entrée par opération.");
        return sb.ToString();
    }

    internal static string Question(IReadOnlyList<DemandeClassement> lot)
    {
        var sb = new StringBuilder("Opérations à classer :\n");
        for (var i = 0; i < lot.Count; i++)
            sb.AppendLine($"{i + 1}. « {lot[i].Libelle} » ({lot[i].Montant.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)})");
        return sb.ToString();
    }

    private static JsonObject Schema(IReadOnlyList<string> noms) => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["resultats"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["n"] = new JsonObject { ["type"] = "integer" },
                        ["categorie"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(noms.Select(n => (JsonNode)JsonValue.Create(n)!).ToArray()) },
                    },
                    ["required"] = new JsonArray("n", "categorie"),
                },
            },
        },
        ["required"] = new JsonArray("resultats"),
    };

    /// <summary>Lit la réponse du modèle ; tolère du texte autour du JSON.</summary>
    internal static IEnumerable<(int N, string? Categorie)> Lire(string contenu)
    {
        var debut = contenu.IndexOf('{');
        var fin = contenu.LastIndexOf('}');
        if (debut < 0 || fin <= debut) yield break;
        JsonNode? racine;
        try { racine = JsonNode.Parse(contenu[debut..(fin + 1)]); }
        catch (JsonException) { yield break; }
        if (racine?["resultats"] is not JsonArray liste) yield break;
        foreach (var item in liste)
        {
            if (item?["n"] is not JsonValue v || !v.TryGetValue<int>(out var n)) continue;
            yield return (n, item["categorie"]?.GetValue<string>());
        }
    }
}
