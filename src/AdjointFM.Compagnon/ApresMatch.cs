using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using AdjointFM.Core.Adjoint;
using AdjointFM.Core.ApresMatch;
using AdjointFM.Core.Consignes;
using AdjointFM.Core.Match;
using AdjointFM.Core.Pilotage;
using AdjointFM.Core.Suivi;
using AdjointFM.Protocole;

namespace AdjointFM.Compagnon;

/// <summary>Une proposition retenue pour le prochain match (depuis l'application ou la page de débrief).</summary>
public sealed record ElementDuPlan(string Id, string Genre, string Quoi, ConsigneFM? Consigne = null);

/// <summary>Le plan du prochain match, dans « plan.json » à côté de AdjointFM.exe.</summary>
public sealed class PlanDuMatch
{
    private static readonly JsonSerializerOptions Options = new(ProtocoleJson.Options) { WriteIndented = true };
    private readonly object _verrou = new();
    private List<ElementDuPlan> _elements = new();

    public static string Chemin => Path.Combine(AppContext.BaseDirectory, "plan.json");

    /// <summary>Le plan a changé (le serveur de la page tourne sur un autre fil).</summary>
    public event Action? Change;

    public static PlanDuMatch Charger()
    {
        var plan = new PlanDuMatch();
        try
        {
            if (File.Exists(Chemin))
                plan._elements = JsonSerializer.Deserialize<List<ElementDuPlan>>(File.ReadAllText(Chemin), Options) ?? new();
        }
        catch (Exception) { }
        return plan;
    }

    public IReadOnlyList<ElementDuPlan> Elements { get { lock (_verrou) return _elements.ToList(); } }

    public bool Contient(string id) { lock (_verrou) return _elements.Any(e => e.Id == id); }

    /// <summary>Retient la proposition, ou l'enlève si elle y était déjà.</summary>
    public void Basculer(ElementDuPlan element)
    {
        lock (_verrou)
        {
            if (_elements.Any(e => e.Id == element.Id))
                _elements.RemoveAll(e => e.Id == element.Id);
            else
                _elements.Add(element);
            Sauvegarder();
        }
        Change?.Invoke();
    }

    public void Retirer(string id)
    {
        lock (_verrou)
        {
            _elements.RemoveAll(e => e.Id == id);
            Sauvegarder();
        }
        Change?.Invoke();
    }

    private void Sauvegarder()
    {
        try { File.WriteAllText(Chemin, JsonSerializer.Serialize(_elements, Options)); } catch (Exception) { }
    }
}

/// <summary>
/// Le débrief complet s'ouvre dans le navigateur : l'application le sert elle-même sur
/// http://localhost (ton PC uniquement), ce qui permet au bouton « Retenir » de la page de
/// remplir le même plan que l'application.
/// </summary>
public sealed class ServeurDebrief : IDisposable
{
    public const int Port = 47828;
    private static readonly JsonSerializerOptions Json = new(ProtocoleJson.Options)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly PlanDuMatch _plan;
    private readonly Visages? _visages;
    private readonly Dictionary<string, DebriefApresMatch> _debriefs = new();
    private HttpListener? _ecoute;

    public ServeurDebrief(PlanDuMatch plan, Visages? visages = null)
    {
        _plan = plan;
        _visages = visages;
    }

    public bool Demarrer()
    {
        try
        {
            _ecoute = new HttpListener();
            _ecoute.Prefixes.Add($"http://localhost:{Port}/");
            _ecoute.Start();
            _ = Task.Run(Boucle);
            return true;
        }
        catch (Exception)
        {
            _ecoute = null;
            return false;
        }
    }

    /// <summary>Ouvre le débrief dans le navigateur (par le serveur si possible, sinon en fichier).</summary>
    public void Ouvrir(DebriefApresMatch debrief)
    {
        string adresse;
        lock (_debriefs) _debriefs[debrief.MatchId] = debrief;
        if (_ecoute != null)
            adresse = $"http://localhost:{Port}/debrief/{Uri.EscapeDataString(debrief.MatchId)}";
        else
        {
            adresse = Path.Combine(AppContext.BaseDirectory, "debrief.html");
            File.WriteAllText(adresse, Page(debrief), new UTF8Encoding(false));
        }
        try { Process.Start(new ProcessStartInfo(adresse) { UseShellExecute = true }); } catch (Exception) { }
    }

    public static string Page(DebriefApresMatch debrief)
    {
        using var flux = typeof(ServeurDebrief).Assembly.GetManifestResourceStream("AdjointFM.Compagnon.debrief.html");
        string modele = flux == null ? "<p>Modèle du débrief introuvable.</p>" : new StreamReader(flux, Encoding.UTF8).ReadToEnd();
        return modele.Replace("/*__DONNEES__*/null", JsonSerializer.Serialize(debrief, Json));
    }

    private async Task Boucle()
    {
        while (_ecoute is { IsListening: true })
        {
            HttpListenerContext ctx;
            try { ctx = await _ecoute.GetContextAsync(); }
            catch (Exception) { return; }
            try { Repondre(ctx); }
            catch (Exception) { try { ctx.Response.StatusCode = 500; ctx.Response.Close(); } catch (Exception) { } }
        }
    }

    private void Repondre(HttpListenerContext ctx)
    {
        string chemin = ctx.Request.Url?.AbsolutePath ?? "/";
        if (chemin == "/api/plan")
        {
            if (ctx.Request.HttpMethod == "POST")
            {
                using var lecteur = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                var element = JsonSerializer.Deserialize<ElementDuPlan>(lecteur.ReadToEnd(), Json);
                if (element != null && !string.IsNullOrEmpty(element.Id))
                    _plan.Basculer(element);
            }
            Envoyer(ctx, JsonSerializer.Serialize(_plan.Elements, Json), "application/json");
            return;
        }
        if (chemin.StartsWith("/visage/"))
        {
            // Les visages des joueurs, pris dans le facepack installé pour FM.
            string id = Uri.UnescapeDataString(chemin["/visage/".Length..]);
            string? fichier = _visages?.Chemin(id);
            if (fichier != null && File.Exists(fichier))
            {
                var octets = File.ReadAllBytes(fichier);
                ctx.Response.ContentType = "image/png";
                ctx.Response.Headers["Cache-Control"] = "max-age=86400";
                ctx.Response.ContentLength64 = octets.Length;
                ctx.Response.OutputStream.Write(octets);
                ctx.Response.Close();
                return;
            }
            ctx.Response.StatusCode = 404;
            ctx.Response.Close();
            return;
        }
        if (chemin.StartsWith("/debrief/"))
        {
            string id = Uri.UnescapeDataString(chemin["/debrief/".Length..]);
            DebriefApresMatch? d;
            lock (_debriefs) _debriefs.TryGetValue(id, out d);
            if (d != null)
            {
                Envoyer(ctx, Page(d), "text/html");
                return;
            }
        }
        ctx.Response.StatusCode = 404;
        Envoyer(ctx, "Débrief introuvable : rouvre-le depuis l'application.", "text/plain");
    }

    private static void Envoyer(HttpListenerContext ctx, string texte, string type)
    {
        var octets = Encoding.UTF8.GetBytes(texte);
        ctx.Response.ContentType = type + "; charset=utf-8";
        ctx.Response.ContentLength64 = octets.Length;
        ctx.Response.OutputStream.Write(octets);
        ctx.Response.Close();
    }

    public void Dispose()
    {
        try { _ecoute?.Stop(); } catch (Exception) { }
    }
}

/// <summary>
/// Les matchs déjà joués : l'application enregistre chaque match (dossier « matchs », une ligne
/// par minute). Au démarrage, ceux qui ne sont pas encore dans l'historique y sont ajoutés, en
/// rejouant l'adjoint en match pour retrouver ses conseils.
/// </summary>
public static class ImportMatchs
{
    public static int Importer(HistoriqueMatchs historique, MemoireJoueurs memoire, Func<DateTime, ProfilAdjoint> adjointDu)
    {
        string dossier = Path.Combine(AppContext.BaseDirectory, "matchs");
        if (!Directory.Exists(dossier))
            return 0;
        int ajoutes = 0;
        foreach (var fichier in Directory.GetFiles(dossier, "*.jsonl").OrderBy(f => f))
        {
            try
            {
                var messages = File.ReadLines(fichier).Select(ProtocoleJson.Lire).Where(m => m != null).Select(m => m!).ToList();
                var etats = messages.Where(m => m.Type == "etat" && m.Etat != null).Select(m => m.Etat!).ToList();
                if (etats.Count == 0)
                    continue;
                var fin = etats[^1];
                // Seulement les matchs allés au bout, et pas déjà dans l'historique.
                if (fin.Minute < 85 || historique.Matchs.Any(x => x.MatchId == fin.MatchId))
                    continue;
                // Ce que le centre de données de FM a montré pendant le match.
                var centre = messages.Where(m => m.Type == "centre" && m.Centre != null && m.MatchId == fin.MatchId)
                    .Aggregate(new AdjointFM.Core.Centre.DonneesCentre(), (total, m) => total.Avec(m.Centre));
                if (!centre.Vide)
                    fin = fin with { Centre = centre.Redresser(fin.Nous.Joueurs.Select(j => j.Numero), fin.Adversaire.Joueurs.Select(j => j.Numero)) };
                var debut = messages.FirstOrDefault(m => m.Type == "debut");
                var date = debut?.Date ?? messages.FirstOrDefault(m => m.Date != null)?.Date ?? File.GetLastWriteTime(fichier);
                var profil = adjointDu(date);

                // On rejoue l'adjoint en match pour retrouver ce qu'il a signalé.
                var adjoint = new AdjointEnMatch(profil, date, fin.MatchId);
                var conseils = new List<ConseilDonne>();
                int derniere = -1;
                foreach (var etat in etats.Where(e => e.MatchId == fin.MatchId))
                {
                    if (etat.Minute <= derniere) continue;
                    derniere = etat.Minute;
                    foreach (var m in adjoint.Minute(etat).Messages)
                        conseils.Add(new ConseilDonne(m.Minute, m.Titre, m.Accroche ?? m.Texte, m.Joueurs.FirstOrDefault()?.Nom, m.Conseil));
                }
                historique.Enregistrer(fin, date, conseils, Array.Empty<string>(), profil);
                if (!memoire.Joueurs.Any())
                    memoire.EnregistrerMatch(fin, date);
                ajoutes++;
            }
            catch (Exception)
            {
                // Fichier incomplet (jeu fermé en plein match) : on passe au suivant.
            }
        }
        return ajoutes;
    }
}
