using AdjointFM.Core.Adjoint;

// Simulateur : montre comment 3 adjoints de niveaux différents perçoivent
// les mêmes situations, sans avoir besoin de FM27.

var aujourdhui = new DateTime(2027, 2, 15);
var modele = new ModeleFiabilite();

ProfilAdjoint Adjoint(string nom, int note, DateTime arrivee, int matchs) => new()
{
    Nom = nom,
    TacticalKnowledge = note, JudgingPlayerAbility = note,
    CoachingTactical = note, CoachingTechnical = note, CoachingFitness = note,
    CoachingMental = note, ManManagement = note,
    DateArrivee = arrivee, MatchsEnsemble = matchs,
};

var adjoints = new[]
{
    Adjoint("Élite (18), 2 saisons", 18, new DateTime(2025, 7, 1), 90),
    Adjoint("Moyen (11), 2 saisons", 11, new DateTime(2025, 7, 1), 90),
    Adjoint("Faible (6), 2 saisons", 6, new DateTime(2025, 7, 1), 90),
    Adjoint("Élite (18), arrivé il y a 10 jours", 18, aujourdhui.AddDays(-10), 2),
};

var situations = new[]
{
    (Nom: "Remplacement adverse", Domaine.Tactique, Difficulte.Evident),
    (Nom: "Passage en 4-2-3-1", Domaine.Tactique, Difficulte.Moyen),
    (Nom: "Adversaire plus offensif", Domaine.Tactique, Difficulte.Subtil),
};

Console.WriteLine("=== Probabilités par adjoint et par situation ===\n");
foreach (var a in adjoints)
{
    double niveau = ConnaissanceEquipe.Niveau(a, aujourdhui);
    Console.WriteLine($"{a.Nom}  —  {ConnaissanceEquipe.Libelle(niveau)} (modif. {ConnaissanceEquipe.Modificateur(niveau):+0.0;-0.0})");
    foreach (var (nom, domaine, difficulte) in situations)
    {
        double note = modele.NoteEffective(a, domaine, difficulte, aujourdhui);
        var p = modele.ProbabilitesPour(note);
        Console.WriteLine(
            $"  {nom,-26} note eff. {note,4:0.0} | parfaite {p.Parfaite,4:P0} | juste+retard {p.JusteMaisTardive,4:P0} " +
            $"| vague {p.Vague,4:P0} | 2e cause {p.CauseSecondaire,4:P0} | ratée {p.Ratee,4:P0}");
    }
    Console.WriteLine();
}

Console.WriteLine("=== 58' : l'adversaire passe en 4-2-3-1 avec un ailier rapide à droite ===");
Console.WriteLine("    (5 matchs différents par adjoint, chaque match a sa propre graine)\n");

string Message(QualitePerception q) => q switch
{
    QualitePerception.Parfaite or QualitePerception.JusteMaisTardive =>
        "« Ils sont en 4-2-3-1, Silva est à droite et a déjà gagné 2 duels contre Dupont. »",
    QualitePerception.Vague => "« Ils ont changé quelque chose, on souffre sur la gauche. »",
    QualitePerception.CauseSecondaire => "« Notre milieu gauche ne couvre pas assez, il faut qu'il redescende. »",
    _ => "(ne remarque rien)",
};

foreach (var a in adjoints)
{
    Console.WriteLine(a.Nom);
    for (int match = 1; match <= 5; match++)
    {
        ulong graine = GenerateurDeterministe.Graine($"match-{match}", "58-changement-formation");
        var perc = modele.Tirer(a, Domaine.Tactique, Difficulte.Moyen, aujourdhui, graine);
        string quand = perc.Signale ? $"{58 + perc.RetardMinutes}'" : " — ";
        Console.WriteLine($"  Match {match} : {quand,4} {perc.Qualite,-17} {Message(perc.Qualite)}");
    }
    Console.WriteLine();
}
