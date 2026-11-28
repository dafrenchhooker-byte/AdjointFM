# Installer et tester AdjointFM

Il y a deux morceaux :

| Morceau | Rôle | État |
|---|---|---|
| **L'application AdjointFM** (`AdjointFM.exe`) | La fenêtre de l'adjoint, toujours au premier plan, à côté du jeu | ✅ Prête : fonctionne en **mode démo** sans le jeu |
| **Le plugin** (BepInEx, dans FM27) | Lit le match dans le jeu, l'envoie à l'application, applique les pauses | 🔶 Version 1 écrite (horloge, score, événements, statistiques, pause), **à tester en jeu** |

---

## A. Tester l'adjoint tout de suite (sans le jeu)

1. Lance `AdjointFM.exe`. (Windows peut afficher « Windows a protégé votre ordinateur » :
   clique sur « Informations complémentaires » puis « Exécuter quand même ». L'application
   n'est pas signée, c'est normal pour un mod.)
2. Source : **Démo (sans le jeu)**. Choisis un scénario et la note de l'adjoint (1 à 20).
3. Clique sur **Démarrer** : un match simulé se joue (1 minute de jeu par seconde).
   Quand l'adjoint met le match en pause, un bandeau rouge apparaît : lis son analyse,
   puis **Reprendre le match**.

Essaie le même scénario avec un adjoint à 18 puis à 6 : tu verras la différence de
rapidité et de précision.

Un fichier `adjoint.json` est créé à côté de l'exécutable : tous les réglages et seuils y
sont modifiables (sensibilité, vitesse de la démo, `AfficherQualite` pour voir si l'adjoint
s'est trompé, etc.).

---

## B. Préparer FM27 (exploration du jeu)

FM27 utilise **Unity 6 en IL2CPP** (vérifié sur ton `fm.exe` : Unity 6000.3.18). Il faut donc
**BepInEx 6 « Bleeding Edge », version IL2CPP x64**.

1. **Sauvegarde ta partie** (copie du dossier de sauvegardes), par précaution.
2. Ouvre le dossier du jeu : Steam → clic droit sur FM27 → Gérer → **Parcourir les fichiers
   locaux**. C'est le dossier qui contient `fm.exe`.
3. Télécharge BepInEx 6 Bleeding Edge **« BepInEx-Unity.IL2CPP-win-x64 »** (site
   builds.bepinex.dev) et décompresse son contenu **dans le dossier du jeu** (à côté de `fm.exe`).
4. Lance FM27 une première fois. Le premier démarrage est **long** (plusieurs minutes) :
   BepInEx génère le dossier `BepInEx\interop`. Ferme le jeu une fois arrivé au menu.
5. Vérifie `BepInEx\LogOutput.log`. S'il y a des erreurs (BepInEx ne gère peut-être pas
   encore Unity 6.3), envoie-moi ce fichier : on passera par une autre méthode (MelonLoader).

### Compiler et installer le plugin

Il faut le **.NET SDK 8** (gratuit, site de Microsoft) et le code du projet.

```bash
dotnet build plugin/AdjointFM.Plugin -c Release -p:FMDir="C:\chemin\vers\le\dossier\du\jeu"
```

Le plugin est copié tout seul dans `BepInEx\plugins\AdjointFM`.

**Plus simple :** envoie-moi le dossier `BepInEx\core` (compressé en ZIP) et je te renvoie le
plugin compilé, à déposer dans `BepInEx\plugins\AdjointFM`.

Au lancement, le plugin écrit `BepInEx\AdjointFM-exploration.txt` (carte des classes du jeu) et,
pendant chaque match, un journal des événements dans `BepInEx\AdjointFM-matchs`. Envoie-moi
ces fichiers après un match de test : ils servent à affiner la lecture et les seuils.

## C. Jouer avec l'adjoint (après l'étape B)

1. Lance `AdjointFM.exe`, Source : **FM27 (plugin)**, puis **Démarrer**.
2. Lance FM27 et un match. L'application affiche « FM27 connecté ».
3. Pendant le match, l'adjoint parle et met en pause quand c'est important.

Méthodes de pause (`MethodePause` dans `adjoint.json`) :
- `Plugin` : le plugin met le jeu en pause (le plus propre, une fois `LecteurFM` écrit) ;
- `Clavier` : l'application appuie sur Espace dans la fenêtre de FM ;
- `Aucune` : messages seulement.

Chaque match reçu est enregistré dans le dossier `matchs` (option `EnregistrerMatchs`) :
ces fichiers serviront à recalibrer les seuils avec de vraies données.

---

## Bon à savoir

- **Solo uniquement.** N'utilise pas le mod en partie en ligne.
- **Mises à jour du jeu** : un patch de FM27 peut casser la lecture des données ; il faudra
  alors mettre `LecteurFM` à jour.
- **Pour désinstaller** : supprime le dossier `BepInEx\plugins\AdjointFM` (ou tout BepInEx).
