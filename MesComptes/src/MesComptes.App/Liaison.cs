using System.Net;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace MesComptes.App;

/// <summary>
/// Ce PC relié à un autre par le partage wifi de celui-ci. Chacun garde ses comptes ; une synchronisation copie
/// ceux que l'utilisateur choisit. Le certificat de l'autre PC est vérifié à chaque connexion.
/// </summary>
public sealed class Liaison
{
    public sealed record Trouve(string Adresse, string Empreinte);
    /// <param name="Modifie">Dernière modification des comptes (heure universelle).</param>
    public sealed record Version(string Nom, DateTime Modifie, int Operations, DateOnly? Derniere);
    public sealed record Copie(string Donnees, DateTime Attendue);
    private sealed record Lien(string Adresse, string Certificat, string Jeton, string? Nom = null);

    private readonly string _fichier;
    private readonly Func<IEnumerable<IPAddress>> _voisins;
    private readonly SemaphoreSlim _recherche = new(1, 1);
    private Lien? _lien;
    private HttpClient? _http;
    private DateTime _derniereRecherche;

    /// <param name="voisins">Où chercher l'autre PC ; par défaut, les adresses voisines sur le réseau.</param>
    public Liaison(string dossier, Func<IEnumerable<IPAddress>>? voisins = null)
    {
        _fichier = Path.Combine(dossier, "liaison.json");
        _voisins = voisins ?? Voisins;
        try { if (File.Exists(_fichier)) _lien = JsonSerializer.Deserialize<Lien>(File.ReadAllText(_fichier)); }
        catch (JsonException) { /* fichier abîmé : il faudra relier à nouveau */ }
        if (_lien is not null) _http = Client(c => Hache(c) == _lien.Certificat);
    }

    public string? Adresse => _lien?.Adresse;
    /// <summary>Le nom de l'autre PC, connu après une première synchronisation.</summary>
    public string? Nom => _lien?.Nom;

    /// <summary>L'autre PC à l'adresse donnée, ou ceux trouvés sur le wifi si elle est vide.</summary>
    public async Task<IReadOnlyList<Trouve>> ChercherAsync(string? adresse)
    {
        var cibles = string.IsNullOrWhiteSpace(adresse)
            ? _voisins().Select(ip => new IPEndPoint(ip, AccesTelephone.PortParDefaut))
            : [Lire(adresse)];
        var trouves = await SonderAsync(cibles);
        return trouves.Select(t => new Trouve(t.Ou.ToString(), AccesTelephone.EmpreinteCourte(t.Certificat))).ToList();
    }

    /// <param name="empreinte">Celle que l'utilisateur a comparée avec l'écran de l'autre PC.</param>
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
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw new ArgumentException("L'autre PC ne répond pas."); }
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
    }

    public void Quitter()
    {
        _lien = null;
        _http?.Dispose();
        _http = null;
        File.Delete(_fichier);
    }

    public async Task<Version> VersionAsync()
    {
        var version = await DemanderAsync<Version>(HttpMethod.Get, "/api/version", null);
        if (_lien is { } lien && lien.Nom != version.Nom) Garder(lien with { Nom = version.Nom });
        return version;
    }

    /// <summary>Les comptes de l'autre PC, à condition qu'ils n'aient pas changé depuis la question posée.</summary>
    public async Task<string> RecevoirAsync(DateTime attendue) =>
        (await DemanderAsync<Copie>(HttpMethod.Get, $"/api/copie?attendue={Uri.EscapeDataString(attendue.ToString("O"))}", null)).Donnees;

    public Task EnvoyerAsync(string donnees, DateTime attendue) =>
        DemanderAsync<Version>(HttpMethod.Post, "/api/copie", new Copie(donnees, attendue));

    private async Task<T> DemanderAsync<T>(HttpMethod methode, string chemin, object? corps)
    {
        if (_lien is not { } lien || _http is not { } http) throw new ArgumentException("Ce PC n'est relié à aucun autre.");
        for (var essai = 0; ; essai++)
        {
            try
            {
                using var demande = new HttpRequestMessage(methode, $"https://{lien.Adresse}{chemin}");
                demande.Headers.Add("Cookie", $"{Serveur.Cookie}={lien.Jeton}");
                demande.Headers.Add("X-MesComptes", "1");
                if (corps is not null) demande.Content = JsonContent.Create(corps, corps.GetType());
                using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                using var reponse = await http.SendAsync(demande, delai.Token);
                if (reponse.StatusCode == HttpStatusCode.Forbidden) throw new ArgumentException("L'autre PC a changé de code. Relie-le à nouveau.");
                if (reponse.StatusCode == HttpStatusCode.NotFound) throw new ArgumentException("L'autre PC a une ancienne version de Mes Comptes. Mets la même sur les deux.");
                if (reponse.StatusCode == HttpStatusCode.Conflict) throw new ArgumentException("Les comptes ont changé entre-temps sur l'autre PC. Recommence.");
                if (!reponse.IsSuccessStatusCode) throw new ArgumentException("L'autre PC n'a pas pu répondre. Rien n'a été changé ici.");
                return await reponse.Content.ReadFromJsonAsync<T>(delai.Token) ?? throw new ArgumentException("Réponse vide de l'autre PC.");
            }
            catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or ObjectDisposedException)
            {
                // La box a pu donner une autre adresse à l'autre PC : on le reconnaît à son certificat.
                // Un envoi n'est pas répété de lui-même : il a pu arriver.
                if (essai == 0 && methode == HttpMethod.Get && await RetrouverAsync(lien) is { } nouveau) { lien = nouveau; continue; }
                throw new ArgumentException("L'autre PC ne répond pas. Vérifie qu'il est allumé, sur le même wifi, avec Mes Comptes ouvert et le partage activé.");
            }
        }
    }

    private async Task<Lien?> RetrouverAsync(Lien perdu)
    {
        await _recherche.WaitAsync();
        try
        {
            if (_lien is null) return null;
            if (_lien.Adresse != perdu.Adresse) return _lien; // déjà retrouvé par une autre demande
            if (DateTime.UtcNow - _derniereRecherche < TimeSpan.FromSeconds(5)) return null;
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
            throw new ArgumentException("Adresse invalide. Recopie celle de l'autre PC, par exemple 192.168.1.20:5443.");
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
