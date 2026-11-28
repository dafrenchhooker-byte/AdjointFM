using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Detection;
using AdjointFM.Core.Diagnostics;

namespace AdjointFM.Core.Messages;

/// <summary>
/// Transforme un constat (ou un diagnostic) et la perception de l'adjoint en
/// phrases. Le ton dépend de son assurance, le niveau de détail de la qualité
/// de sa perception. Les formulations varient, mais restent les mêmes pour un
/// même match (tirage déterministe).
/// </summary>
public sealed class RedacteurMessages
{
    private enum Assurance { Forte, Moyenne, Faible }

    /// <summary>Message pour un constat (changement adverse, bascule…).</summary>
    public MessageAdjoint Rediger(
        Constat constat,
        Perception perception,
        IReadOnlyList<Diagnostic> diagnostics,
        ProfilAdjoint adjoint,
        int minuteActuelle,
        ulong graine)
    {
        var rng = new GenerateurDeterministe(graine);
        var assurance = AssurancePour(perception.NoteEffective);
        bool precis = perception.Precise;
        int retard = minuteActuelle - constat.Minute;

        var phrases = new List<string>();
        string fait = precis ? FaitPrecis(constat, rng) : FaitVague(constat, rng);
        if (precis && retard >= 3)
            fait = Choisir(rng, "Depuis quelques minutes déjà, ", "Je m'en rends compte un peu tard, mais ", "Ça fait un moment que ça dure : ")
                   + Minuscule(fait);
        phrases.Add(fait);

        // L'explication « où ça pêche » accompagne les changements d'attitude et les bascules.
        Diagnostic? explication = null;
        var suggestions = new List<string>();
        bool expliquer = constat.Type is TypeConstat.ChangementAttitudeAdverse or TypeConstat.Bascule;
        // Pour expliquer un changement de jeu, on ne garde que les causes de jeu :
        // la fatigue et les cartons ont leurs propres messages.
        var problemes = diagnostics.Where(d => d.Type is not (TypeProbleme.Fatigue or TypeProbleme.RisqueDeuxiemeJaune)).ToList();

        if (expliquer && problemes.Count > 0)
        {
            switch (perception.Qualite)
            {
                case QualitePerception.Parfaite:
                case QualitePerception.JusteMaisTardive:
                    explication = problemes[0];
                    phrases.Add(Explication(explication, assurance, rng));
                    suggestions.AddRange(explication.Suggestions.Take(2));
                    break;
                case QualitePerception.Vague:
                    explication = problemes[0];
                    phrases.Add(explication.Vague);
                    suggestions.Add(ConseilVague(explication.Type));
                    break;
                case QualitePerception.CauseSecondaire:
                    // Il voit quelque chose de vrai, mais pas le problème principal.
                    explication = problemes.Count > 1 ? problemes[1] : null;
                    if (explication != null)
                    {
                        phrases.Add(Explication(explication, assurance, rng));
                        suggestions.AddRange(explication.Suggestions.Take(2));
                    }
                    break;
            }
        }
        else if (!expliquer)
        {
            suggestions.AddRange(SuggestionsDuConstat(constat, precis));
        }

        if (assurance == Assurance.Forte && precis && retard < 3 && rng.Suivant() < 0.4)
            phrases.Add(Choisir(rng, "J'en suis sûr.", "Aucun doute là-dessus.", "Ça se voit clairement."));

        var priorite = PrioritePour(constat);
        return new MessageAdjoint
        {
            Id = $"{constat.Id}-{adjoint.Nom}",
            Minute = minuteActuelle,
            NomAdjoint = adjoint.Nom,
            Qualite = perception.Qualite,
            Priorite = priorite,
            Titre = TitrePour(constat),
            Texte = Assembler(Ouverture(priorite, rng), string.Join(" ", phrases)),
            Suggestions = suggestions,
            ConstatId = constat.Id,
            DiagnosticId = explication?.Id,
        };
    }

    /// <summary>Message spontané sur un problème grave, sans changement adverse particulier.</summary>
    public MessageAdjoint RedigerDiagnostic(
        Diagnostic diagnostic,
        Perception perception,
        ProfilAdjoint adjoint,
        int minuteActuelle,
        ulong graine)
    {
        var rng = new GenerateurDeterministe(graine);
        var priorite = diagnostic.Gravite >= 0.85 ? PrioriteMessage.Urgent
            : diagnostic.Gravite >= 0.7 ? PrioriteMessage.Important
            : PrioriteMessage.Info;

        string texte;
        IReadOnlyList<string> suggestions;
        if (perception.Precise)
        {
            texte = $"{Ponctuer(diagnostic.Symptome)} {Explication(diagnostic, AssurancePour(perception.NoteEffective), rng, avecSymptome: false)}";
            suggestions = diagnostic.Suggestions.Take(2).ToList();
        }
        else
        {
            texte = diagnostic.Vague;
            suggestions = new[] { ConseilVague(diagnostic.Type) };
        }

        return new MessageAdjoint
        {
            Id = $"{diagnostic.Id}-{minuteActuelle}-{adjoint.Nom}",
            Minute = minuteActuelle,
            NomAdjoint = adjoint.Nom,
            Qualite = perception.Qualite,
            Priorite = priorite,
            Titre = TitrePour(diagnostic.Type),
            Texte = Assembler(Ouverture(priorite, rng), texte),
            Suggestions = suggestions,
            DiagnosticId = diagnostic.Id,
        };
    }

    public static PrioriteMessage PrioritePour(Constat c) => c.Type switch
    {
        TypeConstat.RemplacementAdverse => c.Intensite >= 0.55 ? PrioriteMessage.Important : PrioriteMessage.Info,
        TypeConstat.ChangementFormationAdverse => PrioriteMessage.Important,
        TypeConstat.ChangementAttitudeAdverse => c.Intensite >= 0.8 ? PrioriteMessage.Urgent : PrioriteMessage.Important,
        TypeConstat.Bascule => Sens(c) == "nous" ? PrioriteMessage.Important : PrioriteMessage.Urgent,
        _ => PrioriteMessage.Info,
    };

    // ---------------------------------------------------------------- textes

    private static string FaitPrecis(Constat c, GenerateurDeterministe rng)
    {
        string D(string cle) => c.Details.TryGetValue(cle, out var v) ? v : "?";
        switch (c.Type)
        {
            case TypeConstat.RemplacementAdverse:
                if (D("entrants").Length == 0)
                    return D("nombre") == "1"
                        ? "Ils viennent de faire un changement."
                        : $"Ils viennent de faire {D("nombre")} changements.";
                return D("nombre") == "1"
                    ? Choisir(rng,
                        $"{D("entrants")} ({D("postes")}) vient d'entrer à la place de {D("sortants")}.",
                        $"Ils font entrer {D("entrants")} ({D("postes")}), {D("sortants")} sort.")
                    : $"Ils font {D("nombre")} changements : {D("entrants")} entrent ({D("sortants")} sortent).";

            case TypeConstat.ChangementFormationAdverse:
                if (D("nouvelle").StartsWith("#", StringComparison.Ordinal))
                    return Choisir(rng, "Ils ont changé de système de jeu.", "Ils viennent de modifier leur dispositif.");
                return Choisir(rng,
                    $"Ils sont passés de {D("ancienne")} à {D("nouvelle")}.",
                    $"Ils ont changé de système : {D("nouvelle")} au lieu de {D("ancienne")}.");

            case TypeConstat.ChangementAttitudeAdverse:
                return Sens(c) == "offensif"
                    ? Choisir(rng,
                        $"Ils se projettent beaucoup plus : leur ligne est montée de {Metres(D("ecart_ligne_m"))} et ils pressent plus haut.",
                        $"Ils sont passés à l'attaque : bloc plus haut de {Metres(D("ecart_ligne_m"))}, plus de joueurs devant le ballon.")
                    : Choisir(rng,
                        $"Ils ont reculé : leur bloc est {Metres(D("ecart_ligne_m"))} plus bas, ils défendent leur score.",
                        $"Ils se sont mis à défendre : ligne plus basse de {Metres(D("ecart_ligne_m"))}, moins de joueurs vers l'avant.");

            case TypeConstat.Bascule:
                string tirs = Sens(c) == "nous"
                    ? $"{D("tirs_nous")} tirs contre {D("tirs_adversaire")}"
                    : $"{D("tirs_adversaire")} tirs contre {D("tirs_nous")}";
                return Sens(c) == "nous"
                    ? Choisir(rng,
                        $"On a pris le dessus : {tirs} sur les {D("fenetre_minutes")} dernières minutes, {D("possession_pct")} % de possession.",
                        $"Le match tourne en notre faveur ({tirs} sur les {D("fenetre_minutes")} dernières minutes).")
                    : Choisir(rng,
                        $"Le match est en train de basculer pour eux : {tirs} sur les {D("fenetre_minutes")} dernières minutes, on n'a plus que {D("possession_pct")} % du ballon.",
                        $"On subit : {tirs} sur les {D("fenetre_minutes")} dernières minutes et seulement {D("possession_pct")} % de possession.");

            default:
                return c.Resume;
        }
    }

    private static string FaitVague(Constat c, GenerateurDeterministe rng) => c.Type switch
    {
        TypeConstat.RemplacementAdverse => Choisir(rng, "Ils ont fait un changement.", "Il y a du mouvement sur leur banc."),
        TypeConstat.ChangementFormationAdverse => Choisir(rng,
            "Ils ont changé quelque chose dans leur organisation.", "Leur placement n'est plus le même."),
        TypeConstat.ChangementAttitudeAdverse => Sens(c) == "offensif"
            ? Choisir(rng, "Ils ont l'air d'y aller plus franchement.", "J'ai l'impression qu'ils poussent plus.")
            : Choisir(rng, "On dirait qu'ils ont reculé.", "Ils ont l'air de vouloir garder le score."),
        TypeConstat.Bascule => Sens(c) == "nous"
            ? Choisir(rng, "On est mieux dans le match.", "Ça tourne pour nous.")
            : Choisir(rng, "Le match est en train de nous échapper.", "On est en difficulté, là."),
        _ => "Il se passe quelque chose.",
    };

    private static string Explication(Diagnostic d, Assurance assurance, GenerateurDeterministe rng, bool avecSymptome = true)
    {
        string cause = assurance switch
        {
            Assurance.Forte => d.Cause,
            Assurance.Moyenne => Lier(Choisir(rng, "À mon avis, ", "Je pense que "), d.Cause),
            _ => Lier(Choisir(rng, "Je ne suis pas sûr, mais ", "J'ai l'impression que "), d.Cause),
        };
        return avecSymptome
            ? $"{Ponctuer(cause)} {Ponctuer(d.Symptome)}"
            : Ponctuer(cause);
    }

    private static IEnumerable<string> SuggestionsDuConstat(Constat c, bool precis)
    {
        switch (c.Type)
        {
            case TypeConstat.RemplacementAdverse when precis && c.Details.TryGetValue("postes", out var postes)
                                                    && c.Details.TryGetValue("entrants", out var entrants) && entrants.Length > 0
                                                    && postes.Split(',').Any(p => p.Trim() is "AD" or "AG" or "MD" or "MG"):
                yield return $"Surveiller {c.Details["entrants"]} : prévenir le latéral de son côté";
                break;
            case TypeConstat.ChangementFormationAdverse:
                yield return "Vérifier que notre organisation tient face à leur nouveau système";
                break;
        }
    }

    private static string ConseilVague(TypeProbleme type) => type switch
    {
        TypeProbleme.FlancFaible => "Il faudrait renforcer ce côté",
        TypeProbleme.JoueurEnDifficulte => "Il faudrait peut-être faire un changement",
        TypeProbleme.Fatigue => "Pensez aux changements",
        TypeProbleme.RisqueDeuxiemeJaune => "Attention à ne pas finir à dix",
        TypeProbleme.ProfondeurExploitee => "Il faut faire attention à la profondeur",
        TypeProbleme.PressingInefficace => "On s'use pour rien, il faudrait lever le pied",
        TypeProbleme.EspaceEntreLignes => "Il faut être plus compacts",
        TypeProbleme.DominationSterile => "Il faut trouver autre chose devant",
        _ => "Il faut réagir",
    };

    private static string TitrePour(Constat c) => c.Type switch
    {
        TypeConstat.RemplacementAdverse => "Changement chez l'adversaire",
        TypeConstat.ChangementFormationAdverse => "Nouveau système adverse",
        TypeConstat.ChangementAttitudeAdverse => "L'adversaire change d'attitude",
        TypeConstat.Bascule => Sens(c) == "nous" ? "On prend le dessus" : "Le match bascule",
        _ => "Adjoint",
    };

    private static string TitrePour(TypeProbleme t) => t switch
    {
        TypeProbleme.FlancFaible => "Un côté prend l'eau",
        TypeProbleme.JoueurEnDifficulte => "Joueur en difficulté",
        TypeProbleme.Fatigue => "Fatigue",
        TypeProbleme.RisqueDeuxiemeJaune => "Risque d'expulsion",
        TypeProbleme.ProfondeurExploitee => "Ils jouent dans notre dos",
        TypeProbleme.PressingInefficace => "Pressing inefficace",
        TypeProbleme.EspaceEntreLignes => "Espace entre nos lignes",
        TypeProbleme.DominationSterile => "Domination stérile",
        _ => "Adjoint",
    };

    private static string Ouverture(PrioriteMessage p, GenerateurDeterministe rng) => p switch
    {
        PrioriteMessage.Urgent => Choisir(rng, "Coach, attention ! ", "Coach, il faut réagir. ", "Coach ! "),
        PrioriteMessage.Important => Choisir(rng, "Coach, ", "Coach, regardez : ", ""),
        _ => Choisir(rng, "", "Pour info : "),
    };

    // --------------------------------------------------------------- outils

    private static Assurance AssurancePour(double noteEffective) =>
        noteEffective >= 15 ? Assurance.Forte : noteEffective >= 9 ? Assurance.Moyenne : Assurance.Faible;

    private static string? Sens(Constat c) => c.Details.TryGetValue("sens", out var s) ? s : null;

    /// <summary>« -8.3 » → « 8 m ».</summary>
    private static string Metres(string nombre) =>
        double.TryParse(nombre, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)
            ? $"{Math.Abs(Math.Round(v)):0} m"
            : nombre + " m";

    /// <summary>Colle une ouverture (« Coach, ») et une phrase, en gérant la majuscule.</summary>
    private static string Assembler(string ouverture, string texte) =>
        ouverture.EndsWith(", ", StringComparison.Ordinal) || ouverture.EndsWith(": ", StringComparison.Ordinal)
            ? ouverture + Minuscule(texte)
            : ouverture + texte;

    /// <summary>« Je pense que » + « il… » → « Je pense qu'il… ».</summary>
    private static string Lier(string debut, string suite)
    {
        suite = Minuscule(suite);
        if (debut.EndsWith("que ", StringComparison.Ordinal) && suite.Length > 0 && "aeiouyéèêàâîôh".IndexOf(char.ToLowerInvariant(suite[0])) >= 0)
            return debut.Substring(0, debut.Length - 2) + "'" + suite;
        return debut + suite;
    }

    private static string Choisir(GenerateurDeterministe rng, params string[] variantes) =>
        variantes[rng.Entier(0, variantes.Length - 1)];

    private static string Ponctuer(string phrase) =>
        phrase.Length > 0 && ".!?".IndexOf(phrase[phrase.Length - 1]) >= 0 ? phrase : phrase + ".";

    private static readonly HashSet<string> MotsCourants = new()
    {
        "Notre", "Nos", "Il", "Ils", "On", "Risque", "Trop", "Le", "La", "Les", "Un", "Une", "Leur", "Leurs",
        "Attention", "Depuis", "Je", "J'ai", "Ça", "Certains", "Elle", "Elles", "Quelque", "Pour",
    };

    /// <summary>Met en minuscule le premier mot s'il ne s'agit pas d'un nom propre.</summary>
    private static string Minuscule(string phrase)
    {
        if (string.IsNullOrEmpty(phrase)) return phrase;
        int espace = phrase.IndexOf(' ');
        string premierMot = espace > 0 ? phrase.Substring(0, espace) : phrase;
        bool courant = MotsCourants.Contains(premierMot) || premierMot.StartsWith("L'", StringComparison.Ordinal);
        return courant ? char.ToLowerInvariant(phrase[0]) + phrase.Substring(1) : phrase;
    }
}
