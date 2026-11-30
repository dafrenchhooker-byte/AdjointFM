using AdjointFM.Core.Consignes;
using AdjointFM.Core.Suivi;
using static AdjointFM.Core.ApresMatch.AdjointApresMatch;

namespace AdjointFM.Core.ApresMatch;

/// <summary>
/// Les rubriques qu'un staff professionnel couvre après chaque match, quel que soit le
/// niveau de l'adjoint : les buts, la bataille du ballon, l'efficacité adverse, les duels,
/// les joueurs passés à côté, leur homme fort, la discipline, les contres.
/// Le niveau joue sur la précision (chiffres exacts, détails) et l'audace des propositions,
/// pas sur l'essentiel : même un adjoint modeste reste un professionnel.
/// </summary>
internal static class ApresMatchPro
{
    /// <summary>Les buts du match, avec les minutes et les buteurs, et ce qu'ils racontent.</summary>
    public static ConstatApresMatch? LesButs(ResumeMatch m)
    {
        var buts = m.Faits.Where(f => f.Type == "but").ToList();
        if (buts.Count == 0)
            return m.ButsPour + m.ButsContre == 0 ? Nul0a0(m) : null;
        var pour = buts.Where(b => b.Nous).ToList();
        var contre = buts.Where(b => !b.Nous).ToList();
        string Liste(List<FaitDeMatch> l) => string.Join(", ", l.Select(b => string.IsNullOrEmpty(b.Joueur) ? $"{b.Minute}e" : $"{b.Joueur} ({b.Minute}e)"));

        var phrases = new List<string>();
        if (pour.Count > 0) phrases.Add($"Nos buts : {Liste(pour)}.");
        if (contre.Count > 0) phrases.Add($"Leurs buts : {Liste(contre)}.");

        // Ce que racontent les minutes.
        string? lecture = null;
        int tard = contre.Count(b => b.Minute >= 75);
        int tot = contre.Count(b => b.Minute <= 15);
        var apresNotreBut = contre.Where(c => pour.Any(p => c.Minute > p.Minute && c.Minute - p.Minute <= 5)).ToList();
        var avantMiTemps = contre.Where(b => b.Minute is >= 40 and <= 47).ToList();
        if (tard >= 2) lecture = $"On a encaissé {tard} buts dans le dernier quart d'heure : on a craqué physiquement ou mentalement en fin de match.";
        else if (tot >= 1 && contre.Count >= 2) lecture = "On a pris un but très tôt et on a couru après le score toute la soirée.";
        else if (apresNotreBut.Count > 0) lecture = $"On a encaissé juste après avoir marqué ({apresNotreBut[0].Minute}e) : on s'est relâchés au pire moment.";
        else if (avantMiTemps.Count > 0) lecture = $"Le but juste avant la pause ({avantMiTemps[0].Minute}e) a fait mal : c'est le moment où il faut rester concentrés.";
        else if (pour.Count >= 2 && contre.Count == 0) lecture = "Aucun but encaissé : le bloc a tenu, c'est la base de tout.";
        var multiple = contre.GroupBy(b => b.Joueur).FirstOrDefault(g => g.Key.Length > 0 && g.Count() >= 2);
        if (multiple != null) lecture = (lecture == null ? "" : lecture + " ") + $"{multiple.Key} nous a fait mal à {multiple.Count()} reprises : il fallait le surveiller de plus près.";

        bool mauvais = contre.Count > pour.Count;
        var textes = new List<string>(phrases);
        if (lecture != null) textes.Add(lecture);
        return new ConstatApresMatch
        {
            Id = "les-buts", Sorte = mauvais ? "moins" : pour.Count > contre.Count ? "plus" : "info", Libelle = "Les buts", Min = "modeste",
            Fiab = F(2, 3, 3),
            Texte = new() { ["modeste"] = textes.ToArray(), ["bon"] = textes.ToArray(), ["elite"] = textes.ToArray() },
            Preuves = buts.Select(b => new PreuveApresMatch($"{b.Minute}e · {(b.Nous ? "nous" : "eux")}", string.IsNullOrEmpty(b.Joueur) ? "but" : b.Joueur, Math.Min(1, b.Minute / 95.0))).ToList(),
            Propo = tard >= 2 ? new("Gestion du match", "Changements plus tôt et bloc plus compact après la 75e", CatalogueConsignes.Regroupement)
                  : multiple != null ? new("Préparation", $"Prévoir un marquage serré sur les joueurs du profil de {multiple.Key}") : null,
            Vague = tard >= 2 ? "Mon conseil : mieux gérer les fins de match." : null,
        };
    }

    private static ConstatApresMatch Nul0a0(ResumeMatch m) => new()
    {
        Id = "les-buts", Sorte = "info", Libelle = "Les buts", Min = "modeste", Fiab = F(2, 3, 3),
        Texte = new()
        {
            ["modeste"] = new[] { "Pas de but de part et d'autre. Il a manqué de la justesse dans les trente derniers mètres." },
            ["bon"] = new[] { $"Pas de but. On a tenté {m.StatsNous.Tirs} fois, dont {m.StatsNous.TirsCadres} cadrés : il a manqué la dernière passe." },
            ["elite"] = new[] { $"Pas de but. {m.StatsNous.Tirs} tirs, {m.StatsNous.TirsCadres} cadrés, {m.StatsNous.OccasionsFranches} occasions franches, {F2(m.StatsNous.Xg)} xG.", "Défensivement, rien à redire. Offensivement, il faut plus de monde dans la surface." },
        },
        Preuves = new() { new("Tirs cadrés", $"{m.StatsNous.TirsCadres} / {m.StatsNous.Tirs}", Taux(m.StatsNous.TirsCadres, m.StatsNous.Tirs)) },
    };

    /// <summary>Qui a eu le ballon, et pour quoi faire.</summary>
    public static ConstatApresMatch? BatailleDuBallon(ResumeMatch m)
    {
        var n = m.StatsNous; var e = m.StatsEux;
        double total = n.PossessionSecondes + e.PossessionSecondes;
        if (total <= 0)
            return null;
        double poss = n.PossessionSecondes / total;
        bool gagne = m.ButsPour > m.ButsContre;
        string texte, simple; string sorte; PropositionApresMatch? propo = null;
        if (poss < 0.45)
        {
            sorte = gagne ? "plus" : "moins";
            simple = gagne ? "On leur a laissé le ballon et ça a marché." : "On a couru après le ballon toute la soirée.";
            texte = gagne
                ? $"On n'a eu que {Pct(poss)} du ballon, et ça a suffi : le plan de les laisser venir a fonctionné."
                : $"On n'a eu que {Pct(poss)} du ballon. Avec {Pct(Taux(n.PassesReussies, n.PassesTentees))} de passes réussies, ce n'est pas la technique : on n'a jamais réussi à les priver du ballon.";
            if (!gagne) propo = new("Consigne d'équipe", "Relances GB : Ralentissez le rythme (garder le ballon plus longtemps)", CatalogueConsignes.RalentirLeRythme);
        }
        else if (poss > 0.58)
        {
            sorte = gagne ? "plus" : "surv";
            simple = gagne ? "On a confisqué le ballon, et on en a fait quelque chose." : "On a eu le ballon, mais sans les faire reculer.";
            texte = gagne
                ? $"{Pct(poss)} de possession, et on en a fait quelque chose. C'est notre identité."
                : $"{Pct(poss)} de possession pour seulement {n.OccasionsFranches} occasion{(n.OccasionsFranches > 1 ? "s" : "")} franche{(n.OccasionsFranches > 1 ? "s" : "")} : on a eu le ballon sans les mettre en danger.";
            if (!gagne) propo = new("Consigne d'équipe", "Réception des passes : Passer dans les espaces", CatalogueConsignes.PasserDansLesEspaces);
        }
        else
        {
            sorte = "info";
            simple = "La possession a été partagée.";
            texte = $"Possession partagée ({Pct(poss)}). Le match s'est joué ailleurs : dans les duels et dans les surfaces.";
        }
        return new ConstatApresMatch
        {
            Id = "ballon", Sorte = sorte, Libelle = "La bataille du ballon", Min = "modeste", Fiab = F(2, 3, 3),
            Texte = new() { ["modeste"] = new[] { simple }, ["bon"] = new[] { texte }, ["elite"] = new[] { texte } },
            Preuves = new()
            {
                new("Possession · nous", Pct(poss), poss),
                new("Passes réussies · nous / eux", $"{Pct(Taux(n.PassesReussies, n.PassesTentees))} / {Pct(Taux(e.PassesReussies, e.PassesTentees))}", Taux(n.PassesReussies, n.PassesTentees), Elite: true),
            },
            Propo = propo,
        };
    }

    /// <summary>Leur réalisme (ou le nôtre) : buts marqués face aux tirs cadrés et à l'xG.</summary>
    public static ConstatApresMatch? EfficaciteAdverse(ResumeMatch m)
    {
        var e = m.StatsEux;
        if (m.ButsContre < 2 || e.TirsCadres == 0)
            return null;
        double reussite = Taux(m.ButsContre, e.TirsCadres);
        var gardien = Nous(m).FirstOrDefault(j => j.Poste == "GB" || j.Arrets > 0);
        bool clinique = reussite >= 0.6 || m.ButsContre > e.Xg + 1;
        if (!clinique)
            return null;
        return new ConstatApresMatch
        {
            Id = "efficacite-adverse", Sorte = "moins", Libelle = "Leur réalisme", Min = "modeste", Fiab = F(2, 3, 3),
            Texte = new()
            {
                ["modeste"] = new[] { "Ils ont été très réalistes : presque chaque tir cadré a fait mouche." },
                ["bon"] = new[] { $"Ils ont marqué {m.ButsContre} fois sur {e.TirsCadres} tirs cadrés. Très réalistes." },
                ["elite"] = new[]
                {
                    $"Ils ont marqué {m.ButsContre} fois sur {e.TirsCadres} tirs cadrés ({Pct(reussite)}), pour {F2(e.Xg)} xG. Ils ont été cliniques.",
                    gardien != null ? $"{gardien.Nom} n'a fait que {gardien.Arrets} arrêt{(gardien.Arrets > 1 ? "s" : "")}. Sur les buts, ce sont surtout les situations concédées qui posent problème, plus que le gardien."
                                    : "Ce sont surtout les situations qu'on a concédées qui posent problème.",
                },
            },
            Preuves = new()
            {
                new("Buts / tirs cadrés (eux)", $"{m.ButsContre} / {e.TirsCadres}", reussite),
                new("xG (eux)", F2(e.Xg), Math.Min(1, e.Xg / 3), Elite: true),
            },
            Propo = new("Consigne d'équipe", "Pressing sur centres : Empêcher de centrer", CatalogueConsignes.EmpecherDeCentrer),
        };
    }

    public static ConstatApresMatch? Duels(ResumeMatch m)
    {
        var n = m.StatsNous; var e = m.StatsEux;
        int total = n.DuelsGagnes + e.DuelsGagnes;
        if (total < 30)
            return null;
        double part = Taux(n.DuelsGagnes, total);
        if (part is > 0.44 and < 0.56)
            return null;
        bool bien = part >= 0.56;
        var meilleur = Nous(m).OrderByDescending(j => j.DuelsGagnes).First();
        var pire = Nous(m).OrderByDescending(DuelsPerdus).First();
        return new ConstatApresMatch
        {
            Id = "duels", Sorte = bien ? "plus" : "moins", Libelle = bien ? "L'impact physique" : "Les duels", Min = "modeste", Fiab = F(2, 3, 3),
            Texte = new()
            {
                ["modeste"] = new[] { bien ? "On a gagné la bataille physique, c'est une bonne base." : "On a perdu trop de duels, ils étaient plus agressifs que nous." },
                ["bon"] = new[] { bien ? $"On a gagné la bataille des duels ({n.DuelsGagnes} contre {e.DuelsGagnes}). {meilleur.Nom} a montré l'exemple."
                                       : $"On a perdu la bataille des duels ({n.DuelsGagnes} contre {e.DuelsGagnes}). {pire.Nom} en a perdu {DuelsPerdus(pire)}." },
                ["elite"] = new[]
                {
                    bien ? $"Duels gagnés : {n.DuelsGagnes} contre {e.DuelsGagnes} ({Pct(part)}). {meilleur.Nom} en a gagné {meilleur.DuelsGagnes} à lui seul."
                         : $"Duels gagnés : {n.DuelsGagnes} contre {e.DuelsGagnes} ({Pct(part)}). {pire.Nom} en a perdu {DuelsPerdus(pire)}.",
                    bien ? "Cette agressivité, il faut la garder." : "Il faut remettre de l'impact, ou éviter les duels en jouant plus vite.",
                },
            },
            Preuves = new()
            {
                new("Duels gagnés · nous / eux", $"{n.DuelsGagnes} / {e.DuelsGagnes}", part),
                new(bien ? $"{meilleur.Nom} · duels gagnés" : $"{pire.Nom} · duels perdus", bien ? $"{meilleur.DuelsGagnes}" : $"{DuelsPerdus(pire)}", 0.7, Elite: true),
            },
            Propo = bien ? null : new("Consigne d'équipe", "En taclant : S'engager plus", CatalogueConsignes.SEngagerPlus),
        };
    }

    /// <summary>Les joueurs passés à côté (les notes les plus basses, avec la raison).</summary>
    public static ConstatApresMatch? PassesACote(ResumeMatch m)
    {
        var bas = Nous(m).Where(j => j.Fiable && j.Note < 6.5).OrderBy(j => j.Note).Take(3).ToList();
        if (bas.Count == 0)
            return null;
        string Detail(JoueurResume j) => j.Negatifs.Count > 0 ? $"{j.Nom} ({N1(j.Note)} : {string.Join(", ", j.Negatifs.Take(2))})" : $"{j.Nom} ({N1(j.Note)})";
        string noms = string.Join(" et ", bas.Select(j => j.Nom));
        return new ConstatApresMatch
        {
            Id = "passes-a-cote", Sorte = "moins", Libelle = bas.Count > 1 ? "Passés à côté" : "Passé à côté", Min = "modeste", Fiab = F(2, 3, 3),
            Texte = new()
            {
                ["modeste"] = new[] { $"{noms} {(bas.Count > 1 ? "sont passés" : "est passé")} à côté de {(bas.Count > 1 ? "leur" : "son")} match." },
                ["bon"] = new[] { $"Pas dans le coup : {string.Join(", ", bas.Select(j => $"{j.Nom} ({N1(j.Note)})"))}." },
                ["elite"] = new[] { $"Pas dans le coup : {string.Join(" ; ", bas.Select(Detail))}.", "Je propose d'en parler en tête-à-tête avant le prochain match, sans en faire une affaire publique." },
            },
            Preuves = bas.Select(j => new PreuveApresMatch($"{j.Nom} · note", N1(j.Note), j.Note / 10)).ToList(),
            Propo = new("Gestion du groupe", $"Entretien individuel avec {noms}"),
        };
    }

    public static ConstatApresMatch? LeurHommeFort(ResumeMatch m)
    {
        var j = Eux(m).Where(x => x.Fiable && x.Arrets == 0).OrderByDescending(x => x.Note).FirstOrDefault();
        if (j == null || j.Note < 7.3)
            return null;
        string fait = string.Join(", ", j.Positifs.Take(3));
        return new ConstatApresMatch
        {
            Id = "leur-homme-fort", Sorte = "info", Libelle = "Leur homme fort", Min = "modeste", Fiab = F(2, 3, 3),
            Texte = new()
            {
                ["modeste"] = new[] { $"Chez eux, {j.Nom} a été le plus dangereux." },
                ["bon"] = new[] { $"Chez eux, {j.Nom} a fait la différence ({N1(j.Note)}) : {fait}." },
                ["elite"] = new[] { $"Chez eux, {j.Nom} a fait la différence ({N1(j.Note)}) : {fait}.", "Si on les recroise, il faudra un plan spécifique pour lui." },
            },
            Preuves = new() { new($"{j.Nom} · note", N1(j.Note), j.Note / 10) },
        };
    }

    public static ConstatApresMatch? Discipline(ResumeMatch m)
    {
        var cartons = m.Faits.Where(f => f.Nous && f.Type is "jaune" or "rouge").ToList();
        int fautes = Nous(m).Sum(j => j.Fautes);
        if (cartons.Count < 2 && !cartons.Any(c => c.Type == "rouge"))
            return null;
        bool rouge = cartons.Any(c => c.Type == "rouge");
        string liste = string.Join(", ", cartons.Select(c => $"{c.Joueur} ({c.Minute}e{(c.Type == "rouge" ? ", rouge" : "")})"));
        return new ConstatApresMatch
        {
            Id = "discipline", Sorte = "moins", Libelle = "Discipline", Min = "modeste", Fiab = F(2, 3, 3),
            Texte = new()
            {
                ["modeste"] = new[] { rouge ? "Le carton rouge nous a coûté cher." : "Trop de cartons, il faut rester plus calmes." },
                ["bon"] = new[] { $"Cartons : {liste}." },
                ["elite"] = new[] { $"Cartons : {liste}, pour {fautes} fautes au total.", rouge ? "Jouer à dix change tout : il faut que ça ne se reproduise pas." : "Plusieurs joueurs sous la menace d'une suspension : à surveiller." },
            },
            Preuves = new() { new("Cartons", $"{cartons.Count}", Math.Min(1, cartons.Count / 5.0)), new("Fautes", $"{fautes}", Math.Min(1, fautes / 20.0), Elite: true) },
            Propo = new("Consigne d'équipe", "En taclant : Ne pas se jeter", CatalogueConsignes.NePasSeJeter),
        };
    }

    public static ConstatApresMatch? Contres(ResumeMatch m)
    {
        var n = m.StatsNous; var e = m.StatsEux;
        if (Math.Max(n.ContreAttaques, e.ContreAttaques) < 4 || Math.Abs(n.ContreAttaques - e.ContreAttaques) < 2)
            return null;
        bool nous = n.ContreAttaques > e.ContreAttaques;
        return new ConstatApresMatch
        {
            Id = "contres", Sorte = nous ? "plus" : "moins", Libelle = "Les transitions", Min = "modeste", Fiab = F(2, 3, 3),
            Texte = new()
            {
                ["modeste"] = new[] { nous ? "Nos contres ont fait mal." : "Ils nous ont fait mal en contre." },
                ["bon"] = new[] { nous ? $"On a lancé {n.ContreAttaques} contres, contre {e.ContreAttaques} pour eux : c'est une arme." : $"Ils ont lancé {e.ContreAttaques} contres, contre {n.ContreAttaques} pour nous : on se découvre trop à la perte du ballon." },
                ["elite"] = new[] { nous ? $"Contre-attaques : {n.ContreAttaques} pour nous, {e.ContreAttaques} pour eux. Il faut continuer à partir vite à la récupération."
                                         : $"Contre-attaques : {e.ContreAttaques} pour eux, {n.ContreAttaques} pour nous. À la perte du ballon, il faut se regrouper plus vite." },
            },
            Preuves = new() { new("Contre-attaques · nous / eux", $"{n.ContreAttaques} / {e.ContreAttaques}", Taux(n.ContreAttaques, n.ContreAttaques + e.ContreAttaques)) },
            Propo = nous ? new("Consigne d'équipe", "Transition offensive : Contre-attaque", CatalogueConsignes.ContreAttaque)
                         : new("Consigne d'équipe", "Transition défensive : Regroupement", CatalogueConsignes.Regroupement),
        };
    }
}
