using AdjointFM.Core.Adjoint;
using AdjointFM.Core.Detection;
using AdjointFM.Core.Diagnostics;
using AdjointFM.Core.Match;
using AdjointFM.Core.Messages;
using AdjointFM.Core.Suivi;

namespace AdjointFM.Core.Pilotage;

public enum Sensibilite
{
    /// <summary>Pause seulement pour l'urgent. Le reste en notification.</summary>
    Discret,
    /// <summary>Pause pour l'important et l'urgent.</summary>
    Normal,
    /// <summary>Comme Normal, mais avec plus de pauses autorisées.</summary>
    Bavard,
}

/// <summary>Réglages de l'adjoint pendant le match (sauvegardables en JSON par l'application).</summary>
public sealed record ReglagesAdjoint
{
    public Sensibilite Sensibilite { get; init; } = Sensibilite.Normal;

    /// <summary>Minutes de jeu minimum entre deux pauses (l'urgent passe outre).</summary>
    public int DelaiEntrePauses { get; init; } = 8;

    /// <summary>Nombre maximum de pauses par mi-temps (même pour l'urgent).</summary>
    public int PausesMaxParMiTemps { get; init; } = 3;

    /// <summary>Minute de jeu où se termine la première mi-temps (pour compter les pauses).</summary>
    public int MinuteMiTemps { get; init; } = 45;

    /// <summary>L'adjoint peut-il parler d'un problème grave sans changement adverse ?</summary>
    public bool DiagnosticsSpontanes { get; init; } = true;

    /// <summary>Gravité à partir de laquelle il en parle spontanément.</summary>
    public double GraviteSpontanee { get; init; } = 0.75;

    /// <summary>Minutes avant de reparler d'un même problème…</summary>
    public int DelaiRepetition { get; init; } = 15;

    /// <summary>… et seulement s'il s'est aggravé d'au moins autant (« je vous l'ai déjà dit »).</summary>
    public double AggravationPourRepeter { get; init; } = 0.1;

    /// <summary>Remarques sans pause (joueurs, gestion) : gravité minimum et délai entre deux.</summary>
    public bool Remarques { get; init; } = true;
    public double GraviteRemarque { get; init; } = 0.45;
    public int DelaiEntreRemarques { get; init; } = 3;

    /// <summary>Minutes où l'adjoint fait le point (sans pause).</summary>
    public IReadOnlyList<int> MinutesBilans { get; init; } = new[] { 15, 30, 45, 60, 75 };

    public static ReglagesAdjoint Pour(Sensibilite s) => s switch
    {
        Sensibilite.Discret => new ReglagesAdjoint { Sensibilite = s, DelaiEntrePauses = 10, PausesMaxParMiTemps = 2, GraviteSpontanee = 0.85,
                                                     DelaiEntreRemarques = 10, MinutesBilans = new[] { 30, 45, 75 } },
        Sensibilite.Bavard => new ReglagesAdjoint { Sensibilite = s, DelaiEntrePauses = 4, PausesMaxParMiTemps = 5, GraviteSpontanee = 0.65,
                                                    DelaiEntreRemarques = 3, GraviteRemarque = 0.4 },
        _ => new ReglagesAdjoint(),
    };
}

/// <summary>Ce que l'adjoint fait à une minute donnée.</summary>
public sealed record ReactionAdjoint(IReadOnlyList<MessageAdjoint> Messages, bool MettreEnPause)
{
    public static ReactionAdjoint Rien { get; } = new(Array.Empty<MessageAdjoint>(), false);
}

/// <summary>
/// L'adjoint pendant un match : on lui donne l'état du match à chaque minute,
/// il renvoie ce qu'il dit et s'il faut mettre le match en pause.
/// Il réunit la détection, la fiabilité, le diagnostic et la rédaction.
/// </summary>
public sealed class AdjointEnMatch
{
    private readonly ProfilAdjoint _adjoint;
    private readonly DateTime _date;
    private readonly string _matchId;
    private readonly ReglagesAdjoint _reglages;
    private readonly ModeleFiabilite _fiabilite;
    private readonly MoteurDiagnostic _diagnostic;
    private readonly RedacteurMessages _redacteur = new();

    private readonly List<(int Minute, Constat Constat, Perception Perception)> _enAttente = new();
    private readonly Dictionary<string, (int Minute, double Gravite)> _derniereMention = new();
    private int _dernierePause = int.MinValue / 2;
    private int _derniereRemarque = int.MinValue / 2;
    private int _prochainBilan;
    private readonly int[] _pausesParMiTemps = new int[2];

    public AdjointEnMatch(
        ProfilAdjoint adjoint,
        DateTime dateDuJour,
        string matchId,
        ReglagesAdjoint? reglages = null,
        ReglagesDetection? detection = null,
        ReglagesDiagnostic? diagnostic = null,
        ReglagesFiabilite? fiabilite = null,
        MemoireJoueurs? memoire = null)
    {
        Memoire = memoire;
        _adjoint = adjoint;
        _date = dateDuJour;
        _matchId = matchId;
        _reglages = reglages ?? new ReglagesAdjoint();
        Detection = new MoteurDetection(detection);
        _diagnostic = new MoteurDiagnostic(diagnostic);
        _fiabilite = new ModeleFiabilite(fiabilite);
    }

    public MoteurDetection Detection { get; }

    /// <summary>Mémoire des matchs précédents (facultative).</summary>
    public MemoireJoueurs? Memoire { get; }
    public HistoriqueMatch Historique => Detection.Historique;

    /// <summary>Tous les messages déjà dits pendant ce match.</summary>
    public List<MessageAdjoint> Journal { get; } = new();

    /// <summary>À appeler une fois par minute de jeu.</summary>
    public ReactionAdjoint Minute(EtatMatch etat)
    {
        int t = etat.Minute;

        // 1. Ce qui se passe réellement, et ce que l'adjoint en perçoit.
        foreach (var constat in Detection.Analyser(etat))
        {
            var perception = _fiabilite.Tirer(_adjoint, constat.Domaine, constat.Difficulte, _date, Graine(constat.Id));
            if (perception.Signale)
                _enAttente.Add((constat.Minute + perception.RetardMinutes, constat, perception));
        }

        // 2. Les remarques dont le retard est écoulé.
        var dues = _enAttente.Where(x => x.Minute <= t).ToList();
        _enAttente.RemoveAll(x => x.Minute <= t);
        dues.RemoveAll(x => EstPerimee(x.Constat));

        var messages = new List<MessageAdjoint>();
        IReadOnlyList<Diagnostic>? diagnostics = null;
        IReadOnlyList<Diagnostic> Diagnostics() => diagnostics ??= _diagnostic.Analyser(Historique);

        foreach (var (_, constat, perception) in dues)
        {
            var message = _redacteur.Rediger(constat, perception, Diagnostics(), _adjoint, t, Graine(constat.Id, "texte"), etat);
            messages.Add(message);
            var utilise = Diagnostics().FirstOrDefault(d => d.Id == message.DiagnosticId);
            if (utilise != null)
                _derniereMention[utilise.Id] = (t, utilise.Gravite);
        }

        // 3. Un problème grave dont personne n'a parlé (au plus un par minute).
        if (_reglages.DiagnosticsSpontanes)
        {
            var spontane = Diagnostics()
                .Where(d => d.Gravite >= _reglages.GraviteSpontanee)
                .FirstOrDefault(d => !_derniereMention.TryGetValue(d.Id, out var derniere)
                                     || (t - derniere.Minute >= _reglages.DelaiRepetition
                                         && d.Gravite >= derniere.Gravite + _reglages.AggravationPourRepeter));
            if (spontane != null)
            {
                // Qu'il le voie ou non, on ne reteste pas ce problème avant le délai de répétition.
                _derniereMention[spontane.Id] = (t, spontane.Gravite);
                var perception = _fiabilite.Tirer(_adjoint, spontane.Domaine, spontane.Difficulte, _date, Graine(spontane.Id, t.ToString()));
                if (perception.Signale)
                    messages.Add(_redacteur.RedigerDiagnostic(spontane, perception, _adjoint, t, Graine(spontane.Id, t.ToString(), "texte"),
                        Tendance(spontane.JoueurId), etat));
            }
        }

        // 4. Une remarque sans pause (joueurs qui brillent ou qui coulent, fautes, gestion du score).
        //    Si plusieurs joueurs sont dans la même situation, un seul message les regroupe.
        if (_reglages.Remarques && messages.Count == 0 && t - _derniereRemarque >= _reglages.DelaiEntreRemarques)
        {
            bool Nouvelle(Diagnostic d) => !_derniereMention.TryGetValue(d.Id, out var derniere)
                                           || (t - derniere.Minute >= 20 && d.Gravite >= derniere.Gravite + _reglages.AggravationPourRepeter);
            var candidates = Diagnostics()
                .Where(d => d.Gravite >= _reglages.GraviteRemarque && d.Gravite < _reglages.GraviteSpontanee && Nouvelle(d))
                .ToList();
            var premiere = candidates.FirstOrDefault();
            if (premiere != null)
            {
                var groupe = candidates.Where(d => d.Type == premiere.Type && d.JoueurId != null).ToList();
                var concernes = groupe.Count >= 2 && premiere.JoueurId != null ? groupe : new List<Diagnostic> { premiere };
                foreach (var d in concernes)
                    _derniereMention[d.Id] = (t, d.Gravite);
                _derniereRemarque = t;

                var perception = _fiabilite.Tirer(_adjoint, premiere.Domaine, premiere.Difficulte, _date, Graine(premiere.Id, t.ToString()));
                if (perception.Signale)
                {
                    var graine = Graine(premiere.Id, t.ToString(), "texte");
                    messages.Add(concernes.Count >= 2
                        ? _redacteur.RedigerGroupe(premiere.Type, concernes, perception, _adjoint, t, graine, etat)
                        : _redacteur.RedigerDiagnostic(premiere, perception, _adjoint, t, graine, Tendance(premiere.JoueurId), etat)
                            with { Priorite = PrioriteMessage.Info });
                }
            }
        }

        // 5. Le point régulier de l'adjoint.
        if (_prochainBilan < _reglages.MinutesBilans.Count && t >= _reglages.MinutesBilans[_prochainBilan])
        {
            _prochainBilan++;
            var perception = _fiabilite.Tirer(_adjoint, Domaine.Joueurs, Difficulte.Moyen, _date, Graine("bilan", t.ToString()));
            messages.Add(_redacteur.RedigerBilan(etat, Diagnostics(), perception, _adjoint, Memoire, Graine("bilan", t.ToString(), "texte")));
        }

        if (messages.Count == 0)
            return ReactionAdjoint.Rien;

        messages = messages.OrderByDescending(m => m.Priorite).ToList();
        Journal.AddRange(messages);
        return new ReactionAdjoint(messages, DoitMettreEnPause(messages, t));
    }

    /// <summary>
    /// Une bascule qui n'est plus d'actualité au moment où l'adjoint allait en
    /// parler est abandonnée (le match s'est rééquilibré entre-temps).
    /// </summary>
    private bool EstPerimee(Constat c)
    {
        if (c.Type != TypeConstat.Bascule)
            return false;
        var attendu = c.Details.TryGetValue("sens", out var s) && s == "nous"
            ? EtatBascule.DominationNous
            : EtatBascule.DominationAdversaire;
        return Detection.Bascule.Etat != attendu;
    }

    private bool DoitMettreEnPause(IReadOnlyList<MessageAdjoint> messages, int t)
    {
        var seuil = _reglages.Sensibilite == Sensibilite.Discret ? PrioriteMessage.Urgent : PrioriteMessage.Important;
        var plusImportant = messages.Max(m => m.Priorite);
        if (plusImportant < seuil)
            return false;

        int miTemps = t <= _reglages.MinuteMiTemps ? 0 : 1;
        if (_pausesParMiTemps[miTemps] >= _reglages.PausesMaxParMiTemps)
            return false;
        bool delaiRespecte = t - _dernierePause >= _reglages.DelaiEntrePauses;
        if (!delaiRespecte && plusImportant != PrioriteMessage.Urgent)
            return false;

        _dernierePause = t;
        _pausesParMiTemps[miTemps]++;
        return true;
    }

    private string? Tendance(string? joueurId) =>
        joueurId == null ? null : Memoire?.Tendance(joueurId, _matchId);

    private ulong Graine(params string[] parties) =>
        GenerateurDeterministe.Graine(new[] { _matchId, _adjoint.Nom }.Concat(parties).ToArray());
}
