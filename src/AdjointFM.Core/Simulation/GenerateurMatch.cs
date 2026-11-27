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
    private static readonly string[] Postes = { "GB", "DD", "DC1", "DC2", "DG", "MDC", "MC1", "MC2", "AD", "AG", "BU" };

    private static readonly string[] NomsNous =
        { "Leroy", "Martin", "Dubois", "Moreau", "Dupont", "Girard", "Bonnet", "Lambert", "Faure", "Rousseau", "Mercier" };

    private static readonly string[] NomsAdversaire =
        { "Costa", "Ruiz", "Navarro", "Molina", "Ortega", "Delgado", "Castro", "Vidal", "Romero", "Herrera", "Iglesias" };

    /// <summary>Joue le scénario et renvoie un état par minute (de 0 à la durée).</summary>
    public static IEnumerable<EtatMatch> Jouer(ScenarioMatch s, ulong graine, string matchId = "simulation")
    {
        var rng = new GenerateurDeterministe(graine);
        var equipes = new Dictionary<Camp, EquipeEnCours>
        {
            [Camp.Nous] = new(s.NomNous, s.FormationNous, s.ProfilNous, "nous", NomsNous),
            [Camp.Adversaire] = new(s.NomAdversaire, s.FormationAdversaire, s.ProfilAdversaire, "adv", NomsAdversaire),
        };
        var evenements = new List<EvenementMatch>();
        var actions = s.Actions.OrderBy(a => a.Minute).ToList();
        int prochaineAction = 0;
        int numeroRemplacant = 0;

        for (int minute = 0; minute <= s.Duree; minute++)
        {
            while (prochaineAction < actions.Count && actions[prochaineAction].Minute <= minute)
            {
                var action = actions[prochaineAction++];
                var eq = action switch
                {
                    ChangerProfil a => equipes[a.Camp],
                    ChangerFormation a => equipes[a.Camp],
                    Remplacer a => equipes[a.Camp],
                    Marquer a => equipes[a.Camp],
                    _ => throw new NotSupportedException(action.GetType().Name),
                };
                switch (action)
                {
                    case ChangerProfil a:
                        eq.Profil = a.Modification(eq.Profil);
                        break;
                    case ChangerFormation a:
                        eq.Formation = a.Formation;
                        break;
                    case Remplacer a:
                        string idEntrant = $"{eq.Prefixe}-remplacant-{++numeroRemplacant}";
                        string? idSortant = eq.Remplacer(a.PosteSortant, a.PosteEntrant ?? a.PosteSortant, idEntrant, a.NomEntrant, minute);
                        evenements.Add(new EvenementMatch(minute, TypeEvenement.Remplacement, a.Camp, idSortant, idEntrant));
                        break;
                    case Marquer a:
                        eq.Score++;
                        evenements.Add(new EvenementMatch(minute, TypeEvenement.But, a.Camp));
                        break;
                }
            }

            if (minute > 0)
                JouerUneMinute(equipes[Camp.Nous], equipes[Camp.Adversaire], rng);

            foreach (var eq in equipes.Values)
                eq.Observer(rng, s);

            yield return new EtatMatch
            {
                MatchId = matchId,
                Minute = minute,
                MinuteAffichee = minute.ToString(),
                Nous = equipes[Camp.Nous].Photo(minute),
                Adversaire = equipes[Camp.Adversaire].Photo(minute),
                Evenements = evenements.ToArray(),
            };
        }
    }

    private static void JouerUneMinute(EquipeEnCours nous, EquipeEnCours adv, GenerateurDeterministe rng)
    {
        foreach (var eq in new[] { nous, adv })
        {
            var p = eq.Profil;
            if (rng.Suivant() < p.TirsParMinute)
            {
                eq.Tirs++;
                eq.Xg += p.XgParTir * (0.3 + 1.4 * rng.Suivant());
                if (rng.Suivant() < 0.35)
                    eq.TirsCadres++;
            }
            int entrees = (int)p.EntreesParMinute;
            if (rng.Suivant() < p.EntreesParMinute - entrees)
                entrees++;
            eq.Entrees += entrees;
        }

        double part = nous.Profil.PoidsPossession / (nous.Profil.PoidsPossession + adv.Profil.PoidsPossession);
        part = Math.Clamp(part + 0.08 * Gauss(rng), 0.1, 0.9);
        nous.PossessionSecondes += 60 * part;
        adv.PossessionSecondes += 60 * (1 - part);

        double chanceDuel = nous.Profil.ForceDuels / (nous.Profil.ForceDuels + adv.Profil.ForceDuels);
        for (int i = 0; i < 3; i++)
        {
            nous.DuelsDisputes++;
            adv.DuelsDisputes++;
            if (rng.Suivant() < chanceDuel) nous.DuelsGagnes++;
            else adv.DuelsGagnes++;
        }
    }

    /// <summary>Tirage selon une loi normale centrée réduite (Box-Muller).</summary>
    internal static double Gauss(GenerateurDeterministe rng)
    {
        double u1 = Math.Max(1e-12, rng.Suivant());
        double u2 = rng.Suivant();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    private sealed class EquipeEnCours
    {
        private readonly List<(string Id, string Nom, string Poste, bool EnJeu, int Entree)> _joueurs;

        public EquipeEnCours(string nom, string formation, ProfilJeu profil, string prefixe, string[] noms)
        {
            Nom = nom;
            Formation = formation;
            Profil = profil;
            Prefixe = prefixe;
            _joueurs = Postes.Select((poste, i) => ($"{prefixe}-{poste}", noms[i], poste, true, 0)).ToList();
        }

        public string Nom { get; }
        public string Prefixe { get; }
        public string Formation { get; set; }
        public ProfilJeu Profil { get; set; }
        public int Score { get; set; }
        public int Tirs { get; set; }
        public int TirsCadres { get; set; }
        public double Xg { get; set; }
        public int Entrees { get; set; }
        public double PossessionSecondes { get; set; }
        public int DuelsGagnes { get; set; }
        public int DuelsDisputes { get; set; }
        public ComportementEquipe Comportement { get; private set; } = new();

        public string? Remplacer(string posteSortant, string posteEntrant, string idEntrant, string nomEntrant, int minute)
        {
            int i = _joueurs.FindIndex(j => j.EnJeu && j.Poste == posteSortant);
            if (i < 0)
                return null;
            var sortant = _joueurs[i];
            _joueurs[i] = sortant with { EnJeu = false };
            _joueurs.Add((idEntrant, nomEntrant, posteEntrant, true, minute));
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

        public EtatEquipe Photo(int minute) => new()
        {
            Nom = Nom,
            Score = Score,
            Formation = Formation,
            Stats = new StatsEquipe
            {
                Tirs = Tirs,
                TirsCadres = TirsCadres,
                Xg = Xg,
                EntreesDernierTiers = Entrees,
                PossessionSecondes = PossessionSecondes,
                DuelsGagnes = DuelsGagnes,
                DuelsDisputes = DuelsDisputes,
            },
            Comportement = Comportement,
            Joueurs = _joueurs.Select(j => new EtatJoueur
            {
                Id = j.Id,
                Nom = j.Nom,
                Poste = new string(j.Poste.Where(char.IsLetter).ToArray()),
                EnJeu = j.EnJeu,
                Condition = Math.Max(0.3, 1 - 0.0045 * Math.Max(0, minute - j.Entree)),
            }).ToArray(),
        };
    }
}
