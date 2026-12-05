using System.Globalization;
using AdjointFM.Core.Centre;
using SI.Bindable;
using SI.Core;
using SI.Interop;

namespace AdjointFM.Plugin;

/// <summary>
/// Lit le centre de données de FM (relevé avec l'espion v8) et le traduit pour l'application :
///  - le classement (lignes {équipe, rang, joués, V, N, D, buts, points}), écrit par l'interface ;
///  - la courbe des xG, les zones d'action, la carte des passes et les positions moyennes,
///    relues au moment où FM les dessine.
/// Les numéros des champs viennent de BepInEx\AdjointFM-centre-donnees.txt et AdjointFM-classement.txt.
/// Lecture seule ; tout se passe sur le fil principal du jeu.
/// </summary>
internal static class LecteurCentre
{
    // ---------------------------------------------------------------- numéros des champs
    private const uint IdEquipe = 1685218662;          // dans TeamReference et PersonReference
    private const uint IdJoueurDuMatch = 1970170212;   // dans MatchPlayerReference
    private const uint ChampEquipe = 1415930221;       // TeamReference d'une ligne de classement ou d'une fiche de joueur
    private const uint ChampRang = 2054452848;
    private const uint ChampJoues = 1735421028, ChampVictoires = 1735880558, ChampNuls = 1734636151, ChampDefaites = 1735159667;
    private const uint ChampButsPour = 1735157362, ChampButsContre = 1195468654, ChampPoints = 1735159666;
    private const uint ChampLibelle = 1464423249;
    private const uint ChampTexte = 2018338924;        // l'analyse écrite par FM

    // Courbe des xG : l'équipe A et ses tirs, l'équipe B et ses tirs.
    private const uint XgEquipeA = 1717663572, XgTirsA = 1483892788, XgEquipeB = 1718119764, XgTirsB = 1280927826;
    private const uint TirMinute = 1835234676, TirXg = 1129663831, TirCouleur = 1969436491;

    // Zones d'action : domicile, extérieur ; dans chacune, défense / attaque / milieu et la couleur.
    private const uint ZonesDomicile = 1265713751, ZonesExterieur = 1783711057;
    private const uint ZoneDefense = 1951689527, ZoneAttaque = 825700937, ZoneMilieu = 1163088201, ZoneCouleur = 1750754675;

    // Carte des passes et positions moyennes (un élément par joueur).
    private const uint CarteFiche = 1666542168, CartePosition = 1882341711, PositionLargeur = 1833268561, PositionLongueur = 944011842;
    private const uint CarteCouleur = 1918138422, CartePersonne = 1886157170, CarteNumero = 1349742197;
    private const uint CarteReussite = 1299862595, CartePasses = 1986672455, CarteLiens = 543701351, LienPart = 1949714265;

    // ---------------------------------------------------------------- état
    private static readonly Dictionary<long, LigneClassement> Classement = new();
    private static Dictionary<long, LigneClassement> _avantMatch = new();
    private static int _equipesAuClassement;
    private static readonly Dictionary<string, long> EquipeDuJoueur = new();
    private static long _equipeNous, _equipeEux;
    /// <summary>Couleur « r,g,b » d'une équipe dans les graphiques de FM → c'est nous ?</summary>
    private static readonly Dictionary<string, bool> CouleurEstNous = new();

    private static DonneesCentre _donnees = new();
    private static bool _change;

    /// <summary>Joue-t-on à domicile (pour les zones d'action, rangées domicile / extérieur) ?</summary>
    internal static bool Domicile = true;
    internal static string NomNous = "", NomEux = "";

    // ---------------------------------------------------------------- cycle d'un match

    /// <summary>Nouveau match : le classement d'avant le coup d'envoi est figé, le reste repart de zéro.</summary>
    public static void NouveauMatch()
    {
        _avantMatch = new Dictionary<long, LigneClassement>(Classement);
        _donnees = new DonneesCentre();
        _equipeNous = _equipeEux = 0;
        CouleurEstNous.Clear();
        _change = false;
    }

    /// <summary>Nos joueurs et les leurs (identifiants du match) : on en déduit les deux équipes dans FM.</summary>
    public static void Equipes(IEnumerable<string> nous, IEnumerable<string> eux)
    {
        long n = Majorite(nous), e = Majorite(eux);
        if (n != 0 && n != _equipeNous) { _equipeNous = n; _change = true; }
        if (e != 0 && e != n && e != _equipeEux) { _equipeEux = e; _change = true; }
    }

    private static long Majorite(IEnumerable<string> joueurs) =>
        joueurs.Select(j => EquipeDuJoueur.TryGetValue(j, out long eq) ? eq : 0).Where(eq => eq != 0)
            .GroupBy(eq => eq).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();

    /// <summary>Les données nouvelles depuis le dernier envoi (null si rien n'a changé).</summary>
    public static DonneesCentre? Prendre()
    {
        if (!_change)
            return null;
        _change = false;
        var d = _donnees;
        if (_equipeNous != 0)
        {
            d = d with
            {
                ClassementNous = _avantMatch.TryGetValue(_equipeNous, out var an) ? an : null,
                ClassementEux = _equipeEux != 0 && _avantMatch.TryGetValue(_equipeEux, out var ae) ? ae : null,
                ClassementNousApres = Classement.TryGetValue(_equipeNous, out var pn) ? pn : null,
                ClassementEuxApres = _equipeEux != 0 && Classement.TryGetValue(_equipeEux, out var pe) ? pe : null,
                EquipesAuClassement = _equipesAuClassement,
            };
        }
        return d.Vide ? null : d;
    }

    // ---------------------------------------------------------------- données écrites par l'interface

    /// <summary>Une fiche écrite par l'interface : ligne de classement, ou joueur du match avec son équipe.</summary>
    public static void ObserverFiche(Record fiche)
    {
        try
        {
            if (!fiche.ContainsKey(ChampEquipe))
                return;
            long equipe = Identifiant(fiche[ChampEquipe], IdEquipe);
            if (equipe == 0)
                return;
            if (fiche.ContainsKey(ChampRang) && fiche.ContainsKey(ChampPoints))
            {
                var ligne = new LigneClassement(Entier(fiche, ChampRang), Entier(fiche, ChampJoues), Entier(fiche, ChampVictoires),
                    Entier(fiche, ChampNuls), Entier(fiche, ChampDefaites), Entier(fiche, ChampButsPour), Entier(fiche, ChampButsContre),
                    Entier(fiche, ChampPoints));
                if (ligne.Rang <= 0)
                    return;
                if (!Classement.TryGetValue(equipe, out var ancienne) || ancienne != ligne)
                {
                    Classement[equipe] = ligne;
                    _equipesAuClassement = Math.Max(_equipesAuClassement, ligne.Rang);
                    if (equipe == _equipeNous || equipe == _equipeEux)
                        _change = true;
                }
                return;
            }
            // Fiche d'un joueur du match (composition) : à quelle équipe il appartient.
            foreach (var paire in fiche)
                if (paire.Value?.Get()?.TryCast<InteropReference>() is { } r && r.GetIl2CppType().Name == "MatchPlayerReference")
                {
                    long uid = Identifiant(r, IdJoueurDuMatch);
                    if (uid != 0)
                        EquipeDuJoueur[uid.ToString(CultureInfo.InvariantCulture)] = equipe;
                }
        }
        catch (Exception)
        {
            // Jamais gêner le jeu.
        }
    }

    // ---------------------------------------------------------------- données dessinées

    /// <summary>La courbe des xG (fiche « xgStoryReference »).</summary>
    public static void Xg(TypedValue? valeur)
    {
        if (valeur?.Get()?.TryCast<Record>() is not { } fiche || !fiche.ContainsKey(XgTirsA) || !DuMatch(fiche))
            return;
        long a = fiche.ContainsKey(XgEquipeA) ? Identifiant(fiche[XgEquipeA], IdEquipe) : 0;
        long b = fiche.ContainsKey(XgEquipeB) ? Identifiant(fiche[XgEquipeB], IdEquipe) : 0;
        var tirsA = Tirs(fiche, XgTirsA);
        var tirsB = Tirs(fiche, XgTirsB);
        // Qui est l'équipe A ? D'après les équipes du match, sinon d'après les couleurs, sinon FM met ton équipe en premier.
        bool aEstNous = true;
        if (_equipeNous != 0 && (a == _equipeNous || b == _equipeNous))
            aEstNous = a == _equipeNous;
        else if (tirsA.Count > 0 && CouleurEstNous.TryGetValue(tirsA[0].Couleur, out bool c))
            aEstNous = c;
        else if (tirsB.Count > 0 && CouleurEstNous.TryGetValue(tirsB[0].Couleur, out bool cb))
            aEstNous = !cb;
        if (tirsA.Count > 0) CouleurEstNous[tirsA[0].Couleur] = aEstNous;
        if (tirsB.Count > 0) CouleurEstNous[tirsB[0].Couleur] = !aEstNous;
        var tirs = tirsA.Select(t => new TirXg(Math.Round(t.Minute, 2), Math.Round(t.Xg, 3), aEstNous))
            .Concat(tirsB.Select(t => new TirXg(Math.Round(t.Minute, 2), Math.Round(t.Xg, 3), !aEstNous)))
            .OrderBy(t => t.Minute).ToList();
        string texte = Texte(fiche, ChampTexte);
        if (tirs.Count >= _donnees.Tirs.Count && (tirs.Count != _donnees.Tirs.Count || texte != _donnees.TexteXg))
        {
            _donnees = _donnees with { Tirs = tirs, TexteXg = texte };
            _change = true;
        }
    }

    private static List<(double Minute, double Xg, string Couleur)> Tirs(Record fiche, uint champ)
    {
        var liste = new List<(double, double, string)>();
        if (!fiche.ContainsKey(champ) || fiche[champ]?.Get()?.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>() is not { } tirs)
            return liste;
        for (int i = 0; i < tirs.Count; i++)
            if (tirs[i]?.Get()?.TryCast<Record>() is { } t)
                liste.Add((Nombre(t, TirMinute), Nombre(t, TirXg), Couleur(t, TirCouleur)));
        return liste;
    }

    /// <summary>Les zones d'action (fiche « actionzonesmap »).</summary>
    public static void Zones(TypedValue? valeur)
    {
        if (valeur?.Get()?.TryCast<Record>() is not { } fiche || !fiche.ContainsKey(ZonesDomicile) || !DuMatch(fiche))
            return;
        if (fiche[ZonesDomicile]?.Get()?.TryCast<Record>() is not { } dom || fiche[ZonesExterieur]?.Get()?.TryCast<Record>() is not { } ext)
            return;
        ZonesAction Lire(Record z) => new(Nombre(z, ZoneDefense), Nombre(z, ZoneMilieu), Nombre(z, ZoneAttaque));
        var zDom = Lire(dom);
        var zExt = Lire(ext);
        CouleurEstNous[Couleur(dom, ZoneCouleur)] = Domicile;
        CouleurEstNous[Couleur(ext, ZoneCouleur)] = !Domicile;
        var nous = Domicile ? zDom : zExt;
        var eux = Domicile ? zExt : zDom;
        string texte = Texte(fiche, ChampTexte);
        if (nous != _donnees.ZonesNous || eux != _donnees.ZonesEux || texte != _donnees.TexteZones)
        {
            _donnees = _donnees with { ZonesNous = nous, ZonesEux = eux, TexteZones = texte };
            _change = true;
        }
    }

    /// <summary>La carte des passes (liste « passmap ») : position, passes et liens de chaque joueur.</summary>
    public static void Passes(TypedValue? valeur)
    {
        var (joueurs, nous) = Carte(valeur, avecPasses: true);
        if (joueurs.Count < 7 || nous == null)
            return;
        var actuels = nous.Value ? _donnees.PassesNous : _donnees.PassesEux;
        if (Pareil(actuels, joueurs))
            return;
        _donnees = nous.Value ? _donnees with { PassesNous = joueurs } : _donnees with { PassesEux = joueurs };
        _change = true;
    }

    /// <summary>Les positions moyennes (liste « averagepositionsmap »).</summary>
    public static void Positions(TypedValue? valeur)
    {
        var (joueurs, nous) = Carte(valeur, avecPasses: false);
        if (joueurs.Count < 7 || nous == null)
            return;
        var actuels = nous.Value ? _donnees.PositionsNous : _donnees.PositionsEux;
        if (Pareil(actuels, joueurs))
            return;
        _donnees = nous.Value ? _donnees with { PositionsNous = joueurs } : _donnees with { PositionsEux = joueurs };
        _change = true;
    }

    private static bool Pareil(List<JoueurCarte> a, List<JoueurCarte> b) =>
        a.Count == b.Count && a.Zip(b, (x, y) => x.Numero == y.Numero && Math.Abs(x.X - y.X) < 0.05 && Math.Abs(x.Y - y.Y) < 0.05 && x.Passes == y.Passes).All(v => v);

    private static (List<JoueurCarte> Joueurs, bool? Nous) Carte(TypedValue? valeur, bool avecPasses)
    {
        var resultat = new List<JoueurCarte>();
        if (valeur?.Get()?.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>() is not { } liste)
            return (resultat, null);
        var elements = new List<(Record Element, Record Fiche)>();
        for (int i = 0; i < liste.Count; i++)
        {
            if (liste[i]?.Get()?.TryCast<Record>() is not { } element)
                continue;
            // Carte des passes : la fiche du joueur est un niveau plus bas ; positions moyennes : directement.
            var fiche = element.ContainsKey(CarteFiche) && element[CarteFiche]?.Get()?.TryCast<Record>() is { } f ? f : element;
            if (fiche.ContainsKey(CartePosition))
                elements.Add((element, fiche));
        }
        // Les passes visent une personne : on la retrouve par son numéro.
        var numeros = new Dictionary<long, int>();
        foreach (var (_, fiche) in elements)
        {
            long personne = fiche.ContainsKey(CartePersonne) ? Identifiant(fiche[CartePersonne], IdEquipe) : 0;
            if (personne != 0) numeros[personne] = Entier(fiche, CarteNumero);
        }
        string couleur = "";
        foreach (var (element, fiche) in elements)
        {
            if (fiche[CartePosition]?.Get()?.TryCast<Record>() is not { } pos)
                continue;
            if (couleur.Length == 0) couleur = Couleur(fiche, CarteCouleur);
            List<LienPasse>? liens = null;
            if (avecPasses && element.ContainsKey(CarteLiens) && element[CarteLiens]?.Get()?.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>() is { } passes)
            {
                liens = new List<LienPasse>();
                for (int k = 0; k < passes.Count; k++)
                    if (passes[k]?.Get()?.TryCast<Record>() is { } p && p.ContainsKey(CartePersonne)
                        && numeros.TryGetValue(Identifiant(p[CartePersonne], IdEquipe), out int vers))
                        liens.Add(new LienPasse(vers, Math.Round(Nombre(p, LienPart), 3)));
            }
            resultat.Add(new JoueurCarte(Entier(fiche, CarteNumero), Math.Round(Nombre(pos, PositionLargeur), 2), Math.Round(Nombre(pos, PositionLongueur), 2),
                avecPasses ? Entier(element, CartePasses) : 0, avecPasses ? Entier(element, CarteReussite) : 0, liens));
        }
        bool? nous = CouleurEstNous.TryGetValue(couleur, out bool n) ? n : null;
        return (resultat, nous);
    }

    // ---------------------------------------------------------------- outils

    /// <summary>La fiche parle-t-elle de notre match ? (libellé « Domicile vs Extérieur … » quand il y en a un)</summary>
    private static bool DuMatch(Record fiche)
    {
        string libelle = Texte(fiche, ChampLibelle);
        if (libelle.Length == 0 || NomNous.Length == 0 || NomEux.Length == 0)
            return true;
        return libelle.Contains(NomNous) && libelle.Contains(NomEux);
    }

    private static long Identifiant(TypedValue? valeur, uint champ) =>
        valeur?.Get()?.TryCast<InteropReference>() is { } r ? Identifiant(r, champ) : 0;

    private static long Identifiant(InteropReference r, uint champ)
    {
        var ids = r.m_id;
        if (ids == null)
            return 0;
        for (int i = 0; i < ids.Count; i++)
            if (ids[i].ID == champ && long.TryParse(ids[i].Value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v))
                return v;
        return 0;
    }

    private static double Nombre(Record fiche, uint champ)
    {
        if (!fiche.ContainsKey(champ))
            return 0;
        string texte = fiche[champ]?.AsString() ?? "";
        return double.TryParse(texte.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
    }

    private static int Entier(Record fiche, uint champ) => (int)Math.Round(Nombre(fiche, champ));

    private static string Texte(Record fiche, uint champ) => fiche.ContainsKey(champ) ? (fiche[champ]?.AsString() ?? "").Trim() : "";

    /// <summary>« RGBA(0, 80, 192, 255) » → « 0,80,192 ».</summary>
    private static string Couleur(Record fiche, uint champ)
    {
        string t = Texte(fiche, champ);
        var chiffres = t.Split(new[] { '(', ')', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Where(x => x.All(char.IsDigit)).Take(3);
        return string.Join(",", chiffres);
    }
}
