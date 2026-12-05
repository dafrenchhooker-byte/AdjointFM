using System.Globalization;
using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Consignes;
using AdjointFM.Core.Match;
using AdjointFM.Core.Suivi;

namespace AdjointFM.Core.ApresMatch;

/// <summary>Ce que l'adjoint ose dire après le match, selon ses notes.</summary>
public enum NiveauAdjoint { Modeste, Bon, Elite }

/// <summary>Un chiffre qui appuie un constat (Part : longueur de la jauge, de 0 à 1).</summary>
public sealed record PreuveApresMatch(string L, string V, double P, bool Elite = false);

/// <summary>Ce que l'adjoint propose pour le prochain match (Consigne : applicable en match).</summary>
public sealed record PropositionApresMatch(string Genre, string Quoi, ConsigneFM? Consigne = null);

/// <summary>
/// Un constat d'après-match. Les textes sont écrits pour chaque niveau d'adjoint :
/// le modeste n'a pas de chiffres, le bon arrondit, l'élite croise les matchs.
/// Les clés (« modeste », « bon », « elite ») sont celles de la page de débrief.
/// </summary>
public sealed record ConstatApresMatch
{
    public string Id { get; init; } = "";
    /// <summary>« plus » (à reproduire), « moins » (à corriger), « surv » (à surveiller), « info » (idée).</summary>
    public string Sorte { get; init; } = "info";
    public string Libelle { get; init; } = "";
    /// <summary>Le niveau minimum pour voir ce constat (« modeste », « bon », « elite »).</summary>
    public string Min { get; init; } = "modeste";
    /// <summary>Confiance de l'adjoint par niveau : 1 impression, 2 probable, 3 sûr.</summary>
    public Dictionary<string, int> Fiab { get; init; } = new();
    public Dictionary<string, string[]> Texte { get; init; } = new();
    public List<PreuveApresMatch> Preuves { get; init; } = new();
    public PropositionApresMatch? Propo { get; init; }
    /// <summary>Ce que dit l'adjoint modeste à la place de la proposition précise.</summary>
    public string? Vague { get; init; }

    public bool VisiblePar(NiveauAdjoint n) => Rang(Min) <= (int)n;
    internal static int Rang(string niveau) => niveau switch { "modeste" => 0, "bon" => 1, _ => 2 };
}

/// <summary>Le débrief complet d'un match : tout ce qu'il faut à la page et à l'application.</summary>
public sealed record DebriefApresMatch
{
    public string MatchId { get; init; } = "";
    public string Nous { get; init; } = "";
    public string Adversaire { get; init; } = "";
    public int ButsPour { get; init; }
    public int ButsContre { get; init; }
    public string Resultat { get; init; } = "";
    public string Date { get; init; } = "";
    public string Niveau { get; init; } = "bon";
    public string NomAdjoint { get; init; } = "Adjoint";
    public List<string[]> Bandeau { get; init; } = new();
    public string Competition { get; init; } = "";
    public bool Domicile { get; init; } = true;
    public string CouleurNous { get; init; } = "";
    public string CouleurNous2 { get; init; } = "";
    public string CouleurEux { get; init; } = "";
    public string CouleurEux2 { get; init; } = "";
    public List<FaitDeMatch> Faits { get; init; } = new();
    /// <summary>Le meilleur adversaire (pour sa carte) et nos buteurs, prêts à afficher.</summary>
    public JoueurDebrief? LeurMeilleur { get; init; }
    public List<FaceAFace> FaceAFace { get; init; } = new();
    public FicheAdjoint? Adjoint { get; init; }
    /// <summary>Combien de remarques un adjoint élite aurait faites en plus de celles-ci.</summary>
    public int RemarquesManquees { get; init; }
    public List<ConstatApresMatch> Constats { get; init; } = new();
    public List<JoueurDebrief> Joueurs { get; init; } = new();
    public List<DribbleDebrief> Dribbles { get; init; } = new();
    public string LibellePrecedent { get; init; } = "";
    public int MatchsCompares { get; init; }
    /// <summary>Contre quoi on compare la note de chaque joueur (sa moyenne de la saison dans la compétition du match).</summary>
    public string LibelleSaison { get; init; } = "";
    /// <summary>Qui a gagné chaque compartiment : notre meilleur contre leur meilleur.</summary>
    public List<DuelDebrief> Duels { get; init; } = new();
    /// <summary>Ce que le centre de données de FM a montré (classement, xG, zones, passes, positions).</summary>
    public AdjointFM.Core.Centre.DonneesCentre? Centre { get; init; }
}

/// <summary>Code : poste brut (« DC », « BT »…) pour le placer sur le terrain ; Titulaire : parmi les onze les plus utilisés.</summary>
public sealed record JoueurDebrief(string Nom, string Poste, double? Avant, double Apres, string Fait,
    string Code = "", int Numero = 0, bool Titulaire = false, int Minutes = 0, string Id = "",
    double? Moyenne = null, int MatchsSaison = 0);

/// <summary>Un compartiment du match (dribbles, duels…) : le total de chaque équipe et son meilleur joueur.</summary>
public sealed record DuelDebrief(string Libelle, int TotalNous, int TotalEux,
    string NomNous, string IdNous, int Nous, string NomEux, string IdEux, int Eux);

/// <summary>Une ligne du face-à-face (comme à la télé) : valeurs brutes et texte affiché.</summary>
public sealed record FaceAFace(string Libelle, double Nous, double Eux, string TexteNous, string TexteEux);

/// <summary>L'adjoint qui parle, avec ses attributs (affichés sur sa fiche dans le débrief).</summary>
public sealed record FicheAdjoint(string Nom, string Niveau, List<string[]> Attributs);
public sealed record DribbleDebrief(string Nom, int V, bool Nous);

/// <summary>
/// L'adjoint d'après-match : il relit le dernier match et le compare aux précédents
/// (historique.json). Chaque constat s'appuie sur des chiffres du jeu ; ce qu'il voit
/// et la précision de ce qu'il dit dépendent de son niveau.
/// </summary>
public static class AdjointApresMatch
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Le niveau d'après ses attributs FM : notions tactiques, évaluation joueurs, tactique.</summary>
    public static NiveauAdjoint NiveauDe(ProfilAdjoint? profil)
    {
        if (profil == null)
            return NiveauAdjoint.Bon;
        double moyenne = (profil.TacticalKnowledge + profil.JudgingPlayerAbility + profil.CoachingTactical) / 3.0;
        return moyenne < 10 ? NiveauAdjoint.Modeste : moyenne < 16 ? NiveauAdjoint.Bon : NiveauAdjoint.Elite;
    }

    public static string Cle(NiveauAdjoint n) => n switch { NiveauAdjoint.Modeste => "modeste", NiveauAdjoint.Bon => "bon", _ => "elite" };

    public static DebriefApresMatch Analyser(ResumeMatch m, IReadOnlyList<ResumeMatch> historique, NiveauAdjoint niveau, string nomAdjoint = "Adjoint",
        ProfilAdjoint? profil = null)
    {
        // Les matchs d'avant, du plus récent au plus ancien (quatre au plus).
        var avant = historique.Where(x => x.MatchId != m.MatchId && x.Date <= m.Date)
            .OrderByDescending(x => x.Date).Take(4).ToList();
        var constats = new List<ConstatApresMatch>();
        void Ajouter(ConstatApresMatch? c) { if (c != null) constats.Add(c); }

        Ajouter(Bilan(m));
        Ajouter(ApresMatchPro.LesButs(m));
        Ajouter(HommeDuMatch(m));
        Ajouter(ApresMatchPro.BatailleDuBallon(m));
        Ajouter(ApresMatchPro.EfficaciteAdverse(m));
        Ajouter(UnContreUn(m));
        Ajouter(ApresMatchPro.Duels(m));
        Ajouter(ApresMatchPro.PassesACote(m));
        Ajouter(ApresMatchPro.LeurHommeFort(m));
        Ajouter(ApresMatchPro.Discipline(m));
        Ajouter(ApresMatchPro.Contres(m));
        Ajouter(FinDeMatch(m));
        Ajouter(ApresMatchCentre.XgParPeriode(m));
        Ajouter(ApresMatchCentre.Territoire(m));
        Ajouter(ApresMatchCentre.PlaqueTournante(m));
        Ajouter(ApresMatchCentre.Bloc(m));
        Ajouter(Finition(m, avant.FirstOrDefault()));
        foreach (var c in Recurrents(m, avant).Take(2)) constats.Add(c);
        Ajouter(Forme(m, avant));
        Ajouter(ConseilsQuiReviennent(m, avant));
        Ajouter(IdeeDeJoueur(m, avant));

        var precedent = avant.FirstOrDefault();
        return new DebriefApresMatch
        {
            MatchId = m.MatchId,
            Nous = m.Nous,
            Adversaire = m.Adversaire,
            ButsPour = m.ButsPour,
            ButsContre = m.ButsContre,
            Resultat = m.Resultat,
            Date = m.Date.ToString("d MMMM yyyy", Fr),
            Niveau = Cle(niveau),
            NomAdjoint = nomAdjoint,
            Bandeau = Bandeau(m),
            Competition = m.Competition,
            Domicile = m.Domicile,
            CouleurNous = m.CouleurNous, CouleurNous2 = m.CouleurNous2,
            CouleurEux = m.CouleurEux, CouleurEux2 = m.CouleurEux2,
            Faits = m.Faits,
            LeurMeilleur = Eux(m).Where(j => j.Fiable).OrderByDescending(j => j.Note)
                .Select(j => new JoueurDebrief(j.Nom, PosteLisible(j.Poste), null, j.Note, string.Join(", ", j.Positifs.Take(2)), j.Poste, j.Numero, true, j.Minutes, j.Id))
                .FirstOrDefault(),
            FaceAFace = FaceAFaceDe(m),
            Adjoint = profil == null ? null : new FicheAdjoint(profil.Nom, Cle(niveau), new()
            {
                new[] { "Notions tactiques", $"{profil.TacticalKnowledge}" },
                new[] { "Évaluation joueurs", $"{profil.JudgingPlayerAbility}" },
                new[] { "Tactique", $"{profil.CoachingTactical}" },
                new[] { "Préparation physique", $"{profil.CoachingFitness}" },
                new[] { "Gestion des personnes", $"{profil.ManManagement}" },
            }),
            RemarquesManquees = constats.Count(c => !c.VisiblePar(niveau)),
            Constats = constats,
            Joueurs = Vestiaire(m, precedent, Saison(m, historique)),
            Dribbles = Dribbles(m),
            LibellePrecedent = precedent == null ? "" : $"{precedent.ButsPour}-{precedent.ButsContre} contre {precedent.Adversaire}",
            MatchsCompares = avant.Count,
            LibelleSaison = LibelleSaison(m),
            Duels = DuelsDe(m),
            Centre = m.Centre,
        };
    }

    // ------------------------------------------------------------------ la saison

    /// <summary>Une saison commence le 1er juillet.</summary>
    internal static DateTime DebutSaison(DateTime d) => new(d.Month >= 7 ? d.Year : d.Year - 1, 7, 1);

    /// <summary>
    /// Les matchs d'avant, dans la même saison et la même compétition que ce match. Les vieux matchs
    /// enregistrés sans compétition comptent (c'est presque toujours le championnat).
    /// </summary>
    internal static List<ResumeMatch> Saison(ResumeMatch m, IReadOnlyList<ResumeMatch> historique)
    {
        var debut = DebutSaison(m.Date);
        return historique.Where(x => x.MatchId != m.MatchId && x.Date <= m.Date && x.Date >= debut
                && (string.IsNullOrEmpty(m.Competition) || string.IsNullOrEmpty(x.Competition) || x.Competition == m.Competition))
            .ToList();
    }

    private static string LibelleSaison(ResumeMatch m)
    {
        var debut = DebutSaison(m.Date);
        string saison = $"saison {debut.Year}-{debut.Year + 1}";
        return string.IsNullOrEmpty(m.Competition) ? $"Moyenne de la {saison}" : $"Moyenne en {m.Competition}, {saison}";
    }

    // ------------------------------------------------------------------ les duels du match

    private static List<DuelDebrief> DuelsDe(ResumeMatch m)
    {
        var liste = new List<DuelDebrief>();
        void Duel(string libelle, Func<JoueurResume, int> v)
        {
            var nous = m.Joueurs.Where(j => j.Camp == Camp.Nous).ToList();
            var eux = m.Joueurs.Where(j => j.Camp == Camp.Adversaire).ToList();
            int tn = nous.Sum(v), te = eux.Sum(v);
            if (tn + te == 0)
                return;
            var bn = nous.OrderByDescending(v).ThenByDescending(j => j.Note).FirstOrDefault();
            var be = eux.OrderByDescending(v).ThenByDescending(j => j.Note).FirstOrDefault();
            liste.Add(new DuelDebrief(libelle, tn, te,
                bn != null && v(bn) > 0 ? bn.Nom : "", bn?.Id ?? "", bn == null ? 0 : v(bn),
                be != null && v(be) > 0 ? be.Nom : "", be?.Id ?? "", be == null ? 0 : v(be)));
        }
        Duel("Dribbles réussis", j => j.DribblesReussis);
        Duel("Duels gagnés", j => j.DuelsGagnes);
        Duel("Ballons récupérés", j => j.Interceptions);
        Duel("Passes clés", j => j.PassesCles);
        Duel("Tirs cadrés", j => j.TirsCadres);
        Duel("Arrêts", j => j.Arrets);
        return liste;
    }

    // ------------------------------------------------------------------ outils

    // Minutes = 0 : durée inconnue (vieux enregistrements, simulation) ; on garde le joueur.
    private static bool AJoue(JoueurResume j) => j.Minutes >= 20 || j.Minutes == 0;
    internal static IEnumerable<JoueurResume> Nous(ResumeMatch m) => m.Joueurs.Where(j => j.Camp == Camp.Nous && AJoue(j));
    internal static IEnumerable<JoueurResume> Eux(ResumeMatch m) => m.Joueurs.Where(j => j.Camp == Camp.Adversaire && AJoue(j));
    internal static string N1(double v) => v.ToString("0.0", Fr);
    internal static string Pct(double v) => $"{Math.Round(v * 100):0} %";
    internal static double Taux(int a, int b) => b == 0 ? 0 : (double)a / b;
    private static int PassesRatees(JoueurResume j) => Math.Max(0, j.PassesTentees - j.PassesReussies);
    internal static int DuelsPerdus(JoueurResume j) => Math.Max(0, j.DuelsDisputes - j.DuelsGagnes);
    private static JoueurResume? Dans(ResumeMatch m, string id) => m.Joueurs.FirstOrDefault(j => j.Id == id && j.Camp == Camp.Nous);
    internal static Dictionary<string, int> F(int modeste, int bon, int elite) => new() { ["modeste"] = modeste, ["bon"] = bon, ["elite"] = elite };
    private static Dictionary<string, int> F(int bon, int elite) => new() { ["bon"] = bon, ["elite"] = elite };

    private static List<string[]> Bandeau(ResumeMatch m)
    {
        var n = m.StatsNous; var e = m.StatsEux;
        double poss = n.PossessionSecondes + e.PossessionSecondes > 0 ? n.PossessionSecondes / (n.PossessionSecondes + e.PossessionSecondes) : 0.5;
        return new()
        {
            new[] { $"{n.Tirs}", $"{e.Tirs}", "Tirs (nous / eux)" },
            new[] { $"{n.TirsCadres}", $"{e.TirsCadres}", "Tirs cadrés" },
            new[] { n.Xg.ToString("0.00", Fr), e.Xg.ToString("0.00", Fr), "xG" },
            new[] { Pct(poss), Pct(1 - poss), "Possession" },
            new[] { $"{n.OccasionsFranches}", $"{e.OccasionsFranches}", "Occasions franches" },
        };
    }

    private static List<FaceAFace> FaceAFaceDe(ResumeMatch m)
    {
        var n = m.StatsNous; var e = m.StatsEux;
        double poss = n.PossessionSecondes + e.PossessionSecondes > 0 ? n.PossessionSecondes / (n.PossessionSecondes + e.PossessionSecondes) : 0.5;
        var lignes = new List<FaceAFace>
        {
            new("Possession", poss, 1 - poss, Pct(poss), Pct(1 - poss)),
            new("Tirs", n.Tirs, e.Tirs, $"{n.Tirs}", $"{e.Tirs}"),
            new("Tirs cadrés", n.TirsCadres, e.TirsCadres, $"{n.TirsCadres}", $"{e.TirsCadres}"),
            new("Expected goals", n.Xg, e.Xg, n.Xg.ToString("0.00", Fr), e.Xg.ToString("0.00", Fr)),
            new("Occasions franches", n.OccasionsFranches, e.OccasionsFranches, $"{n.OccasionsFranches}", $"{e.OccasionsFranches}"),
        };
        if (n.PassesTentees + e.PassesTentees > 0)
            lignes.Add(new("Passes réussies", Taux(n.PassesReussies, n.PassesTentees), Taux(e.PassesReussies, e.PassesTentees),
                Pct(Taux(n.PassesReussies, n.PassesTentees)), Pct(Taux(e.PassesReussies, e.PassesTentees))));
        if (n.DuelsDisputes + e.DuelsDisputes > 0)
            lignes.Add(new("Duels gagnés", n.DuelsGagnes, e.DuelsGagnes, $"{n.DuelsGagnes}", $"{e.DuelsGagnes}"));
        if (n.ContreAttaques + e.ContreAttaques > 0)
            lignes.Add(new("Contre-attaques", n.ContreAttaques, e.ContreAttaques, $"{n.ContreAttaques}", $"{e.ContreAttaques}"));
        return lignes;
    }

    // ------------------------------------------------------------------ constats

    private static ConstatApresMatch Bilan(ResumeMatch m)
    {
        var n = m.StatsNous; var e = m.StatsEux;
        bool victoire = m.ButsPour > m.ButsContre, defaite = m.ButsPour < m.ButsContre;
        int ecart = Math.Abs(m.ButsPour - m.ButsContre);
        double xgN = n.Xg, xgE = e.Xg;
        // Qui a vraiment été dangereux : les occasions franches et l'xG avant le nombre de tirs.
        int dangerN = n.OccasionsFranches * 2 + (int)Math.Round(xgN * 2), dangerE = e.OccasionsFranches * 2 + (int)Math.Round(xgE * 2);
        string score = $"{m.ButsPour}-{m.ButsContre}";
        string ouverture = victoire
            ? (ecart >= 3 ? $"Coach, une démonstration contre {m.Adversaire} ({score})." : $"Coach, une victoire importante contre {m.Adversaire} ({score}).")
            : defaite
                ? (ecart >= 3 ? $"Coach, une soirée à oublier : {score} contre {m.Adversaire}." : $"Coach, la défaite contre {m.Adversaire} ({score}) laisse des regrets.")
                : $"Coach, un nul {score} contre {m.Adversaire}.";

        string lecture;
        if (defaite && n.Tirs > e.Tirs && dangerE >= dangerN)
            lecture = $"On a tiré plus qu'eux ({n.Tirs} contre {e.Tirs}), mais leurs occasions étaient bien plus nettes : {e.OccasionsFranches} occasions franches contre {n.OccasionsFranches}, {F2(xgE)} xG contre {F2(xgN)}. On a eu le volume, eux la qualité.";
        else if (defaite && dangerN > dangerE + 2)
            lecture = $"Le score est sévère : on s'est créé plus de vraies occasions ({n.OccasionsFranches} contre {e.OccasionsFranches}, {F2(xgN)} xG contre {F2(xgE)}). C'est la finition qui nous a coûté le match, pas le jeu.";
        else if (defaite)
            lecture = $"Ils ont été meilleurs, il faut le reconnaître : {e.Tirs} tirs contre {n.Tirs}, {F2(xgE)} xG contre {F2(xgN)}.";
        else if (victoire && dangerE > dangerN + 2)
            lecture = $"Soyons lucides : sur les occasions, ils méritaient mieux ({e.OccasionsFranches} occasions franches contre {n.OccasionsFranches}). On a été efficaces, pas dominants.";
        else if (victoire)
            lecture = $"Le score reflète le match : {n.Tirs} tirs contre {e.Tirs}, {n.OccasionsFranches} occasions franches contre {e.OccasionsFranches}.";
        else
            lecture = dangerN > dangerE + 1 ? $"On a eu les meilleures occasions ({n.OccasionsFranches} franches contre {e.OccasionsFranches}) : il y avait la place pour gagner."
                    : dangerE > dangerN + 1 ? $"Ils ont eu les meilleures occasions ({e.OccasionsFranches} franches contre {n.OccasionsFranches}) : le point est bon à prendre."
                    : "Un match équilibré, le nul est logique.";

        return new ConstatApresMatch
        {
            Id = "bilan", Sorte = victoire ? "plus" : defaite ? "moins" : "info", Libelle = "Le match", Min = "modeste",
            Fiab = F(2, 3, 3),
            Texte = new()
            {
                ["modeste"] = new[] { ouverture, Simplifier(lecture) },
                ["bon"] = new[] { ouverture, lecture },
                ["elite"] = new[] { ouverture, lecture },
            },
            Preuves = new()
            {
                new("Tirs · nous / eux", $"{n.Tirs} / {e.Tirs}", Taux(n.Tirs, n.Tirs + e.Tirs)),
                new("Occasions franches · nous / eux", $"{n.OccasionsFranches} / {e.OccasionsFranches}", Taux(n.OccasionsFranches, n.OccasionsFranches + e.OccasionsFranches)),
                new("xG · nous / eux", $"{F2(xgN)} / {F2(xgE)}", xgN + xgE > 0 ? xgN / (xgN + xgE) : 0.5, Elite: true),
            },
        };
    }

    private static ConstatApresMatch? HommeDuMatch(ResumeMatch m)
    {
        var j = Nous(m).Where(x => x.Fiable).OrderByDescending(x => x.Note).FirstOrDefault();
        if (j == null || j.Note < 6.9)
            return null;
        bool defaite = m.ButsPour < m.ButsContre;
        string fait = string.Join(", ", j.Positifs.Take(3));
        string titre = defaite ? "Le seul à surnager" : "Homme du match";
        return new ConstatApresMatch
        {
            Id = "homme-du-match", Sorte = "plus", Libelle = titre, Min = "modeste",
            Fiab = F(2, 3, 3),
            Texte = new()
            {
                ["modeste"] = new[] { defaite ? $"Dans la difficulté, {j.Nom} a tenu son rang ({N1(j.Note)})." : $"Mon homme du match : {j.Nom} ({N1(j.Note)}). Il faut le féliciter." },
                ["bon"] = new[] { (defaite ? $"Dans la difficulté, {j.Nom} a tenu son rang : {N1(j.Note)}. " : $"Mon homme du match : {j.Nom}, {N1(j.Note)}. ") + $"{Majuscule(fait)}." },
                ["elite"] = new[]
                {
                    (defaite ? $"Dans la difficulté, {j.Nom} a tenu son rang : {N1(j.Note)} ({fait})." : $"Mon homme du match : {j.Nom}, {N1(j.Note)} ({fait})."),
                    defaite ? "Il faut le lui dire : c'est sur ce genre de joueur qu'on reconstruit après une défaite." : "Un mot devant le groupe ne serait pas de trop : ça entretient la dynamique.",
                },
            },
            Preuves = new() { new($"{j.Nom} · note de l'adjoint", N1(j.Note), j.Note / 10) },
            Propo = new("Gestion du groupe", defaite ? $"Rassurer et responsabiliser {j.Nom}" : $"Féliciter {j.Nom} devant le groupe"),
            Vague = defaite ? "Mon conseil : s'appuyer sur lui." : "Mon conseil : le féliciter.",
        };
    }

    private static ConstatApresMatch? UnContreUn(ResumeMatch m)
    {
        var top = Nous(m).OrderByDescending(j => j.DribblesReussis).Take(3).ToList();
        int total = top.Sum(j => j.DribblesReussis);
        var leurs = Eux(m).OrderByDescending(j => j.DribblesReussis).Take(3).ToList();
        int totalEux = leurs.Sum(j => j.DribblesReussis);
        if (top.Count < 3 || total < 15 || total < totalEux * 1.4)
            return null;
        var faille = Eux(m).Where(j => j.Arrets == 0).OrderByDescending(DuelsPerdus).FirstOrDefault();
        string noms = $"{top[0].Nom}, {top[1].Nom} et {top[2].Nom}";
        var textesElite = new List<string> { $"On les a battus en un contre un : {total} dribbles réussis pour {noms}, contre {totalEux} pour leurs trois meilleurs." };
        var preuves = new List<PreuveApresMatch>
        {
            new($"Dribbles réussis · {noms}", $"{total}", 1),
            new("Dribbles réussis · leurs trois meilleurs", $"{totalEux}", Taux(totalEux, total)),
        };
        if (faille != null && DuelsPerdus(faille) >= 8)
        {
            textesElite.Add($"Et ce n'est pas un hasard : {faille.Nom} a perdu {DuelsPerdus(faille)} duels. On a trouvé la faille et on l'a usée.");
            preuves.Add(new($"Duels perdus · {faille.Nom} (eux)", $"{DuelsPerdus(faille)}", Math.Min(1, DuelsPerdus(faille) / 15.0), Elite: true));
        }
        return new ConstatApresMatch
        {
            Id = "un-contre-un", Sorte = "plus", Libelle = "À reproduire", Min = "modeste",
            Fiab = F(2, 3, 3),
            Texte = new()
            {
                ["modeste"] = new[] { "Nos joueurs offensifs les ont fait tourner en bourrique balle au pied, il faut continuer comme ça." },
                ["bon"] = new[] { $"On les a battus en un contre un : {noms} ont réussi à eux trois environ {Math.Round(total / 5.0) * 5} dribbles." },
                ["elite"] = textesElite.ToArray(),
            },
            Preuves = preuves,
            Propo = new("Consigne d'équipe", "Dribbles : Encourager", CatalogueConsignes.DribblesEncourager),
            Vague = "Mon conseil : continuer à provoquer.",
        };
    }

    private static readonly string[] TitresDeFin = { "Le match bascule", "Moment clé", "On s'expose", "Ils jouent dans notre dos" };

    private static ConstatApresMatch? FinDeMatch(ResumeMatch m)
    {
        var alertes = m.Conseils.Where(c => c.Minute >= 75 && TitresDeFin.Any(t => c.Titre.StartsWith(t))).ToList();
        if (alertes.Count == 0)
            return null;
        var premiere = alertes.First();
        return new ConstatApresMatch
        {
            Id = "fin-de-match", Sorte = "moins", Libelle = "À corriger", Min = "modeste",
            Fiab = F(1, 3, 3),
            Texte = new()
            {
                ["modeste"] = new[] { "On a un peu subi en fin de match, il faudra mieux gérer." },
                ["bon"] = new[] { $"Attention à la fin de match : à partir de la {premiere.Minute}e, ils ont repris le dessus." },
                ["elite"] = new[]
                {
                    $"Attention à nos fins de match. À la {premiere.Minute}e, je t'ai prévenu : « {Raccourcir(premiere.Texte)} »",
                    "Quand on mène après la 80e, je propose de se regrouper à la perte du ballon plutôt que de chercher le but de trop.",
                },
            },
            Preuves = alertes.Take(3).Select(a => new PreuveApresMatch($"{a.Minute}e · {a.Titre}", a.Joueur ?? "", Math.Min(1, a.Minute / 95.0))).ToList(),
            Propo = new("Plan de fin de match", "Si on mène après la 80e : Transition défensive : Regroupement", CatalogueConsignes.Regroupement),
            Vague = "Mon conseil : rester concentrés jusqu'au bout.",
        };
    }

    private static ConstatApresMatch? Finition(ResumeMatch m, ResumeMatch? avant)
    {
        var n = m.StatsNous;
        if (n.Tirs < 8)
            return null;
        double taux = Taux(n.TirsCadres, n.Tirs);
        if (avant != null && avant.StatsNous.Tirs >= 8)
        {
            double tauxAvant = Taux(avant.StatsNous.TirsCadres, avant.StatsNous.Tirs);
            bool mieux = taux >= tauxAvant + 0.15, moins = taux <= tauxAvant - 0.15;
            if (!mieux && !moins)
                return null;
            return new ConstatApresMatch
            {
                Id = "finition", Sorte = mieux ? "plus" : "moins", Libelle = mieux ? "Progrès" : "À corriger", Min = "bon",
                Fiab = F(2, 3),
                Texte = new()
                {
                    ["bon"] = new[] { mieux ? "Devant le but, c'est beaucoup mieux que la dernière fois : on a cadré bien plus de frappes."
                                            : "Devant le but, on a reculé par rapport au match d'avant : trop de frappes à côté." },
                    ["elite"] = new[]
                    {
                        $"Devant le but : {n.TirsCadres} tirs cadrés sur {n.Tirs} ({Pct(taux)}), contre {avant.StatsNous.TirsCadres} sur {avant.StatsNous.Tirs} ({Pct(tauxAvant)}) au match d'avant.",
                        mieux ? "Je ne changerais rien à notre façon de finir." : "On frappe trop vite. Je propose d'entrer dans la surface avant de tirer.",
                    },
                },
                Preuves = new()
                {
                    new("Tirs cadrés · ce match", $"{n.TirsCadres} / {n.Tirs}", taux),
                    new("Tirs cadrés · match d'avant", $"{avant.StatsNous.TirsCadres} / {avant.StatsNous.Tirs}", tauxAvant),
                },
                Propo = mieux ? new("Rien à changer", "Garder la même approche devant le but")
                              : new("Consigne d'équipe", "Patience : Jouer le ballon dans la surface", CatalogueConsignes.JouerDansLaSurface),
            };
        }
        if (taux > 0.3)
            return null;
        return new ConstatApresMatch
        {
            Id = "finition", Sorte = "moins", Libelle = "À corriger", Min = "bon", Fiab = F(2, 3),
            Texte = new()
            {
                ["bon"] = new[] { "On a beaucoup tiré, mais trop à côté." },
                ["elite"] = new[] { $"{n.TirsCadres} tirs cadrés sur {n.Tirs} ({Pct(taux)}) : on frappe trop vite, souvent de loin.", "Je propose d'entrer dans la surface avant de tirer." },
            },
            Preuves = new() { new("Tirs cadrés", $"{n.TirsCadres} / {n.Tirs}", taux) },
            Propo = new("Consigne d'équipe", "Patience : Jouer le ballon dans la surface", CatalogueConsignes.JouerDansLaSurface),
        };
    }

    /// <summary>Un défaut qui revient d'un match à l'autre chez le même joueur.</summary>
    private static IEnumerable<ConstatApresMatch> Recurrents(ResumeMatch m, List<ResumeMatch> avant)
    {
        var precedent = avant.FirstOrDefault();
        if (precedent == null)
            yield break;
        foreach (var j in Nous(m))
        {
            var p = Dans(precedent, j.Id);
            if (p == null || !AJoue(p))
                continue;
            if (PassesRatees(j) >= 5 && PassesRatees(p) >= 5)
                yield return Recurrent(j, "passes", "rate trop de passes", PassesRatees(p), PassesRatees(j),
                    "Passes ratées", ConsignesJoueur.MoinsDeRisques(j.Id, j.Nom), "Je ne veux pas lui enlever son jeu. Je propose seulement qu'il prenne moins de risques à la passe.");
            else if (j.Fautes >= 3 && p.Fautes >= 3)
                yield return Recurrent(j, "fautes", "fait trop de fautes", p.Fautes, j.Fautes,
                    "Fautes", ConsignesJoueur.TaclerMoins(j.Id, j.Nom), "Un carton finira par tomber au mauvais moment. Je propose qu'il tacle moins.");
            else if (DuelsPerdus(j) >= 6 && DuelsPerdus(p) >= 6)
                yield return Recurrent(j, "duels", "perd beaucoup de duels", DuelsPerdus(p), DuelsPerdus(j),
                    "Duels perdus", null, "Ce n'est peut-être pas son point fort : il faut éviter de l'exposer dans les duels.");
        }
    }

    private static ConstatApresMatch Recurrent(JoueurResume j, string cle, string defaut, int avant, int maintenant,
        string libelle, ConsigneFM? consigne, string proposition) => new()
    {
        Id = $"recurrent-{cle}-{j.Id}", Sorte = "surv", Libelle = "Revient souvent", Min = "bon", Fiab = F(2, 3),
        Texte = new()
        {
            ["bon"] = new[] { $"{j.Nom} {defaut}, et ce n'est pas la première fois." },
            ["elite"] = new[] { $"{j.Nom}, deux matchs de suite : {libelle.ToLowerInvariant()}, {avant} au match d'avant et {maintenant} cette fois.", proposition },
        },
        Preuves = new()
        {
            new($"{libelle} · match d'avant", $"{avant}", Math.Min(1, avant / 12.0)),
            new($"{libelle} · ce match", $"{maintenant}", Math.Min(1, maintenant / 12.0)),
            new($"{j.Nom} · note de l'adjoint", N1(j.Note), j.Note / 10, Elite: true),
        },
        Propo = consigne != null ? new("Consigne individuelle", consigne.Libelle, consigne) : new("Vigilance", $"{j.Nom} : {proposition.Split(':')[0]}"),
    };

    private static ConstatApresMatch? Forme(ResumeMatch m, List<ResumeMatch> avant)
    {
        var evolutions = Nous(m).Where(j => j.Fiable)
            .Select(j => (J: j, Avant: avant.Select(a => Dans(a, j.Id)).Where(p => p != null && AJoue(p) && p.Fiable).Select(p => p!.Note).ToList()))
            .Where(x => x.Avant.Count > 0)
            .Select(x => (x.J, Moyenne: x.Avant.Average(), Matchs: x.Avant.Count))
            .ToList();
        if (evolutions.Count == 0)
            return null;
        var chute = evolutions.OrderBy(x => x.J.Note - x.Moyenne).First();
        if (chute.J.Note - chute.Moyenne > -0.5 || chute.J.Note >= 6.9)
            return null;
        var j = chute.J;
        return new ConstatApresMatch
        {
            Id = $"forme-{j.Id}", Sorte = "surv", Libelle = "À surveiller", Min = "bon", Fiab = F(2, 3),
            Texte = new()
            {
                ["bon"] = new[] { $"{j.Nom} n'était pas dans son meilleur jour, en dessous de ses matchs précédents." },
                ["elite"] = new[]
                {
                    $"{j.Nom} est passé de {N1(chute.Moyenne)} de moyenne sur {(chute.Matchs > 1 ? $"ses {chute.Matchs} derniers matchs" : "son dernier match")} à {N1(j.Note)}." +
                    (j.CartonJaune ? " Avec un carton en plus." : ""),
                    "Un match ne suffit pas pour conclure. Je le garde à l'œil, et je propose de lui parler avant le prochain match.",
                },
            },
            Preuves = new()
            {
                new($"{j.Nom} · moyenne d'avant", N1(chute.Moyenne), chute.Moyenne / 10),
                new($"{j.Nom} · ce match", N1(j.Note), j.Note / 10),
            },
            Propo = new("Gestion du groupe", $"Parler à {j.Nom} avant le prochain match"),
        };
    }

    private static readonly Dictionary<string, (string Quoi, ConsigneFM? Consigne)> ReponsesAuxRecurrences = new()
    {
        ["Joueur absent"] = ("Premiers changements vers la 70e", null),
        ["Trop de fautes"] = ("En taclant : Ne pas se jeter", CatalogueConsignes.NePasSeJeter),
        ["Risque d'expulsion"] = ("En taclant : Ne pas se jeter", CatalogueConsignes.NePasSeJeter),
        ["Ils jouent dans notre dos"] = ("Ligne défensive : Rester plus bas", CatalogueConsignes.LigneResterPlusBas),
        ["On s'expose"] = ("Transition défensive : Regroupement", CatalogueConsignes.Regroupement),
        ["Domination stérile"] = ("Réception des passes : Passer dans les espaces", CatalogueConsignes.PasserDansLesEspaces),
        ["Trop de déchet"] = ("Réception des passes : Passer dans les pieds", CatalogueConsignes.PasserDansLesPieds),
        ["Bataille des duels"] = ("En taclant : S'engager plus", CatalogueConsignes.SEngagerPlus),
        ["Finition"] = ("Patience : Jouer le ballon dans la surface", CatalogueConsignes.JouerDansLaSurface),
    };

    /// <summary>Un conseil donné en match qui revient d'un match à l'autre : il faut le régler à la base.</summary>
    private static ConstatApresMatch? ConseilsQuiReviennent(ResumeMatch m, List<ResumeMatch> avant)
    {
        var matchs = new[] { m }.Concat(avant).ToList();
        var recurrence = ReponsesAuxRecurrences.Keys
            .Select(t => (Titre: t, Fois: matchs.Sum(x => x.Conseils.Count(c => c.Titre.StartsWith(t))), Matchs: matchs.Count(x => x.Conseils.Any(c => c.Titre.StartsWith(t)))))
            .Where(x => x.Fois >= 3 && (x.Matchs >= 2 || x.Fois >= 4))
            .OrderByDescending(x => x.Fois)
            .FirstOrDefault();
        if (recurrence.Titre == null)
            return null;
        var reponse = ReponsesAuxRecurrences[recurrence.Titre];
        var exemples = matchs.SelectMany(x => x.Conseils.Where(c => c.Titre.StartsWith(recurrence.Titre))).Take(4).ToList();
        string qui = string.Join(", ", exemples.Select(e => e.Joueur).Where(n => n != null).Distinct().Take(4));
        return new ConstatApresMatch
        {
            Id = $"recurrence-{recurrence.Titre}", Sorte = "surv", Libelle = "Revient souvent", Min = "bon", Fiab = F(1, 3),
            Texte = new()
            {
                ["bon"] = new[] { $"J'ai l'impression de te répéter souvent la même chose en match : « {recurrence.Titre} »." },
                ["elite"] = new[]
                {
                    $"En {matchs.Count} match{(matchs.Count > 1 ? "s" : "")}, je t'ai signalé « {recurrence.Titre} » {recurrence.Fois} fois" +
                    (qui.Length > 0 ? $" ({qui})." : "."),
                    $"Plutôt que de corriger en cours de match, je propose de le régler dès le départ : {Minuscule(reponse.Quoi)}.",
                },
            },
            Preuves = new()
            {
                new($"« {recurrence.Titre} » signalé en match", $"{recurrence.Fois} fois", Math.Min(1, recurrence.Fois / 6.0)),
                new("Minute moyenne", $"{Math.Round(exemples.Average(e => e.Minute))}e", Math.Min(1, exemples.Average(e => e.Minute) / 95), Elite: true),
            },
            Propo = new(reponse.Consigne != null ? "Consigne d'équipe" : "Gestion du match", reponse.Quoi, reponse.Consigne),
        };
    }

    /// <summary>L'élite ose : un titulaire qui coince sur plusieurs matchs, et une alternative qui a bien joué.</summary>
    private static ConstatApresMatch? IdeeDeJoueur(ResumeMatch m, List<ResumeMatch> avant)
    {
        if (avant.Count == 0)
            return null;
        var matchs = new[] { m }.Concat(avant).ToList();
        var titulaires = Nous(m).Where(j => j.Minutes >= 60 && j.Poste != "GB")
            .Select(j => (J: j, Notes: matchs.Select(x => Dans(x, j.Id)).Where(p => p != null && p.Minutes >= 45).Select(p => p!.Note).ToList()))
            .Where(x => x.Notes.Count >= 2)
            .Select(x => (x.J, Moyenne: x.Notes.Average(), x.Notes))
            .Where(x => x.Moyenne < 6.8)
            .OrderBy(x => x.Moyenne)
            .ToList();
        if (titulaires.Count == 0)
            return null;
        var cible = titulaires[0];
        // Une alternative : quelqu'un du même poste, entré en jeu ou titulaire ailleurs, qui a mieux joué.
        var alternative = matchs.SelectMany(x => x.Joueurs.Where(j => j.Camp == Camp.Nous && j.Id != cible.J.Id && j.Fiable
                                                                   && j.Poste.Length > 0 && j.Poste == cible.J.Poste))
            .GroupBy(j => j.Id)
            .Select(g => (J: g.Last(), Moyenne: g.Average(j => j.Note)))
            .Where(x => x.Moyenne >= cible.Moyenne + 0.4 && !Nous(m).Any(n => n.Id == x.J.Id && n.Minutes >= 60))
            .OrderByDescending(x => x.Moyenne)
            .FirstOrDefault();
        string notes = string.Join(" puis ", cible.Notes.AsEnumerable().Reverse().Select(N1));
        return new ConstatApresMatch
        {
            Id = $"idee-joueur-{cible.J.Id}", Sorte = "info", Libelle = "Idée de joueur", Min = "elite", Fiab = new() { ["elite"] = 2 },
            Texte = new()
            {
                ["elite"] = new[]
                {
                    $"Une idée, pas une certitude. {cible.J.Nom} coince depuis {cible.Notes.Count} matchs : {notes}." +
                    (cible.J.Negatifs.Count > 0 ? $" Cette fois : {string.Join(", ", cible.J.Negatifs.Take(2))}." : ""),
                    alternative.J != null
                        ? $"{alternative.J.Nom} a joué au même poste avec {N1(alternative.Moyenne)} de moyenne. Je lui donnerais sa chance au prochain match."
                        : "Je n'ai pas d'alternative évidente au même poste. Je propose de le reposer si le calendrier est chargé.",
                },
            },
            Preuves = new List<PreuveApresMatch>
            {
                new($"{cible.J.Nom} · moyenne sur {cible.Notes.Count} matchs", N1(cible.Moyenne), cible.Moyenne / 10),
            }.Concat(alternative.J != null ? new[] { new PreuveApresMatch($"{alternative.J.Nom} · moyenne", N1(alternative.Moyenne), alternative.Moyenne / 10) } : Array.Empty<PreuveApresMatch>()).ToList(),
            Propo = alternative.J != null
                ? new("Changement de joueur (option)", $"{alternative.J.Nom} titulaire à la place de {cible.J.Nom}")
                : new("Gestion de l'effectif (option)", $"Reposer {cible.J.Nom} si le calendrier est chargé"),
        };
    }

    // ------------------------------------------------------------------ dossiers

    private static List<JoueurDebrief> Vestiaire(ResumeMatch m, ResumeMatch? avant, List<ResumeMatch> saison)
    {
        // Les onze qui ont le plus joué (pour le terrain).
        var titulaires = Nous(m).OrderByDescending(j => j.Minutes).ThenByDescending(j => j.Poste == "GB").Take(11).Select(j => j.Id).ToHashSet();
        return Nous(m).OrderByDescending(j => j.Note)
            .Select(j =>
            {
                var p = avant == null ? null : Dans(avant, j.Id);
                string fait = string.Join(", ", j.Positifs.Take(2));
                if (j.Negatifs.Count > 0) fait += (fait.Length > 0 ? " · " : "") + string.Join(", ", j.Negatifs.Take(2));
                var notes = saison.Select(x => Dans(x, j.Id)).Where(x => x != null && AJoue(x) && x.Note > 0).Select(x => x!.Note).ToList();
                return new JoueurDebrief(j.Nom, PosteLisible(j.Poste), p != null && AJoue(p) ? p.Note : null, j.Note, fait,
                    j.Poste, j.Numero, titulaires.Contains(j.Id), j.Minutes, j.Id,
                    notes.Count > 0 ? Math.Round(notes.Average(), 2) : null, notes.Count);
            })
            .ToList();
    }

    private static List<DribbleDebrief> Dribbles(ResumeMatch m) =>
        m.Joueurs.Where(j => j.DribblesReussis > 0).OrderByDescending(j => j.DribblesReussis).Take(6)
            .Select(j => new DribbleDebrief(j.Nom, j.DribblesReussis, j.Camp == Camp.Nous)).ToList();

    private static string PosteLisible(string p) => p switch
    {
        "GB" => "GB", "DC" => "D (C)", "DD" => "D (D)", "DG" => "D (G)", "DLD" => "DL (D)", "DLG" => "DL (G)",
        "MDC" => "MDC", "MC" => "M (C)", "MD" => "M (D)", "MG" => "M (G)", "AD" => "MO (D)", "AG" => "MO (G)",
        "MO" => "MO (C)", "BT" => "BT (C)", _ => "—",
    };

    internal static string F2(double v) => v.ToString("0.00", Fr);

    /// <summary>L'adjoint modeste dit la même chose, avec moins de chiffres (on garde la première phrase).</summary>
    private static string Simplifier(string lecture)
    {
        int deuxPoints = lecture.IndexOf(" : ", StringComparison.Ordinal);
        int parenthese = lecture.IndexOf(" (", StringComparison.Ordinal);
        int coupe = new[] { deuxPoints, parenthese }.Where(i => i > 20).DefaultIfEmpty(-1).Min();
        return coupe > 0 ? lecture[..coupe] + "." : lecture;
    }

    private static string Majuscule(string s) => s.Length == 0 ? s : char.ToUpper(s[0], Fr) + s[1..];
    private static string Minuscule(string s) => s.Length == 0 ? s : char.ToLower(s[0], Fr) + s[1..];
    private static string Raccourcir(string s) => s.Length <= 140 ? s : s[..137] + "…";
}
