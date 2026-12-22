'use strict';

const A_CLASSER = 'À classer';
const NATURES = [
  { cle: 'Fixe', nom: 'Charges fixes', couleur: 'var(--fixe)' },
  { cle: 'Courante', nom: 'Vie courante', couleur: 'var(--courante)' },
  { cle: 'Plaisir', nom: 'Plaisirs', couleur: 'var(--plaisir)' },
  { cle: 'Aucune', nom: A_CLASSER, couleur: 'var(--aucune)' },
];
const ONGLETS = [['apercu', "Vue d'ensemble"], ['compta', 'Comptabilité'], ['conseils', 'Conseils'], ['alertes', 'Alertes'], ['budgets', 'Budgets'], ['operations', 'Opérations'], ['projets', 'Projets'], ['prelevements', 'Prélèvements'], ['perso', 'Personnaliser']];

// Sur un téléphone, la page vient du PC par le wifi.
const SUR_TELEPHONE = location.protocol === 'https:';

// Un aperçu contient ses données dans la page et ne peut rien modifier.
const APERCU = window.DONNEES_APERCU ?? null; // lecture seule

let donnees = { operations: [], categories: [], comptes: [], budgets: [], alertes: [], conseils: [], bilan: null, objectif: 0, couleurs: {} };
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
  catch { throw new Error("L'application est arrêtée. Ferme cette fenêtre et relance Mes Comptes."); }
  const texte = await reponse.text();
  const json = texte ? JSON.parse(texte) : {};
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
  dire(erreurs.length ? `${erreurs[0].fichier} : ${erreurs[0].erreur}`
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
  dire(`« ${op.enseigne} » : ${n > 1 ? `${n} opérations classées` : 'classé'} en ${nom}.` + (tous ? ' Les prochains suivront.' : ''));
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
    faire(() => appeler('/api/detail', { id: op.id, pro: v('pro').checked, regret: v('regret').checked, projet: v('projet').value, note: v('note').value }));
  } },
    h('h2', {}, op.enseigne), h('p', { class: 'discret' }, `${jourCourt(op.date)} · ${euros(op.montant)}`), h('p', { class: 'discret' }, op.libelle),
    coche('regret', 'Dépense que j’aurais préféré éviter'), coche('pro', 'Déplacement professionnel'),
    champ('projet', 'Projet (sinistre, travaux, vacances…)', 'liste-projets'), champ('note', 'Note'),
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
        h('div', { class: 'liste' }, regrets.map(o => h('div', {}, h('span', {}, o.enseigne, h('span', { class: 'discret' }, ` ${jourCourt(o.date)} · ${o.categorie}`)), h('span', { class: 'nombre' }, euros(-o.montant)))))]
        : h('p', { class: 'discret' }, 'Aucune pour le moment.')),
  ];
}

function pageBudgets() {
  const nb = periode === 'tout' ? lesMois().length : 1, ops = affichees();
  const budgets = new Map(donnees.budgets.map(b => [b.categorie, b.montant]));
  const passes = lesMois().filter(m => periode === 'tout' || m < periode).slice(-6);
  const habituel = nom => passes.length ? somme(donnees.operations.filter(o => passes.includes(mois(o)) && o.categorie === nom), depense) / passes.length : 0;
  const lignes = donnees.categories.filter(c => c.type === 'Depense').map(c => ({ c, depense: somme(ops.filter(o => o.categorie === c.nom), depense) / nb, budget: budgets.get(c.nom) }))
    .sort((a, b) => (b.budget != null) - (a.budget != null) || b.depense - a.depense);
  return [
    carte('Budgets par mois', periode === 'tout' ? 'Dépenses moyennes par mois' : `Dépenses de ${nomMois(periode)}`,
      h('div', { class: 'budgets' }, lignes.map(l => ligneBudget(l.c.nom, l.depense, l.budget, habituel(l.c.nom))))),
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
      h('div', { class: 'liste' }, ops.map(o => h('div', {}, h('span', {}, o.enseigne, h('span', { class: 'discret' }, ` ${jourCourt(o.date)}`)), h('span', { class: 'nombre' + (o.montant > 0 ? ' entree' : '') }, (o.montant > 0 ? '+' : '') + euros(o.montant))))));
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
      table(['Catégorie', 'Débit', 'Crédit'], parCategorie.map(l => [l.nom, l.d ? euros(l.d) : '', l.c ? euros(l.c) : '']), ['Total', euros(debit(ops)), euros(credit(ops))])),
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
  if (!ia.disponible) return carte('Pose tes questions', null, h('p', {}, 'Lance Ollama sur ce PC, avec un modèle Qwen ou Llama.'), h('button', { class: 'bouton', style: 'margin-top: 10px', onclick: chercherIA }, 'Réessayer'));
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
    carte('En moyenne chaque mois', b.mois > 1 ? `Sur ${b.mois} mois` : 'Sur un seul mois : à confirmer avec d’autres relevés',
      h('div', { class: 'compte', style: 'justify-content: flex-start' }, chiffre('Revenus', b.revenus), chiffre('Dépenses', b.depenses), chiffre('dont charges fixes', b.fixes), chiffre('Variation du compte', b.reste)),
      h('label', { class: 'case', style: 'margin-top: 16px; flex-wrap: wrap' }, 'Combien veux-tu mettre de côté par mois ?', objectif, '€')),
    carte('Mes conseils', 'Calculés à partir de tes relevés', h('div', { class: 'alertes' }, donnees.conseils.map(c => h('div', { class: 'alerte' },
      h('div', { class: 'qui' }, h('p', {}, h('strong', {}, c.titre)), h('p', { class: 'discret' }, c.detail)),
      c.parAn > 0 && h('span', { class: 'nombre' }, `${eurosRonds(c.parAn)} par an`))))),
    carteDiscussion(),
  ];
}

// ───────── Budgets ─────────

function ligneBudget(nom, dep, budget, habituel) {
  const part = budget ? dep / budget : 0;
  const [signe, reste, niveau] = budget == null ? ['', '', ''] : part > 1 ? ['✖', `${euros(dep - budget)} en trop`, 'critique']
    : [part > .85 ? '▲' : '✔', `reste ${euros(budget - dep)}`, part > .85 ? 'attention' : 'bon'];
  return h('div', { class: 'budget ' + niveau },
    h('div', { class: 'ligne' }, h('strong', {}, nom),
      h('span', { class: 'nombre' }, euros(dep), h('span', { class: 'discret' }, budget == null ? ' dépensés' : ` sur ${euros(budget)}`)),
      !APERCU && h('button', { class: 'bouton', onclick: () => modifierBudget(nom, dep, budget, habituel) }, budget == null ? 'Fixer' : 'Modifier')),
    budget != null && h('div', { class: 'jauge' }, h('div', { class: 'rail' }, h('i', { style: `width: ${Math.min(part, 1) * 100}%` })), h('span', {}, `${signe} ${reste}`)));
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

/** Vue d'ensemble : où en est le mois (le dernier connu quand on regarde toute la période). */
function carteBudget() {
  const m = periode === 'tout' ? lesMois().at(-1) : periode;
  const ops = donnees.operations.filter(o => mois(o) === m);
  if (!donnees.budgets.length) return carte('Mon budget', nomMois(m), h('p', {}, 'Fixe un montant par catégorie pour voir ce qu’il te reste.'),
    !APERCU && h('button', { class: 'bouton principal', style: 'margin-top: 10px', onclick: () => allerA('budgets') }, 'Définir mes budgets'));
  const lignes = donnees.budgets.map(b => ({ ...b, dep: somme(ops.filter(o => o.categorie === b.categorie), depense) })).sort((a, b) => b.dep / b.montant - a.dep / a.montant);
  const prevu = somme(lignes, l => l.montant), depense_ = somme(lignes, l => l.dep), reste = Math.round((prevu - depense_) * 100) / 100;
  const autres = Math.round((somme(ops.filter(estDepense), depense) - depense_) * 100) / 100;
  return carte('Mon budget', nomMois(m),
    h('p', { class: 'bilan ' + (reste < 0 ? 'critique' : 'bon') }, h('strong', { class: 'valeur' }, euros(Math.abs(reste))), reste < 0 ? ' en trop' : ' restants', h('span', { class: 'discret' }, ` · ${euros(depense_)} sur ${euros(prevu)}`)),
    h('div', { class: 'budgets' }, lignes.map(l => ligneBudget(l.categorie, l.dep, l.montant))),
    autres > 0 && h('p', { class: 'discret', style: 'margin-top: 8px' }, `Hors budget : ${euros(autres)} dépensés dans les autres catégories.`),
    !APERCU && h('button', { class: 'lien', onclick: () => allerA('budgets') }, 'Toutes les catégories'));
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
  d.replaceChildren(h('h2', {}, 'Téléphones en wifi'), ...(etat.actif ? [
    h('p', {}, '1. Installe MesComptes.apk sur le téléphone.'),
    h('p', {}, '2. Tape cette adresse :'), h('p', { class: 'gros' }, etat.adresses[0] ?? 'Ce PC n’est pas connecté au réseau'),
    etat.adresses.length > 1 && h('p', { class: 'discret' }, 'Sinon : ' + etat.adresses.slice(1).join(', ')),
    h('p', {}, '3. Puis ce code :'), h('p', { class: 'gros' }, etat.code.replace(/(\d{4})/, '$1 ')),
    h('p', { class: 'discret' }, `Empreinte à comparer : ${etat.empreinte}`),
    h('p', { class: 'discret' }, 'Laisse cette application ouverte sur le PC. Ces informations donnent accès à tes comptes.'),
  ] : [h('p', {}, 'Tes téléphones verront les mêmes comptes, sur le wifi de la maison. La connexion est chiffrée et protégée par un code.'),
    h('p', { class: 'discret' }, 'Windows peut demander une autorisation : accepte pour les réseaux privés seulement.')]),
    h('div', { class: 'choix' }, etat.actif && bouton('Désactiver', 'desactiver'), etat.actif && bouton('Nouveau code', 'renouveler'), !etat.actif && bouton('Activer', 'activer', true),
      h('button', { class: 'bouton', onclick: () => d.close() }, 'Fermer')));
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
      h('div', { class: 'qui' }, h('p', {}, g[0].enseigne), h('p', { class: 'discret' }, [jourCourt(g[0].date), g[0].motif, g.length > 1 && `${g.length} fois`].filter(Boolean).join(' · '))),
      h('span', { class: 'nombre' }, euros(somme(g, o => o.montant))), choixCategorie(g[0])))));
}

function carteResume(ops) {
  const depenses = somme(ops, depense);
  const revenus = somme(ops.filter(o => genre(o) === 'Revenu'), o => o.montant);
  const internes = somme(ops.filter(o => genre(o) === 'Interne'), o => o.montant);
  const avant = comparaison();
  const ecart = avant && depenses - somme(avant.ops, depense);
  const signe = n => (n > 0 ? '+' : '') + euros(n);
  const chiffre = (nom, valeur) => h('div', {}, h('p', { class: 'discret' }, nom), h('p', { class: 'valeur' }, valeur));
  return h('section', { class: 'carte resume' },
    h('div', { class: 'phare' }, h('p', { class: 'discret' }, periode === 'tout' ? 'Dépensé sur toute la période' : `Dépensé en ${nomMois(periode)}`),
      h('p', { class: 'valeur' }, euros(depenses)),
      avant && h('p', { class: 'discret' }, `${eurosRonds(Math.abs(ecart))} de ${ecart > 0 ? 'plus' : 'moins'} qu'${avant.nom}`)),
    h('div', { class: 'compte' }, chiffre('Revenus', signe(revenus)), chiffre('Virements internes', signe(internes)),
      chiffre('Dépenses', signe(-depenses)), chiffre('Le compte a varié de', signe(somme(ops, o => o.montant)))));
}

function carteRepartition(ops) {
  const parts = NATURES.map(n => ({ ...n, montant: somme(ops.filter(o => estDepense(o) && nature(o) === n.cle), depense) })).filter(p => p.montant > 0);
  const total = somme(parts, p => p.montant);
  if (!total) return null;
  return carte('Fixe, courant ou plaisir', null,
    h('div', { class: 'segments' }, parts.map(p => {
      const part = p.montant / total;
      return h('button', { type: 'button', class: part < .07 ? 'etroit' : null, style: `flex: ${p.montant} 1 0; background: ${p.couleur}`,
        'aria-label': `${p.nom} : ${euros(p.montant)}, ${pourcent(part)}`, ...bulle(euros(p.montant), `${p.nom}, ${pourcent(part)} des dépenses`) }, part < .07 ? '' : pourcent(part));
    })),
    h('div', { class: 'legende' }, parts.map(p => h('span', {}, h('i', { class: 'pastille', style: `background: ${p.couleur}` }), p.nom, h('span', { class: 'discret nombre' }, euros(p.montant))))));
}

function carteCategories(ops) {
  const groupes = [...grouper(ops.filter(estDepense), o => o.categorie)]
    .map(([nom, l]) => ({ nom, ops: l, montant: somme(l, depense), couleur: donnees.couleurs['cat:' + nom] ?? NATURES.find(n => n.cle === nature(l[0])).couleur }))
    .filter(g => g.montant > 0).sort((a, b) => b.montant - a.montant);
  const total = somme(groupes, g => g.montant), max = groupes[0]?.montant ?? 1;
  return carte("Où part l'argent", 'Clique sur une ligne pour le détail',
    h('div', { class: 'barres' }, groupes.map(g => {
      const deplie = ouverte === g.nom;
      const marchands = [...grouper(g.ops, o => o.enseigne + '|' + o.motif).values()].map(l => ({ l, montant: somme(l, depense) })).sort((a, b) => b.montant - a.montant);
      return h('div', {},
        h('button', { class: 'ligne-barre', 'aria-expanded': String(deplie), onclick: () => { ouverte = deplie ? null : g.nom; cacherBulle(); dessiner(); },
          ...bulle(euros(g.montant), `${g.nom} : ${pourcent(g.montant / total)} des dépenses`, pluriel(g.ops.length, 'opération')) },
          h('span', {}, g.nom),
          h('span', { class: 'piste' }, h('i', { class: 'trait', style: `width: calc((100% - 92px) * ${g.montant / max}); background: ${g.couleur}` }), h('span', { class: 'nombre' }, euros(g.montant)))),
        deplie && h('div', { class: 'detail' },
          marchands.slice(0, 12).map(m => h('div', {}, h('span', {}, m.l[0].enseigne, m.l[0].motif && h('span', { class: 'discret' }, ` ${m.l[0].motif}`), m.l.length > 1 && h('span', { class: 'discret' }, ` ×${m.l.length}`)), h('span', { class: 'nombre' }, euros(m.montant)))),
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
    return { m, excessif: donnees.alertes.some(a => a.type === 'mois' && a.mois === m), total: somme(ops, depense), revenus: somme(ops.filter(o => genre(o) === 'Revenu'), o => o.montant),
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
          ...bulle(euros(l.total), nomMois(l.m), ...visibles.map(p => `${p.nom} ${euros(p.montant)}`), `Revenus ${euros(l.revenus)}`) },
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
    graphique(250, dessin), tableau(['Mois', ...presentes.map(n => n.nom), 'Dépenses', 'Revenus'], liste.map(l => [nomMois(l.m), ...presentes.map(n => euros(l.parts.find(p => p.cle === n.cle).montant)), euros(l.total), euros(l.revenus)])));
}

// ───────── Pages ─────────

function pageApercu() {
  const ops = affichees();
  return [carteResume(ops), carteBudget(), carteAlertes(), carteAClasser(ops), carteRepartition(ops),
    h('div', { class: 'deux' }, carteCategories(ops), h('div', { class: 'pile' }, carteSavoir(ops), carteMarchands(ops))),
    periode !== 'tout' && carteCumul(ops), carteMensuelle()];
}

function pageOperations() {
  const corps = h('div', {});
  const remplir = () => {
    const cherche = sansAccent(filtres.texte.trim());
    const ops = affichees().filter(o =>
      (!cherche || sansAccent(`${o.enseigne} ${o.motif} ${o.libelle} ${o.note ?? ''}`).includes(cherche))
      && (!filtres.categorie || o.categorie === filtres.categorie)
      && (!filtres.genre || (filtres.genre === 'pro' ? o.pro : filtres.genre === 'regret' ? o.regret : genre(o) === filtres.genre)));
    const entrees = somme(ops.filter(o => o.montant > 0), o => o.montant), sorties = somme(ops.filter(o => o.montant < 0), o => o.montant);
    corps.replaceChildren(h('p', { class: 'discret', style: 'margin: 14px 0' }, `${pluriel(ops.length, 'opération')} · sorties ${euros(-sorties)} · entrées ${euros(entrees)}`),
      ops.length ? h('div', { class: 'cadre' }, h('table', { class: 'operations' },
        h('thead', {}, h('tr', {}, ['Date', 'Commerçant', 'Catégorie'].map(t => h('th', {}, t)), h('th', { class: 'droite' }, 'Montant'), h('th', {}, ''))),
        h('tbody', {}, ops.map(o => h('tr', {},
          h('td', { class: 'date' }, jourCourt(o.date)),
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
  const total = somme(lignes, l => l.montant), revenus = somme(affichees().filter(o => genre(o) === 'Revenu'), o => o.montant) / nbMois;
  if (!lignes.length) return [carte('Prélèvements et abonnements', null, h('p', {}, 'Aucun sur cette période.'))];
  return [h('section', { class: 'carte resume' }, h('div', { class: 'phare' }, h('p', { class: 'discret' }, nbMois > 1 ? 'Part tout seul chaque mois, en moyenne' : `Parti tout seul en ${nomMois(periode)}`), h('p', { class: 'valeur' }, euros(total))),
    h('p', { class: 'discret' }, 'Prêts, prélèvements et abonnements. ' + (revenus > 0 ? `Cela représente ${pourcent(total / revenus)} des revenus arrivés sur le compte (hors virements internes).` : ''))),
  carte('Le détail', 'Du plus lourd au plus léger', h('div', { class: 'cadre' }, h('table', {},
    h('thead', {}, h('tr', {}, h('th', {}, 'Organisme'), h('th', {}, 'Catégorie'), h('th', {}, 'Jour'), h('th', { class: 'droite' }, nbMois > 1 ? 'Par mois' : 'Montant'))),
    h('tbody', {}, lignes.map(({ o, montant }) => h('tr', {}, h('td', {}, o.enseigne, o.motif && h('div', { class: 'discret' }, o.motif)), h('td', {}, o.categorie), h('td', { class: 'date' }, `le ${+o.date.slice(8)}`), h('td', { class: 'droite nombre' }, euros(montant))))))))];
}

const pageVide = () => [h('div', { class: 'vide' }, h('h2', {}, 'Ajoute ton premier relevé'),
  h('ol', {}, h('li', {}, 'Sur le site du Crédit Agricole, ouvre ton compte et clique sur « Télécharger ».'), h('li', {}, 'Choisis le format CSV et la période.'), h('li', {}, 'Dépose le fichier ici, ou utilise le bouton « Ajouter un relevé ».')),
  h('p', { class: 'discret' }, 'Tes données restent sur cet ordinateur.'))];

function dessinerPied() {
  const c = donnees.comptes.filter(c => c.solde != null).map(c => h('span', {}, `${c.nom} : ${euros(c.solde)} au ${jourCourt(c.dateSolde)}`));
  if (APERCU) return $('pied').replaceChildren(...c, h('span', {}, "Aperçu en lecture seule. Pour corriger, utilise l'application."));
  $('pied').replaceChildren(...c,
    ia.disponible ? h('label', {}, 'IA locale : ', h('select', { onchange: e => { ia.modele = e.target.value; faire(() => appeler('/api/ia/modele', { modele: ia.modele })); } }, ia.modeles.map(m => h('option', { value: m, selected: m === ia.modele }, m))))
      : h('span', {}, 'IA locale : Ollama n’est pas lancé ', h('button', { class: 'lien', onclick: chercherIA }, 'Réessayer')),
    !SUR_TELEPHONE && h('button', { class: 'lien', onclick: () => faire(partager) }, 'Téléphones'),
    !SUR_TELEPHONE && donnees.operations.length > 0 && h('a', { class: 'lien', href: '/api/excel', download: '' }, 'Exporter vers Excel'),
    !SUR_TELEPHONE && donnees.operations.length > 0 && h('button', { class: 'lien', onclick: () => faire(async () => {
      if (await demander('Effacer toutes les opérations et tes classements de cette application ? C’est définitif.', [['Annuler', false, true], ['Tout effacer', true]])) { await appeler('/api/effacer', {}); periode = null; }
    }) }, 'Effacer mes données'));
}

function allerA(o) { onglet = o; dessiner(); scrollTo(0, 0); }

function dessiner() {
  appliquerCouleurs();
  cacherBulle();
  const l = lesMois();
  if (periode !== 'tout' && !l.includes(periode)) periode = l.at(-1) ?? null;
  const vide = !l.length;
  $('onglets').hidden = $('periode').hidden = vide;
  $('onglets').replaceChildren(...ONGLETS.map(([cle, nom]) => h('button', { 'aria-current': onglet === cle ? 'page' : null, onclick: () => { if (cle === 'operations') Object.assign(filtres, { texte: '', categorie: '', genre: '' }); allerA(cle); } }, nom)));
  $('periode').replaceChildren(...l.toReversed().map(m => h('option', { value: m }, nomMois(m))), ...(l.length > 1 ? [h('option', { value: 'tout' }, 'Toute la période')] : []));
  if (!vide) $('periode').value = periode;
  $('page').replaceChildren(...(vide ? pageVide() : { apercu: pageApercu, compta: pageCompta, conseils: pageConseils, alertes: pageAlertes, budgets: pageBudgets, operations: pageOperations, projets: pageProjets, prelevements: pagePrelevements, perso: pagePerso }[onglet]()).filter(Boolean));
  dessinerPied();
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
  new EventSource('/api/presence');
  addEventListener('pagehide', () => navigator.sendBeacon('/api/fermeture'));
  setInterval(actualiser, 15000);
  addEventListener('visibilitychange', actualiser);
  faire(() => appeler('/api/donnees').then(d => { donnees = d; })).then(chercherIA);
}
