# AdjointFM — conception

Mod pour Football Manager 27 : un adjoint qui suit le match, met la partie en pause
aux moments clés (changement adverse, bascule du match) et explique où ça pêche.
Il fonctionne uniquement avec un moteur de règles, sans IA en ligne.

## Architecture

```
[FM27] ── plugin BepInEx (plugin/) ──JSON sur 127.0.0.1──► Application AdjointFM (src/AdjointFM.Compagnon)
          lit l'état du match              ◄── pause ───   fenêtre toujours au premier plan, mode démo
          applique les pauses                               │
                                                            ▼
                                                  AdjointFM.Core (aucune dépendance à FM ni à Unity)
                                                  - Adjoint : profil, fiabilité, connaissance de l'équipe ✅
                                                  - Détection : moments clés                              ✅
                                                  - Diagnostics : où ça pêche                             ✅
                                                  - Messages : ce que dit l'adjoint                       ✅
                                                  - Pilotage : quand parler, quand mettre en pause        ✅
```

L'adjoint tourne dans l'application, pas dans le jeu : le plugin reste léger (il lit et
envoie), et tout se teste sans FM27 grâce au simulateur et au mode démo.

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

## Diagnostics « où ça pêche » (fait)

`MoteurDiagnostic` passe des règles sur les dernières minutes et renvoie des diagnostics
classés du plus grave au moins grave. Chaque diagnostic contient un **symptôme** mesuré,
une **cause**, des **suggestions**, et une **version vague** (sans nom ni chiffre) pour un
adjoint qui perçoit mal. Un adjoint « cause secondaire » prend le **deuxième** de la liste.

| Règle | Symptôme | Exemple de suggestion |
|---|---|---|
| Flanc faible | La majorité des attaques adverses passe par un de nos côtés (20 min) | « Demander à Rousseau de redescendre aider Dupont » |
| Joueur en difficulté | Duels perdus ou passes ratées (15 min, 30 min ou tout le match) | « Demander à Lambert de jouer simple » |
| Fatigue | Condition physique ≤ 62 % | « Remplacer Dubois » |
| Risque de 2e jaune | Défenseur averti qui continue à aller au duel | « Lui demander de lever le pied » |
| Profondeur exploitée | Ballons joués dans notre dos, surtout avec une ligne haute | « Baisser la ligne défensive d'un cran » |
| Pressing inefficace | Pressing qui récupère peu (et fatigue l'équipe) | « Baisser l'intensité du pressing » |
| Espace entre les lignes | Ballons reçus entre notre milieu et notre défense | « Marquer Castro individuellement » |
| Domination stérile | Possession et entrées dans le dernier tiers, mais pas d'occasions | « Jouer plus direct » |

**Prudence statistique.** Un joueur ne dispute que quelques duels par quart d'heure. Pour ne
pas accuser quelqu'un sur 2 duels perdus sur 3, les règles utilisent un intervalle de
confiance de Wilson (`ReglagesDiagnostic.Confiance`). Résultat dans le simulateur : à la 40e
d'un match équilibré, un problème (hors fatigue) est signalé dans environ 13 % des matchs ;
les vrais problèmes des scénarios sont repérés dans 55 à 100 % des cas selon la règle.

**À faire avec les vraies données de FM27 :** utiliser la note de match des joueurs (elle
résume bien plus d'actions que les seuls duels et passes) et recalibrer tous les seuils.

## Messages (fait)

`RedacteurMessages` transforme un constat et la perception de l'adjoint en phrases :
- **détail** selon la qualité (précis, vague, cause secondaire) ;
- **ton** selon l'assurance (note effective) : « À mon avis… », « Je ne suis pas sûr, mais… » ;
- **retard assumé** : « Je m'en rends compte un peu tard, mais… » ;
- formulations variées, mais identiques pour un même match.

## Pilotage en match (fait)

`AdjointEnMatch` reçoit l'état du match chaque minute et renvoie les messages et la décision
de pause :
- remarques planifiées selon le retard de perception ; une bascule redevenue fausse est abandonnée ;
- problèmes graves signalés spontanément, sans répétition (sauf aggravation) ;
- pause selon la priorité et la sensibilité (Discret / Normal / Bavard), avec un délai entre
  deux pauses et un maximum par mi-temps (l'urgent passe outre le délai).

Dans le simulateur, un match équilibré donne en moyenne moins d'une pause.

## Lecture de FM27 (version 1, faite)

Analyse des assemblages interop du jeu (Unity 6000.3, IL2CPP, Il2CppInterop 1.5.3) :

| Besoin | Où dans FM27 |
|---|---|
| Écran de match | `FM.Match.FMMatchUIComponent` (trouvé avec `FindFirstObjectByType`) |
| Horloge, score | `m_currentMatchFrame` : `ClockMinutes`, `HomeGoals`, `AwayGoals` |
| Ralenti / direct | `CurrentPlaybackMode`, `IsInLiveMatchPlayback()` |
| Événements | `m_currentMatchFrame.CommentaryEvents` (`MatchCommentaryEvent` : type, joueurs, équipe, instant) |
| Domicile / extérieur | `m_matchUIState.m_humanFixtureTeam` |
| Pause | `TogglePlayPause(bool play, bool fromTactics)` |
| Identifiant du match | `m_controller.MatchInterface.GetMatchUniqueIds(...).matchUniqueId` |

Les statistiques sont reconstituées depuis le commentaire (`AgregateurCommentaire`, testé sans
le jeu) : tirs et xG estimé, tirs cadrés (arrêts et buts), entrées dans le dernier tiers par
couloir (`EventInLeft/Central/RightAttack`), passes et interceptions, duels, ballons dans le
dos, réceptions entre les lignes, cartons, remplacements, changement de système
(`EventChangeFormation`) et d'attitude annoncés par le commentaire (`EventGoneAttackingStyle`…).
Les événements postérieurs à l'instant affiché ne sont jamais lus (pas de triche).

**Version 2 (il faut `FM.UI.dll` intact)** : noms, postes, condition et notes des joueurs,
attributs de l'adjoint (`m_assistantCoachReference`), date de la partie.

## Suivi des joueurs et mémoire (v0.3, fait)

- **Feuille de match** : `m_controller.Setup.Entities` (`billboardName`, `shirtNumber`,
  `teamIndex`, `uniqueID`, gardien, titulaire).
- **Actions par joueur** depuis le commentaire : buts, tirs (cadrés), passes clés (passe juste
  avant un tir) et décisives, dribbles, interceptions, duels, fautes, occasions manquées,
  ballons perdus, arrêts, minutes jouées. Les commentaires « au passé » (ralentis) sont ignorés.
- **Note maison** (`Evaluateur`, 3 à 10, 6,5 = moyen), expliquée par ses contributions.
- **Nouvelles règles** : joueur en dessous du reste de l'équipe (même en gagnant), joueur en feu,
  fautes à répétition, adversaire dangereux (production offensive), adversaire fragile ou averti,
  match plié ou à renverser.
- **Remarques sans pause** (au plus une toutes les 5 minutes) et **point régulier** à 15', 30',
  mi-temps, 60', 75'.
- **Mémoire** (`MemoireJoueurs`, sauvegardée dans `memoire.json`) : séries de matchs difficiles,
  grande forme, buts récents, cartons, adversaires qui nous ont déjà fait mal.

## Feuille de route

1. ✅ Profil de l'adjoint, fiabilité, connaissance de l'équipe, simulateur.
2. ✅ Format de l'état du match et détection des moments clés (remplacement, formation,
   changement d'attitude déduit du comportement, indicateur de bascule).
3. ✅ Diagnostics « où ça pêche » : symptôme → cause → suggestion, classés par gravité.
4. ✅ Messages, avec un ton et un niveau de détail qui dépendent de la qualité de la perception.
5. ✅ Gestion des pauses : priorités, délai minimum entre deux pauses, sensibilité.
6. ✅ Application (mode démo inclus) et plugin BepInEx : lecture v1 de FM27 (horloge, score,
   événements, statistiques reconstituées, pause). À valider en jeu.
7. ✅ Suivi des joueurs (noms, numéros, note maison), remarques, points réguliers, mémoire.
8. 🔶 Postes, condition physique et notes officielles du jeu, attributs de l'adjoint (via les bindings).
9. Recalibrer les seuils avec les matchs enregistrés (dossier `matchs`), utiliser la note de
   match des joueurs.

## Commandes

```bash
dotnet test
dotnet run --project src/AdjointFM.Simulateur                  # un match commenté
dotnet run --project src/AdjointFM.Simulateur -- calibration   # statistiques sur 500 matchs
dotnet run --project src/AdjointFM.Simulateur -- fiabilite     # probabilités par adjoint
dotnet run --project src/AdjointFM.Simulateur -- diagnostics 60  # « où ça pêche » à la 60e, par scénario
```
