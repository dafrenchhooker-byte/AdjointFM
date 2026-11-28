using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Match;

namespace AdjointFM.Core.Simulation;

/// <summary>
/// Comment une équipe joue pendant une période. Le générateur en tire des
/// statistiques minute par minute, avec du hasard, comme dans un vrai match.
/// </summary>
public sealed record ProfilJeu
{
    public double TirsParMinute { get; init; } = 0.13;     // ≈ 12 tirs par match
    public double XgParTir { get; init; } = 0.10;
    public double EntreesParMinute { get; init; } = 0.45;  // entrées dans le dernier tiers
    public double PoidsPossession { get; init; } = 1.0;
    public double ForceDuels { get; init; } = 1.0;

    /// <summary>Par où l'équipe attaque (vu par elle : sa gauche, l'axe, sa droite).</summary>
    public ParCouloir RepartitionAttaques { get; init; } = new(0.35, 0.30, 0.35);

    public double PassesParMinute { get; init; } = 5.0;
    public double ReussitePasses { get; init; } = 0.82;
    public double PassesDansLeDosParMinute { get; init; } = 0.05;
    public double PressingsParMinute { get; init; } = 1.5;
    public double ReussitePressing { get; init; } = 0.30;
    public double ReceptionsEntreLignesParMinute { get; init; } = 0.2;

    /// <summary>Poste qui reçoit la plupart des ballons entre les lignes (par exemple « MC1 »).</summary>
    public string? ReceveurPrincipal { get; init; }

    /// <summary>Multiplicateur de fatigue (1 = normal).</summary>
    public double Usure { get; init; } = 1.0;

    /// <summary>Forme du jour par poste (1 = normal, 2 = intenable, 0.5 = à côté de la plaque).</summary>
    public IReadOnlyDictionary<string, double> FormeParPoste { get; init; } = new Dictionary<string, double>();

    public double Forme(string poste) => FormeParPoste.TryGetValue(poste, out var f) ? f : 1.0;

    public double LigneDefensive { get; init; } = 38;      // mètres depuis son but
    public double Pressing { get; init; } = 45;            // mètres depuis son but
    public double JoueursProjetes { get; init; } = 4.0;
}

public abstract record ActionScenario(int Minute);

/// <summary>Une équipe change sa façon de jouer (attitude, domination…).</summary>
public sealed record ChangerProfil(int Minute, Camp Camp, Func<ProfilJeu, ProfilJeu> Modification) : ActionScenario(Minute);

public sealed record ChangerFormation(int Minute, Camp Camp, string Formation) : ActionScenario(Minute);

/// <param name="PosteSortant">Poste du joueur qui sort (« AD », « MC1 »…).</param>
/// <param name="PosteEntrant">Poste du joueur qui entre (par défaut : le même).</param>
public sealed record Remplacer(int Minute, Camp Camp, string PosteSortant, string NomEntrant, string? PosteEntrant = null)
    : ActionScenario(Minute);

public sealed record Marquer(int Minute, Camp Camp) : ActionScenario(Minute);

/// <summary>Carton jaune pour le joueur à ce poste.</summary>
public sealed record Avertir(int Minute, Camp Camp, string Poste) : ActionScenario(Minute);

public sealed record ScenarioMatch
{
    public string Nom { get; init; } = "";
    public string Description { get; init; } = "";
    public int Duree { get; init; } = 90;

    public string NomNous { get; init; } = "Nous";
    public string NomAdversaire { get; init; } = "Adversaire";
    public string FormationNous { get; init; } = "4-4-2";
    public string FormationAdversaire { get; init; } = "4-4-2";
    public ProfilJeu ProfilNous { get; init; } = new();
    public ProfilJeu ProfilAdversaire { get; init; } = new();
    public IReadOnlyList<ActionScenario> Actions { get; init; } = Array.Empty<ActionScenario>();

    /// <summary>Bruit minute par minute sur le comportement observé (écart-type).</summary>
    public double BruitLigne { get; init; } = 3.0;
    public double BruitPressing { get; init; } = 3.0;
    public double BruitProjetes { get; init; } = 0.6;
}

public static class GenerateurMatch
{
    /// <summary>Postes de la composition de départ (le chiffre distingue deux joueurs au même poste).</summary>
    public static IReadOnlyList<string> PostesDeDepart { get; } =
        new[] { "GB", "DD", "DC1", "DC2", "DG", "MDC", "MC1", "MC2", "AD", "AG", "BU" };

    private static readonly string[] NomsNous =
        { "Leroy", "Martin", "Dubois", "Moreau", "Dupont", "Girard", "Bonnet", "Lambert", "Faure", "Rousseau", "Mercier" };

    private static readonly string[] NomsAdversaire =
        { "Costa", "Ruiz", "Navarro", "Molina", "Ortega", "Delgado", "Castro", "Vidal", "Romero", "Herrera", "Iglesias" };

    /// <summary>Joue le scénario et renvoie un état par minute (de 0 à la durée).</summary>
    public static IEnumerable<EtatMatch> Jouer(ScenarioMatch s, ulong graine, string matchId = "simulation")
    {
        var rng = new GenerateurDeterministe(graine);
        var nous = new EquipeEnCours(s.NomNous, s.FormationNous, s.ProfilNous, "nous", NomsNous, rng);
        var adv = new EquipeEnCours(s.NomAdversaire, s.FormationAdversaire, s.ProfilAdversaire, "adv", NomsAdversaire, rng);
        EquipeEnCours Equipe(Camp c) => c == Camp.Nous ? nous : adv;

        var evenements = new List<EvenementMatch>();
        var actions = s.Actions.OrderBy(a => a.Minute).ToList();
        int prochaineAction = 0;
        int numeroRemplacant = 0;

        for (int minute = 0; minute <= s.Duree; minute++)
        {
            while (prochaineAction < actions.Count && actions[prochaineAction].Minute <= minute)
            {
                switch (actions[prochaineAction++])
                {
                    case ChangerProfil a:
                        Equipe(a.Camp).Profil = a.Modification(Equipe(a.Camp).Profil);
                        break;
                    case ChangerFormation a:
                        Equipe(a.Camp).Formation = a.Formation;
                        break;
                    case Remplacer a:
                        var eq = Equipe(a.Camp);
                        string idEntrant = $"{eq.Prefixe}-remplacant-{++numeroRemplacant}";
                        string? idSortant = eq.Remplacer(a.PosteSortant, a.PosteEntrant ?? a.PosteSortant, idEntrant, a.NomEntrant, rng);
                        evenements.Add(new EvenementMatch(minute, TypeEvenement.Remplacement, a.Camp, idSortant, idEntrant));
                        break;
                    case Marquer a:
                        var marqueur = Equipe(a.Camp);
                        marqueur.Score++;
                        var buteur = ChoisirPondere(marqueur, j => PoidsOffensif(j) * marqueur.Profil.Forme(j.PosteComplet), rng);
                        if (buteur != null) { buteur.Buts++; buteur.Tirs++; buteur.TirsCadres++; }
                        var decisif = ChoisirPondere(marqueur, j => j == buteur ? 0 : (PoidsOffensif(j) + 0.5) * marqueur.Profil.Forme(j.PosteComplet), rng);
                        if (decisif != null) { decisif.PassesDecisives++; decisif.PassesCles++; }
                        evenements.Add(new EvenementMatch(minute, TypeEvenement.But, a.Camp, buteur?.Id));
                        break;
                    case Avertir a:
                        var averti = Equipe(a.Camp).Joueur(a.Poste);
                        if (averti != null)
                        {
                            averti.CartonJaune = true;
                            evenements.Add(new EvenementMatch(minute, TypeEvenement.CartonJaune, a.Camp, averti.Id));
                        }
                        break;
                }
            }

            if (minute > 0)
                JouerUneMinute(nous, adv, rng);

            nous.Observer(rng, s);
            adv.Observer(rng, s);

            yield return new EtatMatch
            {
                MatchId = matchId,
                Minute = minute,
                MinuteAffichee = minute.ToString(),
                Nous = nous.Photo(),
                Adversaire = adv.Photo(),
                Evenements = evenements.ToArray(),
            };
        }
    }

    private static void JouerUneMinute(EquipeEnCours nous, EquipeEnCours adv, GenerateurDeterministe rng)
    {
        foreach (var (eq, autre) in new[] { (nous, adv), (adv, nous) })
        {
            var p = eq.Profil;
            int entrees = Compter(p.EntreesParMinute, rng);
            for (int i = 0; i < entrees; i++)
                eq.EntreesParCouloir = eq.EntreesParCouloir.Plus(Tirer(p.RepartitionAttaques, rng), 1);

            if (rng.Suivant() < p.TirsParMinute)
            {
                double xg = p.XgParTir * (0.3 + 1.4 * rng.Suivant());
                eq.Tirs++;
                eq.Xg += xg;
                eq.XgParCouloir = eq.XgParCouloir.Plus(Tirer(p.RepartitionAttaques, rng), xg);
                var tireur = ChoisirPondere(eq, j => PoidsOffensif(j) * p.Forme(j.PosteComplet), rng);
                if (tireur != null) tireur.Tirs++;
                if (rng.Suivant() < 0.35 * Math.Min(1.5, Math.Sqrt(tireur != null ? p.Forme(tireur.PosteComplet) : 1)))
                {
                    eq.TirsCadres++;
                    if (tireur != null) tireur.TirsCadres++;
                }
                else if (tireur != null && xg > 0.12 && rng.Suivant() < 0.35)
                {
                    tireur.OccasionsManquees++;
                }
                if (rng.Suivant() < 0.5)
                {
                    var passeur = ChoisirPondere(eq, j => j == tireur ? 0 : (PoidsOffensif(j) + 0.5) * p.Forme(j.PosteComplet), rng);
                    if (passeur != null) passeur.PassesCles++;
                }
            }

            // Fautes, erreurs et interceptions : les joueurs en petite forme en font plus (fautes, erreurs).
            if (rng.Suivant() < 0.22)
                ChoisirPondere(eq, j => j.Poste == "GB" ? 0 : (2 - Math.Min(1.5, p.Forme(j.PosteComplet))), rng)?.AjouterFaute();
            if (rng.Suivant() < 0.06)
                ChoisirPondere(eq, j => j.Poste == "GB" ? 0 : 1 / Math.Max(0.2, p.Forme(j.PosteComplet)), rng)?.AjouterErreur();
            if (rng.Suivant() < 0.25)
                ChoisirPondere(eq, j => (PoidsDefensif(j)) * p.Forme(j.PosteComplet), rng)?.AjouterInterception();

            // Passes, réparties sur les joueurs de champ.
            int passes = Compter(p.PassesParMinute, rng);
            var joueursDeChamp = eq.EnJeu.Where(j => j.Poste != "GB").ToList();
            for (int i = 0; i < passes; i++)
            {
                var j = joueursDeChamp[rng.Entier(0, joueursDeChamp.Count - 1)];
                j.PassesTentees++;
                double reussite = Math.Min(0.97, p.ReussitePasses * Math.Pow(p.Forme(j.PosteComplet), 0.3));
                if (rng.Suivant() < reussite)
                    j.PassesReussies++;
            }

            if (rng.Suivant() < p.PassesDansLeDosParMinute)
                eq.PassesDansLeDos++;

            int pressings = Compter(p.PressingsParMinute, rng);
            eq.PressingsTentes += pressings;
            for (int i = 0; i < pressings; i++)
                if (rng.Suivant() < p.ReussitePressing)
                    eq.PressingsReussis++;

            if (rng.Suivant() < p.ReceptionsEntreLignesParMinute)
            {
                eq.ReceptionsEntreLignes++;
                var receveur = p.ReceveurPrincipal != null && rng.Suivant() < 0.7
                    ? eq.Joueur(p.ReceveurPrincipal)
                    : null;
                receveur ??= Choisir(eq.EnJeu.Where(j => j.Poste is "MC" or "AD" or "AG" or "BU" or "MO").ToList(), rng);
                if (receveur != null)
                    receveur.ReceptionsEntreLignes++;
            }

            double fatigue = 0.0045 * p.Usure * (1 + 0.15 * (p.PressingsParMinute - 1.5));
            foreach (var j in eq.EnJeu.Where(j => j.Poste != "GB"))
                j.Condition = Math.Max(0.3, j.Condition - fatigue * j.Endurance);
        }

        double part = nous.Profil.PoidsPossession / (nous.Profil.PoidsPossession + adv.Profil.PoidsPossession);
        part = Math.Clamp(part + 0.08 * Gauss(rng), 0.1, 0.9);
        nous.PossessionSecondes += 60 * part;
        adv.PossessionSecondes += 60 * (1 - part);

        JouerDuels(nous, adv, rng);
    }

    /// <summary>
    /// Trois duels par minute. Ils ont lieu surtout là où l'on attaque : notre
    /// côté gauche fait face au côté droit adverse.
    /// </summary>
    private static void JouerDuels(EquipeEnCours nous, EquipeEnCours adv, GenerateurDeterministe rng)
    {
        var a = nous.Profil.RepartitionAttaques;
        var b = adv.Profil.RepartitionAttaques;
        // Zones vues par nous : notre gauche = droite adverse.
        var zones = new ParCouloir(
            (a.Gauche + b.Droite) / 2,
            (a.Axe + b.Axe) / 2,
            (a.Droite + b.Gauche) / 2);

        for (int i = 0; i < 3; i++)
        {
            var zone = Tirer(zones, rng);
            var notreJoueur = ChoisirDansZone(nous, zone, null, rng);
            var leurJoueur = ChoisirDansZone(adv, ParCouloir.VuParLAutreEquipe(zone), notreJoueur, rng);
            if (notreJoueur == null || leurJoueur == null)
                continue;

            double forceNous = nous.Profil.ForceDuels * nous.Profil.Forme(notreJoueur.PosteComplet);
            double forceAdv = adv.Profil.ForceDuels * adv.Profil.Forme(leurJoueur.PosteComplet);
            bool gagne = rng.Suivant() < forceNous / (forceNous + forceAdv);

            notreJoueur.DuelsDisputes++;
            leurJoueur.DuelsDisputes++;
            nous.DuelsDisputes++;
            adv.DuelsDisputes++;
            if (gagne) { notreJoueur.DuelsGagnes++; nous.DuelsGagnes++; if (PoidsOffensif(notreJoueur) >= 2 && rng.Suivant() < 0.5) notreJoueur.Dribbles++; }
            else { leurJoueur.DuelsGagnes++; adv.DuelsGagnes++; if (PoidsOffensif(leurJoueur) >= 2 && rng.Suivant() < 0.5) leurJoueur.Dribbles++; }
        }
    }

    /// <summary>
    /// Choisit le joueur qui dispute le duel. Sur un côté, c'est surtout le
    /// latéral ; et face à un latéral, c'est surtout l'ailier adverse.
    /// </summary>
    private static JoueurEnCours? ChoisirDansZone(EquipeEnCours eq, Couloir zone, JoueurEnCours? vis, GenerateurDeterministe rng)
    {
        var candidats = eq.EnJeu.Where(j => j.Poste != "GB" && AdjointFM.Core.Match.Postes.CouloirDe(j.Poste) == zone).ToList();
        if (candidats.Count == 0)
            return null;
        double total = candidats.Sum(Poids);
        double t = rng.Suivant() * total;
        foreach (var j in candidats)
        {
            t -= Poids(j);
            if (t <= 0) return j;
        }
        return candidats[candidats.Count - 1];

        double Poids(JoueurEnCours j)
        {
            bool lateral = AdjointFM.Core.Match.Postes.EstLateral(j.Poste);
            bool ailier = AdjointFM.Core.Match.Postes.EstCoteOffensif(j.Poste);
            if (vis == null)
                return lateral ? 2 : 1;
            bool visLateral = AdjointFM.Core.Match.Postes.EstLateral(vis.Poste);
            bool visAilier = AdjointFM.Core.Match.Postes.EstCoteOffensif(vis.Poste);
            if ((visLateral && ailier) || (visAilier && lateral))
                return 3;
            return 1;
        }
    }

    private static T? Choisir<T>(IReadOnlyList<T> liste, GenerateurDeterministe rng) where T : class =>
        liste.Count == 0 ? null : liste[rng.Entier(0, liste.Count - 1)];

    private static Couloir Tirer(ParCouloir poids, GenerateurDeterministe rng)
    {
        double t = rng.Suivant() * poids.Total;
        if (t < poids.Gauche) return Couloir.Gauche;
        if (t < poids.Gauche + poids.Axe) return Couloir.Axe;
        return Couloir.Droite;
    }

    private static double PoidsOffensif(JoueurEnCours j) => j.Poste switch
    {
        "BU" => 3, "AD" or "AG" or "MO" => 2, "MC" => 1, "MDC" => 0.5, "GB" => 0, _ => 0.3,
    };

    private static double PoidsDefensif(JoueurEnCours j) => j.Poste switch
    {
        "DC" or "MDC" => 3, "DD" or "DG" => 2, "MC" => 1.5, "GB" => 0, _ => 0.5,
    };

    private static JoueurEnCours? ChoisirPondere(EquipeEnCours eq, Func<JoueurEnCours, double> poids, GenerateurDeterministe rng)
    {
        var candidats = eq.EnJeu.Select(j => (Joueur: j, Poids: Math.Max(0, poids(j)))).Where(x => x.Poids > 0).ToList();
        double total = candidats.Sum(x => x.Poids);
        if (total <= 0) return null;
        double t = rng.Suivant() * total;
        foreach (var (joueur, p) in candidats)
        {
            t -= p;
            if (t <= 0) return joueur;
        }
        return candidats[candidats.Count - 1].Joueur;
    }

    /// <summary>Nombre d'occurrences pour un taux par minute (partie entière + reste au hasard).</summary>
    private static int Compter(double taux, GenerateurDeterministe rng)
    {
        int n = (int)taux;
        return rng.Suivant() < taux - n ? n + 1 : n;
    }

    /// <summary>Tirage selon une loi normale centrée réduite (Box-Muller).</summary>
    internal static double Gauss(GenerateurDeterministe rng)
    {
        double u1 = Math.Max(1e-12, rng.Suivant());
        double u2 = rng.Suivant();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    private sealed class JoueurEnCours
    {
        public JoueurEnCours(string id, string nom, string posteComplet, double endurance)
        {
            Id = id;
            Nom = nom;
            PosteComplet = posteComplet;
            Poste = new string(posteComplet.Where(char.IsLetter).ToArray());
            Endurance = endurance;
        }

        public string Id { get; }
        public string Nom { get; }

        /// <summary>Poste avec son numéro (« MC1 ») : sert de clé dans les scénarios.</summary>
        public string PosteComplet { get; }

        /// <summary>Poste affiché (« MC »).</summary>
        public string Poste { get; }

        /// <summary>Multiplicateur individuel de fatigue (proche de 1).</summary>
        public double Endurance { get; }

        public bool EnJeu { get; set; } = true;
        public double Condition { get; set; } = 1;
        public bool CartonJaune { get; set; }
        public int DuelsGagnes { get; set; }
        public int DuelsDisputes { get; set; }
        public int PassesReussies { get; set; }
        public int PassesTentees { get; set; }
        public int ReceptionsEntreLignes { get; set; }
        public int Buts, Tirs, TirsCadres, PassesDecisives, PassesCles, Dribbles, Interceptions, Fautes, Erreurs, OccasionsManquees;
        public void AjouterFaute() => Fautes++;
        public void AjouterErreur() => Erreurs++;
        public void AjouterInterception() => Interceptions++;

        public EtatJoueur Photo() => new()
        {
            Id = Id,
            Nom = Nom,
            Poste = Poste,
            EnJeu = EnJeu,
            Condition = Condition,
            CartonJaune = CartonJaune,
            DuelsGagnes = DuelsGagnes,
            DuelsDisputes = DuelsDisputes,
            PassesReussies = PassesReussies,
            PassesTentees = PassesTentees,
            ReceptionsEntreLignes = ReceptionsEntreLignes,
            Buts = Buts,
            Tirs = Tirs,
            TirsCadres = TirsCadres,
            PassesDecisives = PassesDecisives,
            PassesCles = PassesCles,
            DribblesReussis = Dribbles,
            Interceptions = Interceptions,
            Fautes = Fautes,
            Erreurs = Erreurs,
            OccasionsManquees = OccasionsManquees,
        };
    }

    private sealed class EquipeEnCours
    {
        private readonly List<JoueurEnCours> _joueurs;

        public EquipeEnCours(string nom, string formation, ProfilJeu profil, string prefixe, string[] noms, GenerateurDeterministe rng)
        {
            Nom = nom;
            Formation = formation;
            Profil = profil;
            Prefixe = prefixe;
            _joueurs = PostesDeDepart.Select((poste, i) =>
                new JoueurEnCours($"{prefixe}-{poste}", noms[i], poste, 0.85 + 0.3 * rng.Suivant())).ToList();
        }

        public string Nom { get; }
        public string Prefixe { get; }
        public string Formation { get; set; }
        public ProfilJeu Profil { get; set; }
        public int Score { get; set; }
        public int Tirs { get; set; }
        public int TirsCadres { get; set; }
        public double Xg { get; set; }
        public double PossessionSecondes { get; set; }
        public int DuelsGagnes { get; set; }
        public int DuelsDisputes { get; set; }
        public ParCouloir EntreesParCouloir { get; set; } = new();
        public ParCouloir XgParCouloir { get; set; } = new();
        public int PassesDansLeDos { get; set; }
        public int PressingsTentes { get; set; }
        public int PressingsReussis { get; set; }
        public int ReceptionsEntreLignes { get; set; }
        public ComportementEquipe Comportement { get; private set; } = new();

        public IEnumerable<JoueurEnCours> EnJeu => _joueurs.Where(j => j.EnJeu);

        public JoueurEnCours? Joueur(string posteComplet) =>
            _joueurs.FirstOrDefault(j => j.EnJeu && j.PosteComplet == posteComplet);

        public string? Remplacer(string posteSortant, string posteEntrant, string idEntrant, string nomEntrant, GenerateurDeterministe rng)
        {
            var sortant = Joueur(posteSortant);
            if (sortant == null)
                return null;
            sortant.EnJeu = false;
            _joueurs.Add(new JoueurEnCours(idEntrant, nomEntrant, posteEntrant, 0.85 + 0.3 * rng.Suivant()));
            return sortant.Id;
        }

        public void Observer(GenerateurDeterministe rng, ScenarioMatch s)
        {
            Comportement = new ComportementEquipe
            {
                HauteurLigneDefensive = Profil.LigneDefensive + s.BruitLigne * Gauss(rng),
                HauteurPressing = Profil.Pressing + s.BruitPressing * Gauss(rng),
                JoueursProjetes = Math.Max(0, Profil.JoueursProjetes + s.BruitProjetes * Gauss(rng)),
            };
        }

        public EtatEquipe Photo() => new()
        {
            Nom = Nom,
            Score = Score,
            Formation = Formation,
            Stats = new StatsEquipe
            {
                Tirs = Tirs,
                TirsCadres = TirsCadres,
                Xg = Xg,
                EntreesDernierTiers = (int)Math.Round(EntreesParCouloir.Total),
                PossessionSecondes = PossessionSecondes,
                DuelsGagnes = DuelsGagnes,
                DuelsDisputes = DuelsDisputes,
                EntreesParCouloir = EntreesParCouloir,
                XgParCouloir = XgParCouloir,
                PassesTentees = _joueurs.Sum(j => j.PassesTentees),
                PassesReussies = _joueurs.Sum(j => j.PassesReussies),
                PassesDansLeDos = PassesDansLeDos,
                PressingsTentes = PressingsTentes,
                PressingsReussis = PressingsReussis,
                ReceptionsEntreLignes = ReceptionsEntreLignes,
            },
            Comportement = Comportement,
            Joueurs = _joueurs.Select(j => j.Photo()).ToArray(),
        };
    }
}
