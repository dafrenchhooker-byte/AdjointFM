namespace MesComptes.Core.Modele;

/// <summary>
/// Catégories et règles de départ. Elles sont écrites dans mescomptes.json au premier lancement :
/// c'est ce fichier qu'on modifie ensuite, pas celui-ci.
/// </summary>
public static class ConfigurationParDefaut
{
    public static Configuration Creer() => new()
    {
        Categories =
        [
            D("Courses"), D("Restaurants & sorties", deplacement: true), D("Carburant", deplacement: true),
            D("Péages & parking", deplacement: true), D("Transports", deplacement: true), D("Hôtels & voyages", deplacement: true),
            D("Logement"), D("Énergie & eau"), D("Télécom & internet"), D("Abonnements"), D("Assurances"),
            D("Santé"), D("Shopping"), D("Maison & bricolage"), D("Loisirs"), D("Impôts & taxes"),
            D("Frais bancaires"), D("Retraits d'espèces"), D("Cadeaux & dons"), D("Divers"),
            R("Salaire"), R("Remboursements"), R("Autres revenus"),
            I("Virements entre mes comptes"), I("Épargne"),
        ],
        Regles =
        [
            // Les règles sont essayées dans l'ordre : la première qui reconnaît le libellé gagne.
            // Les plus précises d'abord.
            G("Salaire", Sens.Credit, "SALAIRE", "PAIE", "REMUNERATION"),
            G("Remboursements", Sens.Credit, "CPAM", "AMELI", "MUTUELLE", "REMBOURSEMENT", "REMB"),
            G("Impôts & taxes", Sens.Tous, "DGFIP", "IMPOT*", "TRESOR PUBLIC", "TAXE*", "AMENDE*", "ANTAI"),
            G("Épargne", Sens.Tous, "LIVRET", "LDD", "LDDS", "PEL", "CEL", "ASSURANCE VIE", "EPARGNE"),
            G("Virements entre mes comptes", Sens.Tous, "VIREMENT INTERNE", "VIR INTERNE", "VIREMENT EMIS VERS * COMPTE", "VERS LIVRET", "DEPUIS COMPTE*", "DEPUIS LIVRET"),
            G("Retraits d'espèces", Sens.Debit, "RETRAIT*", "DAB"),
            G("Frais bancaires", Sens.Debit, "COTISATION*", "FRAIS TENUE*", "FRAIS BANCAIRE*", "FRAIS CARTE*", "FRAIS PAIEMENT*", "FRAIS RETRAIT*", "FRAIS IRREGULARITE*", "COMMISSION*", "AGIOS", "INTERETS DEBITEURS"),
            G("Énergie & eau", Sens.Debit, "EDF", "ENGIE", "TOTALENERGIES ELEC*", "ENI GAZ", "EKWATEUR", "PLANETE OUI", "VEOLIA", "SUEZ", "SAUR", "EAU DE*", "GRDF"),
            G("Péages & parking", Sens.Debit, "PEAGE*", "SANEF", "APRR", "AREA", "ASF", "COFIROUTE", "ESCOTA", "VINCI AUTOROUTES", "ULYS", "BIP&GO", "PARKING", "INDIGO", "EFFIA", "SAEMES", "ONEPARK", "ZENPARK"),
            G("Carburant", Sens.Debit, "TOTAL*", "ESSO", "SHELL", "BP", "AVIA", "AGIP", "ENI", "DYNEFF", "STATION*", "CARBURANT*", "ELAN", "IONITY", "ELECTRA", "TESLA SUPERCHARGER"),
            G("Restaurants & sorties", Sens.Debit, "RESTAURANT*", "RESTO", "BRASSERIE*", "BISTROT*", "CAFE", "BAR", "PIZZ*", "SUSHI*", "KEBAB", "BOULANGERIE*", "MCDONALD*", "MC DONALD*", "BURGER KING", "KFC", "QUICK", "SUBWAY", "STARBUCKS", "COLUMBUS", "BRIOCHE DOREE", "UBER EATS", "UBEREATS", "DELIVEROO", "JUST EAT"),
            G("Transports", Sens.Debit, "SNCF", "SNCF CONNECT", "OUIGO", "TRAINLINE", "RATP", "NAVIGO", "TCL", "RTM", "TISSEO", "UBER", "BOLT", "HEETCH", "G7", "TAXI*", "BLABLACAR", "FLIXBUS", "LIME", "TIER", "DOTT"),
            G("Hôtels & voyages", Sens.Debit, "HOTEL*", "IBIS", "B&B", "CAMPANILE", "KYRIAD", "PREMIERE CLASSE", "NOVOTEL", "MERCURE", "ACCOR*", "BOOKING*", "AIRBNB", "EXPEDIA", "AIR FRANCE", "EASYJET", "RYANAIR", "TRANSAVIA", "VOLOTEA", "VUELING", "LOCATION VOITURE", "EUROPCAR", "HERTZ", "SIXT", "AVIS", "ADA"),
            G("Courses", Sens.Debit, "CARREFOUR*", "LECLERC*", "E.LECLERC", "AUCHAN*", "LIDL", "ALDI", "INTERMARCHE*", "SUPER U", "HYPER U", "U EXPRESS", "SYSTEME U", "MONOPRIX", "FRANPRIX", "CASINO", "GEANT", "NETTO", "LEADER PRICE", "CORA", "MATCH", "SPAR", "GRAND FRAIS", "BIOCOOP", "PICARD", "NATURALIA", "PROXI", "VIVAL"),
            G("Logement", Sens.Debit, "LOYER", "SYNDIC*", "FONCIA", "NEXITY", "CREDIT IMMO*", "ECHEANCE PRET", "PRET IMMOBILIER"),
            G("Télécom & internet", Sens.Debit, "ORANGE", "SOSH", "SFR", "RED BY SFR", "BOUYGUES*", "B&YOU", "FREE", "FREE MOBILE", "FREE TELECOM"),
            G("Abonnements", Sens.Debit, "NETFLIX", "SPOTIFY", "DEEZER", "DISNEY*", "CANAL*", "AMAZON PRIME", "PRIME VIDEO", "APPLE.COM", "APPLE COM", "ITUNES", "GOOGLE PLAY", "GOOGLE *", "YOUTUBE*", "MICROSOFT*", "XBOX", "PLAYSTATION", "SONY INTERACTIVE", "STEAM*", "OPENAI", "CHATGPT", "ANTHROPIC", "CLAUDE.AI", "ICLOUD", "DROPBOX", "SALLE DE SPORT", "BASIC FIT", "FITNESS PARK", "KEEP COOL", "ON AIR"),
            G("Assurances", Sens.Debit, "ASSURANCE*", "PACIFICA", "PREDICA", "MAAF", "MACIF", "MATMUT", "MAIF", "GMF", "AXA", "ALLIANZ", "GROUPAMA", "DIRECT ASSURANCE", "AVIVA", "GENERALI", "MUTUELLE*", "HARMONIE", "ALAN"),
            G("Santé", Sens.Debit, "PHARMACIE*", "PHIE", "DOCTOLIB", "MEDECIN*", "DR", "DOCTEUR", "DENTISTE", "CABINET*", "LABORATOIRE*", "LABO", "OPTIC*", "OPTICIEN", "KINE*", "HOPITAL", "CLINIQUE"),
            G("Maison & bricolage", Sens.Debit, "LEROY MERLIN", "CASTORAMA", "BRICO*", "MR BRICOLAGE", "IKEA", "CONFORAMA", "BUT", "MAISONS DU MONDE", "BOULANGER", "DARTY", "JARDILAND", "TRUFFAUT", "GAMM VERT"),
            G("Shopping", Sens.Debit, "AMAZON*", "AMZN*", "FNAC*", "CDISCOUNT", "DECATHLON", "ZARA", "H&M", "KIABI", "PRIMARK", "UNIQLO", "CELIO", "JULES", "SEPHORA", "ACTION", "GIFI", "LA FOIRFOUILLE", "FOIRFOUILLE", "VINTED", "LEBONCOIN", "SHEIN", "TEMU", "ALIEXPRESS", "ZALANDO", "PAYPAL"),
            G("Loisirs", Sens.Debit, "CINEMA*", "PATHE", "GAUMONT", "UGC", "MK2", "CGR", "FNAC SPECTACLES", "TICKETMASTER", "BOWLING", "MUSEE"),
            G("Cadeaux & dons", Sens.Debit, "DON", "CROIX ROUGE", "RESTOS DU COEUR", "UNICEF", "SECOURS*"),
        ],
    };

    private static Categorie D(string nom, bool deplacement = false) => new() { Nom = nom, Type = TypeCategorie.Depense, Deplacement = deplacement };
    private static Categorie R(string nom) => new() { Nom = nom, Type = TypeCategorie.Revenu };
    private static Categorie I(string nom) => new() { Nom = nom, Type = TypeCategorie.Interne };
    private static Regle G(string categorie, Sens sens, params string[] mots) => new() { Categorie = categorie, Sens = sens, MotsCles = [.. mots] };
}
