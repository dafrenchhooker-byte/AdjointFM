using System.Text.Json;
using AdjointFM.Core.Suivi;
using AdjointFM.Protocole;

namespace AdjointFM.Compagnon;

/// <summary>La mémoire de l'adjoint, dans « memoire.json » à côté de AdjointFM.exe.</summary>
public static class MemoireFichier
{
    private static readonly JsonSerializerOptions Options = new(ProtocoleJson.Options) { WriteIndented = true };

    public static string Chemin => Path.Combine(AppContext.BaseDirectory, "memoire.json");

    public static MemoireJoueurs Charger()
    {
        try
        {
            if (File.Exists(Chemin))
                return JsonSerializer.Deserialize<MemoireJoueurs>(File.ReadAllText(Chemin), Options) ?? new();
        }
        catch (Exception)
        {
            // Fichier abîmé : on le met de côté plutôt que de l'écraser.
            try { File.Copy(Chemin, Chemin + ".abime", overwrite: true); } catch (Exception) { }
        }
        return new MemoireJoueurs();
    }

    public static void Sauvegarder(MemoireJoueurs memoire)
    {
        try
        {
            string temporaire = Chemin + ".tmp";
            File.WriteAllText(temporaire, JsonSerializer.Serialize(memoire, Options));
            File.Move(temporaire, Chemin, overwrite: true);
        }
        catch (Exception)
        {
            // Dossier en lecture seule : la mémoire reste valable pour cette session.
        }
    }
}

/// <summary>L'historique des matchs, dans « historique.json » à côté de AdjointFM.exe.</summary>
public static class HistoriqueFichier
{
    private static readonly JsonSerializerOptions Options = new(ProtocoleJson.Options) { WriteIndented = true };

    public static string Chemin => Path.Combine(AppContext.BaseDirectory, "historique.json");

    public static HistoriqueMatchs Charger()
    {
        try
        {
            if (File.Exists(Chemin))
                return JsonSerializer.Deserialize<HistoriqueMatchs>(File.ReadAllText(Chemin), Options) ?? new();
        }
        catch (Exception)
        {
            try { File.Copy(Chemin, Chemin + ".abime", overwrite: true); } catch (Exception) { }
        }
        return new HistoriqueMatchs();
    }

    public static void Sauvegarder(HistoriqueMatchs historique)
    {
        try
        {
            string temporaire = Chemin + ".tmp";
            File.WriteAllText(temporaire, JsonSerializer.Serialize(historique, Options));
            File.Move(temporaire, Chemin, overwrite: true);
        }
        catch (Exception)
        {
            // Dossier en lecture seule : l'historique reste valable pour cette session.
        }
    }
}
