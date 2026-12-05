using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Detection;
using AdjointFM.Core.Diagnostics;
using AdjointFM.Core.Match;
using AdjointFM.Core.Suivi;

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
        ulong graine,
        EtatMatch? etat = null)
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
        // Quand c'est nous qui prenons le dessus, pas besoin d'expliquer « où ça pêche ».
        bool expliquer = constat.Type == TypeConstat.ChangementAttitudeAdverse
                         || (constat.Type == TypeConstat.Bascule && Sens(constat) != "nous")
                         || (constat.Type == TypeConstat.But && CampDe(constat) == "adversaire");
        // Pour expliquer un changement de jeu, on ne garde que les causes de jeu :
        // la fatigue et les cartons ont leurs propres messages.
        var problemes = diagnostics.Where(d => d.Type is TypeProbleme.FlancFaible or TypeProbleme.JoueurEnDifficulte
            or TypeProbleme.ProfondeurExploitee or TypeProbleme.PressingInefficace or TypeProbleme.EspaceEntreLignes
            or TypeProbleme.DominationSterile or TypeProbleme.AdversaireDangereux).ToList();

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
        else if (constat.Type != TypeConstat.Bascule)
        {
            suggestions.AddRange(SuggestionsDuConstat(constat, precis));
        }

        if (assurance == Assurance.Forte && precis && retard < 3 && constat.Difficulte != Difficulte.Evident && rng.Suivant() < 0.4)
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
            Accroche = phrases[0],
            Conseil = suggestions.FirstOrDefault(),
            Joueurs = precis && constat.Details.TryGetValue("joueur", out var nomCite) && nomCite.Length > 0
                ? Citer(etat, TrouverParNom(etat, nomCite), constat.Type == TypeConstat.CartonJaune ? Tonalite.Averti
                    : constat.Type == TypeConstat.But && CampDe(constat) == "nous" ? Tonalite.Bon : Tonalite.Neutre, "")
                : Array.Empty<JoueurCite>(),
        };
    }

    /// <summary>Message spontané sur un problème grave, sans changement adverse particulier.</summary>
    public MessageAdjoint RedigerDiagnostic(
        Diagnostic diagnostic,
        Perception perception,
        ProfilAdjoint adjoint,
        int minuteActuelle,
        ulong graine,
        string? tendance = null,
        EtatMatch? etat = null)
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
            if (tendance != null)
                texte += " " + tendance; // la mémoire des matchs précédents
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
            Accroche = !perception.Precise ? diagnostic.Vague
                : diagnostic.Type == TypeProbleme.Opportunite ? $"{diagnostic.Cause} ({diagnostic.Symptome}.)"
                : diagnostic.JoueurId != null && etat != null
                    ? Ponctuer(diagnostic.Cause) + (tendance != null ? " " + tendance : "")
                    : $"{Ponctuer(diagnostic.Symptome)} {Ponctuer(diagnostic.Cause)}",
            Conseil = suggestions.FirstOrDefault(),
            Stats = perception.Precise ? diagnostic.Preuves : Array.Empty<StatComparee>(),
            Actions = perception.Precise && diagnostic.AAppliquer != null
                ? new[] { diagnostic.AAppliquer } : Array.Empty<AdjointFM.Core.Consignes.ConsigneFM>(),
            Joueurs = diagnostic.JoueurId != null
                ? Citer(etat, diagnostic.JoueurId, TonaliteDe(diagnostic.Type), "")
                    .Select(j => perception.Precise ? j : SansDetail(j)).ToList()
                : Array.Empty<JoueurCite>(),
        };
    }

    /// <summary>Le point régulier de l'adjoint : score, physionomie, joueurs, conseil.</summary>
    public MessageAdjoint RedigerBilan(
        EtatMatch etat,
        IReadOnlyList<Diagnostic> diagnostics,
        Perception perception,
        ProfilAdjoint adjoint,
        MemoireJoueurs? memoire,
        ulong graine)
    {
        var rng = new GenerateurDeterministe(graine);
        int t = etat.Minute;
        string minute = t == 45 ? "la mi-temps" : $"la {t}e";
        string score = $"{etat.Nous.Score}-{etat.Adversaire.Score}";

        var n = etat.Nous.Stats;
        var a = etat.Adversaire.Stats;
        double totalPossession = n.PossessionSecondes + a.PossessionSecondes;
        double possession = totalPossession > 0 ? n.PossessionSecondes / totalPossession : 0.5;
        string physionomie = Physionomie(n, a, possession);
        var nous = Evaluateur.Equipe(etat, Camp.Nous).Where(e => e.Fiable && e.Joueur.EnJeu).ToList();
        var eux = Evaluateur.Equipe(etat, Camp.Adversaire).Where(e => e.Fiable && e.Joueur.EnJeu).ToList();
        var conseil = diagnostics.FirstOrDefault(d => d.Gravite >= 0.45 && d.Type != TypeProbleme.JoueurEnForme && d.Suggestions.Count > 0);

        var phrases = new List<string>();
        var suggestions = new List<string>();
        string? Memoire(EtatJoueur j) => memoire?.Tendance(j.Id, etat.MatchId);

        if (perception.Precise)
        {
            string occasions = n.OccasionsFranches + a.OccasionsFranches > 0
                ? $", {n.OccasionsFranches} occasion{(n.OccasionsFranches > 1 ? "s" : "")} franche{(n.OccasionsFranches > 1 ? "s" : "")} contre {a.OccasionsFranches}"
                : "";
            phrases.Add($"Point à {minute} ({score}). {physionomie} : {Pct(possession)} de possession, " +
                        $"{n.Tirs} tirs contre {a.Tirs} ({n.TirsCadres} cadrés contre {a.TirsCadres}){occasions}.");
            if (nous.Count >= 4)
            {
                double moyenne = nous.Average(e => e.Note);
                // Jusqu'à trois joueurs au-dessus du lot, et trois en dessous.
                var bons = nous.Where(e => e.Positifs.Count > 0 && e.Note >= moyenne + 0.4)
                    .OrderByDescending(e => e.Note).Take(3).ToList();
                var faibles = nous.Where(e => e.Negatifs.Count > 0 && e.Note <= moyenne - 0.5)
                    .OrderBy(e => e.Note).Take(3).ToList();
                if (bons.Count == 1)
                    phrases.Add($"Chez nous, {bons[0].Joueur.Nom} est le meilleur ({bons[0].NoteTexte} : {bons[0].ResumePositifs(2)})."
                                + (Memoire(bons[0].Joueur) is { } m1 ? " " + m1 : ""));
                else if (bons.Count > 1)
                    phrases.Add("En forme : " + string.Join(", ", bons.Select(e => $"{e.Joueur.Nom} ({e.NoteTexte}, {e.ResumePositifs(1)})")) + ".");
                if (faibles.Count == 1)
                    phrases.Add($"{faibles[0].Joueur.Nom} est en dessous ({faibles[0].NoteTexte} : {faibles[0].ResumeNegatifs(2)})."
                                + (Memoire(faibles[0].Joueur) is { } m2 ? " " + m2 : ""));
                else if (faibles.Count > 1)
                    phrases.Add("En dessous : " + string.Join(", ", faibles.Select(e => $"{e.Joueur.Nom} ({e.NoteTexte}, {e.ResumeNegatifs(1)})")) + ".");
                var avertis = nous.Where(e => e.Joueur.CartonJaune).Select(e => $"{e.Joueur.Nom} ({e.NoteTexte})").ToList();
                if (avertis.Count > 0)
                    phrases.Add($"Averti{(avertis.Count > 1 ? "s" : "")} : {string.Join(", ", avertis)}.");
            }
            var danger = eux.OrderByDescending(e => Evaluateur.Menace(e.Joueur)).FirstOrDefault();
            if (danger != null && Evaluateur.Menace(danger.Joueur) >= 1.0)
                phrases.Add($"En face, {danger.Joueur.Nom} est le plus dangereux ({string.Join(", ", danger.Positifs.Where(c => !c.Libelle.Contains("duel") && !c.Libelle.Contains("récupéré")).Take(2))})."
                            + (Memoire(danger.Joueur) is { } m3 ? " " + m3 : ""));
            if (conseil != null)
            {
                string s = conseil.Suggestions[0];
                phrases.Add($"Mon conseil : {char.ToLowerInvariant(s[0])}{s.Substring(1)}.");
                suggestions.AddRange(conseil.Suggestions.Take(2));
            }
        }
        else
        {
            phrases.Add($"Point à {minute} ({score}). {physionomie}.");
            if (nous.Count >= 4 && nous.Min(e => e.Note) <= nous.Average(e => e.Note) - 0.5)
                phrases.Add(Choisir(rng, "Un ou deux joueurs sont un ton en dessous.", "Tout le monde n'est pas au niveau."));
            if (conseil != null && perception.Qualite != QualitePerception.CauseSecondaire)
                phrases.Add(conseil.Vague);
            else if (perception.Qualite == QualitePerception.CauseSecondaire && diagnostics.Count > 1)
                phrases.Add(diagnostics[1].Vague);
        }

        return new MessageAdjoint
        {
            Id = $"bilan-{t}-{adjoint.Nom}",
            Minute = t,
            NomAdjoint = adjoint.Nom,
            Qualite = perception.Qualite,
            Priorite = PrioriteMessage.Info,
            Titre = t == 45 ? "Le point à la mi-temps" : $"Le point à la {t}e",
            Texte = string.Join(" ", phrases),
            Suggestions = suggestions,
            DiagnosticId = conseil?.Id,
            Verdict = physionomie,
            Accroche = perception.Precise ? null : string.Join(" ", phrases.Skip(1)),
            Conseil = perception.Precise ? conseil?.Suggestions.FirstOrDefault() : null,
            Stats = perception.Precise ? StatsDuBilan(n, a, possession) : Array.Empty<StatComparee>(),
            Joueurs = perception.Precise ? JoueursDuBilan(nous, eux) : Array.Empty<JoueurCite>(),
            JoueursAdverses = perception.Precise ? JoueursAdversesDuBilan(eux) : Array.Empty<JoueurCite>(),
            ForcesNous = perception.Precise ? ForcesFaiblesses(n, a, possession).Forces : Array.Empty<string>(),
            FaiblessesNous = perception.Precise ? ForcesFaiblesses(n, a, possession).Faiblesses : Array.Empty<string>(),
            ForcesEux = perception.Precise ? ForcesFaiblesses(a, n, 1 - possession).Forces : Array.Empty<string>(),
            FaiblessesEux = perception.Precise ? ForcesFaiblesses(a, n, 1 - possession).Faiblesses : Array.Empty<string>(),
        };
    }

    /// <summary>Plusieurs joueurs dans la même situation : un seul message.</summary>
    public MessageAdjoint RedigerGroupe(
        TypeProbleme type,
        IReadOnlyList<Diagnostic> diagnostics,
        Perception perception,
        ProfilAdjoint adjoint,
        int minuteActuelle,
        ulong graine,
        EtatMatch? etat = null)
    {
        var rng = new GenerateurDeterministe(graine);
        string Joueur(Diagnostic d) => d.Details.TryGetValue("joueur", out var j) ? j : "?";
        string Note(Diagnostic d) => d.Details.TryGetValue("note", out var n) ? $" ({n})" : "";
        string liste = string.Join(", ", diagnostics.Select(d => Joueur(d) + Note(d)));

        string texte = perception.Precise
            ? type switch
            {
                TypeProbleme.JoueurEnForme => $"Plusieurs joueurs font un gros match : {liste}.",
                TypeProbleme.JoueurEnDifficulte => $"Plusieurs joueurs sont en dessous : {liste}.",
                TypeProbleme.FautesRepetees => $"Attention aux fautes : {liste}.",
                _ => $"{TitrePour(type)} : {liste}.",
            }
            : type switch
            {
                // Vague = sans chiffres, mais toujours en disant de qui on parle.
                TypeProbleme.JoueurEnForme => $"{string.Join(", ", diagnostics.Select(Joueur))} font un bon match.",
                TypeProbleme.JoueurEnDifficulte => $"{string.Join(", ", diagnostics.Select(Joueur))} ne sont pas dans leur match.",
                _ => diagnostics[0].Vague,
            };

        var suggestions = perception.Precise
            ? diagnostics.Select(d => d.Suggestions.FirstOrDefault()).Where(x => x != null).Select(x => x!).Distinct().Take(3).ToList()
            : new List<string> { ConseilVague(type) };

        return new MessageAdjoint
        {
            Id = $"groupe-{type}-{minuteActuelle}-{adjoint.Nom}",
            Minute = minuteActuelle,
            NomAdjoint = adjoint.Nom,
            Qualite = perception.Qualite,
            Priorite = PrioriteMessage.Info,
            Titre = type == TypeProbleme.JoueurEnForme ? "Ceux qui brillent" : type == TypeProbleme.JoueurEnDifficulte ? "Ceux qui sont en dessous" : TitrePour(type),
            Texte = Choisir(rng, "", "Pour info : ") + texte,
            Suggestions = suggestions,
            Accroche = type switch
            {
                TypeProbleme.JoueurEnForme => "Plusieurs joueurs font un gros match.",
                TypeProbleme.JoueurEnDifficulte => "Plusieurs joueurs sont en dessous.",
                TypeProbleme.FautesRepetees => "Plusieurs joueurs accumulent les fautes.",
                _ => diagnostics[0].Vague,
            },
            Conseil = suggestions.FirstOrDefault(),
            // Un bouton « Appliquer » par joueur concerné (quand l'adjoint a vu juste).
            Actions = perception.Precise
                ? diagnostics.Where(d => d.AAppliquer != null).Select(d => d.AAppliquer!).Distinct().Take(3).ToList()
                : Array.Empty<AdjointFM.Core.Consignes.ConsigneFM>(),
            Joueurs = diagnostics.SelectMany(d => Citer(etat, d.JoueurId, TonaliteDe(type), ""))
                .Select(j => perception.Precise ? j : SansDetail(j)).ToList(),
        };
    }

    private static string Pct(double v) => $"{Math.Round(v * 100):0} %";

    // ------------------------------------------------------- contenu structuré

    /// <summary>Un adjoint « vague » sait de qui il parle, mais ne donne ni note ni chiffres.</summary>
    private static JoueurCite SansDetail(JoueurCite j) => j with { Note = null, Details = Array.Empty<string>() };

    private static Tonalite TonaliteDe(TypeProbleme t) => t switch
    {
        TypeProbleme.JoueurEnForme or TypeProbleme.GardienDecisif => Tonalite.Bon,
        TypeProbleme.RisqueDeuxiemeJaune or TypeProbleme.FautesRepetees => Tonalite.Averti,
        TypeProbleme.AdversaireDangereux => Tonalite.Danger,
        TypeProbleme.Fatigue => Tonalite.Neutre,
        _ => Tonalite.Mauvais,
    };

    private static string? TrouverParNom(EtatMatch? etat, string nom) =>
        etat == null ? null
            : etat.Nous.Joueurs.Concat(etat.Adversaire.Joueurs).FirstOrDefault(j => j.Nom == nom)?.Id;

    /// <summary>Un joueur cité, avec sa note et ce qui la justifie (positif ou négatif selon la tonalité).</summary>
    private static IReadOnlyList<JoueurCite> Citer(EtatMatch? etat, string? id, Tonalite tonalite, string groupe)
    {
        if (etat == null || id == null)
            return Array.Empty<JoueurCite>();
        var camp = etat.Nous.Joueurs.Any(j => j.Id == id) ? Camp.Nous : Camp.Adversaire;
        var joueur = etat.Equipe(camp).Joueurs.FirstOrDefault(j => j.Id == id);
        if (joueur == null || string.IsNullOrEmpty(joueur.Nom))
            return Array.Empty<JoueurCite>();
        return new[] { Cite(Evaluateur.Evaluer(joueur, camp), tonalite, groupe) };
    }

    private static JoueurCite Cite(EvaluationJoueur e, Tonalite tonalite, string groupe)
    {
        var details = (tonalite is Tonalite.Bon or Tonalite.Danger ? e.Positifs : e.Negatifs)
            .Where(c => tonalite != Tonalite.Danger || !(c.Libelle.Contains("duel") || c.Libelle.Contains("récupéré")))
            .Take(3).Select(c => c.ToString()).ToList();
        if (e.Joueur.Fautes >= 2 && tonalite == Tonalite.Averti && !details.Any(d => d.Contains("faute")))
            details.Insert(0, $"{e.Joueur.Fautes} fautes");
        return new JoueurCite(e.Joueur.Id, e.Joueur.Nom, e.Joueur.Numero, e.Fiable ? Math.Round(e.Note, 1) : null,
            tonalite, groupe, details);
    }

    private static IReadOnlyList<StatComparee> StatsDuBilan(StatsEquipe n, StatsEquipe a, double possession)
    {
        var stats = new List<StatComparee>
        {
            new("Possession", possession, 1 - possession, Pourcentage: true),
            new("Tirs", n.Tirs, a.Tirs),
            new("Tirs cadrés", n.TirsCadres, a.TirsCadres),
        };
        if (n.OccasionsFranches + a.OccasionsFranches > 0)
            stats.Add(new("Occasions franches", n.OccasionsFranches, a.OccasionsFranches));
        if (n.Xg + a.Xg > 0)
            stats.Add(new("xG", Math.Round(n.Xg, 2), Math.Round(a.Xg, 2)));
        return stats;
    }

    /// <summary>Les joueurs adverses vus comme les nôtres : en forme, en dessous, avertis.</summary>
    private static IReadOnlyList<JoueurCite> JoueursAdversesDuBilan(List<EvaluationJoueur> eux)
    {
        var cites = new List<JoueurCite>();
        if (eux.Count < 4)
            return cites;
        double moyenne = eux.Average(e => e.Note);
        cites.AddRange(eux.Where(e => e.Positifs.Count > 0 && e.Note >= moyenne + 0.4)
            .OrderByDescending(e => e.Note).Take(3).Select(e => Cite(e, Tonalite.Danger, "En forme chez eux")));
        cites.AddRange(eux.Where(e => e.Negatifs.Count > 0 && e.Note <= moyenne - 0.5)
            .OrderBy(e => e.Note).Take(3).Select(e => Cite(e, Tonalite.Mauvais, "En difficulté chez eux")));
        cites.AddRange(eux.Where(e => e.Joueur.CartonJaune).Select(e => Cite(e, Tonalite.Averti, "Avertis chez eux")));
        return cites;
    }

    /// <summary>
    /// Forces et faiblesses d'une équipe face à l'autre, tirées des stats du match.
    /// Seuls les écarts nets sont retenus.
    /// </summary>
    public static (IReadOnlyList<string> Forces, IReadOnlyList<string> Faiblesses) ForcesFaiblesses(
        StatsEquipe moi, StatsEquipe autre, double possession)
    {
        var forces = new List<string>();
        var faiblesses = new List<string>();

        if (possession >= 0.56) forces.Add($"Maîtrise du ballon ({Pct(possession)})");
        else if (possession <= 0.44) faiblesses.Add($"Peu de ballon ({Pct(possession)})");

        if (moi.OccasionsFranches >= autre.OccasionsFranches + 1 && moi.OccasionsFranches >= 2)
            forces.Add($"Se crée des occasions franches ({moi.OccasionsFranches})");
        if (moi.Tirs >= 5 && moi.Xg / moi.Tirs < 0.07)
            faiblesses.Add("Tire beaucoup mais de loin, sans grand danger");
        if (moi.Tirs >= 3 && moi.TirsCadres * 3 < moi.Tirs)
            faiblesses.Add($"Manque de précision devant le but ({moi.TirsCadres} cadrés sur {moi.Tirs})");
        if (moi.Xg >= autre.Xg + 0.5)
            forces.Add($"Plus dangereux ({moi.Xg:0.00} xG contre {autre.Xg:0.00})");

        if (moi.PassesTentees >= 40)
        {
            double reussite = (double)moi.PassesReussies / moi.PassesTentees;
            if (reussite >= 0.86) forces.Add($"Passes précises ({Pct(reussite)})");
            else if (reussite <= 0.74) faiblesses.Add($"Perd trop de ballons à la passe ({Pct(reussite)} réussies)");
        }

        int duels = moi.DuelsGagnes + autre.DuelsGagnes;
        if (duels >= 10)
        {
            double part = (double)moi.DuelsGagnes / duels;
            if (part >= 0.57) forces.Add($"Gagne ses duels ({Pct(part)})");
            else if (part <= 0.43) faiblesses.Add($"Perd ses duels ({Pct(part)} gagnés)");
        }

        if (moi.ContreAttaques >= 3) forces.Add($"Dangereux en contre-attaque ({moi.ContreAttaques} contres)");
        if (moi.PhasesSousPression >= 2) faiblesses.Add("A dû subir de longues phases de pression");
        if (moi.PassesDansLeDos >= 3) forces.Add($"Trouve la profondeur ({moi.PassesDansLeDos} ballons dans le dos)");
        if (moi.ReceptionsEntreLignes >= 6) forces.Add("Trouve des espaces entre les lignes");

        var entrees = moi.EntreesParCouloir;
        if (entrees.Total >= 8)
        {
            if (entrees.Gauche / entrees.Total >= 0.5) forces.Add("Attaque surtout par son côté gauche");
            else if (entrees.Droite / entrees.Total >= 0.5) forces.Add("Attaque surtout par son côté droit");
        }

        return (forces.Take(4).ToList(), faiblesses.Take(4).ToList());
    }

    private static IReadOnlyList<JoueurCite> JoueursDuBilan(List<EvaluationJoueur> nous, List<EvaluationJoueur> eux)
    {
        var cites = new List<JoueurCite>();
        if (nous.Count >= 4)
        {
            double moyenne = nous.Average(e => e.Note);
            cites.AddRange(nous.Where(e => e.Positifs.Count > 0 && e.Note >= moyenne + 0.4)
                .OrderByDescending(e => e.Note).Take(3).Select(e => Cite(e, Tonalite.Bon, "En forme")));
            cites.AddRange(nous.Where(e => e.Negatifs.Count > 0 && e.Note <= moyenne - 0.5)
                .OrderBy(e => e.Note).Take(3).Select(e => Cite(e, Tonalite.Mauvais, "En dessous")));
            cites.AddRange(nous.Where(e => e.Joueur.CartonJaune)
                .Select(e => Cite(e, Tonalite.Averti, "Avertis")));
        }
        var danger = eux.OrderByDescending(e => Evaluateur.Menace(e.Joueur)).FirstOrDefault();
        if (danger != null && Evaluateur.Menace(danger.Joueur) >= 1.0)
            cites.Add(Cite(danger, Tonalite.Danger, "En face"));
        return cites;
    }

    /// <summary>
    /// Qui fait le match ? Chaque critère compte pour une équipe seulement s'il y a un vrai écart
    /// (sinon il ne compte pour personne). Les occasions franches pèsent double.
    /// </summary>
    /// <summary>Les chiffres qui justifient la bascule : tirs (accordés), et occasions franches s'il y en a.</summary>
    private static string PreuveBascule(Constat c, bool pourNous)
    {
        int Lire(string cle) => c.Details.TryGetValue(cle, out var v) && int.TryParse(v, out int n) ? n : 0;
        int tirsPour = Lire(pourNous ? "tirs_nous" : "tirs_adversaire");
        int tirsContre = Lire(pourNous ? "tirs_adversaire" : "tirs_nous");
        int occPour = Lire(pourNous ? "occasions_nous" : "occasions_adversaire");
        int occContre = Lire(pourNous ? "occasions_adversaire" : "occasions_nous");
        string preuve = $"{tirsPour} tir{(tirsPour > 1 ? "s" : "")} contre {tirsContre}";
        if (occPour > 0)
            preuve += $", {occPour} occasion{(occPour > 1 ? "s" : "")} franche{(occPour > 1 ? "s" : "")} contre {occContre}";
        return preuve;
    }

    public static string Physionomie(StatsEquipe n, StatsEquipe a, double possession)
    {
        static int Ecart(double nous, double eux, double seuil) => nous - eux >= seuil ? 1 : eux - nous >= seuil ? -1 : 0;
        int avantage =
            (possession >= 0.55 ? 1 : possession <= 0.45 ? -1 : 0)
            + Ecart(n.Tirs, a.Tirs, 3)
            + Ecart(n.TirsCadres, a.TirsCadres, 2)
            + 2 * Ecart(n.OccasionsFranches, a.OccasionsFranches, 1)
            + Ecart(n.Xg, a.Xg, 0.4)
            + Ecart(a.PhasesSousPression, n.PhasesSousPression, 1);
        return avantage >= 4 ? "On maîtrise le match"
            : avantage >= 2 ? "On a l'ascendant"
            : avantage <= -4 ? "On subit"
            : avantage <= -2 ? "Ils ont l'ascendant"
            : "Match équilibré";
    }

    public static PrioriteMessage PrioritePour(Constat c) => c.Type switch
    {
        TypeConstat.RemplacementAdverse => c.Intensite >= 0.55 ? PrioriteMessage.Important : PrioriteMessage.Info,
        TypeConstat.ChangementFormationAdverse => PrioriteMessage.Important,
        TypeConstat.ChangementAttitudeAdverse => c.Intensite >= 0.8 ? PrioriteMessage.Urgent : PrioriteMessage.Important,
        TypeConstat.Bascule => Sens(c) == "nous" ? PrioriteMessage.Important : PrioriteMessage.Urgent,
        TypeConstat.AttitudeAnnoncee => PrioriteMessage.Important,
        // Un averti qui n'est pas dans son match mérite qu'on s'arrête.
        TypeConstat.CartonJaune => CampDe(c) == "nous" && SuggestionsDuConstat(c, true).Count() >= 2
            ? PrioriteMessage.Important : PrioriteMessage.Info,
        TypeConstat.CartonRouge => PrioriteMessage.Urgent,
        TypeConstat.But => CampDe(c) == "nous" ? PrioriteMessage.Info : PrioriteMessage.Important,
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
                string poste = D("postes").Length > 0 ? $" ({D("postes")})" : "";
                return D("nombre") == "1"
                    ? Choisir(rng,
                        $"{D("entrants")}{poste} vient d'entrer à la place de {D("sortants")}.",
                        $"Ils font entrer {D("entrants")}{poste}, {D("sortants")} sort.")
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
                string tirs = PreuveBascule(c, Sens(c) == "nous");
                return Sens(c) == "nous"
                    ? Choisir(rng,
                        $"On a pris le dessus : {tirs} sur les {D("fenetre_minutes")} dernières minutes, {D("possession_pct")} % de possession.",
                        $"Le match tourne en notre faveur ({tirs} sur les {D("fenetre_minutes")} dernières minutes).")
                    : Choisir(rng,
                        $"Le match est en train de basculer pour eux : {tirs} sur les {D("fenetre_minutes")} dernières minutes, on n'a plus que {D("possession_pct")} % du ballon.",
                        $"On subit : {tirs} sur les {D("fenetre_minutes")} dernières minutes et seulement {D("possession_pct")} % de possession.");

            case TypeConstat.AttitudeAnnoncee:
                return Sens(c) switch
                {
                    "defensif" => Choisir(rng,
                        "Ils viennent de passer en mode prudent : ils vont reculer et défendre.",
                        "Ils jouent plus prudemment maintenant, ils vont fermer les espaces."),
                    "offensif" => Choisir(rng,
                        "Ils passent en mode offensif : ils vont se découvrir.",
                        "Ils viennent de lâcher les chevaux, ils vont attaquer davantage."),
                    _ => "Ils reviennent à une attitude normale.",
                };

            case TypeConstat.CartonJaune:
                if (CampDe(c) == "adversaire")
                    return D("joueur").Length > 0
                        ? $"{D("joueur")} vient de prendre un jaune chez eux : il ne peut plus aller au duel franchement."
                        : "Un de leurs joueurs vient de prendre un jaune.";
                if (D("joueur").Length == 0)
                    return "On vient de prendre un carton jaune.";
                string etat = c.Details.TryGetValue("note", out var note) ? $" Il est à {note}" : "";
                if (int.TryParse(D("fautes"), out int fautes) && fautes >= 2)
                    etat += etat.Length > 0 ? $" avec {fautes} fautes" : $" Il en est à {fautes} fautes";
                return $"{D("joueur")} vient de prendre un jaune.{(etat.Length > 0 ? etat + "." : "")}";

            case TypeConstat.CartonRouge:
                return CampDe(c) == "nous"
                    ? $"On est à dix{(D("joueur").Length > 0 ? $" après l'expulsion de {D("joueur")}" : "")}. Il faut se réorganiser."
                    : "Ils sont à dix ! C'est le moment de pousser.";

            case TypeConstat.But:
                return CampDe(c) == "nous"
                    ? (D("joueur").Length > 0 ? $"But de {D("joueur")} !" : "But !")
                    : "But encaissé.";

            default:
                return c.Resume;
        }
    }

    private static string? CampDe(Constat c) => c.Details.TryGetValue("camp", out var s) ? s : null;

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
        TypeConstat.AttitudeAnnoncee => Sens(c) == "defensif" ? "On dirait qu'ils reculent." : "Ils ont l'air de vouloir attaquer.",
        TypeConstat.CartonJaune => CampDe(c) == "nous" ? "Attention, on a un joueur averti." : "Ils ont un joueur averti.",
        TypeConstat.CartonRouge => CampDe(c) == "nous" ? "On est à dix." : "Ils sont à dix.",
        TypeConstat.But => CampDe(c) == "nous" ? "But !" : "But encaissé.",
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
            case TypeConstat.AttitudeAnnoncee when Sens(c) == "defensif":
                yield return "Faire circuler plus vite et chercher les côtés pour les étirer";
                yield return "Monter d'un cran notre bloc : ils ne viendront plus nous presser";
                break;
            case TypeConstat.AttitudeAnnoncee when Sens(c) == "offensif":
                yield return "Profiter des espaces dans leur dos en contre-attaque";
                yield return "Garder deux joueurs devant pour les punir";
                break;
            case TypeConstat.CartonJaune when CampDe(c) == "nous" && c.Details.ContainsKey("joueur") && c.Details["joueur"].Length > 0:
                yield return $"Demander à {c.Details["joueur"]} de lever le pied dans les duels";
                if (c.Minute >= Joueurs.MinuteChangementAverti
                    && (c.Details.TryGetValue("note", out var n) && double.TryParse(n.Replace(',', '.'),
                         System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var note) && note <= 6.4)
                    || c.Minute >= Joueurs.MinuteChangementAverti
                    && c.Details.TryGetValue("fautes", out var f) && int.TryParse(f, out var nf) && nf >= 2)
                    yield return $"Remplacer {c.Details["joueur"]} avant un deuxième carton : il n'est pas dans un bon jour";
                break;
            case TypeConstat.CartonJaune when CampDe(c) == "adversaire":
                yield return c.Details.TryGetValue("joueur", out var averti) && averti.Length > 0
                    ? $"Provoquer {averti} en un contre un, jouer sur son côté"
                    : "Provoquer le joueur averti en un contre un";
                break;
            case TypeConstat.CartonRouge when CampDe(c) == "nous":
                yield return "Resserrer le bloc et sacrifier un attaquant";
                yield return "Passer en attitude plus prudente";
                break;
            case TypeConstat.CartonRouge:
                yield return "Faire tourner le ballon et étirer leur défense";
                yield return "Passer en attitude plus offensive";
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
        TypeProbleme.JoueurEnForme => "Il faut continuer à le chercher",
        TypeProbleme.FautesRepetees => "Il faut lever le pied",
        TypeProbleme.AdversaireDangereux => "Il faut mieux le surveiller",
        TypeProbleme.AdversaireFragile => "Il faut jouer sur lui",
        TypeProbleme.MatchPlie => "On peut faire tourner",
        TypeProbleme.MatchARenverser => "Il faut prendre des risques",
        TypeProbleme.Opportunite => "Il y a quelque chose à tenter",
        TypeProbleme.Finition => "Il faut mieux finir nos actions",
        TypeProbleme.DefenseExposee => "Il faut se protéger",
        TypeProbleme.BatailleDesDuels => "Il faut remettre de l'impact",
        TypeProbleme.Indiscipline => "Il faut se calmer",
        TypeProbleme.JeuImprecis => "Il faut soigner nos passes",
        TypeProbleme.EntameRatee => "Il faut entrer dans le match",
        TypeProbleme.MomentDuMatch => "C'est un moment clé",
        TypeProbleme.Superiorite => "Il faut en profiter",
        TypeProbleme.Inferiorite => "Il faut s'organiser",
        TypeProbleme.GardienDecisif => "On concède trop",
        TypeProbleme.JoueurAbsent => "Il faut le remettre dans le match",
        TypeProbleme.ErreursIndividuelles => "Il faut le rassurer",
        TypeProbleme.Territoire => "Il faut sortir de notre camp",
        TypeProbleme.ScoreTrompeur => "Le score ne dit pas tout",
        _ => "Il faut réagir",
    };

    private static string TitrePour(Constat c) => c.Type switch
    {
        TypeConstat.RemplacementAdverse => "Changement chez l'adversaire",
        TypeConstat.ChangementFormationAdverse => "Nouveau système adverse",
        TypeConstat.ChangementAttitudeAdverse => "L'adversaire change d'attitude",
        TypeConstat.Bascule => Sens(c) == "nous" ? "On prend le dessus" : "Le match bascule",
        TypeConstat.AttitudeAnnoncee => "L'adversaire change d'attitude",
        TypeConstat.CartonJaune => CampDe(c) == "nous" ? "Carton jaune chez nous" : "Carton jaune chez eux",
        TypeConstat.CartonRouge => CampDe(c) == "nous" ? "Expulsion chez nous" : "Expulsion chez eux",
        TypeConstat.But => CampDe(c) == "nous" ? "But !" : "But encaissé",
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
        TypeProbleme.JoueurEnForme => "Un joueur en feu",
        TypeProbleme.FautesRepetees => "Trop de fautes",
        TypeProbleme.AdversaireDangereux => "Adversaire dangereux",
        TypeProbleme.AdversaireFragile => "Un adversaire à exploiter",
        TypeProbleme.MatchPlie => "Gestion du match",
        TypeProbleme.MatchARenverser => "Il faut réagir",
        TypeProbleme.Opportunite => "Banc de touche",
        TypeProbleme.Finition => "Finition",
        TypeProbleme.DefenseExposee => "On s'expose",
        TypeProbleme.BatailleDesDuels => "Bataille des duels",
        TypeProbleme.Indiscipline => "Trop de fautes",
        TypeProbleme.JeuImprecis => "Trop de déchet",
        TypeProbleme.EntameRatee => "Entame ratée",
        TypeProbleme.MomentDuMatch => "Moment clé",
        TypeProbleme.Superiorite => "Ils sont à dix",
        TypeProbleme.Inferiorite => "On est à dix",
        TypeProbleme.GardienDecisif => "Notre gardien nous sauve",
        TypeProbleme.JoueurAbsent => "Joueur absent",
        TypeProbleme.ErreursIndividuelles => "Joueur fébrile",
        TypeProbleme.Territoire => "Enfermés dans notre camp",
        TypeProbleme.ScoreTrompeur => "Le score trompe",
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
