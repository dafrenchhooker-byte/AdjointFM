using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using MesComptes.Core;
using MesComptes.Core.Classement;
using MesComptes.Core.Export;
using MesComptes.Core.Modele;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MesComptes.App;

public sealed record DemandeClasser(string Id, string Categorie, bool MemeCommercant);
public sealed record DemandeDetail(string Id, bool? Valide, bool? Pro, string? Note, bool? Regret, string? Projet, string? ComptePour);
public sealed record DemandeReport(string Mois, decimal Montant);
public sealed record DemandeBudget(string Categorie, decimal Montant);
/// <param name="Action">« ajouter », « modifier » ou « supprimer ».</param>
/// <param name="Ancien">Le nom complet de la catégorie à modifier ou supprimer.</param>
/// <param name="Budget">Montant prévu par mois, facultatif, à la création.</param>
public sealed record DemandeCategorie(string Action, string? Nom, string? Ancien, string? Parent, TypeCategorie Type, Nature Nature, decimal Budget);
public sealed record DemandeModele(string Modele);
public sealed record DemandeObjectif(decimal Montant);
public sealed record DemandeCouleur(string? Cle, string? Couleur);
public sealed record DemandeQuestion(List<Message> Messages);

public sealed record DemandeTelephones(string Action);
public sealed record DemandeLiaison(string Action, string? Adresse, string? Empreinte, string? Code);
public sealed record DemandeNom(string Nom);
/// <param name="Garder">« ici » ou « autre ».</param>
public sealed record DemandeSynchro(string Garder, DateTime Ici, DateTime Autre);

public static class Serveur
{
    internal const string Cookie = "mescomptes";

    /// <param name="cle">Secret tiré au hasard à chaque lancement : sans lui, aucune page web ne peut lire les comptes.</param>
    /// <param name="arretAutomatique">S'arrêter quand la fenêtre est fermée.</param>
    /// <param name="telephone">Non nul : ce serveur est celui du wifi, pour les téléphones.</param>
    /// <param name="partage">Sur le serveur du PC : le partage à piloter depuis la fenêtre.</param>
    /// <param name="liaison">Sur le serveur du PC : le lien vers un autre PC, pour synchroniser.</param>
    public static WebApplication Creer(Depot depot, string cle, bool arretAutomatique, HttpMessageHandler? ollama = null,
        object? verrouCommun = null, AccesTelephone? telephone = null, X509Certificate2? certificat = null, int port = 0,
        AccesTelephone? partage = null, Liaison? liaison = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        if (telephone is null) builder.WebHost.UseUrls("http://127.0.0.1:0");
        else
        {
            builder.WebHost.UseKestrelHttpsConfiguration();
            builder.WebHost.UseUrls($"https://0.0.0.0:{port}");
            builder.WebHost.ConfigureKestrel(k => k.ConfigureHttpsDefaults(h => h.ServerCertificate = certificat));
        }
        builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 50_000_000);
        var app = builder.Build();
        var verrou = verrouCommun ?? new object();
        var presence = new Presence(app.Lifetime, arretAutomatique);

        app.Use(async (ctx, suite) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            ctx.Response.Headers.ContentSecurityPolicy = "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; frame-ancestors 'none'";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            if (telephone is not null) { await PorteTelephone(ctx, suite, telephone); return; }
            if (ctx.Request.Host.Host != "127.0.0.1") { ctx.Response.StatusCode = 403; return; }
            if (ctx.Request.Path == "/" && Egal(ctx.Request.Query["cle"], cle))
            {
                ctx.Response.Cookies.Append(Cookie, cle, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict });
                ctx.Response.Redirect("/");
                return;
            }
            if (!Egal(ctx.Request.Cookies[Cookie], cle))
            {
                ctx.Response.StatusCode = 403;
                ctx.Response.ContentType = "text/plain; charset=utf-8";
                await ctx.Response.WriteAsync("Ouvre Mes Comptes avec son icône.");
                return;
            }
            // Un formulaire d'un autre site ne peut pas ajouter cet en-tête.
            if (ctx.Request.Method == "POST" && ctx.Request.Path != "/api/fermeture" && !ctx.Request.Headers.ContainsKey("X-MesComptes"))
            {
                ctx.Response.StatusCode = 403;
                return;
            }
            try { await suite(ctx); }
            catch (ArgumentException e)
            {
                ctx.Response.StatusCode = 400;
                await ctx.Response.WriteAsJsonAsync(new { erreur = e.Message });
            }
        });

        app.MapGet("/", () => Fichier("index.html", "text/html; charset=utf-8"));
        app.MapGet("/style.css", () => Fichier("style.css", "text/css; charset=utf-8"));
        app.MapGet("/app.js", () => Fichier("app.js", "text/javascript; charset=utf-8"));
        app.MapGet("/icone.svg", () => Fichier("icone.svg", "image/svg+xml"));

        app.MapGet("/api/donnees", () => { lock (verrou) return Results.Json(Vue(depot)); });

        if (partage is not null)
        {
            object Etat() => new { actif = partage.Actif, code = partage.Actif ? partage.Code : null, empreinte = partage.Empreinte, adresses = partage.Actif ? partage.Adresses() : [] };
            app.MapPost("/api/nom", (DemandeNom d) => { partage.Nommer(d.Nom); return Results.Json(new { ici = partage.Nom }); });
            app.MapGet("/api/telephones", () => Results.Json(Etat()));
            app.MapPost("/api/telephones", async (DemandeTelephones d) =>
            {
                try
                {
                    if (d.Action == "activer") await partage.ActiverAsync();
                    else if (d.Action == "desactiver") await partage.DesactiverAsync();
                    else partage.Renouveler();
                }
                catch (IOException) { return Results.Json(new { erreur = "Le partage n'a pas démarré : le port est déjà utilisé. Redémarre le PC et réessaie." }, statusCode: 502); }
                return Results.Json(Etat());
            });
        }

        if (liaison is not null)
        {
            app.MapGet("/api/liaison", () => Results.Json(new { adresse = liaison.Adresse, nom = liaison.Nom, ici = partage?.Nom }));
            app.MapPost("/api/liaison", async (DemandeLiaison d) =>
            {
                if (d.Action == "chercher") return Results.Json(new { trouves = await liaison.ChercherAsync(d.Adresse) });
                if (d.Action == "relier")
                {
                    if (partage is { Actif: true } && partage.Empreinte == d.Empreinte) throw new ArgumentException("C'est ce PC. Indique l'adresse de l'autre.");
                    await liaison.RelierAsync(d.Adresse ?? "", d.Empreinte ?? "", d.Code ?? "");
                }
                else if (d.Action == "quitter") liaison.Quitter();
                return Results.Json(new { adresse = liaison.Adresse, nom = liaison.Nom, ici = partage?.Nom });
            });

            app.MapGet("/api/synchro", async () => { var autre = await liaison.VersionAsync(); return Results.Json(new { ici = VersionIci(), autre }); });
            app.MapPost("/api/synchro", async (DemandeSynchro d) =>
            {
                const string change = "Les comptes ont changé entre-temps sur ce PC. Recommence.";
                if (d.Garder == "autre")
                {
                    var recue = await liaison.RecevoirAsync(d.Autre);
                    lock (verrou)
                    {
                        if (depot.Donnees.Modifie != d.Ici.ToUniversalTime()) throw new ArgumentException(change);
                        depot.Remplacer(recue);
                    }
                }
                else if (d.Garder == "ici")
                {
                    string copie;
                    lock (verrou)
                    {
                        if (depot.Donnees.Modifie != d.Ici.ToUniversalTime()) throw new ArgumentException(change);
                        copie = depot.Copier();
                    }
                    await liaison.EnvoyerAsync(copie, d.Autre);
                }
                else throw new ArgumentException("Choisis la version à garder.");
                lock (verrou) return Results.Json(new { donnees = Vue(depot) });
            });
        }

        Liaison.Version VersionIci()
        {
            lock (verrou)
            {
                var ops = depot.Donnees.Operations;
                return new((partage ?? telephone)?.Nom ?? Environment.MachineName, depot.Donnees.Modifie!.Value, ops.Count, ops.Count > 0 ? ops.Max(o => o.Date) : null);
            }
        }

        if (telephone is not null)
        {
            // Pour l'autre PC. La date vérifie que la version copiée ou remplacée est bien celle montrée à l'utilisateur.
            app.MapGet("/api/version", () => Results.Json(VersionIci()));
            app.MapGet("/api/copie", (DateTime attendue) =>
            {
                lock (verrou) return depot.Donnees.Modifie == attendue.ToUniversalTime() ? Results.Json(new Liaison.Copie(depot.Copier(), attendue)) : Results.Conflict();
            });
            app.MapPost("/api/copie", (Liaison.Copie c) =>
            {
                lock (verrou)
                {
                    if (depot.Donnees.Modifie != c.Attendue.ToUniversalTime()) return Results.Conflict();
                    depot.Remplacer(c.Donnees);
                }
                return Results.Json(VersionIci());
            });
        }

        app.MapPost("/api/import", async (HttpRequest requete) =>
        {
            var formulaire = await requete.ReadFormAsync();
            var bilans = new List<BilanImport>();
            foreach (var fichier in formulaire.Files)
            {
                using var memoire = new MemoryStream();
                await fichier.CopyToAsync(memoire);
                lock (verrou) bilans.Add(depot.Importer(fichier.FileName, memoire.ToArray()));
            }
            lock (verrou) return Results.Json(new { bilans, donnees = Vue(depot) });
        });

        app.MapPost("/api/classer", (DemandeClasser d) =>
        {
            lock (verrou)
            {
                var n = depot.Classer(d.Id, d.Categorie, d.MemeCommercant);
                return Results.Json(new { n, donnees = Vue(depot) });
            }
        });

        app.MapPost("/api/detail", (DemandeDetail d) =>
        {
            lock (verrou)
            {
                var op = depot.Trouver(d.Id);
                if (d.Valide is { } valide) op.Valide = valide;
                if (d.Pro is { } pro) op.Pro = pro;
                if (d.Note is not null) op.Note = d.Note.Trim() is { Length: > 0 } note ? note : null;
                if (d.Regret is { } regret) op.Regret = regret;
                if (d.ComptePour is not null) op.MoisSuivant = d.ComptePour switch { "suivant" => true, "meme" => false, _ => null };
                if (d.Projet is not null) op.Projet = Texte.Aplatir(d.Projet) is { Length: > 0 } projet ? projet : null;
                depot.Enregistrer();
                return Results.Json(new { donnees = Vue(depot) });
            }
        });

        app.MapPost("/api/budget", (DemandeBudget d) => { lock (verrou) { depot.Budget(d.Categorie, d.Montant); return Results.Json(new { donnees = Vue(depot) }); } });

        app.MapPost("/api/categorie", (DemandeCategorie d) =>
        {
            lock (verrou)
            {
                string? nom = null;
                if (d.Action == "supprimer") depot.SupprimerCategorie(d.Ancien ?? "");
                else if (d.Action == "modifier") nom = depot.ModifierCategorie(d.Ancien ?? "", d.Nom ?? "", d.Type, d.Nature);
                else
                {
                    nom = depot.AjouterCategorie(d.Nom ?? "", d.Type, d.Nature, d.Parent);
                    if (d.Budget > 0) depot.Budget(nom, d.Budget);
                }
                return Results.Json(new { nom, donnees = Vue(depot) });
            }
        });

        app.MapPost("/api/objectif", (DemandeObjectif d) => { lock (verrou) { depot.Objectif(d.Montant); return Results.Json(new { donnees = Vue(depot) }); } });

        app.MapPost("/api/question", async (DemandeQuestion d, CancellationToken annulation) =>
        {
            string contexte;
            lock (verrou) contexte = Assistant.Contexte(depot.Donnees, depot.ToutesCategories);
            try { return Results.Json(new { reponse = await Assistant.RepondreAsync(Ollama(), contexte, d.Messages, annulation) }); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                return Results.Json(new { erreur = e is TaskCanceledException ? "L'IA a mis trop de temps. Essaie un modèle plus petit." : $"L'IA locale n'a pas répondu : {e.Message}" }, statusCode: 502);
            }
        });

        app.MapPost("/api/report", (DemandeReport d) => { lock (verrou) { depot.Report(d.Mois, d.Montant); return Results.Json(new { donnees = Vue(depot) }); } });

        app.MapPost("/api/couleur", (DemandeCouleur d) => { lock (verrou) { depot.Couleur(d.Cle, d.Couleur); return Results.Json(new { donnees = Vue(depot) }); } });

        app.MapPost("/api/effacer", () => { lock (verrou) { depot.ToutEffacer(); return Results.Json(new { donnees = Vue(depot) }); } });

        app.MapGet("/api/excel", () =>
        {
            byte[] contenu;
            lock (verrou) contenu = ClasseurExcel.Creer(depot.Donnees.Operations, depot.ToutesCategories);
            return Results.File(contenu, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"MesComptes {DateTime.Now:yyyy-MM-dd}.xlsx");
        });

        // ── IA locale ──
        ClassifieurOllama Ollama() => new(ollama is null ? new HttpClient() : new HttpClient(ollama, disposeHandler: false), depot.Donnees.Ollama);

        app.MapGet("/api/ia", async (CancellationToken annulation) =>
        {
            var ia = Ollama();
            using var delai = CancellationTokenSource.CreateLinkedTokenSource(annulation);
            delai.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                var modeles = (await ia.ListerModelesAsync(delai.Token)).Where(m => !m.Contains("embed", StringComparison.OrdinalIgnoreCase)).ToList();
                var choisi = modeles.Contains(depot.Donnees.Ollama.Modele) ? depot.Donnees.Ollama.Modele : ClassifieurOllama.ChoisirModele(modeles);
                return Results.Json(new { disponible = choisi is not null, modele = choisi, modeles });
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
            {
                return Results.Json(new { disponible = false, modele = (string?)null, modeles = Array.Empty<string>() });
            }
        });

        app.MapPost("/api/ia/modele", (DemandeModele d) =>
        {
            lock (verrou) { depot.Donnees.Ollama.Modele = d.Modele; depot.Enregistrer(dater: false); }
            return Results.Ok();
        });

        app.MapPost("/api/ia/classer", async (CancellationToken annulation) =>
        {
            List<Operation> copie;
            lock (verrou) copie = [.. depot.Donnees.Operations];
            try
            {
                // L'IA peut mettre une minute : on ne bloque pas l'application pendant ce temps.
                var propositions = await ServiceClassement.DemanderIAAsync(copie, Ollama(), annulation, depot.ToutesCategories);
                lock (verrou)
                {
                    var n = ServiceClassement.Appliquer(depot.Donnees.Operations, propositions);
                    depot.Enregistrer();
                    return Results.Json(new { n, donnees = Vue(depot) });
                }
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                return Results.Json(new { erreur = e is TaskCanceledException ? "L'IA locale a mis trop de temps à répondre. Essaie un modèle plus petit." : $"L'IA locale n'a pas répondu : {e.Message}" }, statusCode: 502);
            }
        });

        // ── Vie de la fenêtre ──
        app.MapGet("/api/presence", async (HttpContext ctx) =>
        {
            ctx.Response.ContentType = "text/event-stream";
            await ctx.Response.WriteAsync(": ouvert\n\n");
            await ctx.Response.Body.FlushAsync();
            using (presence.Entrer())
            {
                try { await Task.Delay(Timeout.Infinite, CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, app.Lifetime.ApplicationStopping).Token); }
                catch (OperationCanceledException) { }
            }
        });
        app.MapPost("/api/fermeture", () => { presence.FenetreFermee(); return Results.Ok(); });

        return app;
    }

    /// <summary>Contrôle d'accès du serveur wifi.</summary>
    private static async Task PorteTelephone(HttpContext ctx, RequestDelegate suite, AccesTelephone acces)
    {
        // Réseau local seulement, et appelé par son adresse : un nom de domaine trompeur est refusé.
        var ip = ctx.Connection.RemoteIpAddress;
        if (ip is null || !AccesTelephone.EstLocale(ip) || !IPAddress.TryParse(ctx.Request.Host.Host, out _)) { ctx.Response.StatusCode = 403; return; }

        if (ctx.Request.Method == "POST" && ctx.Request.Path == "/appairage" && ctx.Request.HasFormContentType)
        {
            var formulaire = await ctx.Request.ReadFormAsync();
            if (!acces.Essayer(formulaire["code"].ToString())) { await PageCode(ctx, "Code refusé. Après cinq erreurs, attends cinq minutes."); return; }
            ctx.Response.Cookies.Append(Cookie, acces.Jeton, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, MaxAge = TimeSpan.FromDays(365) });
            ctx.Response.Redirect("/");
            return;
        }
        if (!Egal(ctx.Request.Cookies[Cookie], acces.Jeton))
        {
            if (ctx.Request.Path == "/") await PageCode(ctx, "");
            else ctx.Response.StatusCode = 403;
            return;
        }
        if (ctx.Request.Method == "POST" && ctx.Request.Path != "/api/fermeture" && !ctx.Request.Headers.ContainsKey("X-MesComptes")) { ctx.Response.StatusCode = 403; return; }
        // Effacer toutes les données reste réservé au PC.
        if (ctx.Request.Path.StartsWithSegments("/api/effacer")) { ctx.Response.StatusCode = 403; return; }
        try { await suite(ctx); }
        catch (ArgumentException e)
        {
            ctx.Response.StatusCode = 400;
            await ctx.Response.WriteAsJsonAsync(new { erreur = e.Message });
        }
    }

    private static Task PageCode(HttpContext ctx, string erreur)
    {
        ctx.Response.ContentType = "text/html; charset=utf-8";
        return ctx.Response.WriteAsync("""
            <!DOCTYPE html><html lang="fr"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Mes Comptes</title>
            <style>body{font:17px system-ui,sans-serif;max-width:320px;margin:15vh auto;padding:0 20px;text-align:center;color-scheme:light dark}
            input,button{font:inherit;width:100%;box-sizing:border-box;padding:12px;border-radius:8px;border:1px solid #888;margin-top:12px;text-align:center}
            button{background:#2370cd;color:#fff;border:0;font-weight:600}</style>
            <h1>Mes Comptes</h1><p>Tape le code affiché sur le PC.</p><p>{erreur}</p>
            <form method="post" action="/appairage"><input name="code" inputmode="numeric" autocomplete="off" maxlength="12" required autofocus><button>Entrer</button></form></html>
            """.Replace("{erreur}", erreur));
    }

    private static bool Egal(string? recu, string attendu) =>
        recu is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(recu), Encoding.UTF8.GetBytes(attendu));

    private static IResult Fichier(string nom, string type) =>
        Results.Stream(Assembly.GetExecutingAssembly().GetManifestResourceStream($"web/{nom}")!, type);

    /// <summary>
    /// Ce que la page affiche. Les totaux et graphiques sont calculés dans la page. Tout est copié ici, sous le
    /// verrou : l'envoi a lieu après, quand un autre appareil peut déjà modifier les données.
    /// </summary>
    public static object Vue(Depot depot)
    {
        var (bilan, conseils) = Conseils.Calculer(depot.Donnees.Operations, depot.ToutesCategories, depot.Donnees.Objectif);
        return new
        {
        bilan, conseils, objectif = depot.Donnees.Objectif, couleurs = depot.Donnees.Couleurs.ToDictionary(), reports = depot.Donnees.Reports.ToDictionary(),
        operations = depot.Donnees.Operations.Select(o => new
        {
            o.Id, date = o.Date.ToString("yyyy-MM-dd"), achat = o.DateAchat.ToString("yyyy-MM-dd"), o.Compte, o.Montant,
            o.Lu.Enseigne, o.Lu.Motif, moyen = o.Lu.Moyen.ToString(), // Un chèque ne dit pas à qui il va : chacun se classe seul.
            commercant = o.Lu.Cle.Length > 0 ? $"{o.Lu.Cle}|{(o.Montant > 0 ? "+" : "-")}" : o.Id,
            libelle = Texte.Aplatir(o.Libelle), o.Categorie, source = o.Source.ToString(), o.Valide, o.Pro, o.Note, o.Regret, o.Projet, o.MoisSuivant,
        }).ToList(),
        categories = depot.ToutesCategories.Select(c => new { c.Nom, c.Parent, type = c.Type.ToString(), nature = c.Nature.ToString(), perso = depot.Donnees.MesCategories.Contains(c) }).ToList(),
        budgets = depot.Donnees.Budgets.Select(b => new { categorie = b.Key, montant = b.Value }).ToList(),
        alertes = Alertes.Calculer(depot.Donnees.Operations, depot.ToutesCategories, depot.Donnees.Budgets),
        comptes = depot.Donnees.Comptes.Select(c => new { c.Nom, c.Solde, dateSolde = c.DateSolde?.ToString("yyyy-MM-dd") }).ToList(),
        };
    }

    /// <summary>Arrête le programme quand plus aucune fenêtre n'est ouverte.</summary>
    private sealed class Presence(IHostApplicationLifetime vie, bool actif)
    {
        private readonly object _verrou = new();
        private int _fenetres;
        private CancellationTokenSource? _arret;

        public IDisposable Entrer()
        {
            lock (_verrou) { _fenetres++; _arret?.Cancel(); _arret = null; }
            return new Sortie(this);
        }

        /// <summary>La page annonce sa fermeture (ou un rechargement, qui la rouvre aussitôt).</summary>
        public void FenetreFermee() => Programmer(TimeSpan.FromSeconds(8));

        private void Programmer(TimeSpan delai)
        {
            if (!actif) return;
            CancellationTokenSource arret;
            lock (_verrou)
            {
                if (_arret is not null && delai > TimeSpan.FromSeconds(8)) return; // une fermeture annoncée est déjà en cours
                _arret?.Cancel();
                _arret = arret = new CancellationTokenSource();
            }
            _ = Task.Delay(delai, arret.Token).ContinueWith(t =>
            {
                if (t.IsCanceled) return;
                lock (_verrou) { if (_fenetres > 0) { _arret = null; return; } }
                vie.StopApplication();
            }, TaskScheduler.Default);
        }

        private sealed class Sortie(Presence p) : IDisposable
        {
            public void Dispose()
            {
                lock (p._verrou) if (--p._fenetres > 0) return;
                // Le navigateur n'annonce pas toujours sa fermeture. On laisse à une page encore ouverte
                // (sortie de veille) le temps de se reconnecter ; tout est déjà enregistré de toute façon.
                p.Programmer(TimeSpan.FromSeconds(20));
            }
        }
    }
}
