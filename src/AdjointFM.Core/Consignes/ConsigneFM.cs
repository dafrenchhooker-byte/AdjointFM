namespace AdjointFM.Core.Consignes;

/// <summary>
/// Une consigne que l'adjoint peut appliquer lui-même dans FM27 (bouton « Appliquer »).
/// Genre « equipe » : consigne d'équipe = (numéro de la consigne, numéro du choix),
/// exactement ce que l'interface de FM envoie (relevé avec l'espion).
/// Genre « joueur » : consigne individuelle = groupe de consignes (Id) décalé d'un cran
/// (Valeur = -1 ou +1), pour le joueur JoueurId (identifiant FM du joueur, celui du match).
/// </summary>
public sealed record ConsigneFM(string Libelle, string Genre, int Id, int Valeur,
    string? JoueurId = null, bool EnPossession = true);

/// <summary>
/// Les consignes individuelles « Avec le ballon », relevées avec l'espion et les captures du 28/11
/// (fiche d'un milieu axial). Groupe = numéro envoyé par FM ; -1 / +1 = un cran (bouton gauche / droit).
///   0 Largeur du jeu offensif · 1 Direction des courses · 2 Fréquence des courses (dribbles, -1 = dribblez moins)
///   3 Courses vers l'avant · 4 Liberté de mouvement · 6 Tirs (-1 = tirer moins)
///   8 Risque des passes (-1 = prenez moins de risques) · 9 Stratégie du jeu de passes (-1 = plus direct)
///   7 Stratégie des centres.
/// </summary>
public static class ConsignesJoueur
{
    public static ConsigneFM MoinsDeRisques(string joueurId, string nom) =>
        new($"{nom} : Prendre moins de risques à la passe", "joueur", 8, -1, joueurId, EnPossession: true);

    public static ConsigneFM PassesPlusCourtes(string joueurId, string nom) =>
        new($"{nom} : Passes plus courtes", "joueur", 9, +1, joueurId, EnPossession: true);

    public static ConsigneFM DribblerMoins(string joueurId, string nom) =>
        new($"{nom} : Dribbler moins", "joueur", 2, -1, joueurId, EnPossession: true);

    public static ConsigneFM DribblerPlus(string joueurId, string nom) =>
        new($"{nom} : Dribbler plus", "joueur", 2, +1, joueurId, EnPossession: true);

    public static ConsigneFM PlusDeRisques(string joueurId, string nom) =>
        new($"{nom} : Prendre plus de risques à la passe", "joueur", 8, +1, joueurId, EnPossession: true);

    /// <summary>Groupe 4 (liberté de mouvement), un cran à gauche = « Décrochez ».</summary>
    public static ConsigneFM Decrocher(string joueurId, string nom) =>
        new($"{nom} : Décrocher pour toucher plus de ballons", "joueur", 4, -1, joueurId, EnPossession: true);

    /// <summary>
    /// Groupe 14 (sans ballon) : « Marquage individuel ». Depuis « Normal », deux crans à gauche
    /// (Normal → Marquage de zone → Marquage individuel, relevé le 28/11 avec S. Bröker).
    /// Le choix de l'adversaire se fait ensuite dans la fiche du joueur (FM ne l'expose pas en ordre simple).
    /// </summary>
    public static ConsigneFM MarquageIndividuel(string joueurId, string nom, string cible) =>
        new($"{nom} : Marquage individuel sur {cible}", "joueur", 14, -2, joueurId, EnPossession: false);

    /// <summary>Le marqueur le mieux placé contre un adversaire, d'après les postes (null si aucun).</summary>
    public static AdjointFM.Core.Match.EtatJoueur? Marqueur(AdjointFM.Core.Match.EtatJoueur adversaire,
        IEnumerable<AdjointFM.Core.Match.EtatJoueur> nous)
    {
        // Son côté droit est notre côté gauche, et inversement.
        string[] preferes = adversaire.Poste switch
        {
            "BT" => new[] { "DC" },
            "MO" => new[] { "MDC", "MC", "DC" },
            "MC" or "MDC" => new[] { "MDC", "MC" },
            "AD" or "MD" or "DLD" or "DD" => new[] { "DG", "DLG", "MG" },
            "AG" or "MG" or "DLG" or "DG" => new[] { "DD", "DLD", "MD" },
            _ => Array.Empty<string>(),
        };
        var candidats = nous.Where(j => j.EnJeu && j.Poste != "GB" && !j.CartonRouge).ToList();
        foreach (var poste in preferes)
        {
            var choix = candidats.Where(j => j.Poste == poste)
                .OrderBy(j => j.CartonJaune) // un averti marque moins bien (risque du second jaune)
                .ThenByDescending(j => j.DuelsDisputes == 0 ? 0.5 : (double)j.DuelsGagnes / j.DuelsDisputes)
                .FirstOrDefault();
            if (choix != null)
                return choix;
        }
        return null;
    }

    public static ConsigneFM TirerMoins(string joueurId, string nom) =>
        new($"{nom} : Tirer moins", "joueur", 6, -1, joueurId, EnPossession: true);

    // « Sans le ballon » (captures du 28/11) : 11 Pressing (-1 = moins souvent), 12 Marquage
    // (-1 = marquez de plus près), 13 Tacles (-1 = taclez moins), 14 Marquage individuel.
    public static ConsigneFM PresserMoins(string joueurId, string nom) =>
        new($"{nom} : Presser moins souvent", "joueur", 11, -1, joueurId, EnPossession: false);

    public static ConsigneFM MarquerDePlusPres(string joueurId, string nom) =>
        new($"{nom} : Marquer de plus près", "joueur", 12, -1, joueurId, EnPossession: false);

    public static ConsigneFM TaclerMoins(string joueurId, string nom) =>
        new($"{nom} : Taclez moins", "joueur", 13, -1, joueurId, EnPossession: false);
}

/// <summary>
/// Les consignes d'équipe relevées avec l'espion (FM27, écran « Consignes d'équipe »).
/// Seuls les boutons à choix (pas les curseurs, qui passent par un autre chemin) sont ici.
/// Choix : 0 = bouton de gauche, 1 = Standard (aucun bouton), 2 = bouton de droite
/// (vérifié avec l'espion le 28/11 : tous les boutons de gauche, puis tous ceux de droite).
/// Les numéros sont ceux de l'ordre « EventFmxSetTacticTeamInstruction ».
/// </summary>
public static class CatalogueConsignes
{
    public static readonly ConsigneFM PlusDeDiscipline = Equipe("Liberté créative : Plus de discipline", 5, 0);
    public static readonly ConsigneFM PlusDExpression = Equipe("Liberté créative : Plus d'expression", 5, 2);
    public static readonly ConsigneFM ObtenirCoupsFrancs = Equipe("Obtenir des coups de pied arrêtés", 6, 1);
    public static readonly ConsigneFM CentrerDeLoin = Equipe("Patience : Centrer de loin", 18, 0);
    public static readonly ConsigneFM JouerDansLaSurface = Equipe("Patience : Jouer le ballon dans la surface", 18, 2);
    public static readonly ConsigneFM TirsDeLoinDissuader = Equipe("Tirs de loin : Dissuader", 27, 0);
    public static readonly ConsigneFM TirsDeLoinEncourager = Equipe("Tirs de loin : Encourager", 27, 2);
    public static readonly ConsigneFM PasserDansLesPieds = Equipe("Réception des passes : Passer dans les pieds", 20, 0);
    public static readonly ConsigneFM PasserDansLesEspaces = Equipe("Réception des passes : Passer dans les espaces", 20, 2);
    public static readonly ConsigneFM ResterEnPlace = Equipe("Transition offensive : Rester en place", 3, 0);
    public static readonly ConsigneFM ContreAttaque = Equipe("Transition offensive : Contre-attaque", 3, 2);
    public static readonly ConsigneFM SortiesCourtes = Equipe("Sorties de but : Courtes", 29, 0);
    public static readonly ConsigneFM SortiesLongues = Equipe("Sorties de but : Longues", 29, 2);
    public static readonly ConsigneFM RalentirLeRythme = Equipe("Relances GB : Ralentissez le rythme", 17, 0);
    public static readonly ConsigneFM RelancesRapides = Equipe("Relances GB : Relances rapides", 17, 2);
    public static readonly ConsigneFM DribblesDissuader = Equipe("Dribbles : Dissuader", 19, 0);
    public static readonly ConsigneFM DribblesEncourager = Equipe("Dribbles : Encourager", 19, 2);

    // Sans le ballon (relevé du 28/11, écran « Sans le ballon »).
    public static readonly ConsigneFM LigneResterPlusHaut = Equipe("Ligne défensive : Rester plus haut", 15, 0);
    public static readonly ConsigneFM LigneResterPlusBas = Equipe("Ligne défensive : Rester plus bas", 15, 2);
    public static readonly ConsigneFM Regroupement = Equipe("Transition défensive : Regroupement", 11, 0);
    public static readonly ConsigneFM ContrePressing = Equipe("Transition défensive : Contre-pressing", 11, 2);
    public static readonly ConsigneFM NePasSeJeter = Equipe("En taclant : Ne pas se jeter", 12, 0);
    public static readonly ConsigneFM SEngagerPlus = Equipe("En taclant : S'engager plus", 12, 2);
    public static readonly ConsigneFM EmpecherDeCentrer = Equipe("Pressing sur centres : Empêcher de centrer", 22, 0);
    public static readonly ConsigneFM LaisserCentrer = Equipe("Pressing sur centres : Laisser centrer", 22, 2);
    public static readonly ConsigneFM AttirerVersLAxe = Equipe("Piège du pressing : Attirer vers l'axe", 23, 0);
    // À confirmer : le dernier relevé a donné 0 au lieu de 2 (non utilisé par l'adjoint pour l'instant).
    public static readonly ConsigneFM PressingVersLesCotes = Equipe("Piège du pressing : Pressing vers les côtés", 23, 2);

    public static IReadOnlyList<ConsigneFM> Toutes { get; } = new[]
    {
        PlusDeDiscipline, PlusDExpression, ObtenirCoupsFrancs, CentrerDeLoin, JouerDansLaSurface,
        TirsDeLoinDissuader, TirsDeLoinEncourager, PasserDansLesPieds, PasserDansLesEspaces,
        ResterEnPlace, ContreAttaque, SortiesCourtes, SortiesLongues, RalentirLeRythme, RelancesRapides,
        DribblesDissuader, DribblesEncourager,
        LigneResterPlusHaut, LigneResterPlusBas, Regroupement, ContrePressing, NePasSeJeter, SEngagerPlus,
        EmpecherDeCentrer, LaisserCentrer, AttirerVersLAxe, PressingVersLesCotes,
    };

    private static ConsigneFM Equipe(string libelle, int id, int valeur) => new(libelle, "equipe", id, valeur);
}
