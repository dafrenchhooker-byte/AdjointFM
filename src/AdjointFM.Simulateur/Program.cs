using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Detection;
using AdjointFM.Core.Diagnostics;
using AdjointFM.Core.Match;
using AdjointFM.Core.Pilotage;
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
    case "rejouer": RejouerMatchReel(args[1], exterieur: args.Length > 2 && args[2] == "exterieur", note: args.Length > 3 ? int.Parse(args[3]) : 16); break;
    // apres-match <niveau> <sortie.json|-> <fichier>|<domicile/exterieur>|<nous>|<eux>|<aaaa-mm-jj> ... (le dernier est débriefé)
    case "apres-match": ApresMatch(args[1], args[2], args.Skip(3).ToList()); break;
    case "diagnostics": Diagnostics(args.Length > 1 ? int.Parse(args[1]) : 75); break;
    default:
        // « match 1 » : scénario n°1 de Scenarios.Tous (par défaut : la remontada).
        var scenario = args.Length > 1 && int.TryParse(args[1], out int i) && i >= 0 && i < Scenarios.Tous.Count
            ? Scenarios.Tous[i] : Scenarios.RemontadeAdverse;
        MatchCommente(scenario, graine: 1);
        break;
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
    var profils = new[]
    {
        Adjoint("Élite (18)", 18, new DateTime(2025, 7, 1), 90),
        Adjoint("Moyen (11)", 11, new DateTime(2025, 7, 1), 90),
        Adjoint("Faible (6)", 6, new DateTime(2025, 7, 1), 90),
    };
    string matchId = $"demo-{graine}";
    var adjoints = profils.Select(p => new AdjointEnMatch(p, date, matchId)).ToList();

    Console.WriteLine($"=== {scenario.Nom} ===");
    Console.WriteLine(scenario.Description);
    Console.WriteLine("Trois adjoints de niveaux différents suivent le même match (sensibilité « Normal »).\n");

    foreach (var etat in GenerateurMatch.Jouer(scenario, graine, matchId))
    {
        var reactions = adjoints.Select(a => a.Minute(etat)).ToList();

        var m = adjoints[0].Detection.Bascule.DerniereMesure;
        if (etat.Minute % 5 == 0 && m != null)
        {
            int largeur = (int)Math.Round(Math.Abs(m.Indice) * 10);
            string barre = m.Indice >= 0
                ? new string(' ', 10) + "|" + new string('█', largeur)
                : new string(' ', 10 - largeur) + new string('█', largeur) + "|";
            Console.WriteLine($"  {etat.Minute,3}'  {etat.Nous.Score}-{etat.Adversaire.Score}  adv. ◄{barre,-21}► nous");
        }

        for (int i = 0; i < adjoints.Count; i++)
        {
            var r = reactions[i];
            foreach (var msg in r.Messages)
            {
                string pause = r.MettreEnPause && msg == r.Messages[0] ? "⏸ PAUSE " : "        ";
                Console.WriteLine($"\n  {pause}{etat.Minute}' {profils[i].Nom} — {msg.Titre} [{msg.Priorite}, {msg.Qualite}]");
                Console.WriteLine($"           « {msg.Texte} »");
                foreach (var sug in msg.Suggestions)
                    Console.WriteLine($"             → {sug}");
            }
        }
    }

    Console.WriteLine();
    for (int i = 0; i < adjoints.Count; i++)
        Console.WriteLine($"  {profils[i].Nom} : {adjoints[i].Journal.Count} message(s)");
}

// Rejoue un fichier enregistré par le plugin pendant un vrai match de FM27.
static void ApresMatch(string niveau, string sortie, List<string> matchs)
{
    var historique = new AdjointFM.Core.Suivi.HistoriqueMatchs();
    AdjointFM.Core.Suivi.ResumeMatch? dernier = null;
    // Les noms des fichiers récents servent aux vieux fichiers sans effectif.
    foreach (var m in matchs)
        foreach (var l in File.ReadLines(m.Split('|')[0]).Where(l => l.StartsWith("# joueur;")))
            NomsConnus.Noms[l.Split(';')[1]] = l.Split(';')[2];
    foreach (var m in matchs)
    {
        var p = m.Split('|');
        var (fin, conseils) = RejouerEnSilence(p[0], p[1] == "exterieur");
        fin = fin with { MatchId = Path.GetFileNameWithoutExtension(p[0]), Nous = fin.Nous with { Nom = p[2] }, Adversaire = fin.Adversaire with { Nom = p[3] } };
        dernier = historique.Enregistrer(fin, DateTime.Parse(p[4]), conseils, Array.Empty<string>());
    }
    var n = niveau switch { "modeste" => AdjointFM.Core.ApresMatch.NiveauAdjoint.Modeste, "bon" => AdjointFM.Core.ApresMatch.NiveauAdjoint.Bon, _ => AdjointFM.Core.ApresMatch.NiveauAdjoint.Elite };
    var d = AdjointFM.Core.ApresMatch.AdjointApresMatch.Analyser(dernier!, historique.Matchs, n);
    Console.WriteLine($"=== Débrief {d.Nous} {d.ButsPour}-{d.ButsContre} {d.Adversaire} ({d.Resultat}), adjoint {d.Niveau}, {d.MatchsCompares} match(s) comparé(s)");
    foreach (var c in d.Constats.Where(c => c.VisiblePar(n)))
    {
        string cle = d.Niveau;
        Console.WriteLine($"\n[{c.Libelle}] confiance {c.Fiab.GetValueOrDefault(cle)}");
        foreach (var t in c.Texte[cle]) Console.WriteLine($"  « {t} »");
        foreach (var pr in c.Preuves.Where(x => n == AdjointFM.Core.ApresMatch.NiveauAdjoint.Elite || !x.Elite)) Console.WriteLine($"    · {pr.L} : {pr.V}");
        if (c.Propo != null) Console.WriteLine($"  → {c.Propo.Genre} : {c.Propo.Quoi}{(c.Propo.Consigne != null ? " [applicable]" : "")}");
    }
    if (sortie != "-")
        File.WriteAllText(Path.ChangeExtension(sortie, ".historique.json"), System.Text.Json.JsonSerializer.Serialize(historique,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }));
    if (sortie != "-")
        File.WriteAllText(sortie, System.Text.Json.JsonSerializer.Serialize(d, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
}

/// <summary>Rejoue un match réel sans rien afficher : l'état final et les conseils donnés pendant le match.</summary>
static (EtatMatch Fin, List<AdjointFM.Core.Suivi.ConseilDonne> Conseils) RejouerEnSilence(string chemin, bool exterieur)
{
    var date = new DateTime(2027, 2, 15);
    var agregateur = new AdjointFM.Plugin.AgregateurCommentaire();
    var adjoint = new AdjointEnMatch(Adjoint("Adjoint", 16, new DateTime(2025, 7, 1), 90), date, "reel");
    var conseils = new List<AdjointFM.Core.Suivi.ConseilDonne>();
    var toutes = File.ReadLines(chemin).Skip(1).ToList();
    var lignes = toutes.Where(l => !l.StartsWith("#")).Select(l => l.Split(';')).ToList();
    var effectif = toutes.Where(l => l.StartsWith("# joueur;")).Select(l => l.Split(';'))
        .Select(c => new AdjointFM.Plugin.FicheEffectif(int.Parse(c[1]), c[2], int.Parse(c[3]), c[4] == "E" ? 1 : 0, c[5] == "1", c[6] == "1"))
        .ToList();
    if (effectif.Count == 0)
        effectif = lignes.SelectMany(c => c[3].Split(',').Select(int.Parse).Zip(c[4], (id, eq) => (id, eq)))
            .Where(x => x.id > 0).GroupBy(x => x.id)
            .Select(g => new AdjointFM.Plugin.FicheEffectif(g.Key, NomsConnus.Noms.GetValueOrDefault(g.Key.ToString(), $"Joueur {g.Key % 10000}"), 0, g.First().eq == 'E' ? 1 : 0, false, false))
            .ToList();
    agregateur.DefinirEffectif(effectif);
    foreach (var f in effectif) NomsConnus.Noms[f.Id.ToString()] = f.Nom;
    int buts0 = 0, buts1 = 0, minuteCourante = 0;
    void Minute(int m)
    {
        var r = adjoint.Minute(agregateur.Photo("reel", m, m.ToString(), buts0, buts1, exterieur));
        foreach (var msg in r.Messages)
            conseils.Add(new AdjointFM.Core.Suivi.ConseilDonne(msg.Minute, msg.Titre, msg.Accroche ?? msg.Texte, msg.Joueurs.FirstOrDefault()?.Nom, msg.Conseil));
    }
    foreach (var c in lignes)
    {
        int minute = int.Parse(c[0]);
        while (minuteCourante < minute) Minute(minuteCourante++);
        var ids = c[3].Split(',').Select(int.Parse).ToArray();
        var e = new AdjointFM.Plugin.EvenementBrut(int.Parse(c[1]), c[2], ids, c[4].Select(x => x == 'E').ToArray());
        agregateur.Ajouter(e, minute);
        if (c[2] == "EventGoalScored") { if (e.Equipe(0) == 1) buts1++; else buts0++; }
    }
    Minute(minuteCourante);
    return (agregateur.Photo("reel", minuteCourante, "", buts0, buts1, exterieur), conseils);
}

static void RejouerMatchReel(string chemin, bool exterieur, int note)
{
    var date = new DateTime(2027, 2, 15);
    var agregateur = new AdjointFM.Plugin.AgregateurCommentaire();
    var adjoint = new AdjointEnMatch(Adjoint($"Adjoint ({note})", note, new DateTime(2025, 7, 1), 90), date, "reel");
    var toutes = File.ReadLines(chemin).Skip(1).ToList();
    var lignes = toutes.Where(l => !l.StartsWith("#")).Select(l => l.Split(';')).ToList();
    // Les noms, si le journal les contient ; sinon « Joueur 1234 » (fin de l'identifiant).
    var effectif = toutes.Where(l => l.StartsWith("# joueur;")).Select(l => l.Split(';'))
        .Select(c => new AdjointFM.Plugin.FicheEffectif(int.Parse(c[1]), c[2], int.Parse(c[3]), c[4] == "E" ? 1 : 0, c[5] == "1", c[6] == "1"))
        .ToList();
    if (effectif.Count == 0)
        effectif = lignes.SelectMany(c => c[3].Split(',').Select(int.Parse).Zip(c[4], (id, eq) => (id, eq)))
            .Where(x => x.id > 0).GroupBy(x => x.id)
            .Select(g => new AdjointFM.Plugin.FicheEffectif(g.Key, $"Joueur {g.Key % 10000}", 0, g.First().eq == 'E' ? 1 : 0, false, false))
            .ToList();
    agregateur.DefinirEffectif(effectif);
    int buts0 = 0, buts1 = 0, minuteCourante = 0;

    void Minute(int m)
    {
        var etat = agregateur.Photo("reel", m, m.ToString(), buts0, buts1, exterieur);
        var r = adjoint.Minute(etat);
        foreach (var msg in r.Messages)
        {
            Console.WriteLine($"\n{(r.MettreEnPause && msg == r.Messages[0] ? "⏸ " : "  ")}{m}' {msg.Titre} [{msg.Priorite}, {msg.Qualite}]");
            Console.WriteLine($"     « {msg.Texte} »");
            foreach (var s in msg.Suggestions) Console.WriteLine($"       → {s}");
        }
    }

    foreach (var c in lignes)
    {
        int minute = int.Parse(c[0]);
        while (minuteCourante < minute) Minute(minuteCourante++);
        var ids = c[3].Split(',').Select(int.Parse).ToArray();
        var ext = c[4].Select(x => x == 'E').ToArray();
        var e = new AdjointFM.Plugin.EvenementBrut(int.Parse(c[1]), c[2], ids, ext);
        agregateur.Ajouter(e, minute);
        if (c[2] == "EventGoalScored") { if (e.Equipe(0) == 1) buts1++; else buts0++; }
    }
    Minute(minuteCourante);
    var fin = agregateur.Photo("reel", minuteCourante, "", buts0, buts1, exterieur);
    Console.WriteLine($"\n=== Fin : {fin.Nous.Score}-{fin.Adversaire.Score} | tirs {fin.Nous.Stats.Tirs}-{fin.Adversaire.Stats.Tirs} " +
                      $"| cadrés {fin.Nous.Stats.TirsCadres}-{fin.Adversaire.Stats.TirsCadres} | xG {fin.Nous.Stats.Xg:0.00}-{fin.Adversaire.Stats.Xg:0.00} " +
                      $"| passes {fin.Nous.Stats.PassesReussies}/{fin.Nous.Stats.PassesTentees}-{fin.Adversaire.Stats.PassesReussies}/{fin.Adversaire.Stats.PassesTentees} " +
                      $"| actions {fin.Nous.Stats.PossessionSecondes:0}-{fin.Adversaire.Stats.PossessionSecondes:0}");
    foreach (var camp in new[] { Camp.Nous, Camp.Adversaire })
        foreach (var ev in AdjointFM.Core.Suivi.Evaluateur.Equipe(fin, camp).OrderByDescending(x => x.Note))
            Console.WriteLine($"   {camp,-10} {ev.Joueur.Nom,-12} {ev.Joueur.Id,-11} {ev.NoteTexte} {(ev.Fiable ? "" : "(peu de jeu)")} + {ev.ResumePositifs(3)} | - {ev.ResumeNegatifs(3)}");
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

/// <summary>Les noms vus dans les fichiers qui en ont (pour les vieux fichiers sans effectif).</summary>
static class NomsConnus
{
    public static readonly Dictionary<string, string> Noms = new();
}
