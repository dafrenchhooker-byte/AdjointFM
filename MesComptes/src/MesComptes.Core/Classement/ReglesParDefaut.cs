using MesComptes.Core.Import;
using MesComptes.Core.Modele;
using static MesComptes.Core.Import.Moyen;

namespace MesComptes.Core.Classement;

/// <summary>Enseignes et organismes connus. Essayées dans l'ordre : la première qui reconnaît gagne.</summary>
public static class ReglesParDefaut
{
    // Un prêt ou une assurance ne se paie pas à la caisse : ces règles ignorent la carte.
    private static readonly Moyen[] HorsCarte = [Prelevement, Virement, Pret, Autre];

    public static readonly IReadOnlyList<Regle> Toutes =
    [
        // ── Argent reçu ──
        Credit("Salaire", "SALAIRE*", "PAIE", "PAYE", "REMUNERATION"),
        Credit("Aides & allocations", "CAF", "DGFIP", "FINANCES PUBLIQUES", "FRANCE TRAVAIL", "POLE EMPLOI", "MSA", "PRIME ACTIVITE"),
        Credit("Remboursements", "CPAM", "AMELI", "MUTUELLE*", "APGIS", "MGEN", "HARMONIE", "ALAN", "REMBOURSEMENT*", "REMB", "PACIFICA", "MAAF", "MACIF", "MATMUT", "MAIF", "GMF", "AXA", "ALLIANZ", "GROUPAMA", "DIRECT ASSURANCE", "AVANSSUR"),
        new("Autres revenus", Sens.Credit, ["*"], [Moyen.Depot, Cheque]),

        // ── Entre comptes ──
        new("Épargne", Sens.Tous, ["LIVRET", "LDD", "LDDS", "PEL", "CEL", "ASSURANCE VIE", "EPARGNE", "PREDICA"], HorsCarte),
        new(Categories.EntreComptes, Sens.Tous, ["VIREMENT INTERNE", "VIR INTERNE", "DEPUIS COMPTE*", "VERS COMPTE*"], HorsCarte),

        // ── Charges fixes ──
        new("Retraits d'espèces", Sens.Debit, ["*"], [Retrait]),
        new("Assurances", Sens.Debit, ["ASSURANCE*", "ASSU", "ASSU.", "PACIFICA", "MAAF", "MACIF", "MATMUT", "MAIF", "GMF", "AXA", "ALLIANZ", "GROUPAMA", "AVANSSUR", "AMV", "AVIVA", "ABEILLE", "GENERALI", "MUTUELLE*", "HARMONIE", "ALAN", "APRIL", "MGEN"], HorsCarte),
        new("Logement", Sens.Debit, ["LOGEMENT*", "LOYER*", "PRET HABITAT", "PRET IMMO*", "CREDIT IMMO*", "SYNDIC*", "COPROPRIETE", "FONCIA", "NEXITY", "HLM"], HorsCarte),
        new("Crédits", Sens.Debit, ["PRET", "CREDIT CONSO*", "COFIDIS", "CETELEM", "SOFINCO", "FRANFINANCE", "ONEY", "YOUNITED", "COFINOGA", "FLOA", "DIAC"], HorsCarte),
        new("Crédits", Sens.Debit, ["*"], [Pret]),
        new("Frais bancaires", Sens.Debit, ["TENUE DE COMPTE", "COTISATION*", "FRAIS", "COMMISSION*", "AGIOS", "INTERETS DEBITEURS"], HorsCarte),
        Debit("Impôts & taxes", "DGFIP", "DIRECTION GENERALE DES FINANCES", "IMPOT*", "TRESOR PUBLIC", "TAXE*", "AMENDE*", "ANTAI"),
        new("Énergie & eau", Sens.Debit, ["TOTALENERGIES", "TOTAL ENERGIES", "TOTAL DIRECT ENERGIE", "ENI"], [Prelevement]),
        Debit("Énergie & eau", "EDF", "ENGIE", "OCTOPUS ENERGY", "EKWATEUR", "ENERCOOP", "MINT ENERGIE", "VATTENFALL", "PLANETE OUI", "GRDF", "VEOLIA", "SUEZ", "SAUR", "EAUX", "EAU"),
        Debit("Téléphone & internet", "ORANGE", "SOSH", "SFR", "RED BY SFR", "BOUYGUES TELECOM", "B&YOU", "FREE", "FREE MOBILE", "FREE TELECOM", "NRJ MOBILE", "LA POSTE MOBILE", "PRIXTEL"),
        Debit("Abonnements", "NETFLIX*", "SPOTIFY*", "DEEZER", "DISNEY*", "CANAL*", "AMAZON PRIME", "PRIME VIDEO", "APPLE.COM*", "ITUNES", "GOOGLE*", "YOUTUBE*", "MICROSOFT*", "OPENAI", "CHATGPT", "ANTHROPIC*", "CLAUDE.AI", "ICLOUD", "DROPBOX", "BASIC FIT", "BASIC-FIT", "FITNESS PARK", "KEEP COOL", "ORANGE BLEUE"),

        // ── Vie courante ──
        // « DAC » : distributeur automatique de carburant, la pompe d'un supermarché. Avant « Courses ».
        Debit("Carburant", "DAC", "TOTAL", "TOTALENERGIES", "ESSO*", "SHELL", "BP", "AVIA", "AGIP", "ENI", "DYNEFF", "STATION*", "CARBURANT*", "ELAN", "IONITY", "ELECTRA", "TESLA"),
        Debit("Péages & parking", "PEAGE*", "AUTOROUTE*", "SANEF", "APRR", "AREA", "ASF", "COFIROUTE", "ESCOTA", "VINCI", "ULYS", "BIP&GO", "PARKING*", "INDIGO", "EFFIA", "SAEMES", "PAYBYPHONE", "EASYPARK"),
        Debit("Enfants & école", "PERISCOLAIRE*", "CENTRE AERE", "CANTINE*", "CRECHE*", "ECOLE*", "COLLEGE", "LYCEE", "GARDERIE", "PAJEMPLOI", "BABYCHOU"),
        Debit("Restaurants & sorties", "RESTAURANT*", "RESTO*", "BRASSERIE*", "BISTRO*", "CAFE", "BAR", "PIZZ*", "SUSHI*", "KEBAB*", "TACOS", "MCDONALD*", "MC DONALD*", "BURGER*", "KFC", "QUICK", "SUBWAY", "STARBUCKS", "COLUMBUS", "UBER EATS", "UBEREATS", "DELIVEROO", "JUST EAT", "BUFFALO GRILL", "HIPPOPOTAMUS", "FLUNCH"),
        Debit("Transports", "SNCF*", "OUIGO", "TRAINLINE", "RATP", "NAVIGO", "TCL", "RTM", "TISSEO", "UBER", "BOLT", "HEETCH", "G7", "TAXI*", "BLABLACAR", "FLIXBUS", "LIME", "DOTT"),
        Debit("Hôtels & voyages", "HOTEL*", "IBIS", "B&B", "CAMPANILE", "KYRIAD", "PREMIERE CLASSE", "NOVOTEL", "MERCURE", "ACCOR*", "BOOKING*", "AIRBNB*", "EXPEDIA", "AIR FRANCE", "EASYJET", "RYANAIR", "TRANSAVIA", "VOLOTEA", "VUELING", "EUROPCAR", "HERTZ", "SIXT", "CAMPING*"),
        Debit("Voiture & entretien", "GARAGE*", "NORAUTO", "FEU VERT", "MIDAS", "SPEEDY", "EUROMASTER", "POINT S", "OSCARO", "CONTROLE TECHNIQUE", "AUTO5", "CARGLASS", "LAVAGE", "RENAULT", "PEUGEOT", "CITROEN", "DACIA", "TOYOTA"),
        Debit("Courses", "CARREFOUR*", "LECLERC*", "E.LECLERC*", "AUCHAN*", "LIDL", "ALDI", "INTERMARCHE*", "SUPER U", "HYPER U", "U EXPRESS", "SYSTEME U", "MONOPRIX", "FRANPRIX", "CASINO", "GEANT", "NETTO", "LEADER PRICE", "CORA", "SPAR", "GRAND FRAIS", "BIOCOOP", "PICARD", "NATURALIA", "PROXI", "VIVAL", "MERCADONA", "TOO GOOD TO GO", "BOULANG*", "PATISSERIE*", "BOUCHERIE*", "PRIMEUR*", "FROMAGERIE*", "PAINS", "PAIN", "MARIE BLACHERE"),
        Debit("Santé", "PHARM", "PHARMACIE*", "PHIE", "DOCTOLIB", "MEDECIN*", "DR", "DOCTEUR", "DENTISTE*", "DENTAIRE", "LABORATOIRE*", "LABO", "OPTIC*", "OPTIQUE*", "AFFLELOU", "KRYS", "KINE*", "OSTEO*", "HOPITAL", "CLINIQUE", "CHU", "SANTE"),
        Debit("Maison & travaux", "LEROY MERLIN*", "CASTORAMA", "BRICO*", "MR BRICOLAGE", "POINT P", "IKEA", "CONFORAMA", "BUT", "MAISONS DU MONDE", "BOULANGER", "DARTY", "ELECTRO DEPOT", "JARDILAND", "TRUFFAUT", "GAMM VERT", "PLOMB*", "ELECTRICIEN", "CHAUFFAGISTE", "VOLET*", "TABLIER"),
        Debit("Beauté & coiffeur", "COIFF*", "BARBER*", "BARBIER", "SEPHORA", "NOCIBE", "MARIONNAUD", "YVES ROCHER", "INSTITUT", "ESTHETIQUE"),
        Debit("Tabac & presse", "TABAC*", "ESTANC*", "PRESSE", "RELAY", "VAPOSTORE", "VAPE*"),

        // ── Plaisirs ──
        Debit("Jeux & loisirs", "FANATICAL*", "STEAM*", "STEAMGAMES*", "INSTANT GAMING", "XBOX*", "PLAYSTATION*", "NINTENDO*", "EPIC GAMES", "MICROMANIA", "CINEMA*", "PATHE", "GAUMONT", "UGC", "MK2", "CGR", "MEGARAMA", "TICKETMASTER", "BOWLING*", "MUSEE*", "ZOO*", "PARC", "ECOZONIA", "PUY DU FOU", "PISCINE", "FDJ", "PMU"),
        Debit("Cadeaux & dons", "DON", "CROIX ROUGE", "RESTOS DU COEUR", "UNICEF", "SECOURS*", "TELETHON", "INTERFLORA", "FLEURISTE"),
        Debit("Shopping & jouets", "AMAZON*", "AMZN*", "FNAC*", "CDISCOUNT*", "DECATHLON*", "INTERSPORT", "ZARA", "H&M", "KIABI*", "PRIMARK", "UNIQLO", "CELIO", "JULES", "GEMO", "ACTION", "GIFI", "LA FOIRFOUILLE", "CENTRAKOR", "NOZ", "STOKOMANI", "VINTED*", "LEBONCOIN*", "SHEIN*", "TEMU*", "ALIEXPRESS*", "ZALANDO*", "PAYPAL*", "SMYTHS*", "JOUECLUB", "KING JOUET", "LA GRANDE RECRE", "CULTURA"),
    ];

    private static Regle Debit(string categorie, params string[] mots) => new(categorie, Sens.Debit, mots, []);
    private static Regle Credit(string categorie, params string[] mots) => new(categorie, Sens.Credit, mots, [Virement, Prelevement, Autre]);
}
