using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace MesComptes.App;

/// <summary>
/// Ce PC relié à un autre : la fenêtre reste ici, les comptes viennent du PC principal par son partage wifi.
/// Le certificat du PC principal est vérifié à chaque connexion. Les données déjà présentes ici ne sont pas touchées.
/// </summary>
public sealed class Liaison
{
    public sealed record Trouve(string Adresse, string Empreinte);
    private sealed record Lien(string Adresse, string Certificat, string Jeton);

    private static readonly HashSet<string> Statiques = ["/", "/app.js", "/style.css", "/icone.svg"];

    private readonly string _fichier;
    private readonly Func<IEnumerable<IPAddress>> _voisins;
    private readonly SemaphoreSlim _recherche = new(1, 1);
    private Lien? _lien;
    private HttpClient? _http;
    private DateTime _derniereRecherche, _enPanneJusque;

    /// <param name="voisins">Où chercher le PC principal ; par défaut, les adresses voisines sur le réseau.</param>
    public Liaison(string dossier, Func<IEnumerable<IPAddress>>? voisins = null)
    {
        _fichier = Path.Combine(dossier, "liaison.json");
        _voisins = voisins ?? Voisins;
        try { if (File.Exists(_fichier)) _lien = JsonSerializer.Deserialize<Lien>(File.ReadAllText(_fichier)); }
        catch (JsonException) { /* fichier abîmé : il faudra relier à nouveau */ }
        if (_lien is not null) _http = Client(c => Hache(c) == _lien.Certificat);
    }

    public string? Adresse => _lien?.Adresse;

    /// <summary>Le PC principal à l'adresse donnée, ou ceux trouvés sur le wifi si elle est vide.</summary>
    public async Task<IReadOnlyList<Trouve>> ChercherAsync(string? adresse)
    {
        var cibles = string.IsNullOrWhiteSpace(adresse)
            ? _voisins().Select(ip => new IPEndPoint(ip, AccesTelephone.PortParDefaut))
            : [Lire(adresse)];
        var trouves = await SonderAsync(cibles);
        return trouves.Select(t => new Trouve(t.Ou.ToString(), AccesTelephone.EmpreinteCourte(t.Certificat))).ToList();
    }

    /// <param name="empreinte">Celle que l'utilisateur a comparée avec l'écran du PC principal.</param>
    public async Task RelierAsync(string adresse, string empreinte, string code)
    {
        var ou = Lire(adresse);
        string? certificat = null;
        using var http = Client(c =>
        {
            if (AccesTelephone.EmpreinteCourte(c.RawData) != empreinte) return false;
            certificat = Hache(c);
            return true;
        });
        HttpResponseMessage reponse;
        try { reponse = await http.PostAsync($"https://{ou}/appairage", new FormUrlEncodedContent([new("code", code)])); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw new ArgumentException("Le PC principal ne répond pas."); }
        using (reponse)
        {
            const string debut = Serveur.Cookie + "=";
            var jeton = reponse.StatusCode == HttpStatusCode.Redirect && reponse.Headers.TryGetValues("Set-Cookie", out var cookies)
                ? cookies.FirstOrDefault(c => c.StartsWith(debut, StringComparison.Ordinal))?[debut.Length..].Split(';')[0] : null;
            if (jeton is null || certificat is null) throw new ArgumentException("Code refusé. Après cinq erreurs, attends cinq minutes.");
            Garder(new Lien(ou.ToString(), certificat, jeton));
        }
        _http?.Dispose();
        _http = Client(c => Hache(c) == _lien?.Certificat);
        _enPanneJusque = default;
    }

    public void Quitter()
    {
        _lien = null;
        _http?.Dispose();
        _http = null;
        File.Delete(_fichier);
    }

    /// <returns>Faux si la demande doit être servie par ce PC.</returns>
    public async Task<bool> RelayerAsync(HttpContext ctx)
    {
        if (_lien is not { } lien || _http is not { } http) return false;
        var chemin = ctx.Request.Path.Value ?? "";
        var statique = Statiques.Contains(chemin);
        if (!statique && !chemin.StartsWith("/api/", StringComparison.Ordinal)) return false;
        if (chemin is "/api/presence" or "/api/fermeture" or "/api/liaison") return false;
        if (chemin == "/api/effacer") { await Refuser(ctx, "Les comptes s'effacent seulement depuis le PC principal.", false); return true; }
        if (statique && DateTime.UtcNow < _enPanneJusque) return false;

        byte[]? corps = null;
        if (ctx.Request.Method == "POST")
        {
            using var memoire = new MemoryStream();
            await ctx.Request.Body.CopyToAsync(memoire, ctx.RequestAborted);
            corps = memoire.ToArray();
        }
        for (var essai = 0; ; essai++)
        {
            try
            {
                using var reponse = await EnvoyerAsync(http, lien, ctx, chemin, corps);
                if (statique && (!reponse.IsSuccessStatusCode || reponse.Headers.Contains(Serveur.EnTetePageCode))) return false;
                if (reponse.StatusCode == HttpStatusCode.Forbidden)
                {
                    await Refuser(ctx, "Le PC principal a changé de code. Relie ce PC à nouveau.", true);
                    return true;
                }
                ctx.Response.StatusCode = (int)reponse.StatusCode;
                ctx.Response.ContentType = reponse.Content.Headers.ContentType?.ToString();
                if (reponse.Content.Headers.TryGetValues("Content-Disposition", out var nom)) ctx.Response.Headers.ContentDisposition = nom.ToArray();
                await reponse.Content.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
                return true;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or ObjectDisposedException && !ctx.Response.HasStarted)
            {
                if (ctx.RequestAborted.IsCancellationRequested) return true;
                // La box a pu donner une autre adresse au PC principal : on le reconnaît à son certificat.
                // Une modification n'est pas renvoyée d'elle-même : elle a pu arriver.
                if (essai == 0 && await RetrouverAsync(lien) is { } nouveau && corps is null) { lien = nouveau; continue; }
                _enPanneJusque = DateTime.UtcNow.AddSeconds(5);
                if (statique) return false;
                await Refuser(ctx, "Le PC principal ne répond pas. Vérifie qu'il est allumé, sur le même wifi, avec Mes Comptes ouvert.", true);
                return true;
            }
        }
    }

    private static async Task<HttpResponseMessage> EnvoyerAsync(HttpClient http, Lien lien, HttpContext ctx, string chemin, byte[]? corps)
    {
        using var demande = new HttpRequestMessage(new HttpMethod(ctx.Request.Method), $"https://{lien.Adresse}{chemin}{ctx.Request.QueryString}");
        demande.Headers.Add("Cookie", $"{Serveur.Cookie}={lien.Jeton}");
        demande.Headers.Add("X-MesComptes", "1");
        if (corps is not null)
        {
            demande.Content = new ByteArrayContent(corps);
            if (ctx.Request.ContentType is { } type) demande.Content.Headers.TryAddWithoutValidation("Content-Type", type);
        }
        // L'IA peut réfléchir plusieurs minutes ; le reste est immédiat.
        var longue = corps is not null && (chemin.StartsWith("/api/ia", StringComparison.Ordinal) || chemin == "/api/question");
        using var delai = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        delai.CancelAfter(longue ? TimeSpan.FromMinutes(10) : TimeSpan.FromSeconds(20));
        return await http.SendAsync(demande, HttpCompletionOption.ResponseContentRead, delai.Token);
    }

    private static Task Refuser(HttpContext ctx, string erreur, bool panne)
    {
        ctx.Response.StatusCode = panne ? 502 : 403;
        return ctx.Response.WriteAsJsonAsync(new { erreur, panne });
    }

    private async Task<Lien?> RetrouverAsync(Lien perdu)
    {
        await _recherche.WaitAsync();
        try
        {
            if (_lien is null) return null;
            if (_lien.Adresse != perdu.Adresse) return _lien; // déjà retrouvé par une autre demande
            if (DateTime.UtcNow - _derniereRecherche < TimeSpan.FromSeconds(30)) return null;
            _derniereRecherche = DateTime.UtcNow;
            var port = IPEndPoint.Parse(perdu.Adresse).Port;
            foreach (var (ou, certificat) in await SonderAsync(_voisins().Select(ip => new IPEndPoint(ip, port))))
                if (Convert.ToHexString(SHA256.HashData(certificat)) == perdu.Certificat && _lien is not null)
                {
                    Garder(perdu with { Adresse = ou.ToString() });
                    return _lien;
                }
            return null;
        }
        finally { _recherche.Release(); }
    }

    private void Garder(Lien lien)
    {
        _lien = lien;
        File.WriteAllText(_fichier, JsonSerializer.Serialize(lien));
    }

    private static HttpClient Client(Func<X509Certificate2, bool> accepte) => new(new SocketsHttpHandler
    {
        UseProxy = false, UseCookies = false, AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(3),
        SslOptions = { RemoteCertificateValidationCallback = (_, c, _, _) => c is not null && accepte(new X509Certificate2(c)) },
    }) { Timeout = Timeout.InfiniteTimeSpan };

    private static string Hache(X509Certificate2 c) => Convert.ToHexString(SHA256.HashData(c.RawData));

    private static IPEndPoint Lire(string adresse)
    {
        var a = adresse.Trim().Replace("https://", "", StringComparison.OrdinalIgnoreCase).TrimEnd('/');
        if (!IPEndPoint.TryParse(a, out var ou) || ou.AddressFamily != AddressFamily.InterNetwork || !AccesTelephone.EstLocale(ou.Address))
            throw new ArgumentException("Adresse invalide. Recopie celle du PC principal, par exemple 192.168.1.20:5443.");
        return ou.Port == 0 ? new IPEndPoint(ou.Address, AccesTelephone.PortParDefaut) : ou;
    }

    private static async Task<List<(IPEndPoint Ou, byte[] Certificat)>> SonderAsync(IEnumerable<IPEndPoint> cibles)
    {
        var essais = await Task.WhenAll(cibles.Select(async ou => (Ou: ou, Certificat: await CertificatAsync(ou))));
        return essais.Where(e => e.Certificat is not null).Select(e => (e.Ou, e.Certificat!)).ToList();
    }

    /// <summary>Le certificat présenté à cette adresse, si c'est bien « Mes Comptes ». Rien n'est envoyé.</summary>
    private static async Task<byte[]?> CertificatAsync(IPEndPoint ou)
    {
        using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(2.5));
        try
        {
            using var prise = new TcpClient(AddressFamily.InterNetwork);
            await prise.ConnectAsync(ou, delai.Token);
            byte[]? certificat = null;
            await using var ssl = new SslStream(prise.GetStream());
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = ou.Address.ToString(),
                RemoteCertificateValidationCallback = (_, c, _, _) =>
                {
                    if (c?.Subject == AccesTelephone.Sujet) certificat = c.GetRawCertData();
                    return certificat is not null;
                },
            }, delai.Token);
            return certificat;
        }
        catch (Exception e) when (e is SocketException or IOException or OperationCanceledException or System.Security.Authentication.AuthenticationException) { return null; }
    }

    /// <summary>Les 254 adresses autour de chaque adresse locale de ce PC, sauf la sienne.</summary>
    private static IEnumerable<IPAddress> Voisins()
    {
        var miennes = NetworkInterface.GetAllNetworkInterfaces()
            .Where(i => i.OperationalStatus == OperationalStatus.Up && i.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(i => i.GetIPProperties())
            .Where(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
            .SelectMany(p => p.UnicastAddresses).Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && AccesTelephone.EstLocale(a)).ToHashSet();
        return miennes.Select(a => a.GetAddressBytes()[..3]).DistinctBy(Convert.ToHexString)
            .SelectMany(r => Enumerable.Range(1, 254).Select(n => new IPAddress([r[0], r[1], r[2], (byte)n])))
            .Where(ip => !miennes.Contains(ip));
    }
}
