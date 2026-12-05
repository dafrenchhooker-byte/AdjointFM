namespace AdjointFM.Core.Centre;

/// <summary>Une ligne du classement : rang, matchs joués, bilan, buts et points.</summary>
public sealed record LigneClassement(int Rang, int Joues, int Victoires, int Nuls, int Defaites, int ButsPour, int ButsContre, int Points);

/// <summary>Un tir de la courbe des xG de FM : la minute (avec décimales) et sa valeur en xG.</summary>
public sealed record TirXg(double Minute, double Xg, bool Nous);

/// <summary>
/// Les zones d'action de FM pour une équipe : la part (en % de toutes les actions du match,
/// les deux équipes comptées ensemble) jouée dans son tiers défensif, au milieu et dans le tiers offensif.
/// </summary>
public sealed record ZonesAction(double Defense, double Milieu, double Attaque)
{
    public double Total => Defense + Milieu + Attaque;
}

/// <summary>Une passe de la carte des passes : vers quel numéro, et quelle part des passes du joueur.</summary>
public sealed record LienPasse(int Numero, double Part);

/// <summary>
/// Un joueur sur la carte des passes ou des positions moyennes. Coordonnées en mètres depuis
/// le centre du terrain : X sur la largeur (environ -34 à 34), Y sur la longueur (environ -52 à 52),
/// notre but du côté des Y négatifs.
/// </summary>
public sealed record JoueurCarte(int Numero, double X, double Y, int Passes = 0, int Reussite = 0, List<LienPasse>? Liens = null);

/// <summary>
/// Ce que le mod a lu dans le centre de données de FM pour un match. Tout est facultatif :
/// FM ne fournit une donnée que lorsque son écran est affiché.
/// </summary>
public sealed record DonneesCentre
{
    /// <summary>Le classement juste avant le coup d'envoi, et à la fin du match (classement en direct).</summary>
    public LigneClassement? ClassementNous { get; init; }
    public LigneClassement? ClassementEux { get; init; }
    public LigneClassement? ClassementNousApres { get; init; }
    public LigneClassement? ClassementEuxApres { get; init; }
    public int EquipesAuClassement { get; init; }

    /// <summary>Les tirs de la courbe des xG, des deux équipes.</summary>
    public List<TirXg> Tirs { get; init; } = new();
    public string TexteXg { get; init; } = "";

    public ZonesAction? ZonesNous { get; init; }
    public ZonesAction? ZonesEux { get; init; }
    /// <summary>L'analyse écrite par FM sous les zones d'action.</summary>
    public string TexteZones { get; init; } = "";

    /// <summary>Carte des passes (positions moyennes avec le ballon, passes, liens) de chaque équipe.</summary>
    public List<JoueurCarte> PassesNous { get; init; } = new();
    public List<JoueurCarte> PassesEux { get; init; } = new();

    /// <summary>Positions moyennes (tout le match) de chaque équipe.</summary>
    public List<JoueurCarte> PositionsNous { get; init; } = new();
    public List<JoueurCarte> PositionsEux { get; init; } = new();

    public bool Vide => ClassementNous == null && ClassementNousApres == null && Tirs.Count == 0 && ZonesNous == null
                        && PassesNous.Count == 0 && PassesEux.Count == 0 && PositionsNous.Count == 0 && PositionsEux.Count == 0;

    /// <summary>Complète ces données avec une lecture plus récente (ce qu'elle contient remplace l'ancien).</summary>
    public DonneesCentre Avec(DonneesCentre? recent)
    {
        if (recent == null)
            return this;
        return new DonneesCentre
        {
            // Le classement d'avant-match est le premier lu ; celui d'après se met à jour.
            ClassementNous = ClassementNous ?? recent.ClassementNous,
            ClassementEux = ClassementEux ?? recent.ClassementEux,
            ClassementNousApres = recent.ClassementNousApres ?? ClassementNousApres,
            ClassementEuxApres = recent.ClassementEuxApres ?? ClassementEuxApres,
            EquipesAuClassement = Math.Max(EquipesAuClassement, recent.EquipesAuClassement),
            Tirs = recent.Tirs.Count >= Tirs.Count && recent.Tirs.Count > 0 ? recent.Tirs : Tirs,
            TexteXg = recent.TexteXg.Length > 0 ? recent.TexteXg : TexteXg,
            ZonesNous = recent.ZonesNous ?? ZonesNous,
            ZonesEux = recent.ZonesEux ?? ZonesEux,
            TexteZones = recent.TexteZones.Length > 0 ? recent.TexteZones : TexteZones,
            PassesNous = recent.PassesNous.Count > 0 ? recent.PassesNous : PassesNous,
            PassesEux = recent.PassesEux.Count > 0 ? recent.PassesEux : PassesEux,
            PositionsNous = recent.PositionsNous.Count > 0 ? recent.PositionsNous : PositionsNous,
            PositionsEux = recent.PositionsEux.Count > 0 ? recent.PositionsEux : PositionsEux,
        };
    }

    /// <summary>
    /// Garde-fou : si les numéros d'une carte correspondent mieux à l'autre équipe (couleurs trompeuses),
    /// on échange nos cartes et les leurs.
    /// </summary>
    public DonneesCentre Redresser(IEnumerable<int> nosNumeros, IEnumerable<int> leursNumeros)
    {
        var nous = new HashSet<int>(nosNumeros.Where(n => n > 0));
        var eux = new HashSet<int>(leursNumeros.Where(n => n > 0));
        if (nous.Count < 7 || eux.Count < 7)
            return this;
        static int Ecart(List<JoueurCarte> carte, HashSet<int> a, HashSet<int> b) =>
            carte.Count(j => b.Contains(j.Numero) && !a.Contains(j.Numero)) - carte.Count(j => a.Contains(j.Numero) && !b.Contains(j.Numero));
        var d = this;
        if (Ecart(PassesNous, nous, eux) + Ecart(PassesEux, eux, nous) >= 3)
            d = d with { PassesNous = PassesEux, PassesEux = PassesNous };
        if (Ecart(PositionsNous, nous, eux) + Ecart(PositionsEux, eux, nous) >= 3)
            d = d with { PositionsNous = PositionsEux, PositionsEux = PositionsNous };
        return d;
    }

    /// <summary>Les xG cumulés d'une équipe entre deux minutes (bornes comprises au début).</summary>
    public double XgEntre(bool nous, double debut, double fin) =>
        Tirs.Where(t => t.Nous == nous && t.Minute >= debut && t.Minute < fin).Sum(t => t.Xg);
}
