using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using MesComptes.Core;
using Microsoft.AspNetCore.Builder;

namespace MesComptes.App;

/// <summary>
/// Le partage avec les téléphones du wifi : un second serveur, chiffré (certificat propre à ce PC),
/// éteint tant qu'on ne l'active pas, et protégé par un code à saisir sur chaque téléphone.
/// </summary>
public sealed class AccesTelephone : IAsyncDisposable
{
    public const int PortParDefaut = 5443;
    internal const string Sujet = "CN=Mes Comptes";

    /// <summary>Ce que l'on compare à l'œil d'un appareil à l'autre.</summary>
    internal static string EmpreinteCourte(byte[] certificat) =>
        string.Join(" ", Convert.ToHexString(SHA256.HashData(certificat))[..16].Chunk(4).Select(c => new string(c)));

    private sealed record Reglage(bool Actif, string Code, string Jeton, string Certificat, string? Nom = null);

    private readonly string _fichier;
    private readonly Depot _depot;
    private readonly object _verrou;
    private readonly int _port;
    private readonly HttpMessageHandler? _ollama;
    private readonly object _essais = new();
    private Reglage _reglage;
    private WebApplication? _serveur;
    private int _rates;
    private DateTime _bloqueJusque;

    public AccesTelephone(string dossier, Depot depot, object verrou, int port = PortParDefaut, HttpMessageHandler? ollama = null)
    {
        (_depot, _verrou, _port, _ollama) = (depot, verrou, port, ollama);
        _fichier = Path.Combine(dossier, "telephones.json");
        Reglage? lu = null;
        try { if (File.Exists(_fichier)) lu = JsonSerializer.Deserialize<Reglage>(File.ReadAllText(_fichier)); }
        catch (JsonException) { /* fichier abîmé : on repart éteint, avec un nouveau code */ }
        _reglage = lu ?? new(false, NouveauCode(), NouveauJeton(), "");
    }

    public bool Actif => _serveur is not null;
    public string Code => _reglage.Code;

    /// <summary>Le nom de ce PC, à défaut celui que Windows lui donne. Il reste ici quand les comptes sont synchronisés.</summary>
    public string Nom => _reglage.Nom ?? Environment.MachineName;

    public void Nommer(string nom)
    {
        nom = Core.Modele.Texte.Aplatir(nom);
        if (nom.Length > 30) throw new ArgumentException("Donne un nom de 30 caractères au plus.");
        Enregistrer(_reglage with { Nom = nom.Length > 0 ? nom : null });
    }

    public string Jeton => _reglage.Jeton;
    public int Port => _serveur is null ? _port : new Uri(_serveur.Urls.First().Replace("0.0.0.0", "127.0.0.1")).Port;
    public string Empreinte { get; private set; } = "";

    /// <summary>Au lancement de l'application : reprend le partage s'il était actif.</summary>
    public async Task ReprendreAsync()
    {
        if (!_reglage.Actif) return;
        try { await DemarrerAsync(); }
        catch (IOException) { /* port occupé : l'écran « Téléphones » permettra de réessayer */ }
    }

    public async Task ActiverAsync()
    {
        if (_serveur is null) await DemarrerAsync();
        Enregistrer(_reglage with { Actif = true });
    }

    public async Task DesactiverAsync()
    {
        await ArreterAsync();
        Enregistrer(_reglage with { Actif = false, Code = NouveauCode(), Jeton = NouveauJeton() });
    }

    /// <summary>Déconnecte tous les téléphones.</summary>
    public void Renouveler() => Enregistrer(_reglage with { Code = NouveauCode(), Jeton = NouveauJeton() });

    /// <returns>Vrai si le code est bon. Cinq erreurs bloquent les essais pendant cinq minutes.</returns>
    public bool Essayer(string code)
    {
        lock (_essais)
        {
            if (DateTime.UtcNow < _bloqueJusque) return false;
            var bon = CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.UTF8.GetBytes(code.Replace(" ", "")), System.Text.Encoding.UTF8.GetBytes(_reglage.Code));
            if (bon) _rates = 0;
            else if (++_rates >= 5) (_rates, _bloqueJusque) = (0, DateTime.UtcNow.AddMinutes(5));
            return bon;
        }
    }

    /// <summary>Les adresses de ce PC sur le réseau de la maison, la plus probable d'abord.</summary>
    public IReadOnlyList<string> Adresses() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(i => i.OperationalStatus == OperationalStatus.Up && i.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .Select(i => i.GetIPProperties())
        .OrderByDescending(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
        .SelectMany(p => p.UnicastAddresses)
        .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && EstLocale(a.Address) && !IPAddress.IsLoopback(a.Address))
        .Select(a => $"{a.Address}:{Port}")
        .ToList();

    public static bool EstLocale(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily != AddressFamily.InterNetwork) return ip.IsIPv6LinkLocal;
        var o = ip.GetAddressBytes();
        return o[0] == 10 || (o[0] == 172 && o[1] is >= 16 and <= 31) || (o[0] == 192 && o[1] == 168) || (o[0] == 169 && o[1] == 254);
    }

    private async Task DemarrerAsync()
    {
        var certificat = Certificat();
        Empreinte = EmpreinteCourte(certificat.RawData);
        var serveur = Serveur.Creer(_depot, "", arretAutomatique: false, _ollama, _verrou, this, certificat, _port);
        try { await serveur.StartAsync(); }
        catch
        {
            await serveur.DisposeAsync();
            throw;
        }
        _serveur = serveur;
    }

    private async Task ArreterAsync()
    {
        if (_serveur is null) return;
        using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await _serveur.StopAsync(delai.Token);
        await _serveur.DisposeAsync();
        _serveur = null;
    }

    private X509Certificate2 Certificat()
    {
        if (_reglage.Certificat.Length > 0) return new X509Certificate2(Convert.FromBase64String(_reglage.Certificat));
        using var cle = RSA.Create(2048);
        var demande = new CertificateRequest(Sujet, cle, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificat = demande.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
        var pfx = certificat.Export(X509ContentType.Pfx);
        Enregistrer(_reglage with { Certificat = Convert.ToBase64String(pfx) });
        return new X509Certificate2(pfx);
    }

    private void Enregistrer(Reglage reglage)
    {
        _reglage = reglage;
        File.WriteAllText(_fichier, JsonSerializer.Serialize(reglage));
    }

    private static string NouveauCode() => RandomNumberGenerator.GetInt32(0, 100_000_000).ToString("D8");
    private static string NouveauJeton() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    public async ValueTask DisposeAsync() => await ArreterAsync();
}
