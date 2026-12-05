using System.Globalization;
using AdjointFM.Core.Centre;
using AdjointFM.Core.Match;
using AdjointFM.Core.Suivi;

namespace AdjointFM.Core.ApresMatch;

/// <summary>
/// Les constats tirés du centre de données de FM (courbe des xG, zones d'action, carte des passes,
/// positions moyennes). Chacun n'apparaît que si l'écran correspondant a été affiché pendant ou après le match.
/// </summary>
public static class ApresMatchCentre
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private static string F2(double v) => v.ToString("0.00", Fr);
    private static string F0(double v) => v.ToString("0", Fr);

    private static readonly (double Debut, double Fin, string Libelle)[] Periodes =
    {
        (0, 15, "0-15'"), (15, 30, "15-30'"), (30, 46, "30-45'"),
        (46, 60, "45-60'"), (60, 75, "60-75'"), (75, 200, "75-90'"),
    };

    /// <summary>xG par quart d'heure : notre meilleur moment et notre pire.</summary>
    public static ConstatApresMatch? XgParPeriode(ResumeMatch m)
    {
        var c = m.Centre;
        if (c == null || c.Tirs.Count < 4)
            return null;
        var periodes = Periodes.Select(p => (p.Libelle, Nous: c.XgEntre(true, p.Debut, p.Fin), Eux: c.XgEntre(false, p.Debut, p.Fin))).ToList();
        var meilleur = periodes.OrderByDescending(p => p.Nous - p.Eux).First();
        var pire = periodes.OrderBy(p => p.Nous - p.Eux).First();
        double xgN = c.XgEntre(true, 0, 200), xgE = c.XgEntre(false, 0, 200);
        double mt1N = c.XgEntre(true, 0, 46), mt1E = c.XgEntre(false, 0, 46);
        double mt2N = xgN - mt1N, mt2E = xgE - mt1E;
        bool pireNegatif = pire.Nous - pire.Eux < -0.25;
        bool meilleurPositif = meilleur.Nous - meilleur.Eux > 0.25;
        if (!pireNegatif && !meilleurPositif)
            return null;

        string bon = meilleurPositif
            ? $"Notre meilleur moment : {meilleur.Libelle}, {F2(meilleur.Nous)} xG contre {F2(meilleur.Eux)}."
            : "On n'a jamais vraiment pris le dessus sur une période.";
        string mauvais = pireNegatif
            ? $"Notre trou : {pire.Libelle}, ils se créent {F2(pire.Eux)} xG contre {F2(pire.Nous)} pour nous."
            : "On n'a pas connu de vrai temps faible.";
        string mitemps = mt2N - mt2E > mt1N - mt1E + 0.3 ? "On a été bien meilleurs après la pause."
                       : mt1N - mt1E > mt2N - mt2E + 0.3 ? "On a baissé de pied en deuxième mi-temps."
                       : "Les deux mi-temps se ressemblent.";
        return new ConstatApresMatch
        {
            Id = "xg-periodes",
            Sorte = pireNegatif && pire.Eux - pire.Nous > meilleur.Nous - meilleur.Eux ? "surv" : "info",
            Libelle = "Les temps forts (xG de FM)",
            Min = "bon",
            Fiab = AdjointApresMatch.F(2, 3, 3),
            Texte = new()
            {
                ["modeste"] = new[] { meilleurPositif ? $"On a été forts autour de {meilleur.Libelle}." : "", pireNegatif ? $"On a souffert autour de {pire.Libelle}." : "" }.Where(t => t.Length > 0).ToArray(),
                ["bon"] = new[] { bon, mauvais },
                ["elite"] = new[] { bon, mauvais, $"{mitemps} 1re période : {F2(mt1N)} – {F2(mt1E)} ; 2e : {F2(mt2N)} – {F2(mt2E)}." },
            },
            Preuves = periodes.Select(p => new PreuveApresMatch($"{p.Libelle} · xG nous / eux", $"{F2(p.Nous)} / {F2(p.Eux)}",
                p.Nous + p.Eux > 0 ? p.Nous / (p.Nous + p.Eux) : 0.5, Elite: p.Libelle != meilleur.Libelle && p.Libelle != pire.Libelle)).ToList(),
            Propo = pireNegatif && pire.Libelle == "75-90'"
                ? new PropositionApresMatch("Gestion", "On craque en fin de match : préparer les changements plus tôt (60e-65e).")
                : pireNegatif && pire.Libelle == "0-15'"
                    ? new PropositionApresMatch("Entame", "On rate nos débuts de match : une causerie plus offensive, ou une mentalité plus prudente pour le premier quart d'heure.")
                    : null,
        };
    }

    /// <summary>Le territoire : où les actions du match se sont jouées (zones d'action de FM).</summary>
    public static ConstatApresMatch? Territoire(ResumeMatch m)
    {
        var c = m.Centre;
        if (c?.ZonesNous is not { } nous || c.ZonesEux is not { } eux)
            return null;
        double ecart = nous.Attaque - eux.Attaque;
        string sorte = ecart >= 6 ? "plus" : ecart <= -6 ? "moins" : "info";
        string lecture = ecart >= 6 ? "On a vécu dans leur camp."
                       : ecart <= -6 ? "On a passé le match dans notre camp."
                       : "Le territoire a été partagé.";
        string chiffres = $"{F0(nous.Attaque)} % des actions dans leur dernier tiers, {F0(eux.Attaque)} % dans le nôtre ; {F0(nous.Milieu + eux.Milieu)} % au milieu.";
        bool sterile = ecart >= 6 && m.StatsNous.Xg <= m.StatsEux.Xg + 0.2;
        var textes = new List<string> { lecture, chiffres };
        if (sterile)
            textes.Add("Mais cette présence n'a pas produit plus d'occasions qu'eux : il manque la dernière passe.");
        if (c.TexteZones.Length > 0)
            textes.Add($"FM : « {c.TexteZones} »");
        return new ConstatApresMatch
        {
            Id = "territoire",
            Sorte = sterile ? "surv" : sorte,
            Libelle = "Le territoire",
            Min = "modeste",
            Fiab = AdjointApresMatch.F(2, 3, 3),
            Texte = new()
            {
                ["modeste"] = new[] { lecture },
                ["bon"] = textes.Take(sterile ? 3 : 2).ToArray(),
                ["elite"] = textes.ToArray(),
            },
            Preuves = new()
            {
                new("Dernier tiers · nous / eux", $"{F0(nous.Attaque)} % / {F0(eux.Attaque)} %", nous.Attaque + eux.Attaque > 0 ? nous.Attaque / (nous.Attaque + eux.Attaque) : 0.5),
                new("Milieu · nous / eux", $"{F0(nous.Milieu)} % / {F0(eux.Milieu)} %", nous.Milieu + eux.Milieu > 0 ? nous.Milieu / (nous.Milieu + eux.Milieu) : 0.5),
                new("Notre tiers · nous / eux", $"{F0(nous.Defense)} % / {F0(eux.Defense)} %", nous.Defense + eux.Defense > 0 ? nous.Defense / (nous.Defense + eux.Defense) : 0.5, Elite: true),
            },
            Propo = ecart <= -6
                ? new PropositionApresMatch("Tactique", "Pour sortir de notre camp : jouer plus vite vers l'avant à la récupération (contre-attaque).",
                    AdjointFM.Core.Consignes.CatalogueConsignes.ContreAttaque)
                : sterile
                    ? new PropositionApresMatch("Tactique", "On a le territoire : travailler le dernier geste (jouer le ballon dans la surface).",
                        AdjointFM.Core.Consignes.CatalogueConsignes.JouerDansLaSurface)
                    : null,
        };
    }

    /// <summary>La plaque tournante : par qui passe notre jeu (carte des passes de FM).</summary>
    public static ConstatApresMatch? PlaqueTournante(ResumeMatch m)
    {
        var carte = m.Centre?.PassesNous;
        if (carte == null || carte.Count < 7 || carte.Sum(j => j.Passes) < 50)
            return null;
        string Nom(int numero) => m.Joueurs.FirstOrDefault(j => j.Camp == Camp.Nous && j.Numero == numero)?.Nom ?? $"le n°{numero}";
        int total = carte.Sum(j => j.Passes);
        var plaque = carte.OrderByDescending(j => j.Passes).First();
        var deuxieme = carte.Where(j => j != plaque).OrderByDescending(j => j.Passes).First();
        var lien = carte.SelectMany(j => (j.Liens ?? new()).Select(l => (De: j.Numero, l.Numero, l.Part)))
            .Where(l => l.Numero != l.De).OrderByDescending(l => l.Part).FirstOrDefault();
        var gardien = carte.OrderBy(j => j.Y).First();
        double partGardien = (double)gardien.Passes / total;
        var oublie = carte.Where(j => j != gardien).OrderBy(j => j.Passes).First();
        double part = (double)plaque.Passes / total;

        var textes = new List<string>
        {
            $"Notre jeu passe par {Nom(plaque.Numero)} : {plaque.Passes} passes ({F0(part * 100)} % des nôtres), {plaque.Reussite} % de réussite.",
        };
        if (lien.De != 0)
            textes.Add($"La connexion la plus utilisée : {Nom(lien.De)} → {Nom(lien.Numero)}.");
        string? alerte = partGardien > 0.15 ? $"Notre gardien a touché beaucoup de ballons ({gardien.Passes} passes) : on relance souvent long ou sous pression."
                       : oublie.Passes < total / 40.0 ? $"{Nom(oublie.Numero)} a été oublié : seulement {oublie.Passes} passes."
                       : null;
        if (alerte != null)
            textes.Add(alerte);
        return new ConstatApresMatch
        {
            Id = "plaque-tournante",
            Sorte = alerte != null ? "surv" : "info",
            Libelle = "Par où passe notre jeu",
            Min = "bon",
            Fiab = AdjointApresMatch.F(2, 3, 3),
            Texte = new()
            {
                ["modeste"] = new[] { $"Le ballon passe beaucoup par {Nom(plaque.Numero)}." },
                ["bon"] = textes.Take(2).ToArray(),
                ["elite"] = textes.ToArray(),
            },
            Preuves = new()
            {
                new($"{Nom(plaque.Numero)} · passes", $"{plaque.Passes}", Math.Min(1, part * 4)),
                new($"{Nom(deuxieme.Numero)} · passes", $"{deuxieme.Passes}", Math.Min(1, (double)deuxieme.Passes / total * 4)),
                new($"{Nom(plaque.Numero)} · réussite", $"{plaque.Reussite} %", plaque.Reussite / 100.0, Elite: true),
            },
        };
    }

    /// <summary>Notre bloc : hauteur de la ligne défensive, distance entre les lignes, largeur (positions moyennes de FM).</summary>
    public static ConstatApresMatch? Bloc(ResumeMatch m)
    {
        var c = m.Centre;
        var nous = Bloc(c?.PositionsNous);
        if (nous == null)
            return null;
        var eux = Bloc(c?.PositionsEux);
        var (ligne, longueur, largeur) = nous.Value;
        // Positions moyennes sur tout le match (avec et sans ballon) : une ligne « médiane » est vers 36-45 m.
        string hauteur = ligne < 30 ? "très bas" : ligne < 36 ? "bas" : ligne < 45 ? "médian" : "haut";
        var textes = new List<string>
        {
            $"Notre ligne défensive s'est tenue en moyenne à {F0(ligne)} m de notre but : un bloc {hauteur}.",
            $"Entre notre défenseur le plus bas et notre joueur le plus haut : {F0(longueur)} m ; largeur {F0(largeur)} m.",
        };
        string sorte = "info";
        if (longueur > 45)
        {
            textes.Add("C'est beaucoup : l'équipe était étirée, avec des espaces entre les lignes.");
            sorte = "surv";
        }
        if (eux is { } e)
            textes.Add($"Eux : ligne à {F0(e.Ligne)} m de leur but, bloc de {F0(e.Longueur)} m.");
        bool perdu = m.ButsPour < m.ButsContre;
        return new ConstatApresMatch
        {
            Id = "bloc",
            Sorte = sorte,
            Libelle = "Notre bloc",
            Min = "bon",
            Fiab = AdjointApresMatch.F(2, 3, 3),
            Texte = new()
            {
                ["modeste"] = new[] { $"On a défendu {hauteur}." },
                ["bon"] = textes.Take(2).ToArray(),
                ["elite"] = textes.ToArray(),
            },
            Preuves = new()
            {
                new("Ligne défensive · m de notre but", F0(ligne), Math.Min(1, ligne / 52.5)),
                new("Longueur du bloc · m", F0(longueur), Math.Min(1, longueur / 60)),
                new("Largeur · m", F0(largeur), Math.Min(1, largeur / 68), Elite: true),
            },
            Propo = longueur > 45
                ? new PropositionApresMatch("Tactique", "Resserrer les lignes : un bloc plus compact laisse moins d'espaces entre défense et milieu.")
                : perdu && ligne >= 45 && m.StatsEux.OccasionsFranches >= 3
                    ? new PropositionApresMatch("Tactique", "Ligne haute et occasions concédées : la reculer d'un cran contre ce genre d'équipe.",
                        AdjointFM.Core.Consignes.CatalogueConsignes.LigneResterPlusBas)
                    : null,
        };
    }

    /// <summary>(ligne défensive en m depuis le but, longueur du bloc, largeur) sans le gardien.</summary>
    internal static (double Ligne, double Longueur, double Largeur)? Bloc(List<JoueurCarte>? positions)
    {
        if (positions == null || positions.Count < 10)
            return null;
        var champ = positions.OrderBy(j => j.Y).Skip(1).ToList(); // sans le gardien (le plus proche de son but)
        var defense = champ.Take(4).ToList();
        double ligne = defense.Average(j => j.Y) + 52.5;
        double longueur = champ.Max(j => j.Y) - champ.Min(j => j.Y);
        double largeur = champ.Max(j => j.X) - champ.Min(j => j.X);
        return (ligne, longueur, largeur);
    }
}
