using System.Text.Json;
using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Detection;
using AdjointFM.Core.Diagnostics;
using AdjointFM.Core.Pilotage;
using AdjointFM.Protocole;

namespace AdjointFM.Compagnon;

public enum MethodePause
{
    /// <summary>Le plugin met le match en pause dans le jeu (le plus fiable).</summary>
    Plugin,
    /// <summary>L'application appuie sur Espace dans la fenêtre de FM.</summary>
    Clavier,
    /// <summary>Pas de pause automatique : seulement les messages.</summary>
    Aucune,
}

/// <summary>
/// Réglages de l'application, dans « adjoint.json » à côté de AdjointFM.exe.
/// Le fichier est créé au premier lancement ; tous les seuils y sont modifiables.
/// </summary>
public sealed class ConfigurationCompagnon
{
    public Sensibilite Sensibilite { get; set; } = Sensibilite.Normal;
    public MethodePause MethodePause { get; set; } = MethodePause.Plugin;

    /// <summary>Nom du processus du jeu (pour la pause au clavier).</summary>
    public string ProcessusJeu { get; set; } = "fm";

    public int Port { get; set; } = ProtocoleJson.PortParDefaut;

    /// <summary>Enregistre chaque match reçu du jeu (dossier « matchs ») pour recalibrer les seuils.</summary>
    public bool EnregistrerMatchs { get; set; } = true;

    public bool Son { get; set; } = true;

    /// <summary>Opacité de la fenêtre de l'adjoint (0,3 = très transparente, 1 = opaque).</summary>
    public double Opacite { get; set; } = 0.95;

    /// <summary>
    /// Affiche aussi les messages dans une bulle directement dans FM27. Désactivée par défaut :
    /// l'application à côté du jeu suffit (case à cocher dans la fenêtre).
    /// (Nouveau nom : l'ancien réglage « BulleEnJeu », activé par défaut, est ignoré.)
    /// </summary>
    public bool BulleDansLeJeu { get; set; }

    /// <summary>Source au lancement : FM27 (par défaut) ou la démo.</summary>
    public bool DemarrerEnDemo { get; set; }

    /// <summary>
    /// Dossier d'un facepack (visages des joueurs). Vide : recherche automatique dans
    /// Documents\Sports Interactive\Football Manager…\graphics.
    /// </summary>
    public string DossierVisages { get; set; } = "";

    /// <summary>Affiche la qualité réelle de l'info (pour tester ; casse l'immersion).</summary>
    public bool AfficherQualite { get; set; }

    // --- Mode démo ---
    public double MinutesDeJeuParSeconde { get; set; } = 1.0;
    public int NoteAdjointDemo { get; set; } = 14;

    /// <summary>Adjoint utilisé si le plugin n'envoie pas ses attributs.</summary>
    public int NoteAdjointParDefaut { get; set; } = 12;

    // --- Seuils avancés ---
    public ReglagesDetection Detection { get; set; } = new();
    public ReglagesDiagnostic Diagnostic { get; set; } = new();
    public ReglagesFiabilite Fiabilite { get; set; } = new();

    private static readonly JsonSerializerOptions OptionsFichier = new(ProtocoleJson.Options) { WriteIndented = true };

    public static string Chemin => Path.Combine(AppContext.BaseDirectory, "adjoint.json");

    public static ConfigurationCompagnon Charger()
    {
        try
        {
            if (File.Exists(Chemin))
                return JsonSerializer.Deserialize<ConfigurationCompagnon>(File.ReadAllText(Chemin), OptionsFichier) ?? new();
        }
        catch (Exception)
        {
            // Fichier abîmé : on repart des valeurs par défaut sans l'écraser.
            return new ConfigurationCompagnon();
        }

        var defaut = new ConfigurationCompagnon();
        defaut.Sauvegarder();
        return defaut;
    }

    public void Sauvegarder()
    {
        try
        {
            File.WriteAllText(Chemin, JsonSerializer.Serialize(this, OptionsFichier));
        }
        catch (Exception)
        {
            // Dossier en lecture seule : tant pis, les réglages restent en mémoire.
        }
    }

    public static ProfilAdjoint ProfilUniforme(string nom, int note, DateTime date) => new()
    {
        Nom = nom,
        TacticalKnowledge = note, JudgingPlayerAbility = note,
        CoachingTactical = note, CoachingTechnical = note, CoachingFitness = note,
        CoachingMental = note, ManManagement = note,
        DateArrivee = date.AddYears(-1), MatchsEnsemble = 40,
    };
}
