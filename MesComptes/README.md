# Mes Comptes

Une application Windows qui analyse les dépenses à partir des relevés du Crédit Agricole.
Tout reste sur l'ordinateur : ni compte à créer, ni envoi sur Internet.

## Utiliser

1. Double-clique sur `MesComptes.exe`. Windows peut afficher « Windows a protégé votre ordinateur »
   (programme non signé) : *Informations complémentaires*, puis *Exécuter quand même*.
2. Sur le site du Crédit Agricole : ton compte, *Télécharger*, format **CSV**.
3. Dépose le fichier dans la fenêtre. Les relevés peuvent se chevaucher, rien n'est compté deux fois.

- **Comptabilité** : débits, crédits et solde, par catégorie et mois par mois.
- **Conseils** : moyennes, objectif d'épargne, pistes d'économie (calculées sans IA), et une zone pour poser des
  questions à l'IA locale sur tes comptes.
- **Alertes** : mois excessif (15 % et 150 € au-dessus de tes mois précédents), budget dépassé, compte en baisse,
  agios et amendes, double paiement, prélèvement en hausse, grosses dépenses, passages répétés ; et les dépenses
  que tu as toi-même marquées « à éviter ».
- **Budgets** : un montant par mois pour chaque dépense, revenu ou sous-catégorie. On peut écrire un calcul (`260+23`). Le budget
  d'une catégorie vaut au moins la somme de ses sous-catégories.
- **Personnaliser** : tes couleurs, tes catégories et sous-catégories (dépenses, revenus ou ni l'un ni l'autre). « + Nouvelle
  catégorie » est aussi en haut de chaque liste, triée de A à Z.
- **Projets** : donne le même nom à un remboursement et à ses dépenses (un sinistre) pour voir le reste à charge.
- **Vue d'ensemble** : dépenses du mois, charges fixes / vie courante / plaisirs, catégories, commerçants, évolution.
- **Opérations** : chercher, cocher celles que tu as vérifiées (ligne verte), changer une catégorie, et, avec « ⋯ », marquer « Pro » ou « à éviter », rattacher à un projet, ajouter une note.
- **Prélèvements** : ce qui part tout seul chaque mois.
- **Exporter vers Excel** (en bas) : un classeur avec synthèse, opérations et déplacements pro.

Une catégorie choisie à la main vaut pour tous les passages chez ce commerçant, y compris les prochains.

### Virements internes

Les virements entre les titulaires du compte, reconnus grâce à l'en-tête du relevé, ne comptent ni comme
dépense ni comme revenu.

### IA locale (facultatif)

Si [Ollama](https://ollama.com) est lancé avec un modèle (Qwen, Llama…), le bouton « Demander à l'IA » propose
une catégorie pour les commerçants inconnus. Ces propositions portent l'étiquette « IA ».

### Téléphones Android (en wifi)

Le PC garde les données ; les téléphones les consultent et les modifient sur le wifi de la maison.

1. Sur le PC : *Téléphones et autre PC* (en bas), *Activer*. Si Windows demande une autorisation, accepter pour les réseaux privés.
2. Sur chaque téléphone : installer `MesComptes.apk` (autoriser l'installation depuis cette source).
3. Taper l'adresse affichée sur le PC, comparer l'empreinte, puis taper le code.

L'application doit rester ouverte sur le PC. La connexion est chiffrée, limitée au réseau local, et cinq mauvais
codes bloquent les essais cinq minutes. *Nouveau code* déconnecte tous les téléphones.

### Un deuxième PC

Chaque PC garde ses comptes. Sur l'un : *Téléphones et autre PC*, *Activer*. Sur l'autre : *Synchroniser* ; la première
fois, l'application cherche l'autre PC sur le wifi, montre son empreinte à comparer et demande le code. Ensuite, chaque
synchronisation montre les deux versions avec leur date et demande laquelle garder. L'autre est remplacée, et sauvegardée à
côté des données (`donnees.avant-synchro-….json`, les cinq dernières).

Fabriquer l'APK : `android/construire.sh ma-cle.keystore MesComptes.apk` (garder la même clé pour les mises à jour).

### Où sont les données

Dans `%LOCALAPPDATA%\MesComptes\donnees.json`, non chiffré. « Effacer mes données » vide ce fichier.

## Développer

```bash
dotnet test
dotnet run --project src/MesComptes.App -- --dossier essai   # données à part ; relevés inventés dans exemples/
```

Fabriquer l'exécutable :

```bash
dotnet publish src/MesComptes.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish
```

- `src/MesComptes.Core` : lecture des relevés (`Import`), règles et IA (`Classement`), données (`Depot.cs`), Excel (`Export`)
- `src/MesComptes.App` : serveur local (127.0.0.1, protégé par une clé tirée à chaque lancement) et interface (`wwwroot`)
