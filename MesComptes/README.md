# MesComptes

Analyse tes relevés du Crédit Agricole dans un classeur Excel, avec une IA locale (Ollama)
pour classer les dépenses. **Rien ne quitte ton PC** : les relevés sont lus sur place, et l'IA
tourne chez toi.

## Ce que ça fait

1. Tu télécharges tes relevés sur le site du Crédit Agricole (CSV, Excel .xlsx ou OFX) et tu
   les ranges dans un dossier `exports`, **un sous-dossier par compte** :
   ```
   exports/
     Compte courant/   CA_octobre.csv, CA_novembre.csv…
     Livret A/         …
   ```
   Les relevés peuvent se chevaucher : une opération déjà vue n'est comptée qu'une fois
   (deux cafés identiques le même jour restent bien deux cafés).
2. `mescomptes analyser` classe chaque opération, dans cet ordre :
   - ce que tu as **corrigé à la main** dans Excel n'est jamais touché ;
   - **même commerçant** qu'une opération que tu as corrigée : il suit ta correction ;
   - **règles à mots-clés** (`mescomptes.json`, environ 300 enseignes françaises de départ) ;
   - **IA locale** pour le reste, une seule question par commerçant ;
   - sinon **« À classer »** (surligné en orange).
3. Il écrit `MesComptes.xlsx` :
   - **Synthèse** : dépenses par catégorie et par mois, revenus, solde réel (hors virements
     entre tes comptes), détail par compte ;
   - **Opérations** : toutes les lignes, avec listes déroulantes pour la catégorie et la case **Pro** ;
   - **Déplacements pro** : les dépenses cochées « Pro » par mois, un journal des trajets et
     l'estimation des indemnités kilométriques ;
   - **Catégories**, **Paramètres** (barème kilométrique, à mettre à jour chaque année).

   La synthèse est faite de formules : **change une catégorie dans Excel, les totaux suivent**.
   À l'analyse suivante, le classeur est relu : tes corrections, cases Pro, notes et lignes
   ajoutées à la main (une dépense en espèces, par exemple) sont gardées. L'ancien classeur est
   conservé en `MesComptes.xlsx.bak`.

## Installation (Windows)

Il faut le SDK .NET 8, que tu as déjà pour AdjointFM.

```bat
cd MesComptes
dotnet publish src\MesComptes.Console -c Release -o C:\MesComptes\programme
```

Puis, dans le dossier où tu veux garder tes comptes (par exemple `C:\MesComptes`) :

```bat
C:\MesComptes\programme\mescomptes init       :: crée exports\ et mescomptes.json
C:\MesComptes\programme\mescomptes ollama     :: vérifie que l'IA locale répond
C:\MesComptes\programme\mescomptes analyser   :: lit exports\ et écrit MesComptes.xlsx
```

Pour essayer sans tes données : `mescomptes analyser chemin\vers\MesComptes\exemples\exports`.
Ces relevés d'exemple sont entièrement inventés.

### L'IA locale

- Installe Ollama (ollama.com), puis un modèle : `ollama pull qwen2.5:7b` (ou un Qwen/Llama que tu as déjà).
- Sans réglage, le programme prend le premier modèle **Qwen** installé, sinon **Llama**.
  Pour en imposer un : `--modele llama3.1:8b`, ou `"modele"` dans `mescomptes.json`.
- Le modèle ne peut répondre qu'une catégorie de ta liste (réponse contrainte par un schéma JSON).
- Seuls le libellé et le montant de chaque opération inconnue sont envoyés, et seulement à
  Ollama sur ton PC (`http://localhost:11434`).
- Sans Ollama, tout marche quand même : `--sans-ia`, ou l'analyse prévient et laisse « À classer ».

### Options

| Option | Effet |
|---|---|
| `--classeur X.xlsx` | Classeur à produire et à relire (défaut `MesComptes.xlsx`) |
| `--config X.json` | Catégories et règles (défaut `mescomptes.json`) |
| `--modele nom` | Modèle Ollama |
| `--sans-ia` | Règles et mémoire seulement |
| `--reclasser` | Redemande à l'IA ce qu'elle avait classé (tes corrections restent) |

## Adapter à toi : `mescomptes.json`

- **Catégories** : nom, type (`Depense`, `Revenu`, `Interne`) et `deplacement: true` pour celles
  détaillées dans la feuille Déplacements pro.
- **Règles** : essayées dans l'ordre, la première qui reconnaît le libellé gagne. Les mots-clés
  sont des mots entiers, sans tenir compte des accents ni des majuscules ; `*` termine un mot
  (`MCDONALD*`). `"sens": "Debit"` ou `"Credit"` limite une règle. `"pro": true` coche aussi la case Pro.
- **Conseil** : ajoute ton propre nom dans la règle « Virements entre mes comptes ». Les virements
  d'un de tes comptes vers un autre portent souvent ton nom, et ils ne doivent compter ni comme
  dépense ni comme revenu.

## Développement

```bash
dotnet test                                   # 48 tests
dotnet run --project src/MesComptes.Console -- analyser exemples/exports --sans-ia
```

```
src/MesComptes.Core/
  Import/        lecture CSV (format CA, libellés multi-lignes, Windows-1252), Excel, OFX, fusion
  Classement/    règles, mémoire par commerçant, IA Ollama, orchestration
  Export/        le classeur Excel (écriture et relecture)
  Analyse.cs     le traitement complet, commun à la ligne de commande et à la future application
src/MesComptes.Console/   la commande mescomptes
tests/                    tests xUnit
exemples/exports/         relevés inventés
```

## Prochaines étapes

1. **Vérifier le format réel de l'export Crédit Agricole.** Le lecteur est souple (en-tête
   cherché automatiquement, colonnes Débit/Crédit ou Montant, `;` ou `,`, UTF-8 ou Windows-1252),
   mais il a été écrit d'après le format habituel, pas d'après un vrai fichier. Un export
   **anonymisé** de quelques lignes suffit pour le confirmer.
2. Essayer l'IA avec tes modèles (`mescomptes ollama`), et choisir le meilleur entre Qwen et Llama.
3. **L'application Windows** (Avalonia, comme AdjointFM), branchée sur `Analyse.LancerAsync` :
   choisir le dossier, bouton Analyser, liste des « À classer » à corriger d'un clic, graphiques.
