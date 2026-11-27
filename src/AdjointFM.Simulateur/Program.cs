using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Detection;
using AdjointFM.Core.Diagnostics;
using AdjointFM.Core.Match;
using AdjointFM.Core.Simulation;

// Simulateur de l'adjoint, sans FM27.
//   dotnet run --project src/AdjointFM.Simulateur              -> un match commenté
//   dotnet run --project src/AdjointFM.Simulateur calibration  -> statistiques sur 500 matchs par scénario
//   dotnet run --project src/AdjointFM.Simulateur fiabilite    -> démonstration de la fiabilité seule
//   dotnet run --project src/AdjointFM.Simulateur diagnostics [minute] -> « où ça pêche » dans chaque scénario

string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "match";
switch (mode)
{
    case "calibration": Calibration(500); break;
    case "fiabilite": DemoFiabilite(); break;
    case "diagnostics": Diagnostics(args.Length > 1 ? int.Parse(args[1]) : 75); break;
    default: MatchCommente(Scenarios.RemontadeAdverse, graine: 1); break;
}

static ProfilAdjoint Adjoint(string nom, int note, DateTime arrivee, int matchs) => new()
{
    Nom = nom,
    TacticalKnowledge = note, JudgingPlayerAbility = note,
    CoachingTactical = note, CoachingTechnical = note, CoachingFitness = note,
    CoachingMental = note, ManManagement = note,
    DateArrivee = arrivee, MatchsEnsemble = matchs,
};

static void MatchCommente(ScenarioMatch scenario, ulong graine)
{
    var date = new DateTime(2027, 2, 15);
    var fiabilite = new ModeleFiabilite();
    var adjoints = new[]
    {
        Adjoint("Élite (18)", 18, new DateTime(2025, 7, 1), 90),
        Adjoint("Moyen (11)", 11, new DateTime(2025, 7, 1), 90),
        Adjoint("Faible (6)", 6, new DateTime(2025, 7, 1), 90),
    };

    Console.WriteLine($"=== {scenario.Nom} ===");
    Console.WriteLine(scenario.Description + "\n");

    var moteur = new MoteurDetection();
    var diagnostic = new MoteurDiagnostic();
    var enAttente = new List<(int Minute, ProfilAdjoint Adjoint, Constat Constat, Perception Perception)>();
    string matchId = $"demo-{graine}";

    foreach (var etat in GenerateurMatch.Jouer(scenario, graine, matchId))
    {
        var constats = moteur.Analyser(etat);

        if (etat.Minute % 5 == 0 && moteur.Bascule.DerniereMesure is { } m)
        {
            int largeur = (int)Math.Round(Math.Abs(m.Indice) * 10);
            string barre = m.Indice >= 0
                ? new string(' ', 10) + "|" + new string('█', largeur)
                : new string(' ', 10 - largeur) + new string('█', largeur) + "|";
            Console.WriteLine($"  {etat.Minute,3}'  {etat.Nous.Score}-{etat.Adversaire.Score}  " +
                              $"bascule {m.Indice,5:+0.00;-0.00}  adv. ◄{barre,-21}► nous");
        }

        foreach (var c in constats)
        {
            Console.WriteLine($"\n  ▶ CE QUI SE PASSE : {c.Resume}");
            foreach (var a in adjoints)
            {
                var p = fiabilite.Tirer(a, c.Domaine, c.Difficulte, date, GenerateurDeterministe.Graine(matchId, c.Id, a.Nom));
                if (p.Signale)
                    enAttente.Add((c.Minute + p.RetardMinutes, a, c, p));
                else
                    Console.WriteLine($"      {a.Nom,-11} ne remarque rien");
            }
        }

        // Les adjoints parlent quand leur retard est écoulé : l'analyse « où ça
        // pêche » est faite à ce moment-là, avec les données de ce moment-là.
        var quiParle = enAttente.Where(x => x.Minute <= etat.Minute).ToList();
        if (quiParle.Count > 0)
        {
            var diags = diagnostic.Analyser(moteur.Historique);
            foreach (var (_, a, c, p) in quiParle)
                Console.WriteLine($"    🗣 {etat.Minute}' {a.Nom,-11} [{p.Qualite}] {Message(c, p, diags)}");
            enAttente.RemoveAll(x => x.Minute <= etat.Minute);
        }
    }
}

// Aperçu des messages ; l'étape 4 les rendra plus naturels et plus variés.
static string Message(Constat c, Perception p, IReadOnlyList<Diagnostic> diags)
{
    string Fait() => c.Resume.Contains("— ") ? c.Resume.Substring(c.Resume.IndexOf("— ") + 2) : c.Resume;
    string FaitVague() => c.Type switch
    {
        TypeConstat.RemplacementAdverse => "Ils ont fait un changement.",
        TypeConstat.ChangementFormationAdverse => "Ils ont changé quelque chose dans leur organisation.",
        TypeConstat.ChangementAttitudeAdverse => "Ils n'ont plus la même attitude.",
        _ => c.Details.TryGetValue("sens", out var s) && s == "nous" ? "On prend le dessus." : "Le match est en train de nous échapper.",
    };
    static string Complet(Diagnostic d) => $"{d.Symptome}. {d.Cause}. → {d.Suggestions[0]}.";

    // Seuls l'attitude adverse et la bascule appellent une explication « où ça pêche ».
    bool expliquer = c.Type is TypeConstat.ChangementAttitudeAdverse or TypeConstat.Bascule;
    var problemes = diags.Where(d => d.Type != TypeProbleme.Fatigue || diags.Count == 1).ToList();

    return p.Qualite switch
    {
        QualitePerception.Parfaite or QualitePerception.JusteMaisTardive =>
            Fait() + (expliquer && problemes.Count > 0 ? "\n" + new string(' ', 34) + Complet(problemes[0]) : ""),
        QualitePerception.Vague =>
            FaitVague() + (expliquer && problemes.Count > 0 ? " " + problemes[0].Vague : ""),
        _ => // Cause secondaire : le bon constat, mais il ne pointe pas le problème principal.
            FaitVague() + (expliquer && problemes.Count > 1 ? "\n" + new string(' ', 34) + Complet(problemes[1]) : ""),
    };
}

static void Diagnostics(int minute)
{
    Console.WriteLine($"=== Diagnostics à la {minute}e minute (un match par scénario) ===\n");
    foreach (var scenario in Scenarios.Tous)
    {
        var historique = new HistoriqueMatch();
        foreach (var etat in GenerateurMatch.Jouer(scenario, 1))
        {
            historique.Ajouter(etat);
            if (etat.Minute == minute) break;
        }
        Console.WriteLine($"--- {scenario.Nom} : {scenario.Description}");
        var diags = new MoteurDiagnostic().Analyser(historique);
        if (diags.Count == 0) Console.WriteLine("    Rien à signaler.");
        foreach (var d in diags.Take(3))
        {
            Console.WriteLine($"    [{d.Gravite:0.00}] {d.Symptome}");
            Console.WriteLine($"           Cause : {d.Cause}");
            Console.WriteLine($"           À faire : {string.Join(" | ", d.Suggestions)}");
        }
        Console.WriteLine();
    }
}

static void Calibration(int nombreMatchs)
{
    Console.WriteLine($"=== Calibration : {nombreMatchs} matchs par scénario ===\n");
    foreach (var scenario in Scenarios.Tous)
    {
        var parType = new Dictionary<string, List<int>>();
        var matchsAvec = new Dictionary<string, int>();

        for (int i = 0; i < nombreMatchs; i++)
        {
            var moteur = new MoteurDetection();
            var vus = new HashSet<string>();
            foreach (var etat in GenerateurMatch.Jouer(scenario, (ulong)(i + 1) * 104729UL))
            {
                foreach (var c in moteur.Analyser(etat))
                {
                    string cle = c.Details.TryGetValue("sens", out var sens) ? $"{c.Type} ({sens})" : c.Type.ToString();
                    if (!parType.ContainsKey(cle)) parType[cle] = new List<int>();
                    parType[cle].Add(c.Minute);
                    if (vus.Add(cle)) matchsAvec[cle] = matchsAvec.TryGetValue(cle, out var n) ? n + 1 : 1;
                }
            }
        }

        Console.WriteLine($"--- {scenario.Nom} ---");
        Console.WriteLine($"    {scenario.Description}");
        if (parType.Count == 0) Console.WriteLine("    (aucun constat)");
        foreach (var (cle, minutes) in parType.OrderBy(kv => kv.Value.Min()))
        {
            minutes.Sort();
            Console.WriteLine(
                $"    {cle,-42} dans {100.0 * matchsAvec[cle] / nombreMatchs,5:0.0} % des matchs | " +
                $"{(double)minutes.Count / nombreMatchs,4:0.00} par match | minute médiane {minutes[minutes.Count / 2]}'");
        }
        Console.WriteLine();
    }
}

static void DemoFiabilite()
{
    var date = new DateTime(2027, 2, 15);
    var modele = new ModeleFiabilite();
    var adjoints = new[]
    {
        Adjoint("Élite (18), 2 saisons", 18, new DateTime(2025, 7, 1), 90),
        Adjoint("Moyen (11), 2 saisons", 11, new DateTime(2025, 7, 1), 90),
        Adjoint("Faible (6), 2 saisons", 6, new DateTime(2025, 7, 1), 90),
        Adjoint("Élite (18), arrivé il y a 10 jours", 18, date.AddDays(-10), 2),
    };
    var situations = new[]
    {
        ("Remplacement adverse", Difficulte.Evident),
        ("Passage en 4-2-3-1", Difficulte.Moyen),
        ("Adversaire plus offensif", Difficulte.Subtil),
    };

    Console.WriteLine("=== Probabilités par adjoint et par situation ===\n");
    foreach (var a in adjoints)
    {
        double niveau = ConnaissanceEquipe.Niveau(a, date);
        Console.WriteLine($"{a.Nom}  —  {ConnaissanceEquipe.Libelle(niveau)} (modif. {ConnaissanceEquipe.Modificateur(niveau):+0.0;-0.0})");
        foreach (var (nom, difficulte) in situations)
        {
            double note = modele.NoteEffective(a, Domaine.Tactique, difficulte, date);
            var p = modele.ProbabilitesPour(note);
            Console.WriteLine(
                $"  {nom,-26} note eff. {note,4:0.0} | parfaite {p.Parfaite,4:P0} | juste+retard {p.JusteMaisTardive,4:P0} " +
                $"| vague {p.Vague,4:P0} | 2e cause {p.CauseSecondaire,4:P0} | ratée {p.Ratee,4:P0}");
        }
        Console.WriteLine();
    }
}
