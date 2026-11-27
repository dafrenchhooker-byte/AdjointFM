# AdjointFM — conception

Mod pour Football Manager 27 : un adjoint qui suit le match, met la partie en pause
aux moments clés (changement adverse, bascule du match) et explique où ça pêche.
Il fonctionne uniquement avec un moteur de règles, sans IA en ligne.

## Architecture

```
[FM27] ──► Plugin BepInEx (à venir)       ──► AdjointFM.Core
           lit l'état du match,               - Adjoint : profil, fiabilité,
           met le jeu en pause,                 connaissance de l'équipe   ✅
           affiche les messages               - Détection : moments clés    ✅
                                              - Diagnostics : où ça pêche   (étape 3)
                                              - Messages : textes selon la qualité (étape 4)
```

`AdjointFM.Core` ne dépend ni de Unity ni de FM : il se teste seul, avec le simulateur.

## Fiabilité de l'adjoint (fait)

- **Note par domaine** (Tactique, Joueurs, Physique, Mental), calculée à partir des attributs du staff.
- **Note effective** = note du domaine + connaissance de l'équipe (de -3 à +1) + facilité du constat
  (évident +8, moyen 0, subtil -3), bornée entre 1 et 20.
- **Chaque alerte est un tirage.** Même un adjoint faible peut avoir une info parfaite et immédiate.
  Une meilleure note augmente seulement la probabilité que ça arrive.
- **Les 5 issues possibles :** Parfaite (0-1 min de retard) · Juste mais tardive · Vague · Cause secondaire · Ratée.
- **Tirage déterministe par match :** recharger la sauvegarde ne change pas le conseil.

Les réglages sont dans `ReglagesFiabilite` et pourront être sortis dans un fichier JSON.

## Détection des moments clés (fait)

Le plugin enverra un `EtatMatch` par minute de jeu : score, formations, stats cumulées,
comportement observé (hauteur de ligne, pressing, joueurs projetés), joueurs et événements.
`MoteurDetection` fait tourner les détecteurs et renvoie des **constats**, la « vérité terrain ».
L'adjoint perçoit ensuite chaque constat selon sa fiabilité.

| Détecteur | Principe | Difficulté |
|---|---|---|
| Remplacement adverse | Événements de remplacement, regroupés par minute | Évident |
| Formation adverse | Nouvelle formation conservée au moins 2 minutes | Moyen |
| Attitude adverse | 5 dernières minutes comparées aux 10 précédentes (ligne, pressing, joueurs projetés) | Subtil (Moyen si très marqué) |
| Bascule | Indice de -1 à +1 sur 10 min (xG, tirs, entrées dans le dernier tiers, possession, duels), hystérésis, 2 minutes de persistance, pas de nouvelle alerte dans le même sens avant 15 min | Subtil (Moyen si très marqué) |

Calibration sur le simulateur (`dotnet run --project src/AdjointFM.Simulateur -- calibration`) :

| Scénario | Résultat |
|---|---|
| Match équilibré | Environ 1 % de matchs avec une fausse bascule, aucun faux changement d'attitude |
| Remontada adverse (changement à la 58e) | Remplacement à la 58e, formation à la 59e, attitude dans 97 % des matchs (médiane 61e), bascule dans 99 % (médiane 67e) |
| L'adversaire recule (65e) | Attitude défensive dans 99 % des matchs (médiane 68e), bascule pour nous dans 99 % (médiane 74e) |

⚠️ Ces seuils sont calibrés sur des données simulées. Il faudra les recalibrer avec des matchs réels de FM27.

## Feuille de route

1. ✅ Profil de l'adjoint, fiabilité, connaissance de l'équipe, simulateur.
2. ✅ Format de l'état du match et détection des moments clés (remplacement, formation,
   changement d'attitude déduit du comportement, indicateur de bascule).
3. Diagnostics « où ça pêche » : symptôme → cause → suggestion, classés par pertinence.
4. Messages, avec un ton et un niveau de détail qui dépendent de la qualité de la perception.
5. Gestion des pauses : priorités, délai minimum entre deux pauses, sensibilité.
6. Plugin BepInEx : rétro-ingénierie de FM27, lecture des données, pause, affichage.

## Commandes

```bash
dotnet test
dotnet run --project src/AdjointFM.Simulateur                  # un match commenté
dotnet run --project src/AdjointFM.Simulateur -- calibration   # statistiques sur 500 matchs
dotnet run --project src/AdjointFM.Simulateur -- fiabilite     # probabilités par adjoint
```
