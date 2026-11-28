using AdjointFM.Core.Adjoint;

namespace AdjointFM.Core.Messages;

public enum PrioriteMessage
{
    /// <summary>Simple information, affichée sans interrompre le match.</summary>
    Info,
    /// <summary>Mérite une pause (selon la sensibilité choisie).</summary>
    Important,
    /// <summary>Il faut réagir maintenant.</summary>
    Urgent,
}

/// <summary>Ce que l'adjoint dit, prêt à être affiché.</summary>
public sealed record MessageAdjoint
{
    public string Id { get; init; } = "";
    public int Minute { get; init; }
    public string NomAdjoint { get; init; } = "";
    public QualitePerception Qualite { get; init; }
    public PrioriteMessage Priorite { get; init; }

    /// <summary>Titre court (« Changement chez l'adversaire »).</summary>
    public string Titre { get; init; } = "";

    /// <summary>Ce que l'adjoint dit, en une ou plusieurs phrases.</summary>
    public string Texte { get; init; } = "";

    /// <summary>Ce qu'il propose de faire.</summary>
    public IReadOnlyList<string> Suggestions { get; init; } = Array.Empty<string>();

    /// <summary>Le constat (détection) à l'origine du message, s'il y en a un.</summary>
    public string? ConstatId { get; init; }

    /// <summary>Le diagnostic utilisé pour l'explication, s'il y en a un.</summary>
    public string? DiagnosticId { get; init; }

    // --- Contenu structuré, pour un affichage en fiches (l'application) ---
    // Le Texte reste la version complète en phrases (bulle dans le jeu, journal).

    /// <summary>Une phrase courte qui résume le message (affichée en grand).</summary>
    public string? Accroche { get; init; }

    /// <summary>Jugement global (« On maîtrise le match »), pour le point de l'adjoint.</summary>
    public string? Verdict { get; init; }

    /// <summary>Statistiques nous / eux.</summary>
    public IReadOnlyList<StatComparee> Stats { get; init; } = Array.Empty<StatComparee>();

    /// <summary>Joueurs cités, avec leur note et ce qui la justifie.</summary>
    public IReadOnlyList<JoueurCite> Joueurs { get; init; } = Array.Empty<JoueurCite>();

    /// <summary>Le conseil principal, mis en avant.</summary>
    public string? Conseil { get; init; }

    /// <summary>Les consignes que l'adjoint peut appliquer lui-même dans FM (bouton « Appliquer »).</summary>
    public IReadOnlyList<AdjointFM.Core.Consignes.ConsigneFM> Actions { get; init; } = Array.Empty<AdjointFM.Core.Consignes.ConsigneFM>();

    /// <summary>Les joueurs adverses (en forme, en dessous, avertis), pour la vue « eux ».</summary>
    public IReadOnlyList<JoueurCite> JoueursAdverses { get; init; } = Array.Empty<JoueurCite>();

    /// <summary>Forces et faiblesses de chaque équipe, d'après les stats du match.</summary>
    public IReadOnlyList<string> ForcesNous { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> FaiblessesNous { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ForcesEux { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> FaiblessesEux { get; init; } = Array.Empty<string>();
}

/// <summary>Comment présenter un joueur cité.</summary>
public enum Tonalite
{
    Bon,
    Mauvais,
    Averti,
    Danger,
    Neutre,
}

/// <param name="Groupe">Rubrique d'affichage (« En forme », « En dessous », « Avertis », « En face »…).</param>
/// <param name="Details">Ce qui justifie sa note (« 10 dribbles réussis », « 1 but »…).</param>
public sealed record JoueurCite(
    string Id,
    string Nom,
    int Numero,
    double? Note,
    Tonalite Tonalite,
    string Groupe,
    IReadOnlyList<string> Details);

/// <param name="Pourcentage">Valeurs en part (0 à 1) : affichées comme une barre.</param>
public sealed record StatComparee(string Libelle, double Nous, double Eux, bool Pourcentage = false);
