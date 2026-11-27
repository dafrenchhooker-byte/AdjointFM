# AdjointFM — conception

Mod pour Football Manager 27 : un adjoint qui suit le match, met la partie en pause
aux moments clés (changement adverse, bascule du match) et explique où ça pêche.
Il fonctionne uniquement avec un moteur de règles, sans IA en ligne.

## Architecture

```
[FM27] ──► Plugin BepInEx (à venir)       ──► AdjointFM.Core
           lit l'état du match,               - Adjoint : profil, fiabilité,
           met le jeu en pause,                 connaissance de l'équipe   ✅
           affiche les messages               - Détection : moments clés    (étape 2)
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

## Feuille de route

1. ✅ Profil de l'adjoint, fiabilité, connaissance de l'équipe, simulateur.
2. Format de l'état du match et détection des moments clés (remplacement, formation,
   changement d'attitude déduit du comportement, indicateur de bascule).
3. Diagnostics « où ça pêche » : symptôme → cause → suggestion, classés par pertinence.
4. Messages, avec un ton et un niveau de détail qui dépendent de la qualité de la perception.
5. Gestion des pauses : priorités, délai minimum entre deux pauses, sensibilité.
6. Plugin BepInEx : rétro-ingénierie de FM27, lecture des données, pause, affichage.

## Commandes

```bash
dotnet test
dotnet run --project src/AdjointFM.Simulateur
```
