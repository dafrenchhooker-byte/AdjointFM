using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using AdjointFM.Protocole;

namespace AdjointFM.Compagnon;

/// <summary>
/// Attend le plugin de FM27 sur 127.0.0.1 (ton PC uniquement, rien ne sort sur
/// Internet) et reçoit l'état du match, une ligne JSON par message.
/// Les événements arrivent sur un fil d'exécution secondaire.
/// </summary>
public sealed class ServeurJeu : IDisposable
{
    private readonly CancellationTokenSource _arret = new();
    private TcpListener? _ecoute;
    private StreamWriter? _ecrivain;

    public event Action<MessageProtocole, string>? MessageRecu;
    public event Action<bool>? ConnexionChangee;

    public bool Demarre => _ecoute != null;

    public void Demarrer(int port)
    {
        if (_ecoute != null)
            return;
        _ecoute = new TcpListener(IPAddress.Loopback, port);
        _ecoute.Start();
        _ = BoucleAsync(_ecoute, _arret.Token);
    }

    private async Task BoucleAsync(TcpListener ecoute, CancellationToken arret)
    {
        while (!arret.IsCancellationRequested)
        {
            try
            {
                using var client = await ecoute.AcceptTcpClientAsync(arret);
                var flux = client.GetStream();
                using var lecteur = new StreamReader(flux, Encoding.UTF8);
                _ecrivain = new StreamWriter(flux, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                ConnexionChangee?.Invoke(true);

                string? ligne;
                while ((ligne = await lecteur.ReadLineAsync(arret)) != null)
                {
                    var message = ProtocoleJson.Lire(ligne);
                    if (message != null)
                        MessageRecu?.Invoke(message, ligne);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception)
            {
                // Le jeu s'est fermé ou la connexion a sauté : on attend la suivante.
            }
            finally
            {
                _ecrivain = null;
                if (!arret.IsCancellationRequested)
                    ConnexionChangee?.Invoke(false);
            }
        }
    }

    public bool Envoyer(MessageProtocole message)
    {
        try
        {
            var ecrivain = _ecrivain;
            if (ecrivain == null)
                return false;
            lock (ecrivain)
                ecrivain.WriteLine(ProtocoleJson.Ecrire(message));
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _arret.Cancel();
        _ecoute?.Stop();
    }
}

/// <summary>Met FM en pause en appuyant sur Espace dans sa fenêtre (Windows uniquement).</summary>
public static class PauseClavier
{
    private const byte ToucheEspace = 0x20;
    private const uint ToucheRelachee = 0x0002;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr fenetre);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte touche, byte scan, uint options, UIntPtr extra);

    [DllImport("user32.dll")]
    private static extern bool MessageBeep(uint type);

    public static bool AppuyerSurEspace(string processus)
    {
        if (!OperatingSystem.IsWindows())
            return false;
        var jeu = Process.GetProcessesByName(processus).FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
        if (jeu == null)
            return false;

        SetForegroundWindow(jeu.MainWindowHandle);
        Thread.Sleep(60);
        keybd_event(ToucheEspace, 0, 0, UIntPtr.Zero);
        Thread.Sleep(30);
        keybd_event(ToucheEspace, 0, ToucheRelachee, UIntPtr.Zero);
        return true;
    }

    public static void Bip()
    {
        if (OperatingSystem.IsWindows())
            MessageBeep(0x30); // son « exclamation » de Windows
    }
}
