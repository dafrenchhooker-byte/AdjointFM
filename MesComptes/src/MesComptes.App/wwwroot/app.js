'use strict';

const A_CLASSER = 'À classer';
const NATURES = [
  { cle: 'Fixe', nom: 'Charges fixes', couleur: 'var(--fixe)' },
  { cle: 'Courante', nom: 'Vie courante', couleur: 'var(--courante)' },
  { cle: 'Plaisir', nom: 'Plaisirs', couleur: 'var(--plaisir)' },
  { cle: 'Aucune', nom: A_CLASSER, couleur: 'var(--aucune)' },
];
// Un dessin par catégorie (emoji du système : rien n'est téléchargé).
const LOGOS = {
  'Logement': '🏠', 'Énergie & eau': '⚡', 'Téléphone & internet': '📱', 'Assurances': '🛡️', 'Crédits': '💳', 'Impôts & taxes': '🏛️', 'Frais bancaires': '🏦',
  'Courses': '🛒', 'Carburant': '⛽', 'Péages & parking': '🅿️', 'Transports': '🚌', 'Voiture & entretien': '🚗', 'Santé': '💊', 'Enfants & école': '🎒',
  'Maison & travaux': '🛠️', 'Retraits d\'espèces': '💶', 'Divers': '📦', 'Restaurants & sorties': '🍽️', 'Shopping & jouets': '🛍️', 'Jeux & loisirs': '🎮',
  'Abonnements': '📺', 'Hôtels & voyages': '🧳', 'Tabac & presse': '📰', 'Beauté & coiffeur': '💇', 'Cadeaux & dons': '🎁', 'Salaire': '💼',
  'Aides & allocations': '🤝', 'Remboursements': '↩️', 'Autres revenus': '💰', 'Épargne': '🐷', 'Virements internes': '🔁', 'À classer': '❓',
};
const logo = nom => h('span', { class: 'logo', 'aria-hidden': 'true' }, LOGOS[nom] ?? '🏷️');
const PICTOS = { apercu: '🏡', compta: '📒', conseils: '💡', alertes: '🔔', budgets: '🎯', operations: '🧾', projets: '📁', prelevements: '📆', perso: '🎨' };
const ONGLETS = [['apercu', "Vue d'ensemble"], ['compta', 'Comptabilité'], ['conseils', 'Conseils'], ['alertes', 'Alertes'], ['budgets', 'Budgets'], ['operations', 'Opérations'], ['projets', 'Projets'], ['prelevements', 'Prélèvements'], ['perso', 'Personnaliser']];

// Sur un téléphone, la page vient du PC par le wifi.
const SUR_TELEPHONE = location.protocol === 'https:';

// Un aperçu contient ses données dans la page et ne peut rien modifier.
const APERCU = window.DONNEES_APERCU ?? null; // lecture seule

let donnees = { operations: [], categories: [], comptes: [], budgets: [], alertes: [], conseils: [], bilan: null, objectif: 0, couleurs: {}, reports: {} };
let liaison = { adresse: null, nom: null, ici: null }; // l'autre PC, pour synchroniser
const discussion = [];
let reflechit = false;
let ia = { disponible: false, modeles: [] };
let iaEnCours = false;
let onglet = 'apercu';
let periode = null; // « 2026-11 », ou « tout »
let ouverte = null; // catégorie dépliée
const filtres = { texte: '', categorie: '', genre: '' };

// ───────── Petits outils ─────────

const $ = id => document.getElementById(id);
const euros = n => n.toLocaleString('fr-FR', { style: 'currency', currency: 'EUR' });
const eurosRonds = n => n.toLocaleString('fr-FR', { style: 'currency', currency: 'EUR', maximumFractionDigits: 0 });
const pourcent = n => n.toLocaleString('fr-FR', { style: 'percent', maximumFractionDigits: 0 });
const majuscule = t => t[0].toUpperCase() + t.slice(1);
const jourLong = d => majuscule(new Date(d + 'T12:00').toLocaleDateString('fr-FR', { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' }).replace(/ 1 /, ' 1er '));
const nomMois = m => new Date(m + '-01T12:00').toLocaleDateString('fr-FR', { month: 'long', year: 'numeric' });
const moisCourt = m => new Date(m + '-01T12:00').toLocaleDateString('fr-FR', { month: 'short', year: '2-digit' });
const jourCourt = d => new Date(d + 'T12:00').toLocaleDateString('fr-FR', { day: 'numeric', month: 'short' });
const somme = (l, f) => Math.round(l.reduce((s, x) => s + f(x), 0) * 100) / 100;
const pluriel = (n, mot) => `${n} ${mot}${n > 1 ? 's' : ''}`;
const sansAccent = s => s.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase();

/** Crée un élément. Le texte passe toujours par des nœuds texte, jamais par du HTML. */
function h(balise, attributs = {}, ...enfants) {
  const svg = ['svg', 'g', 'path', 'line', 'rect', 'circle', 'text'].includes(balise);
  const e = svg ? document.createElementNS('http://www.w3.org/2000/svg', balise) : document.createElement(balise);
  for (const [nom, valeur] of Object.entries(attributs)) {
    if (valeur == null || valeur === false) continue;
    if (nom.startsWith('on')) e.addEventListener(nom.slice(2), valeur);
    else if (nom === 'style') e.style.cssText = valeur;
    else if (nom === 'value' || nom === 'checked') e[nom] = valeur;
    else e.setAttribute(nom, valeur === true ? '' : valeur);
  }
  e.append(...enfants.flat(Infinity).filter(x => x != null && x !== false));
  return e;
}

function grouper(liste, cle) {
  const m = new Map();
  for (const x of liste) { const k = cle(x); if (!m.has(k)) m.set(k, []); m.get(k).push(x); }
  return m;
}

let finMessage;
function dire(texte) {
  $('message').textContent = texte;
  $('message').hidden = false;
  clearTimeout(finMessage);
  finMessage = setTimeout(() => $('message').hidden = true, 5000);
}

function demander(texte, choix) {
  return new Promise(ok => {
    const d = $('dialogue');
    const finir = v => { d.oncancel = null; d.close(); ok(v); };
    d.replaceChildren(h('p', {}, texte), h('div', { class: 'choix' },
      choix.map(([libelle, valeur, principal]) => h('button', { class: 'bouton' + (principal ? ' principal' : ''), onclick: () => finir(valeur) }, libelle))));
    d.oncancel = () => finir(null);
    d.showModal();
  });
}

// ───────── Sens d'une opération ─────────

const categorie = nom => donnees.categories.find(c => c.nom === nom);
const genre = o => categorie(o.categorie)?.type ?? (o.montant < 0 ? 'Depense' : 'Revenu');
const nature = o => categorie(o.categorie)?.nature ?? 'Aucune';
const estDepense = o => genre(o) === 'Depense';
const depense = o => estDepense(o) ? -o.montant : 0; // un achat remboursé vient en moins
const estPrelevement = o => estDepense(o) && (['Prelevement', 'Pret'].includes(o.moyen) || o.categorie === 'Abonnements');
const mois = o => o.date.slice(0, 7);
const lesMois = () => [...new Set(donnees.operations.map(mois))].sort();
const affichees = () => donnees.operations.filter(o => periode === 'tout' || mois(o) === periode);
const moisDavant = () => { const l = lesMois(); return periode === 'tout' ? null : l[l.indexOf(periode) - 1] ?? null; };

/** Un mois en cours se compare au mois d'avant arrêté au même jour, pas au mois entier. */
function comparaison() {
  const avant = moisDavant();
  if (!avant) return null;
  const jour = Math.max(...affichees().map(o => +o.date.slice(8)));
  const enCours = periode === lesMois().at(-1) && jour < 25;
  return { ops: donnees.operations.filter(o => mois(o) === avant && (!enCours || +o.date.slice(8) <= jour)), nom: (enCours ? `au ${jour} ` : 'en ') + nomMois(avant) };
}

// ───────── Échanges avec l'application ─────────

async function appeler(chemin, corps, enCours) {
  const options = corps === undefined ? {} : {
    method: 'POST',
    headers: { 'X-MesComptes': '1', ...(corps instanceof FormData ? {} : { 'Content-Type': 'application/json' }) },
    body: corps instanceof FormData ? corps : JSON.stringify(corps),
  };
  let reponse;
  try { reponse = await fetch(chemin, options); }
  catch { throw new Error(SUR_TELEPHONE ? 'Le PC ne répond pas. Vérifie qu’il est allumé, avec Mes Comptes ouvert.' : "L'application est arrêtée. Ferme cette fenêtre et relance Mes Comptes."); }
  // Le PC a changé de code : la page d'accueil le redemande.
  if (SUR_TELEPHONE && reponse.status === 403) { location.reload(); throw new Error('Le PC a changé de code.'); }
  const texte = await reponse.text();
  let json = {};
  try { if (texte) json = JSON.parse(texte); } catch { /* réponse sans détail */ }
  if (!reponse.ok) throw new Error(json.erreur ?? 'Quelque chose a échoué.');
  if (json.donnees) donnees = json.donnees;
  return json;
}

/** Lance une action, affiche l'erreur éventuelle, puis redessine. */
async function faire(action) {
  try { await action(); } catch (e) { dire(e.message); }
  dessiner();
}

const importer = fichiers => faire(async () => {
  if (!fichiers.length) return;
  const formulaire = new FormData();
  for (const f of fichiers) formulaire.append('fichiers', f);
  const { bilans } = await appeler('/api/import', formulaire);
  const erreurs = bilans.filter(b => b.erreur);
  const nouvelles = somme(bilans, b => b.nouvelles), ignorees = somme(bilans, b => b.avertissements.length);
  if (nouvelles) { periode = lesMois().at(-1); onglet = 'apercu'; }
  dire(erreurs.length ? `${erreurs[0].fichier} : ${erreurs[0].erreur}` + (nouvelles ? ` Les autres fichiers sont lus (${pluriel(nouvelles, 'opération')}).` : '')
    : (nouvelles ? `${pluriel(nouvelles, 'opération')} ajoutée${nouvelles > 1 ? 's' : ''}.` : 'Rien de nouveau : ces opérations étaient déjà là.')
      + (ignorees ? ` ${pluriel(ignorees, 'ligne')} illisible${ignorees > 1 ? 's' : ''}.` : ''));
});

const classer = (op, nom) => faire(async () => {
  const autres = donnees.operations.filter(o => o.commercant === op.commercant && o.id !== op.id).length;
  let tous = true;
  if (autres > 0 && op.categorie !== A_CLASSER) {
    tous = await demander(`Classer aussi ${autres > 1 ? `les ${autres} autres opérations` : "l'autre opération"} « ${op.enseigne} » en « ${nom} » ?`,
      [['Seulement celle-ci', false], ['Toutes', true, true]]);
    if (tous === null) return;
  }
  const { n } = await appeler('/api/classer', { id: op.id, categorie: nom, memeCommercant: tous });
  dire(`« ${op.enseigne} » : ${n > 1 ? `${n} opérations classées` : 'classé'} en ${nom}.` + (tous && op.commercant !== op.id ? ' Les prochains suivront.' : ''));
});

const demanderIA = () => {
  iaEnCours = true;
  dessiner();
  return faire(async () => {
    try {
      const { n } = await appeler('/api/ia/classer', {});
      dire(n ? `L'IA a classé ${pluriel(n, 'opération')}. Vérifie celles marquées « IA ».` : "L'IA n'a rien proposé.");
    } finally { iaEnCours = false; }
  });
};

const etiquette = (texte, titre) => h('span', { class: 'etiquette', title: titre }, texte);
const lesProjets = () => [...new Set(donnees.operations.map(o => o.projet).filter(Boolean))].sort();

/** La fiche d'une opération : pro, à éviter, projet, note. */
function fiche(op) {
  const d = $('dialogue');
  const coche = (cle, texte) => h('label', { class: 'case' }, h('input', { type: 'checkbox', name: cle, checked: op[cle] }), texte);
  const champ = (cle, texte, liste) => h('label', { class: 'champ' }, texte, h('input', { type: 'text', name: cle, value: op[cle] ?? '', list: liste, maxlength: 80 }));
  const formulaire = h('form', { method: 'dialog', onsubmit: () => {
    const v = n => formulaire.elements[n];
    faire(() => appeler('/api/detail', { id: op.id, pro: v('pro').checked, regret: v('regret').checked, projet: v('projet').value, note: v('note').value, comptePour: v('comptePour')?.value }));
  } },
    h('h2', {}, op.enseigne), h('p', { class: 'discret' }, `${jourCourt(op.achat)} · ${euros(op.montant)}` + (op.achat !== op.date ? ` · débité le ${jourCourt(op.date)}` : '')), h('p', { class: 'discret' }, op.libelle),
    coche('regret', 'Dépense que j’aurais préféré éviter'), coche('pro', 'Déplacement professionnel'),
    op.montant > 0 && h('label', { class: 'champ' }, 'Cet argent compte pour', h('select', { name: 'comptePour' },
      [['auto', 'Automatique'], ['meme', 'Le mois où il arrive'], ['suivant', 'Le mois suivant']].map(([v, t]) => h('option', { value: v, selected: v === (op.moisSuivant == null ? 'auto' : op.moisSuivant ? 'suivant' : 'meme') }, t)))),
    champ('projet', 'Projet (sinistre, travaux, vacances…)', 'liste-projets'), champ('note', 'C’est quoi ? (ex. tamagotchi)'),
    h('datalist', { id: 'liste-projets' }, lesProjets().map(p => h('option', { value: p }))),
    h('div', { class: 'choix' }, h('button', { type: 'button', class: 'bouton', onclick: () => d.close() }, 'Annuler'), h('button', { class: 'bouton principal' }, 'Enregistrer')));
  d.oncancel = null;
  d.replaceChildren(formulaire);
  d.showModal();
}

// ───────── Alertes, budgets, projets ─────────

const GRAVITES = { critique: ['✖', 'Important'], attention: ['▲', 'À vérifier'], info: ['●', 'À savoir'] };
const alertesVues = () => donnees.alertes.filter(a => periode === 'tout' || a.mois === periode);

function voirAlerte(a) {
  periode = a.mois; ouverte = null;
  Object.assign(filtres, { texte: a.cherche, categorie: a.categorie, genre: '' });
  allerA('operations');
}

const ligneAlerte = a => h('div', { class: 'alerte ' + a.gravite },
  h('span', { class: 'signe', title: GRAVITES[a.gravite][1], 'aria-label': GRAVITES[a.gravite][1] }, GRAVITES[a.gravite][0]),
  h('div', { class: 'qui' }, h('p', {}, h('strong', {}, a.titre), periode === 'tout' && h('span', { class: 'discret' }, ` · ${nomMois(a.mois)}`)), h('p', { class: 'discret' }, a.detail)),
  (a.cherche || a.categorie) && h('button', { class: 'lien', onclick: () => voirAlerte(a) }, 'Voir'));

function carteAlertes() {
  const l = alertesVues().filter(a => a.gravite !== 'info');
  if (!l.length) return null;
  return carte(`${pluriel(l.length, 'alerte')}`, null, h('div', { class: 'alertes' }, l.slice(0, 3).map(ligneAlerte)),
    h('button', { class: 'lien', onclick: () => allerA('alertes') }, 'Tout voir'));
}

function pageAlertes() {
  const liste = alertesVues(), ops = affichees();
  const regrets = ops.filter(o => o.regret).sort((a, b) => a.montant - b.montant);
  return [
    carte('Alertes et mois excessifs', periode === 'tout' ? 'Toute la période' : nomMois(periode),
      liste.length ? h('div', { class: 'alertes' }, liste.map(ligneAlerte)) : h('p', {}, 'Rien à signaler sur cette période.'),
      lesMois().length < 3 && h('p', { class: 'discret', style: 'margin-top: 12px' }, 'Pour repérer les mois excessifs et les hausses, ajoute au moins trois mois de relevés.')),
    carte('Mes dépenses à éviter', 'Celles que tu as marquées avec « ⋯ » dans les opérations',
      regrets.length ? [h('p', { style: 'margin-bottom: 10px' }, h('strong', {}, euros(somme(regrets, depense))), ` en ${pluriel(regrets.length, 'dépense')}`),
        h('div', { class: 'liste' }, regrets.map(o => h('div', {}, h('span', {}, o.enseigne, h('span', { class: 'discret' }, ` ${o.note ? o.note + ' · ' : ''}${jourCourt(o.achat)} · ${o.categorie}`)), h('span', { class: 'nombre' }, euros(-o.montant)))))]
        : h('p', { class: 'discret' }, 'Aucune pour le moment.')),
  ];
}

function pageBudgets() {
  const m = periode === 'tout' ? lesMois().at(-1) : periode;
  const ops = donnees.operations.filter(o => mois(o) === m && estDepense(o));
  const budgets = lesBudgets();
  const passes = lesMois().filter(x => x < m).slice(-6);
  const lignes = donnees.categories.filter(c => c.type === 'Depense').map(c => ({
    nom: c.nom, dep: somme(ops.filter(o => o.categorie === c.nom), depense), budget: budgets.get(c.nom),
    habituel: passes.length ? somme(donnees.operations.filter(o => passes.includes(mois(o)) && o.categorie === c.nom), depense) / passes.length : 0,
  }));
  const suivis = lignes.filter(l => l.budget != null).sort((a, b) => b.dep / b.budget - a.dep / a.budget);
  const autres = lignes.filter(l => l.budget == null).sort((a, b) => b.dep - a.dep);
  const prevu = somme(suivis, l => l.budget), depense_ = somme(suivis, l => l.dep), reste = Math.round((prevu - depense_) * 100) / 100;
  const chiffre = (t, v) => h('div', {}, h('p', { class: 'discret' }, t), h('p', { class: 'valeur' }, v));
  return [
    suivis.length > 0 && h('section', { class: 'carte resume' },
      h('div', { class: 'phare ' + (reste < 0 ? 'mal' : 'bien') }, h('p', { class: 'discret' }, `${reste < 0 ? 'Dépassement' : 'Il te reste'} en ${nomMois(m)}`), h('p', { class: 'valeur' }, euros(Math.abs(reste)))),
      h('div', { class: 'compte' }, chiffre('Budget prévu', euros(prevu)), chiffre('Déjà dépensé', euros(depense_)))),
    suivis.length > 0 && h('div', { class: 'tuiles' }, suivis.map(tuileBudget)),
    carte(suivis.length ? 'Ajouter un budget' : 'Choisis une catégorie à suivre', `Le montant affiché est ta dépense de ${nomMois(m)}`,
      h('div', { class: 'suggestions' }, autres.map(l => h('button', { class: 'bouton', onclick: () => modifierBudget(l.nom, l.dep, undefined, l.habituel) },
        `+ ${l.nom}`, l.dep > 0 && h('span', { class: 'discret' }, ` ${eurosRonds(l.dep)}`))))),
  ];
}

/** Un projet se suit sur toute la période : un remboursement peut arriver des mois après la dépense. */
function pageProjets() {
  const projets = [...grouper(donnees.operations.filter(o => o.projet), o => o.projet)];
  if (!projets.length) return [carte('Projets et sinistres', null, h('p', {}, 'Dans « Opérations », clique sur « ⋯ » et donne le même nom de projet à un remboursement et aux dépenses qui vont avec.'),
    h('p', { class: 'discret' }, 'Tu verras ce qu’il te reste à payer de ta poche.'))];
  return projets.map(([nom, ops]) => {
    const sorti = -somme(ops.filter(o => o.montant < 0), o => o.montant), recu = somme(ops.filter(o => o.montant > 0), o => o.montant);
    const chiffre = (t, v) => h('div', {}, h('p', { class: 'discret' }, t), h('p', { class: 'valeur' }, euros(v)));
    return carte(nom, pluriel(ops.length, 'opération'),
      h('div', { class: 'compte', style: 'justify-content: flex-start; margin-bottom: 14px' }, chiffre('Dépensé', sorti), chiffre('Reçu', recu), chiffre(sorti >= recu ? 'Reste à ta charge' : 'Reçu en plus', Math.abs(sorti - recu))),
      h('div', { class: 'liste' }, ops.map(o => h('div', {}, h('span', {}, o.enseigne, h('span', { class: 'discret' }, ` ${o.note ? o.note + ' · ' : ''}${jourCourt(o.achat)}`)), h('span', { class: 'nombre' + (o.montant > 0 ? ' entree' : '') }, (o.montant > 0 ? '+' : '') + euros(o.montant))))));
  });
}

// ───────── Comptabilité et conseils ─────────

function pageCompta() {
  const ops = affichees();
  const debit = l => -somme(l.filter(o => o.montant < 0), o => o.montant), credit = l => somme(l.filter(o => o.montant > 0), o => o.montant);
  const net = n => (n > 0 ? '+' : '') + euros(n);
  const table = (entetes, lignes, total) => h('div', { class: 'cadre' }, h('table', { class: 'compta' },
    h('thead', {}, h('tr', {}, entetes.map((t, i) => h('th', { class: i ? 'droite' : null }, t)))),
    h('tbody', {}, [...lignes, total].filter(Boolean).map(l => h('tr', { class: l === total ? 'total' : null }, l.map((c, i) => h('td', { class: i ? 'droite nombre' : null }, c)))))));
  const parCategorie = [...grouper(ops, o => o.categorie)].map(([nom, l]) => ({ nom, d: debit(l), c: credit(l) })).sort((a, b) => b.d - a.d || b.c - a.c);
  let cumul = 0;
  const parMois = lesMois().map(m => {
    const l = donnees.operations.filter(o => mois(o) === m), s = somme(l, o => o.montant);
    cumul = Math.round((cumul + s) * 100) / 100;
    return [nomMois(m), euros(debit(l)), euros(credit(l)), net(s), net(cumul)];
  });
  const chiffre = (t, v) => h('div', {}, h('p', { class: 'discret' }, t), h('p', { class: 'valeur' }, v));
  return [
    h('section', { class: 'carte resume' }, h('div', { class: 'phare' }, h('p', { class: 'discret' }, periode === 'tout' ? 'Solde de la période' : `Solde de ${nomMois(periode)}`), h('p', { class: 'valeur' }, net(somme(ops, o => o.montant)))),
      h('div', { class: 'compte' }, chiffre('Total des débits', euros(debit(ops))), chiffre('Total des crédits', euros(credit(ops))))),
    carte('Par catégorie', 'Tout ce qui sort et tout ce qui entre, virements internes compris',
      table(['Catégorie', 'Débit', 'Crédit'], parCategorie.map(l => [h('span', { class: 'nom' }, logo(l.nom), l.nom), l.d ? euros(l.d) : '', l.c ? euros(l.c) : '']), ['Total', euros(debit(ops)), euros(credit(ops))])),
    carte('Mois par mois', 'Le cumul additionne les soldes depuis le premier relevé', table(['Mois', 'Débits', 'Crédits', 'Solde', 'Cumul'], parMois)),
  ];
}

const QUESTIONS = ['Analyse mes débits et crédits.', 'Où puis-je économiser ?', 'Pourquoi ce mois a-t-il coûté cher ?', 'Pose-moi des questions pour mieux me conseiller.'];

async function poser(texte) {
  if (!texte.trim() || reflechit) return;
  discussion.push({ role: 'user', contenu: texte.trim() });
  reflechit = true;
  dessiner();
  try {
    const { reponse } = await appeler('/api/question', { messages: discussion });
    discussion.push({ role: 'assistant', contenu: reponse || 'Pas de réponse.' });
  } catch (e) { discussion.pop(); dire(e.message); }
  reflechit = false;
  dessiner();
}

function carteDiscussion() {
  if (!ia.disponible) return carte('Pose tes questions', null, h('p', {}, `Lance Ollama sur ${SUR_TELEPHONE ? 'le PC' : 'ce PC'}, avec un modèle Qwen ou Llama.`), h('button', { class: 'bouton', style: 'margin-top: 10px', onclick: chercherIA }, 'Réessayer'));
  const champ = h('input', { type: 'text', id: 'question', placeholder: 'Ta question…', 'aria-label': 'Ta question', maxlength: 2000, autocomplete: 'off' });
  return carte('Pose tes questions', 'IA locale. Elle peut se tromper : vérifie les chiffres.',
    h('div', { class: 'fil', 'aria-live': 'polite' }, discussion.map(m => h('p', { class: 'bulle-' + m.role }, m.contenu)), reflechit && h('p', { class: 'discret' }, "L'IA réfléchit…")),
    h('div', { class: 'suggestions' }, QUESTIONS.map(x => periode === 'tout' ? x.replace('ce mois a-t-il', 'mon dernier mois a-t-il') : x.replace('ce mois', nomMois(periode))).map(q => h('button', { class: 'bouton', disabled: reflechit, onclick: () => poser(q) }, q))),
    h('form', { class: 'filtres', onsubmit: e => { e.preventDefault(); poser(champ.value); } }, champ, h('button', { class: 'bouton principal', disabled: reflechit }, 'Envoyer'),
      discussion.length > 0 && h('button', { type: 'button', class: 'lien', disabled: reflechit, onclick: () => { discussion.length = 0; dessiner(); } }, 'Recommencer')));
}

function pageConseils() {
  const b = donnees.bilan;
  const chiffre = (t, v) => h('div', {}, h('p', { class: 'discret' }, t), h('p', { class: 'valeur' }, euros(v)));
  const objectif = h('input', { type: 'number', min: 0, step: 10, class: 'montant-budget', style: 'width: 140px', value: donnees.objectif || '', 'aria-label': 'Objectif par mois', onchange: e => faire(() => appeler('/api/objectif', { montant: +e.target.value || 0 })) });
  return [
    carte('En moyenne chaque mois', (b.mois > 1 ? `Sur ${b.mois} mois` : 'Sur un seul mois : à confirmer avec d’autres relevés') + (b.mois < Math.min(6, lesMois().length) ? ' · mois en cours non compté' : ''),
      h('div', { class: 'compte', style: 'justify-content: flex-start' }, chiffre('Revenus', b.revenus), chiffre('Virements internes', Math.round((b.reste - b.revenus + b.depenses) * 100) / 100), chiffre('Dépenses', b.depenses), chiffre('dont charges fixes', b.fixes), chiffre('Variation du compte', b.reste)),
      h('label', { class: 'case', style: 'margin-top: 16px; flex-wrap: wrap' }, 'Combien veux-tu mettre de côté par mois ?', objectif, '€')),
    carte('Mes conseils', 'Calculés à partir de tes relevés', h('div', { class: 'alertes' }, donnees.conseils.map(c => h('div', { class: 'alerte' },
      h('div', { class: 'qui' }, h('p', {}, h('strong', {}, c.titre)), h('p', { class: 'discret' }, c.detail)),
      c.parAn > 0 && h('span', { class: 'nombre' }, `${eurosRonds(c.parAn)} par an`))))),
    carteDiscussion(),
  ];
}

// ───────── Budgets ─────────

function tuileBudget({ nom, dep, budget }) {
  const part = dep / budget, niveau = part > 1 ? 'critique' : part > .85 ? 'attention' : 'bon';
  const changer = montant => faire(() => appeler('/api/budget', { categorie: nom, montant: Math.max(1, Math.round(montant * 100) / 100) }));
  const pas = (v, texte) => h('button', { class: 'bouton rond', 'aria-label': `${v > 0 ? 'Augmenter' : 'Diminuer'} ${nom} de 10 €`, onclick: () => changer(budget + v) }, texte);
  return h('section', { class: 'carte tuile ' + niveau },
    h('h2', { class: 'nom' }, logo(nom), nom),
    h('p', {}, h('strong', { class: 'gros' }, euros(Math.abs(budget - dep))), part > 1 ? ' en trop' : ' restants'),
    h('div', { class: 'jauge' }, h('div', { class: 'rail' }, h('i', { style: `width: ${Math.max(0, Math.min(part, 1)) * 100}%` }))),
    h('p', { class: 'discret' }, `${euros(dep)} dépensés`),
    !APERCU && h('div', { class: 'reglage' }, pas(-10, '−'),
      h('button', { class: 'montant', title: 'Saisir un montant', onclick: () => modifierBudget(nom, dep, budget, budget) }, h('span', { class: 'discret' }, 'Budget '), h('strong', {}, euros(budget)), ' ✎'),
      pas(10, '+')));
}

function modifierBudget(nom, dep, budget, habituel) {
  const d = $('dialogue');
  const champ = h('input', { type: 'number', min: 0, step: 'any', class: 'grand', inputmode: 'decimal', 'aria-label': `Budget ${nom}`, value: budget ?? Math.round(habituel || dep || 100) });
  const bouger = pas => h('button', { type: 'button', class: 'bouton', onclick: () => { champ.value = Math.max(0, Math.round((+champ.value + pas) * 100) / 100); } }, (pas > 0 ? '+ ' : '− ') + Math.abs(pas));
  const fixer = montant => { d.close(); faire(() => appeler('/api/budget', { categorie: nom, montant })); };
  d.oncancel = null;
  d.replaceChildren(h('form', { onsubmit: e => { e.preventDefault(); fixer(+champ.value || 0); } },
    h('h2', {}, `Budget : ${nom}`), h('p', { class: 'discret' }, `Dépensé : ${euros(dep)}`),
    h('div', { class: 'saisie' }, champ, h('span', {}, '€ par mois')),
    h('div', { class: 'pas' }, [-50, -10, 10, 50].map(bouger)),
    h('div', { class: 'choix' }, budget != null && h('button', { type: 'button', class: 'lien', onclick: () => fixer(0) }, 'Retirer'),
      h('button', { type: 'button', class: 'bouton', onclick: () => d.close() }, 'Annuler'), h('button', { class: 'bouton principal' }, 'Enregistrer'))));
  d.showModal();
}

// ───────── Accueil : budget et réel ─────────

const lesBudgets = () => new Map(donnees.budgets.map(b => [b.categorie, b.montant]));
const moisSuivant = m => { const [a, n] = m.split('-').map(Number); return n === 12 ? `${a + 1}-01` : `${a}-${String(n + 1).padStart(2, '0')}`; };
const deMois = m => (/^[aeiouéâ]/i.test(nomCourt(m)) ? 'd’' : 'de ') + nomCourt(m);
const moisAvant = m => { const [a, n] = m.split('-').map(Number); return n === 1 ? `${a - 1}-12` : `${a}-${String(n - 1).padStart(2, '0')}`; };
const nomCourt = m => new Date(m + '-01T12:00').toLocaleDateString('fr-FR', { month: 'long' });

/** L'argent de fin de mois sert au mois suivant : paie dès le 20, virement entre vous dès le 25, sauf choix contraire. */
function moisRevenu(o) {
  if (o.montant <= 0) return mois(o);
  const jour = +o.date.slice(8);
  const auto = o.categorie === 'Salaire' ? jour >= 20 : o.categorie === 'Virements internes' && jour >= 25;
  return o.moisSuivant ?? auto ? moisSuivant(mois(o)) : mois(o);
}

/** Un passage d'un de tes comptes à l'autre, tous deux dans l'appli, n'est ni une rentrée ni une sortie. */
function passagesEntreComptes() {
  const internes = donnees.operations.filter(o => genre(o) === 'Interne'), vus = new Set();
  for (const o of internes.filter(o => o.montant > 0)) {
    const depart = internes.find(x => !vus.has(x.id) && x.montant === -o.montant && x.compte !== o.compte && x.date === o.date);
    if (depart) vus.add(o.id).add(depart.id);
  }
  return vus;
}

/** Un écart global n'a de sens que si chaque poste dépensé a son budget ; les revenus se comparent en bloc. */
function totaux(liste, aDepenser) {
  const fixes = liste.filter(l => l.budget != null), reel = somme(liste, l => l.reel), budget = fixes.length ? somme(fixes, l => l.budget) : null;
  const complet = budget != null && (!aDepenser || liste.every(l => l.budget != null || !l.reel));
  return { reel, budget, ecart: complet ? Math.round((reel - budget) * 100) / 100 : null };
}

function chiffresDuMois(m = periode === 'tout' ? lesMois().at(-1) : periode) {
  const passages = passagesEntreComptes();
  const sorties = donnees.operations.filter(o => mois(o) === m && estDepense(o));
  // Les virements entre titulaires alimentent le compte ; l'argent mis de côté n'est pas un revenu en moins.
  const recu = o => genre(o) === 'Revenu' || (genre(o) === 'Interne' && !passages.has(o.id) && (o.montant > 0 || o.categorie === 'Virements internes'));
  const entrees = donnees.operations.filter(o => recu(o) && moisRevenu(o) === m);
  const pourApres = somme(donnees.operations.filter(o => recu(o) && mois(o) === m && moisRevenu(o) !== m), o => o.montant);
  const moisConnu = lesMois().includes(moisAvant(m)), saisi = moisConnu ? 0 : donnees.reports?.[m] ?? 0;
  const deAvant = l => somme(l.filter(o => mois(o) !== m), o => o.montant);
  const budgets = lesBudgets();
  const ligne = (c, reel) => ({ c, nom: c.nom, budget: budgets.get(c.nom), reel });
  const depenses = donnees.categories.filter(c => c.type === 'Depense').map(c => ligne(c, somme(sorties.filter(o => o.categorie === c.nom), depense))).filter(l => l.reel || l.budget != null);
  const aClasser = somme(sorties.filter(o => !categorie(o.categorie)), depense);
  if (aClasser) depenses.push({ nom: A_CLASSER, reel: aClasser });
  const revenus = donnees.categories.filter(c => c.type === 'Revenu').map(c => ligne(c, somme(entrees.filter(o => o.categorie === c.nom), o => o.montant))).filter(l => l.reel || l.budget != null);
  const autres = [['Virements internes', entrees.filter(o => genre(o) === 'Interne')], [A_CLASSER, entrees.filter(o => genre(o) === 'Revenu' && !categorie(o.categorie))]];
  for (const [nom, l] of autres) if (l.length) revenus.push({ nom, reel: somme(l, o => o.montant) });
  for (const l of revenus) l.avant = deAvant(entrees.filter(o => l.nom === 'Virements internes' ? genre(o) === 'Interne' : o.categorie === l.nom));
  if (saisi) revenus.push({ nom: `Reçu fin ${nomCourt(moisAvant(m))}`, reel: saisi, saisi: true });
  const reporte = Math.round((saisi + deAvant(entrees)) * 100) / 100;
  const groupe = (nom, liste, aDepenser = true) => ({ nom, ...totaux(liste, aDepenser), aDepenser });
  const de = n => depenses.filter(l => l.c?.nature === n);
  const recap = [groupe('Revenus', revenus, false), groupe('Charges fixes', de('Fixe')), groupe('Vie courante', de('Courante')), groupe('Plaisirs', de('Plaisir'))];
  if (aClasser) recap.push(groupe(A_CLASSER, depenses.filter(l => !l.c)));
  const reste = Math.round((recap[0].reel - somme(depenses, l => l.reel)) * 100) / 100;
  recap.push({ nom: 'Épargne', reel: reste, budget: donnees.objectif || null, ecart: donnees.objectif ? Math.round((reste - donnees.objectif) * 100) / 100 : null, aDepenser: false });
  // Les salaires du mois : les paies, et l'argent de fin du mois d'avant (virement entre vous ou montant saisi).
  const salaires = [...(saisi ? [saisi] : []), ...entrees.filter(o => o.categorie === 'Salaire' || (o.categorie === 'Virements internes' && mois(o) !== m)).sort((a, b) => a.date.localeCompare(b.date)).map(o => o.montant)];
  return { m, depenses, revenus, recap, reste, reporte, pourApres, moisConnu, salaires };
}

function carteBudgetReel(d) {
  const groupes = d.recap.filter(g => g.nom !== A_CLASSER);
  const L = 460, H = 200, g = { gauche: 52, bas: 34, haut: 8 };
  const max = Math.max(100, ...groupes.flatMap(x => [x.budget ?? 0, x.reel]));
  const pas = [100, 200, 500, 1000, 2000, 5000, 10000, 20000].find(p => max / p <= 5) ?? 50000;
  const haut = Math.ceil(max / pas) * pas, y = v => g.haut + (H - g.haut - g.bas) * (1 - v / haut), large = (L - g.gauche) / groupes.length;
  const barre = (x, v, fill, nom, texte) => h('rect', { x, y: y(Math.max(v, 0)), width: 24, height: Math.max(0, y(0) - y(Math.max(v, 0))), rx: 3, fill, ...bulle(euros(v), `${nom}, ${texte}`) });
  return carte('Budget et réel', 'Budget : les montants que tu as fixés',
    h('div', { class: 'legende', style: 'margin-bottom: 8px' }, [['Budget', 'var(--prevu)'], ['Réel', 'var(--accent)']].map(([n, c]) => h('span', {}, h('i', { class: 'pastille', style: `background: ${c}` }), n))),
    h('svg', { viewBox: `0 0 ${L} ${H}`, width: '100%', role: 'img', 'aria-label': 'Budget et dépenses réelles par type' },
      Array.from({ length: Math.round(haut / pas) + 1 }, (_, i) => i * pas).map(v => [h('line', { class: 'grille', x1: g.gauche, x2: L, y1: y(v), y2: y(v) }), h('text', { x: g.gauche - 6, y: y(v) + 4, 'text-anchor': 'end' }, eurosRonds(v))]),
      groupes.map((x, i) => {
        const centre = g.gauche + large * (i + .5);
        return [x.budget != null && barre(centre - 26, x.budget, 'var(--prevu)', x.nom, 'budget'), barre(centre + 2, x.reel, 'var(--accent)', x.nom, 'réel'), h('text', { x: centre, y: H - 14, 'text-anchor': 'middle' }, x.nom)];
      })),
    !donnees.budgets.length && h('p', { class: 'discret' }, 'Fixe des budgets pour comparer.'));
}

function carteCamembert(d) {
  const parts = NATURES.map(n => ({ ...n, montant: Math.max(0, somme(d.depenses.filter(l => (l.c?.nature ?? 'Aucune') === n.cle), l => l.reel)) })).filter(p => p.montant > 0);
  const total = somme(parts, p => p.montant);
  if (!total) return null;
  let angle = 0;
  const point = (a, r = 90) => [100 + r * Math.sin(a * 2 * Math.PI), 100 - r * Math.cos(a * 2 * Math.PI)];
  return carte('Répartition réelle', nomMois(d.m),
    h('svg', { class: 'camembert', viewBox: '0 0 200 200', role: 'img', 'aria-label': 'Répartition des dépenses' }, parts.map(p => {
      const part = p.montant / total, a = angle, b = angle += part;
      const [x0, y0] = point(a), [x1, y1] = point(b), [tx, ty] = point((a + b) / 2, 58);
      const info = bulle(euros(p.montant), `${p.nom}, ${pourcent(part)}`);
      return [part > .999 ? h('circle', { cx: 100, cy: 100, r: 90, fill: p.couleur, ...info })
        : h('path', { d: `M100,100L${x0},${y0}A90,90 0 ${part > .5 ? 1 : 0} 1 ${x1},${y1}Z`, fill: p.couleur, stroke: 'var(--carte)', 'stroke-width': 2, ...info }),
        part >= .07 && h('text', { class: 'dans', x: tx, y: ty + 4, 'text-anchor': 'middle' }, pourcent(part))];
    })),
    h('div', { class: 'legende' }, parts.map(p => h('span', {}, h('i', { class: 'pastille', style: `background: ${p.couleur}` }), p.nom))));
}

function saisirReport(d) {
  const f = $('dialogue'), avant = nomCourt(moisAvant(d.m));
  const champ = h('input', { type: 'number', min: 0, step: 'any', class: 'grand', inputmode: 'decimal', 'aria-label': `Argent reçu fin ${avant}`, value: donnees.reports?.[d.m] ?? '' });
  f.oncancel = null;
  f.replaceChildren(h('form', { onsubmit: e => { e.preventDefault(); f.close(); faire(() => appeler('/api/report', { mois: d.m, montant: +champ.value || 0 })); } },
    h('h2', {}, `Argent reçu fin ${avant}`), h('p', { class: 'discret' }, `Paie et virements de fin ${avant}, qui servent à ${nomCourt(d.m)}.`),
    h('div', { class: 'saisie' }, champ, h('span', {}, '€')),
    h('div', { class: 'choix' }, h('button', { type: 'button', class: 'bouton', onclick: () => f.close() }, 'Annuler'), h('button', { class: 'bouton principal' }, 'Enregistrer'))));
  f.showModal();
}

function cartesTableaux(d) {
  const ecart = (e, aDepenser) => e == null ? '' : h('span', { class: (aDepenser ? e > 0 : e < 0) ? 'mal' : 'bien' }, (e > 0 ? '+' : '') + euros(e));
  const nomLigne = l => h('span', { class: 'nom' }, logo(l.nom), l.c && !APERCU ? h('button', { class: 'lien', title: 'Modifier le budget', onclick: () => modifierBudget(l.nom, l.reel, l.budget, l.reel) }, l.nom) : l.nom, l.avant > 0 && h('span', { class: 'discret' }, `dont ${euros(l.avant)} de fin ${nomCourt(moisAvant(d.m))}`));
  const table = (titre, liste, aDepenser) => {
    if (!liste.length) return null;
    const t = totaux(liste, aDepenser);
    // Sans aucun budget, des colonnes de tirets n'apprennent rien.
    const avec = t.budget != null;
    const colonnes = ['nom', avec && 'prevu', 'reel', avec && 'ecart'].filter(Boolean);
    const titres = { nom: 'Poste', prevu: 'Budget', reel: aDepenser ? 'Dépensé' : 'Reçu', ecart: 'Écart' };
    const ligne = (cellules, classe) => h('tr', { class: classe }, colonnes.map(c => h('td', { class: c === 'nom' ? null : `droite nombre ${c}` }, cellules[c])));
    return h('div', { class: 'bloc' }, h('h3', {}, titre),
      h('table', { class: 'compta' },
        h('thead', {}, h('tr', {}, colonnes.map(c => h('th', { class: c === 'nom' ? null : `droite ${c}` }, titres[c])))),
        h('tbody', {},
          [...liste].sort((a, b) => b.reel - a.reel).map(l => ligne({ nom: nomLigne(l), prevu: l.budget != null ? euros(l.budget) : '—', reel: euros(l.reel), ecart: ecart(l.budget != null ? Math.round((l.reel - l.budget) * 100) / 100 : null, aDepenser) })),
          ligne({ nom: 'Total', prevu: avec && euros(t.budget), reel: euros(t.reel), ecart: ecart(t.ecart, aDepenser) }, 'total'))));
  };
  const entrees = somme(d.revenus, l => l.reel), sorties = somme(d.depenses, l => l.reel), reste = Math.round((entrees - sorties) * 100) / 100;
  const max = Math.max(entrees, sorties, 1);
  const cote = (classe, titre, montant) => h('div', { class: 'cote ' + classe }, h('p', {}, titre), h('p', { class: 'valeur' }, euros(montant)),
    h('div', { class: 'rail' }, h('i', { style: `width: ${100 * Math.max(0, montant) / max}%` })));
  const colonne = (classe, titre, total, ...blocs) => h('section', { class: 'carte colonne ' + classe },
    h('header', {}, h('h2', {}, titre), h('strong', { class: 'nombre' }, euros(total))), ...blocs);
  return h('div', { class: 'comptes' },
    h('section', { class: 'carte' },
      h('header', {}, h('h2', {}, `Rentré et sorti, ${nomMois(d.m)}`), h('p', { class: 'discret' }, 'Virements entre vous compris')),
      h('div', { class: 'face' }, cote('entre', '⬇ Ce qui rentre', entrees), cote('sort', '⬆ Ce qui sort', sorties)),
      h('p', { class: 'solde ' + (reste < 0 ? 'mal' : 'bien') }, reste < 0 ? `Il manque ${euros(-reste)}` : `Il reste ${euros(reste)}`,
        donnees.objectif > 0 && h('span', { class: 'discret' }, ` · objectif d’épargne ${euros(donnees.objectif)}`))),
    h('div', { class: 'tableaux' },
      colonne('entre', '⬇ Ce qui rentre', entrees, table('Revenus', d.revenus, false),
        d.pourApres > 0 && h('p', { class: 'apres' }, `➡ ${euros(d.pourApres)} reçus fin ${nomCourt(d.m)} : comptés en ${nomCourt(moisSuivant(d.m))}.`),
        !d.moisConnu && h('p', { class: 'discret' }, `Relevé manquant : ${nomMois(moisAvant(d.m))}. Ajoute-le`, !APERCU && [' ou ', h('button', { class: 'lien', onclick: () => saisirReport(d) }, `saisis l’argent reçu fin ${nomCourt(moisAvant(d.m))}`)], '.'),
        h('p', { class: 'discret' }, 'Pour changer le mois d’une somme : Opérations, puis « ⋯ ».')),
      colonne('sort', '⬆ Ce qui sort', sorties,
        table('Dépenses fixes', d.depenses.filter(l => l.c?.nature === 'Fixe'), true),
        table('Dépenses variables', d.depenses.filter(l => l.c?.nature !== 'Fixe'), true))));
}

// ───────── Personnalisation ─────────

const NOUVELLE = '__nouvelle';
const TEINTES = [['fixe', 'Charges fixes'], ['courante', 'Vie courante'], ['plaisir', 'Plaisirs'], ['aucune', A_CLASSER], ['accent', 'Boutons et liens']];

function appliquerCouleurs() {
  for (const [cle] of TEINTES) {
    const c = donnees.couleurs?.[cle];
    if (c) document.documentElement.style.setProperty('--' + cle, c);
    else document.documentElement.style.removeProperty('--' + cle);
  }
}

const couleurActuelle = valeur => /^var\(/.test(valeur) ? getComputedStyle(document.documentElement).getPropertyValue(valeur.slice(4, -1)).trim() : valeur;
const colorer = (cle, couleur) => faire(() => appeler('/api/couleur', { cle, couleur }));
const choixNature = () => h('select', { 'aria-label': 'Type de dépense' }, NATURES.slice(0, 3).map(n => h('option', { value: n.cle, selected: n.cle === 'Courante' }, n.nom)));
const champNom = () => h('input', { type: 'text', placeholder: 'Nom (ex. Animaux)', 'aria-label': 'Nom de la nouvelle catégorie', maxlength: 40, required: true });

/** Créer la catégorie au moment du doute, et y ranger l'opération. */
function nouvelleCategorie(op, liste) {
  liste.value = op.categorie;
  const d = $('dialogue'), nom = champNom(), type = choixNature();
  d.oncancel = null;
  d.replaceChildren(h('form', { onsubmit: e => {
    e.preventDefault();
    d.close();
    faire(async () => {
      await appeler('/api/categorie', { nom: nom.value, nature: type.value, supprimer: false });
      await classer(op, donnees.categories.filter(c => c.perso).at(-1).nom);
    });
  } }, h('h2', {}, 'Nouvelle catégorie'), h('p', { class: 'discret' }, `Pour « ${op.enseigne} »`), nom, type,
    h('div', { class: 'choix' }, h('button', { type: 'button', class: 'bouton', onclick: () => d.close() }, 'Annuler'), h('button', { class: 'bouton principal' }, 'Créer'))));
  d.showModal();
}

function pagePerso() {
  const teinte = (cle, libelle, defaut) => h('div', {}, h('span', {}, libelle), h('span', { class: 'teinte' },
    donnees.couleurs[cle] && h('button', { class: 'lien', onclick: () => colorer(cle, null) }, 'D’origine'),
    h('input', { type: 'color', value: donnees.couleurs[cle] ?? couleurActuelle(defaut), 'aria-label': `Couleur : ${libelle}`, onchange: e => colorer(cle, e.target.value) })));
  const nom = champNom(), type = choixNature();
  return [
    carte('Mes couleurs', 'Clique sur un carré pour changer',
      h('div', { class: 'liste' }, TEINTES.map(([cle, libelle]) => teinte(cle, libelle, `var(--${cle})`))),
      Object.keys(donnees.couleurs).length > 0 && h('button', { class: 'bouton', style: 'margin-top: 14px', onclick: () => colorer(null, null) }, 'Tout remettre d’origine')),
    carte('Mes catégories', 'Aussi depuis chaque liste de catégories',
      h('form', { class: 'filtres', onsubmit: e => { e.preventDefault(); faire(() => appeler('/api/categorie', { nom: nom.value, nature: type.value, supprimer: false })); } }, nom, type, h('button', { class: 'bouton' }, 'Ajouter')),
      h('div', { class: 'liste', style: 'margin-top: 14px' }, donnees.categories.filter(c => c.type === 'Depense').sort((a, b) => !!b.perso - !!a.perso).map(c => h('div', {},
        h('span', {}, c.nom, c.perso && etiquette('À moi')),
        h('span', { class: 'teinte' },
          c.perso && h('button', { class: 'lien', onclick: () => faire(async () => {
            if (await demander(`Supprimer « ${c.nom} » ? Ses opérations seront reclassées.`, [['Annuler', false, true], ['Supprimer', true]])) await appeler('/api/categorie', { nom: c.nom, nature: c.nature, supprimer: true });
          }) }, 'Supprimer'),
          h('input', { type: 'color', value: donnees.couleurs['cat:' + c.nom] ?? couleurActuelle(NATURES.find(n => n.cle === c.nature).couleur), 'aria-label': `Couleur : ${c.nom}`, onchange: e => colorer('cat:' + c.nom, e.target.value) })))))),
  ];
}

// ───────── Téléphones ─────────

async function partager(action) {
  const etat = await appeler('/api/telephones', typeof action === 'string' ? { action } : undefined);
  const d = $('dialogue');
  const bouton = (texte, a, principal) => h('button', { class: 'bouton' + (principal ? ' principal' : ''), onclick: () => { d.close(); faire(() => partager(a)); } }, texte);
  d.oncancel = null;
  if (d.open) d.close();
  d.replaceChildren(h('h2', {}, 'Téléphones et autre PC'), ...(etat.actif ? [
    h('p', {}, '1. Téléphone : installe MesComptes.apk. Autre PC : ouvre Mes Comptes, puis « Relier à un autre PC ».'),
    h('p', {}, '2. L’adresse, si on te la demande :'), h('p', { class: 'gros' }, etat.adresses[0] ?? 'Ce PC n’est pas connecté au réseau'),
    etat.adresses.length > 1 ? h('p', { class: 'discret' }, 'Sinon : ' + etat.adresses.slice(1).join(', ')) : '',
    h('p', {}, '3. Le code :'), h('p', { class: 'gros' }, etat.code.replace(/(\d{4})/, '$1 ')),
    h('p', { class: 'discret' }, `Empreinte à comparer : ${etat.empreinte}`),
    h('p', { class: 'discret' }, 'Laisse cette application ouverte sur le PC. Ces informations donnent accès à tes comptes.'),
  ] : [h('p', {}, 'Tes téléphones verront ces comptes, et ton autre PC pourra se synchroniser, sur le wifi de la maison. La connexion est chiffrée et protégée par un code.'),
    h('p', { class: 'discret' }, 'Windows peut demander une autorisation : accepte pour les réseaux privés seulement.')]),
    h('div', { class: 'choix' }, etat.actif && bouton('Désactiver', 'desactiver'), etat.actif && bouton('Nouveau code', 'renouveler'), !etat.actif && bouton('Activer', 'activer', true),
      h('button', { class: 'bouton', onclick: () => d.close() }, 'Fermer')));
  d.showModal();
}

// ───────── Relier ce PC à un autre ─────────

function relier() {
  const d = $('dialogue');
  const suite = h('div', { class: 'relier' });
  const erreur = h('p', { class: 'erreur', role: 'alert' });
  const fermer = h('button', { type: 'button', class: 'bouton', onclick: () => d.close() }, 'Annuler');
  const essayer = async action => { erreur.textContent = ''; try { await action(); } catch (e) { erreur.textContent = e.message; } };

  const demanderCode = pc => {
    const code = h('input', { type: 'text', class: 'intitule', inputmode: 'numeric', autocomplete: 'off', maxlength: 12, placeholder: 'Code à 8 chiffres', 'aria-label': 'Code affiché sur l’autre PC' });
    const ok = h('button', { class: 'bouton principal' }, 'Relier');
    suite.replaceChildren(h('form', { class: 'relier', onsubmit: e => { e.preventDefault(); ok.disabled = true; essayer(async () => {
      try { await appeler('/api/liaison', { action: 'relier', adresse: pc.adresse, empreinte: pc.empreinte, code: code.value }); liaison.adresse = pc.adresse; d.close(); dessiner(); synchroniser(); } finally { ok.disabled = false; }
    }); } },
      h('p', {}, `PC trouvé : ${pc.adresse}`), h('p', {}, 'Vérifie que son empreinte est la même que sur l’autre écran :'), h('p', { class: 'gros' }, pc.empreinte),
      h('p', {}, 'Puis tape le code affiché là-bas.'), code, h('div', { class: 'choix' }, fermer, ok)));
    code.focus();
  };

  const chercher = adresse => essayer(async () => {
    suite.replaceChildren(h('p', { class: 'discret' }, 'Je cherche l’autre PC…'), h('div', { class: 'choix' }, fermer));
    let trouves = [];
    try { trouves = (await appeler('/api/liaison', { action: 'chercher', adresse })).trouves; }
    finally { if (trouves.length === 1) demanderCode(trouves[0]); else choisir(trouves, adresse); }
  });

  const choisir = (trouves, adresse) => {
    const champ = h('input', { type: 'text', class: 'intitule', value: adresse ?? '', placeholder: '192.168.1.20:5443', 'aria-label': 'Adresse de l’autre PC', autocomplete: 'off' });
    suite.replaceChildren(trouves.length ? h('div', { class: 'relier' }, h('p', {}, 'Plusieurs PC trouvés. Choisis le bon :'), trouves.map(t => h('button', { class: 'bouton', onclick: () => demanderCode(t) }, `${t.adresse} · ${t.empreinte}`)))
      : h('form', { class: 'relier', onsubmit: e => { e.preventDefault(); chercher(champ.value); } }, h('p', {}, 'Je ne trouve pas l’autre PC. Le partage y est-il activé ? Tu peux aussi taper son adresse :'), champ,
        h('div', { class: 'choix' }, fermer, h('button', { type: 'button', class: 'bouton', onclick: () => chercher() }, 'Chercher encore'), h('button', { class: 'bouton principal' }, 'Continuer'))));
  };

  suite.replaceChildren(h('p', {}, 'Sur l’autre PC, ouvre Mes Comptes, clique sur « Téléphones et autre PC » en bas, puis « Activer ».'),
    donnees.operations.length > 0 && h('p', { class: 'discret' }, 'Rien ne change tout de suite : tu choisiras ensuite quelle version garder.') || '',
    h('div', { class: 'choix' }, fermer, h('button', { class: 'bouton principal', onclick: () => chercher() }, 'C’est fait, chercher')));
  d.oncancel = null;
  d.replaceChildren(h('h2', {}, 'Relier à un autre PC'), suite, erreur);
  d.showModal();
}

async function delier() {
  if (!await demander('Enlever le lien avec l’autre PC ? Les comptes ne changent pas.', [['Annuler', false, true], ['Enlever le lien', true]])) return;
  liaison = await appeler('/api/liaison', { action: 'quitter' });
}

/** Le nom de ce PC : il s'affiche au moment de choisir une version. */
function nommer(ensuite) {
  const d = $('dialogue'), champ = h('input', { type: 'text', class: 'intitule', value: liaison.ici ?? '', maxlength: 30, placeholder: 'Ex. PC salon', 'aria-label': 'Nom de ce PC', autocomplete: 'off' });
  d.oncancel = null;
  if (d.open) d.close();
  d.replaceChildren(h('form', { onsubmit: async e => {
    e.preventDefault(); d.close();
    await faire(async () => { liaison.ici = (await appeler('/api/nom', { nom: champ.value })).ici; });
    ensuite?.();
  } }, h('h2', {}, 'Nom de ce PC'), h('p', { class: 'discret' }, 'Pour le reconnaître quand tu synchronises. Chaque PC garde le sien.'), champ,
    h('div', { class: 'choix' }, h('button', { type: 'button', class: 'bouton', onclick: () => d.close() }, 'Annuler'), h('button', { class: 'bouton principal' }, 'Enregistrer'))));
  d.showModal();
  champ.select();
}

/** Compare les deux PC, puis demande laquelle des deux versions garder. */
async function synchroniser() {
  if (!liaison.adresse) return relier();
  dire('Je regarde l’autre PC…');
  let v;
  try { v = await appeler('/api/synchro'); }
  catch (e) {
    $('message').hidden = true;
    if (await demander(e.message, [['Relier à nouveau', 'relier'], ['Fermer', null, true]])) relier();
    return;
  }
  $('message').hidden = true;
  const { ici, autre } = v;
  liaison.nom = autre.nom;
  dessinerPied();
  if (ici.modifie === autre.modifie) { dire('Les deux PC ont déjà les mêmes comptes.'); return; }
  const quand = d => new Date(d).getFullYear() < 2000 ? 'jamais modifié' : 'Modifié le ' + new Date(d).toLocaleDateString('fr-FR', { weekday: 'long', day: 'numeric', month: 'long' }) + ' à ' + new Date(d).toLocaleTimeString('fr-FR', { hour: '2-digit', minute: '2-digit' });
  const d = $('dialogue'), recent = ici.modifie > autre.modifie ? ici : autre;
  const garder = (choix, x) => async () => {
    const perdue = choix === 'ici' ? autre : ici;
    if (!x.operations && perdue.operations && !await demander('Cette version est vide. La garder viderait les comptes des deux PC.', [['Annuler', false, true], ['Vider les deux', true]])) return;
    d.close();
    faire(async () => { await appeler('/api/synchro', { garder: choix, ici: ici.modifie, autre: autre.modifie }); periode = null; dire('C’est synchronisé : les deux PC ont les mêmes comptes.'); });
  };
  const version = (choix, titre, x) => h('button', { class: 'version', onclick: garder(choix, x) },
    h('strong', {}, x.nom), h('span', { class: 'discret' }, titre), x === recent && etiquette('La plus récente'),
    h('span', {}, quand(x.modifie)), h('span', { class: 'discret' }, x.operations ? `${pluriel(x.operations, 'opération')}, jusqu’au ${jourCourt(x.derniere)}` : 'Aucune opération'));
  d.oncancel = null;
  d.replaceChildren(h('h2', {}, 'Quelle version garder ?'), h('p', { class: 'discret' }, 'Elle remplacera l’autre : ce qui a été changé seulement sur l’autre PC ne sera plus affiché.'),
    h('div', { class: 'versions' }, version('ici', 'Ce PC', ici), version('autre', 'L’autre PC', autre)),
    h('div', { class: 'choix' }, h('button', { class: 'lien', onclick: () => nommer(synchroniser) }, 'Renommer ce PC'), h('button', { class: 'bouton', onclick: () => d.close() }, 'Annuler')));
  d.showModal();
}

/** Reprend les changements faits sur un autre appareil, sans gêner une saisie en cours. */
async function actualiser() {
  if (document.hidden || $('dialogue').open || iaEnCours || reflechit || document.activeElement?.matches('input, select, textarea')) return;
  const avant = JSON.stringify(donnees);
  try { donnees = await appeler('/api/donnees'); } catch { return; }
  if (JSON.stringify(donnees) !== avant) dessiner();
}

// ───────── Infobulle ─────────

function montrerBulle(evenement, valeur, ...lignes) {
  const b = $('infobulle');
  b.replaceChildren(h('strong', {}, valeur), ...lignes.filter(Boolean).map(l => typeof l === 'string' ? h('div', { class: 'discret' }, l) : l));
  b.hidden = false;
  const cible = evenement.currentTarget.getBoundingClientRect();
  const x = evenement.clientX || cible.left + cible.width / 2, y = evenement.clientY || cible.top;
  b.style.left = Math.max(8, Math.min(x + 14, innerWidth - b.offsetWidth - 8)) + 'px';
  b.style.top = (y + 16 + b.offsetHeight > innerHeight ? y - b.offsetHeight - 12 : y + 16) + 'px';
}
const cacherBulle = () => $('infobulle').hidden = true;
const bulle = (valeur, ...lignes) => ({
  onpointermove: e => montrerBulle(e, valeur, ...lignes), onpointerleave: cacherBulle,
  onfocus: e => montrerBulle(e, valeur, ...lignes), onblur: cacherBulle,
});

// ───────── Morceaux de page ─────────

const carte = (titre, precision, ...contenu) =>
  h('section', { class: 'carte' }, h('header', {}, h('h2', {}, titre), precision && h('span', { class: 'discret' }, precision)), ...contenu);

function choixCategorie(op, nom = `Catégorie de ${op.enseigne}`) {
  const groupe = (titre, filtre) => h('optgroup', { label: titre }, donnees.categories.filter(filtre).map(c => h('option', { value: c.nom }, c.nom)));
  const s = h('select', {
    'aria-label': nom, class: op.categorie === A_CLASSER ? 'a-classer' : null, disabled: !!APERCU,
    onchange: e => e.target.value === NOUVELLE ? nouvelleCategorie(op, e.target) : classer(op, e.target.value),
  },
    op.categorie === A_CLASSER && h('option', { value: A_CLASSER, disabled: true }, 'Choisir…'),
    NATURES.slice(0, 3).map(n => groupe(n.nom, c => c.type === 'Depense' && c.nature === n.cle)),
    groupe('Revenus', c => c.type === 'Revenu'), groupe('Ni dépense ni revenu', c => c.type === 'Interne'),
    h('option', { value: NOUVELLE }, '+ Nouvelle catégorie…'));
  s.value = op.categorie;
  return s;
}

function carteAClasser(ops) {
  const groupes = [...grouper(ops.filter(o => o.categorie === A_CLASSER), o => o.commercant).values()]
    .sort((a, b) => Math.abs(somme(b, o => o.montant)) - Math.abs(somme(a, o => o.montant)));
  if (!groupes.length) return null;
  return h('section', { class: 'carte' },
    h('header', {}, h('div', {}, h('h2', {}, `${pluriel(groupes.length, 'commerçant')} à classer`),
      h('p', { class: 'discret' }, "Choisis une fois : l'application s'en souviendra pour les prochains relevés.")),
      ia.disponible && h('button', { class: 'bouton', disabled: iaEnCours, onclick: demanderIA }, iaEnCours ? "L'IA réfléchit…" : "Demander à l'IA")),
    h('div', { class: 'trier' }, groupes.map(g => h('div', { class: 'rang' },
      logo(A_CLASSER), h('div', { class: 'qui' }, h('p', {}, g[0].enseigne), h('p', { class: 'discret' }, [jourCourt(g[0].achat), g[0].motif, g.length > 1 && `${g.length} fois`].filter(Boolean).join(' · '))),
      h('span', { class: 'nombre' }, euros(somme(g, o => o.montant))), choixCategorie(g[0])))));
}

function carteResume(ops, d) {
  const depenses = somme(ops, depense);
  const revenus = somme(ops.filter(o => genre(o) === 'Revenu'), o => o.montant);
  const internes = somme(ops.filter(o => genre(o) === 'Interne'), o => o.montant);
  const avant = comparaison();
  const ecart = avant && depenses - somme(avant.ops, depense);
  const signe = n => (n > 0 ? '+' : '') + euros(n);
  const chiffre = (nom, valeur) => h('div', {}, h('p', { class: 'discret' }, nom), h('p', { class: 'valeur' }, valeur));
  return h('section', { class: 'carte resume accueil' },
    h('div', { class: 'phare' }, h('p', { class: 'discret' }, periode === 'tout' ? 'Dépensé sur toute la période' : `Dépensé en ${nomMois(periode)}`),
      h('p', { class: 'valeur' }, euros(depenses)),
      avant && h('p', { class: 'discret' }, `${eurosRonds(Math.abs(ecart))} de ${ecart > 0 ? 'plus' : 'moins'} qu'${avant.nom}`)),
    periode !== 'tout' ? h('div', { class: 'compte' },
      h('div', { class: 'salaire' }, h('p', { class: 'discret' }, `Salaire ${deMois(d.m)}`), h('p', { class: 'valeur' }, euros(somme(d.salaires, x => x)),
        d.salaires.length > 1 && h('span', { class: 'discret' }, ` (${d.salaires.map(euros).join(' + ')})`)),
        !d.moisConnu && !d.reporte && !APERCU && h('button', { class: 'bouton', onclick: () => saisirReport(d) }, `Ajouter celui de fin ${nomCourt(moisAvant(d.m))}`)),
      chiffre('Autres rentrées', signe(Math.round((d.recap[0].reel - somme(d.salaires, x => x)) * 100) / 100)),
      chiffre('Dépenses', signe(-depenses)), chiffre(d.reste < 0 ? 'Il manque' : 'Il reste', euros(Math.abs(d.reste))))
    : h('div', { class: 'compte' }, chiffre('Revenus', signe(revenus)), chiffre('Virements internes', signe(internes)),
      chiffre('Dépenses', signe(-depenses)), chiffre('Le compte a varié de', signe(somme(ops, o => o.montant)))));
}

const depliees = new Set();
const cleMarchand = o => [o.categorie, o.enseigne, o.motif].join('|');

/** Un achat : son intitulé s'il en a un, sinon la date (le commerçant est écrit au-dessus). Un appui permet de l'écrire. */
const passage = o => h('button', { class: 'passage', disabled: !!APERCU, title: 'Dire ce que c’était', onclick: () => intituler(o) },
  h('span', {}, o.note ? [h('strong', {}, o.note), ' - ', h('em', {}, jourLong(o.achat))] : jourLong(o.achat)),
  h('span', { class: 'nombre' }, euros(-o.montant)), !APERCU && h('span', { class: 'crayon', 'aria-hidden': 'true' }, '✎'));

function intituler(o) {
  const d = $('dialogue');
  const champ = h('input', { type: 'text', class: 'intitule', value: o.note ?? '', maxlength: 80, placeholder: 'Ex. courses, tamagotchi…', 'aria-label': 'Intitulé de l’achat', autocomplete: 'off' });
  const garder = note => { d.close(); faire(() => appeler('/api/detail', { id: o.id, note })); };
  d.oncancel = null;
  d.replaceChildren(h('form', { onsubmit: e => { e.preventDefault(); garder(champ.value); } },
    h('h2', {}, 'C’était quoi ?'), h('p', { class: 'discret' }, `${o.enseigne} · ${jourLong(o.achat)} · ${euros(-o.montant)}`),
    o.achat !== o.date && h('p', { class: 'discret debite' }, `Débité le ${jourCourt(o.date)}`), champ,
    h('div', { class: 'choix' }, o.note && h('button', { type: 'button', class: 'lien', onclick: () => garder('') }, 'Retirer'),
      h('button', { type: 'button', class: 'bouton', onclick: () => d.close() }, 'Annuler'), h('button', { class: 'bouton principal' }, 'Enregistrer'))));
  d.showModal();
  champ.focus();
}

function carteCategories(ops) {
  // Sur un mois, chaque budget se lit dans la barre : dépensé puis reste, ou budget puis dépassement.
  const budgets = periode === 'tout' ? new Map() : lesBudgets();
  const depensees = grouper(ops.filter(estDepense), o => o.categorie);
  const noms = new Set([...depensees.keys(), ...[...budgets.keys()].filter(n => categorie(n)?.type === 'Depense')]);
  const groupes = [...noms].map(nom => {
    const l = depensees.get(nom) ?? [];
    return { nom, ops: l, montant: somme(l, depense), budget: budgets.get(nom), couleur: donnees.couleurs['cat:' + nom] ?? NATURES.find(n => n.cle === (categorie(nom)?.nature ?? 'Aucune')).couleur };
  }).filter(g => g.montant > 0 || g.budget != null).sort((a, b) => b.montant - a.montant);
  const total = somme(groupes, g => g.montant), max = Math.max(1, ...groupes.map(g => Math.max(g.montant, g.budget ?? 0)));
  const morceau = (v, classe, texte, couleur) => v > 0 && h('i', { class: 'trait ' + classe, style: `width: ${100 * v / max}%` + (couleur ? `; background: ${couleur}` : '') }, v / max >= .14 ? texte : '');
  const barre = g => {
    const depense_ = Math.max(0, g.montant), b = g.budget, reste = b == null ? 0 : Math.round((b - depense_) * 100) / 100;
    return h('span', { class: 'piste' },
      h('span', { class: 'traits' }, b == null ? morceau(depense_, 'fait', '', g.couleur)
        : reste >= 0 ? [morceau(depense_, 'fait', eurosRonds(depense_), g.couleur), morceau(reste, 'libre', `reste ${eurosRonds(reste)}`)]
        : [morceau(b, 'fait', eurosRonds(b), g.couleur), morceau(-reste, 'trop', `+${eurosRonds(-reste)}`)]),
      h('span', { class: 'nombre valeurs' }, euros(g.montant), reste < 0 && h('b', { class: 'mal' }, ` +${euros(-reste)}`), b != null && reste >= 0 && h('span', { class: 'bien' }, ` reste ${euros(reste)}`)));
  };
  return carte("Où part l'argent", budgets.size ? 'Couleur : dépensé · vert : reste · rouge : dépassement' : 'Clique sur une ligne pour le détail et le budget',
    h('div', { class: 'barres' + (noms.has(ouverte) ? ' focus' : '') }, groupes.map(g => {
      const deplie = ouverte === g.nom;
      const marchands = [...grouper(g.ops, o => o.enseigne + '|' + o.motif).values()].map(l => ({ l, montant: somme(l, depense) })).sort((a, b) => b.montant - a.montant);
      return h('div', { class: deplie ? 'segment ouvert' : 'segment', style: deplie ? `--teinte: ${g.couleur}` : null },
        h('button', { class: 'ligne-barre', 'aria-expanded': String(deplie), onclick: () => { ouverte = deplie ? null : g.nom; cacherBulle(); dessiner(); },
          ...bulle(euros(g.montant), g.budget != null ? `${g.nom}, budget ${euros(g.budget)}` : `${g.nom} : ${pourcent(total ? g.montant / total : 0)} des dépenses`, pluriel(g.ops.length, 'opération')) },
          h('span', { class: 'nom' }, logo(g.nom), g.nom), barre(g)),
        deplie && h('div', { class: 'detail' },
          marchands.slice(0, 12).map(m => h('details', { class: 'marchand', open: depliees.has(cleMarchand(m.l[0])), ontoggle: e => depliees[e.target.open ? 'add' : 'delete'](cleMarchand(m.l[0])) },
            h('summary', {}, h('span', {}, m.l[0].enseigne, m.l[0].motif && h('span', { class: 'discret' }, ` ${m.l[0].motif}`), m.l.length > 1 ? h('span', { class: 'discret' }, ` ×${m.l.length}`) : m.l[0].note && h('span', { class: 'discret' }, ` ${m.l[0].note}`)), h('span', { class: 'nombre' }, euros(m.montant))),
            [...m.l].sort((a, b) => b.achat.localeCompare(a.achat)).map(passage))),
          !APERCU && categorie(g.nom) && h('button', { class: 'bouton', onclick: () => modifierBudget(g.nom, g.montant, lesBudgets().get(g.nom), g.montant) }, lesBudgets().has(g.nom) ? 'Modifier le budget' : 'Fixer un budget'),
          h('button', { class: 'lien', onclick: () => { Object.assign(filtres, { texte: '', categorie: g.nom, genre: '' }); allerA('operations'); } }, 'Voir et corriger ces opérations')));
    })));
}
function carteMarchands(ops) {
  const groupes = [...grouper(ops.filter(o => estDepense(o) && o.moyen === 'Carte'), o => o.enseigne)]
    .map(([nom, l]) => ({ nom, n: l.length, montant: somme(l, depense) })).sort((a, b) => b.montant - a.montant).slice(0, 8);
  if (!groupes.length) return null;
  return carte('Tes principaux commerçants', 'Paiements par carte', h('div', { class: 'liste' }, groupes.map(g =>
    h('div', {}, h('button', { class: 'lien', onclick: () => { Object.assign(filtres, { texte: g.nom, categorie: '', genre: '' }); allerA('operations'); } }, g.nom),
      h('span', { class: 'nombre' }, h('span', { class: 'discret' }, `${g.n} fois  `), euros(g.montant))))));
}

function carteSavoir(ops) {
  const depenses = ops.filter(o => estDepense(o) && o.montant < 0), total = somme(ops, depense), points = [];
  if (!depenses.length) return null;
  const grosse = depenses.reduce((a, b) => b.montant < a.montant ? b : a);
  points.push(`Plus grosse dépense : ${grosse.enseigne}${grosse.motif ? ` (${grosse.motif})` : ''}, ${euros(-grosse.montant)}.`);
  const auto = somme(ops.filter(estPrelevement), depense);
  if (auto > 0) points.push(`${euros(auto)} partent tout seuls (prêts, prélèvements, abonnements), soit ${pourcent(auto / total)} des dépenses.`);
  const courses = depenses.filter(o => o.categorie === 'Courses');
  if (courses.length > 2) points.push(`${courses.length} passages en courses, ${euros(somme(courses, depense) / courses.length)} en moyenne.`);
  const petites = depenses.filter(o => o.moyen === 'Carte' && o.montant > -10);
  if (petites.length > 2) points.push(`${petites.length} petits achats de moins de 10 €, ${euros(somme(petites, depense))} en tout.`);
  const avant = comparaison();
  if (avant) {
    const parCat = l => new Map([...grouper(l.filter(estDepense), o => o.categorie)].map(([k, l]) => [k, somme(l, depense)]));
    const a = parCat(avant.ops), b = parCat(ops);
    const [nom, hausse] = [...b].map(([k, v]) => [k, v - (a.get(k) ?? 0)]).sort((x, y) => y[1] - x[1])[0] ?? [];
    if (hausse > 20) points.push(`Plus forte hausse par rapport à ${nomMois(moisDavant())} : ${nom}, +${eurosRonds(hausse)}.`);
  }
  return carte('À retenir', null, h('ul', { class: 'savoir' }, points.map(p => h('li', {}, p))));
}

// ───────── Graphiques ─────────

function graduations(max) {
  const brut = max / 4, p = 10 ** Math.floor(Math.log10(brut || 1));
  const pas = [1, 2, 2.5, 5, 10].map(k => k * p).find(v => v >= brut);
  return Array.from({ length: Math.ceil(max / pas) + 1 }, (_, i) => i * pas);
}
const tableau = (entetes, lignes) => h('details', {}, h('summary', {}, 'Voir en tableau'), h('div', { class: 'cadre' }, h('table', {},
  h('thead', {}, h('tr', {}, entetes.map((t, i) => h('th', { class: i ? 'droite' : null }, t)))),
  h('tbody', {}, lignes.map(l => h('tr', {}, l.map((c, i) => h('td', { class: i ? 'droite nombre' : null }, c))))))));

/** Dessine dans un cadre à la largeur réelle, et redessine si elle change. */
function graphique(hauteur, dessin) {
  const cadre = h('div', { style: `height: ${hauteur}px` });
  let largeur = 0;
  new ResizeObserver(([e]) => {
    const l = Math.round(e.contentRect.width);
    if (l && l !== largeur) { largeur = l; cadre.replaceChildren(dessin(l, hauteur)); }
  }).observe(cadre);
  return cadre;
}

function carteCumul(ops) {
  const avant = moisDavant();
  const cumul = m => {
    const [a, mm] = m.split('-').map(Number), jours = new Date(a, mm, 0).getDate();
    const liste = donnees.operations.filter(o => mois(o) === m && estDepense(o));
    const dernier = m === lesMois().at(-1) ? Math.max(...donnees.operations.filter(o => mois(o) === m).map(o => +o.date.slice(8))) : jours;
    let t = 0;
    return Array.from({ length: Math.max(dernier, 1) }, (_, i) => {
      const duJour = liste.filter(o => +o.date.slice(8) === i + 1);
      t += somme(duJour, depense);
      return { jour: i + 1, total: t, duJour };
    });
  };
  const courbe = cumul(periode), autre = avant ? cumul(avant) : null;
  const jours = Math.max(28, courbe.length, autre?.length ?? 0, new Date(...periode.split('-').map(Number), 0).getDate());
  const max = Math.max(...courbe.map(p => p.total), ...(autre ?? []).map(p => p.total), 1);
  const grads = graduations(max), haut = grads.at(-1);

  const dessin = (L, H) => {
    const g = { gauche: 58, droite: 84, haut: 14, bas: 26 };
    const x = j => g.gauche + (j - 1) / (jours - 1) * (L - g.gauche - g.droite), y = v => H - g.bas - v / haut * (H - g.haut - g.bas);
    const trace = c => c.map((p, i) => `${i ? 'L' : 'M'}${x(p.jour)},${y(p.total)}`).join('');
    const fin = courbe.at(-1);
    const repere = h('line', { y1: g.haut, y2: H - g.bas, stroke: 'var(--axe)', visibility: 'hidden' });
    const point = h('circle', { r: 5, fill: 'var(--fixe)', stroke: 'var(--carte)', 'stroke-width': 2, visibility: 'hidden' });
    const svg = h('svg', { viewBox: `0 0 ${L} ${H}`, height: H, role: 'img', tabindex: 0, 'aria-label': `Dépenses cumulées, ${euros(fin.total)} au ${fin.jour}` },
      grads.map(v => [h('line', { x1: g.gauche, x2: L - g.droite, y1: y(v), y2: y(v), stroke: v ? 'var(--trait)' : 'var(--axe)' }),
        h('text', { x: g.gauche - 8, y: y(v) + 4, 'text-anchor': 'end' }, eurosRonds(v))]),
      [1, 5, 10, 15, 20, 25, jours >= 30 ? 30 : 28].map(j => h('text', { x: x(j), y: H - 6, 'text-anchor': 'middle' }, String(j))),
      autre && h('path', { d: trace(autre), fill: 'none', stroke: 'var(--aucune)', 'stroke-width': 2, 'stroke-linejoin': 'round' }),
      h('path', { d: `${trace(courbe)}L${x(fin.jour)},${y(0)}L${x(1)},${y(0)}Z`, fill: 'var(--fixe)', opacity: .1 }),
      h('path', { d: trace(courbe), fill: 'none', stroke: 'var(--fixe)', 'stroke-width': 2, 'stroke-linejoin': 'round', 'stroke-linecap': 'round' }),
      h('circle', { cx: x(fin.jour), cy: y(fin.total), r: 4, fill: 'var(--fixe)', stroke: 'var(--carte)', 'stroke-width': 2 }),
      h('text', { class: 'fort', x: x(fin.jour) + 10, y: y(fin.total) + 4 }, eurosRonds(fin.total)), repere, point);
    const viser = (e, j) => {
      const p = courbe[Math.min(Math.max(j, 1), courbe.length) - 1];
      for (const [k, v] of [['x1', x(p.jour)], ['x2', x(p.jour)], ['visibility', 'visible']]) repere.setAttribute(k, v);
      for (const [k, v] of [['cx', x(p.jour)], ['cy', y(p.total)], ['visibility', 'visible']]) point.setAttribute(k, v);
      const avantCeJour = autre?.[Math.min(p.jour, autre.length) - 1];
      montrerBulle(e, euros(p.total), `dépensés au ${p.jour} ${nomMois(periode)}`, avantCeJour && `${euros(avantCeJour.total)} au même jour en ${nomMois(avant)}`,
        ...p.duJour.toSorted((a, b) => a.montant - b.montant).slice(0, 4).map(o => `${o.enseigne} ${euros(-o.montant)}`),
        p.duJour.length > 4 && `et ${p.duJour.length - 4} de plus ce jour-là`);
      vise = p.jour;
    };
    let vise = courbe.length;
    const quitter = () => { cacherBulle(); repere.setAttribute('visibility', 'hidden'); point.setAttribute('visibility', 'hidden'); };
    svg.addEventListener('pointermove', e => viser(e, Math.round((e.clientX - svg.getBoundingClientRect().left - g.gauche) / (L - g.gauche - g.droite) * (jours - 1)) + 1));
    svg.addEventListener('pointerleave', quitter);
    svg.addEventListener('focus', e => viser(e, vise));
    svg.addEventListener('blur', quitter);
    svg.addEventListener('keydown', e => { const d = { ArrowLeft: -1, ArrowRight: 1 }[e.key]; if (d) { e.preventDefault(); viser(e, vise + d); } });
    return svg;
  };
  return carte('Au fil du mois', 'Dépenses cumulées, jour après jour',
    autre && h('div', { class: 'legende', style: 'margin-bottom: 8px' }, [[periode, 'var(--fixe)'], [avant, 'var(--aucune)']].map(([m, c]) => h('span', {}, h('i', { style: `width:16px;height:2px;background:${c}` }), nomMois(m)))),
    graphique(250, dessin), tableau(['Jour', 'Dépensé ce jour', 'Cumul'], courbe.filter(p => p.duJour.length).map(p => [jourCourt(`${periode}-${String(p.jour).padStart(2, '0')}`), euros(somme(p.duJour, depense)), euros(p.total)])));
}

function carteMensuelle() {
  const liste = lesMois().slice(-12).map(m => {
    const ops = donnees.operations.filter(o => mois(o) === m);
    return { m, excessif: donnees.alertes.some(a => a.type === 'mois' && a.mois === m), total: somme(ops, depense), revenus: chiffresDuMois(m).recap[0].reel,
      parts: NATURES.map(n => ({ ...n, montant: Math.max(0, somme(ops.filter(o => estDepense(o) && nature(o) === n.cle), depense)) })) };
  });
  if (liste.length < 2) return null;
  const grads = graduations(Math.max(...liste.map(l => l.total), 1)), haut = grads.at(-1);
  const dessin = (L, H) => {
    const g = { gauche: 58, haut: 36, bas: 26 }, pas = (L - g.gauche) / liste.length, larg = Math.min(24, pas * .6);
    const y = v => H - g.bas - v / haut * (H - g.haut - g.bas);
    return h('svg', { viewBox: `0 0 ${L} ${H}`, height: H, role: 'group', 'aria-label': 'Dépenses de chaque mois' },
      grads.map(v => [h('line', { x1: g.gauche, x2: L, y1: y(v), y2: y(v), stroke: v ? 'var(--trait)' : 'var(--axe)' }), h('text', { x: g.gauche - 8, y: y(v) + 4, 'text-anchor': 'end' }, eurosRonds(v))]),
      liste.map((l, i) => {
        const cx = g.gauche + pas * (i + .5), visibles = l.parts.filter(p => p.montant > 0);
        let base = 0;
        return h('g', { tabindex: 0, role: 'button', style: 'cursor: pointer', 'aria-label': `${nomMois(l.m)} : ${euros(l.total)}`,
          onclick: () => { cacherBulle(); periode = l.m; dessiner(); scrollTo(0, 0); }, onkeydown: e => { if (e.key === 'Enter') { periode = l.m; dessiner(); } },
          ...bulle(euros(l.total), nomMois(l.m), ...visibles.map(p => `${p.nom} ${euros(p.montant)}`), `Rentrées ${euros(l.revenus)}`) },
          h('rect', { x: cx - pas / 2, y: 0, width: pas, height: H, fill: 'transparent' }),
          visibles.map((p, k) => {
            const y0 = y(base), y1 = y(base += p.montant), hh = Math.max(1, y0 - y1 - (k ? 2 : 0)), r = k === visibles.length - 1 ? Math.min(4, hh) : 0, bas = y1 + hh, x0 = cx - larg / 2, x1 = cx + larg / 2;
            return h('path', { fill: p.couleur, d: `M${x0},${bas}V${y1 + r}Q${x0},${y1} ${x0 + r},${y1}H${x1 - r}Q${x1},${y1} ${x1},${y1 + r}V${bas}Z` });
          }),
          (liste.length <= 6 || i === liste.length - 1) && h('text', { class: 'fort', x: cx, y: y(l.total) - 7, 'text-anchor': 'middle' }, eurosRonds(l.total)),
          l.excessif && h('text', { class: 'fort', x: cx, y: y(l.total) - (liste.length <= 6 || i === liste.length - 1 ? 22 : 7), 'text-anchor': 'middle' }, '▲ excessif'),
          h('text', { x: cx, y: H - 6, 'text-anchor': 'middle' }, moisCourt(l.m)));
      }));
  };
  const presentes = NATURES.filter(n => liste.some(l => l.parts.find(p => p.cle === n.cle).montant > 0));
  return carte('Mois par mois', 'Clique sur un mois pour le voir',
    h('div', { class: 'legende', style: 'margin-bottom: 8px' }, presentes.map(n => h('span', {}, h('i', { class: 'pastille', style: `background: ${n.couleur}` }), n.nom))),
    graphique(250, dessin), tableau(['Mois', ...presentes.map(n => n.nom), 'Dépenses', 'Rentrées'], liste.map(l => [nomMois(l.m), ...presentes.map(n => euros(l.parts.find(p => p.cle === n.cle).montant)), euros(l.total), euros(l.revenus)])));
}

// ───────── Pages ─────────

function pageApercu() {
  const ops = affichees(), d = chiffresDuMois();
  return [carteResume(ops, d), h('div', { class: 'moitie' }, carteBudgetReel(d), carteCamembert(d)), carteCategories(ops), cartesTableaux(d), carteAClasser(ops), carteAlertes(),
    h('div', { class: 'moitie' }, carteSavoir(ops), carteMarchands(ops)), periode !== 'tout' && carteCumul(ops), carteMensuelle()];
}

function pageOperations() {
  const corps = h('div', {});
  const remplir = () => {
    const cherche = sansAccent(filtres.texte.trim());
    const ops = affichees().filter(o =>
      (!cherche || sansAccent(`${o.enseigne} ${o.motif} ${o.libelle} ${o.note ?? ''}`).includes(cherche))
      && (!filtres.categorie || o.categorie === filtres.categorie)
      && (!filtres.genre || (filtres.genre === 'pro' ? o.pro : filtres.genre === 'regret' ? o.regret : genre(o) === filtres.genre))).sort((a, b) => b.achat.localeCompare(a.achat));
    const entrees = somme(ops.filter(o => o.montant > 0), o => o.montant), sorties = somme(ops.filter(o => o.montant < 0), o => o.montant);
    corps.replaceChildren(h('p', { class: 'discret', style: 'margin: 14px 0' }, `${pluriel(ops.length, 'opération')} · sorties ${euros(-sorties)} · entrées ${euros(entrees)}`),
      ops.length ? h('div', { class: 'cadre' }, h('table', { class: 'operations' },
        h('thead', {}, h('tr', {}, ['Date', 'Commerçant', 'Catégorie'].map(t => h('th', {}, t)), h('th', { class: 'droite' }, 'Montant'), h('th', {}, ''))),
        h('tbody', {}, ops.map(o => h('tr', {},
          h('td', { class: 'date', title: o.achat !== o.date ? `Débité le ${jourCourt(o.date)}` : null }, jourCourt(o.achat)),
          h('td', { class: 'qui', title: o.libelle }, o.enseigne,
            o.source === 'IA' && etiquette('IA', "Classé par l'IA locale, à vérifier"), o.pro && etiquette('Pro'), o.regret && etiquette('À éviter'), o.projet && etiquette(o.projet),
            (o.motif || o.note) && h('div', { class: 'discret' }, [o.motif, o.note].filter(Boolean).join(' · '))),
          h('td', { class: 'cat' }, choixCategorie(o)),
          h('td', { class: 'droite nombre montant' + (o.montant > 0 ? ' entree' : '') }, (o.montant > 0 ? '+' : '') + euros(o.montant)),
          h('td', { class: 'droite plus' }, !APERCU && h('button', { class: 'bouton', 'aria-label': `Détails, ${o.enseigne}`, onclick: () => fiche(o) }, '⋯'))))))): h('p', {}, 'Aucune opération ne correspond.'));
  };
  const liste = (cle, nom, options) => h('select', { 'aria-label': nom, onchange: e => { filtres[cle] = e.target.value; remplir(); } }, options.map(([v, t]) => h('option', { value: v, selected: filtres[cle] === v }, t)));
  remplir();
  return [h('section', { class: 'carte' }, h('div', { class: 'filtres' },
    h('input', { type: 'search', placeholder: 'Chercher un commerçant, une note…', 'aria-label': 'Chercher', value: filtres.texte, oninput: e => { filtres.texte = e.target.value; remplir(); } }),
    liste('categorie', 'Catégorie', [['', 'Toutes les catégories'], [A_CLASSER, A_CLASSER], ...donnees.categories.map(c => [c.nom, c.nom])]),
    liste('genre', 'Type', [['', 'Tout'], ['Depense', 'Dépenses'], ['Revenu', 'Revenus'], ['Interne', 'Virements internes'], ['pro', 'Pro'], ['regret', 'À éviter']])), corps)];
}

function pagePrelevements() {
  const ops = affichees().filter(estPrelevement), nbMois = periode === 'tout' ? lesMois().length : 1;
  const lignes = [...grouper(ops, o => o.commercant + (nbMois > 1 ? '' : o.id)).values()].map(l => ({ o: l[0], n: l.length, montant: somme(l, depense) / nbMois })).sort((a, b) => b.montant - a.montant);
  const total = somme(lignes, l => l.montant), revenus = periode === 'tout' ? somme(lesMois(), m => chiffresDuMois(m).recap[0].reel) / nbMois : chiffresDuMois().recap[0].reel;
  if (!lignes.length) return [carte('Prélèvements et abonnements', null, h('p', {}, 'Aucun sur cette période.'))];
  return [h('section', { class: 'carte resume' }, h('div', { class: 'phare' }, h('p', { class: 'discret' }, nbMois > 1 ? 'Part tout seul chaque mois, en moyenne' : `Parti tout seul en ${nomMois(periode)}`), h('p', { class: 'valeur' }, euros(total))),
    h('p', { class: 'discret' }, 'Prêts, prélèvements et abonnements. ' + (revenus > 0 ? `Cela représente ${pourcent(total / revenus)} de ce qui rentre.` : ''))),
  carte('Le détail', 'Du plus lourd au plus léger', h('div', { class: 'cadre' }, h('table', {},
    h('thead', {}, h('tr', {}, h('th', {}, 'Organisme'), h('th', {}, 'Catégorie'), h('th', {}, 'Jour'), h('th', { class: 'droite' }, nbMois > 1 ? 'Par mois' : 'Montant'))),
    h('tbody', {}, lignes.map(({ o, montant }) => h('tr', {}, h('td', {}, o.enseigne, o.motif && h('div', { class: 'discret' }, o.motif)), h('td', {}, o.categorie), h('td', { class: 'date' }, `le ${+o.date.slice(8)}`), h('td', { class: 'droite nombre' }, euros(montant))))))))];
}

const pageVide = () => [h('div', { class: 'vide' }, h('h2', {}, 'Ajoute ton premier relevé'),
  h('ol', {}, h('li', {}, 'Sur le site du Crédit Agricole, ouvre ton compte et clique sur « Télécharger ».'), h('li', {}, 'Choisis le format CSV et la période.'), h('li', {}, 'Dépose le fichier ici, ou utilise le bouton « Ajouter un relevé ».')),
  h('p', { class: 'discret' }, 'Tes données restent sur cet ordinateur.'),
  !SUR_TELEPHONE && h('p', {}, 'Tes comptes sont déjà sur un autre PC ?'),
  !SUR_TELEPHONE && h('button', { class: 'bouton principal', onclick: synchroniser }, liaison.adresse ? 'Synchroniser avec l’autre PC' : 'Relier à l’autre PC'))];

function dessinerPied() {
  const c = donnees.comptes.filter(c => c.solde != null).map(c => h('span', {}, `${c.nom} : ${euros(c.solde)} au ${jourCourt(c.dateSolde)}`));
  if (APERCU) return $('pied').replaceChildren(...c, h('span', {}, "Aperçu en lecture seule. Pour corriger, utilise l'application."));
  $('pied').replaceChildren(...[...c,
    ia.disponible ? h('label', {}, 'IA locale : ', h('select', { onchange: e => { ia.modele = e.target.value; faire(() => appeler('/api/ia/modele', { modele: ia.modele })); } }, ia.modeles.map(m => h('option', { value: m, selected: m === ia.modele }, m))))
      : h('span', {}, 'IA locale : Ollama n’est pas lancé ', h('button', { class: 'lien', onclick: chercherIA }, 'Réessayer')),
    liaison.adresse && h('span', {}, `Relié à ${liaison.nom ?? liaison.adresse} `, h('button', { class: 'lien', onclick: () => faire(delier) }, 'Enlever le lien')),
    !SUR_TELEPHONE && h('button', { class: 'lien', title: 'Changer le nom de ce PC', onclick: () => nommer() }, `Ce PC : ${liaison.ici ?? '…'} ✎`),
    !SUR_TELEPHONE && h('button', { class: 'lien', onclick: () => faire(partager) }, 'Téléphones et autre PC'),
    !SUR_TELEPHONE && !liaison.adresse && h('button', { class: 'lien', onclick: relier }, 'Relier à un autre PC'),
    !SUR_TELEPHONE && donnees.operations.length > 0 && h('a', { class: 'lien', href: '/api/excel', download: '' }, 'Exporter vers Excel'),
    !SUR_TELEPHONE && donnees.operations.length > 0 && h('button', { class: 'lien', onclick: () => faire(async () => {
      if (await demander('Effacer toutes les opérations et tes classements de cette application ? C’est définitif.', [['Annuler', false, true], ['Tout effacer', true]])) { await appeler('/api/effacer', {}); periode = null; }
    }) }, 'Effacer mes données')].filter(Boolean));
}

function allerA(o) { onglet = o; dessiner(); scrollTo(0, 0); }

/** Sur téléphone, seule la rangée des pages reste en haut ; l'onglet actif y est gardé en vue. */
function caleBarre() {
  const barre = document.querySelector('.barre'), nav = $('onglets');
  barre.style.top = matchMedia('(max-width: 820px)').matches ? `${-Math.max(0, nav.offsetTop - 6)}px` : '0';
  const actif = nav.querySelector('[aria-current]');
  if (actif) nav.scrollTo({ left: actif.offsetLeft - nav.offsetLeft - (nav.clientWidth - actif.offsetWidth) / 2 });
}

const defileDeCote = e => { const c = e.closest('.cadre'); return !!c && c.scrollWidth > c.clientWidth + 1; };

/** Glisser le doigt vers la gauche ou la droite change de page. */
function glisserEntrePages() {
  let depart = null;
  addEventListener('touchstart', e => {
    const t = e.touches[0];
    // Pas depuis un champ, une fenêtre, ni une zone qui défile déjà de côté.
    depart = e.touches.length === 1 && !e.target.closest('input, select, textarea, dialog, nav') && !defileDeCote(e.target) ? { x: t.clientX, y: t.clientY } : null;
  }, { passive: true });
  addEventListener('touchend', e => {
    if (!depart) return;
    const t = e.changedTouches[0], dx = t.clientX - depart.x, dy = t.clientY - depart.y;
    depart = null;
    if (Math.abs(dx) < 70 || Math.abs(dx) < 2 * Math.abs(dy)) return;
    const i = ONGLETS.findIndex(([cle]) => cle === onglet) + (dx < 0 ? 1 : -1);
    if (i >= 0 && i < ONGLETS.length) allerA(ONGLETS[i][0]);
  }, { passive: true });
}

function dessiner() {
  appliquerCouleurs();
  cacherBulle();
  const l = lesMois();
  if (periode !== 'tout' && !l.includes(periode)) periode = l.at(-1) ?? null;
  const vide = !l.length;
  $('onglets').hidden = $('periode').hidden = vide;
  $('onglets').replaceChildren(...ONGLETS.map(([cle, nom]) => h('button', { 'aria-current': onglet === cle ? 'page' : null, onclick: () => { if (cle === 'operations') Object.assign(filtres, { texte: '', categorie: '', genre: '' }); allerA(cle); } }, h('span', { class: 'picto', 'aria-hidden': 'true' }, PICTOS[cle]), nom)));
  $('periode').replaceChildren(...l.toReversed().map(m => h('option', { value: m }, nomMois(m))), ...(l.length > 1 ? [h('option', { value: 'tout' }, 'Toute la période')] : []));
  if (!vide) $('periode').value = periode;
  $('page').replaceChildren(...(vide ? pageVide() : { apercu: pageApercu, compta: pageCompta, conseils: pageConseils, alertes: pageAlertes, budgets: pageBudgets, operations: pageOperations, projets: pageProjets, prelevements: pagePrelevements, perso: pagePerso }[onglet]()).filter(Boolean));
  dessinerPied();
  caleBarre();
}

async function chercherIA() {
  try { ia = await appeler('/api/ia'); } catch { /* le pied de page indique que l'IA est absente */ }
  dessiner();
}

// ───────── Démarrage ─────────

$('periode').addEventListener('change', e => { periode = e.target.value; ouverte = null; dessiner(); });

if (APERCU) {
  donnees = APERCU;
  $('importer').hidden = true;
  dessiner();
} else {
  $('fichiers').addEventListener('change', e => { const f = [...e.target.files]; e.target.value = ''; importer(f); });
  let survols = 0;
  addEventListener('dragenter', e => { e.preventDefault(); survols++; $('depose').hidden = false; });
  addEventListener('dragover', e => e.preventDefault());
  addEventListener('dragleave', () => { if (--survols <= 0) { survols = 0; $('depose').hidden = true; } });
  addEventListener('drop', e => { e.preventDefault(); survols = 0; $('depose').hidden = true; importer([...e.dataTransfer.files]); });
  glisserEntrePages();
  addEventListener('resize', caleBarre);
  new EventSource('/api/presence');
  addEventListener('pagehide', () => navigator.sendBeacon('/api/fermeture'));
  setInterval(actualiser, 15000);
  addEventListener('visibilitychange', actualiser);
  $('synchro').hidden = SUR_TELEPHONE;
  $('synchro').addEventListener('click', synchroniser);
  faire(async () => {
    if (!SUR_TELEPHONE) liaison = await appeler('/api/liaison');
    donnees = await appeler('/api/donnees');
  }).then(chercherIA);
}
