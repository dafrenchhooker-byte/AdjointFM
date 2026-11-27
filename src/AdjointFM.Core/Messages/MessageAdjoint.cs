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
}
