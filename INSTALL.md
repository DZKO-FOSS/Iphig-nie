# Manuel d'installation – Iphigénie

## 1. Prérequis

| Pour… | Il faut |
|---|---|
| Utiliser l'exécutable autonome (section 5) | Windows 10 ou 11 en 64 bits (x64). Rien d'autre à installer. |
| Lancer une version compilée non autonome | Le **.NET 8 Desktop Runtime** (x64), ou une version plus récente avec la variable d'environnement `DOTNET_ROLL_FORWARD=Major`. |
| Compiler le projet | Le **SDK .NET 8.0 ou plus récent** ([téléchargement](https://dotnet.microsoft.com/download)). Le projet cible `net8.0-windows` et a été compilé ici avec le SDK 10.0.401. |
| Facultatif | Visual Studio 2022 version 17.8 ou plus récente, avec la charge de travail « Développement .NET Desktop ». |

**Accès Internet** (HTTPS) :

- `catalogue.bnf.fr` : notices des livres. Indispensable pour la mise à jour.
- `covers.openlibrary.org` et `www.googleapis.com` : couvertures. Facultatif : sans eux, les livres sans couverture BnF affichent un emplacement neutre.
- `www.sudoc.fr` et `www.sudoc.abes.fr` : Sudoc (catalogue des bibliothèques universitaires) pour compléter les notices et ajouter les livres absents de la BnF. Facultatif.
- `www.googleapis.com` : Google Books pour compléter les notices. Facultatif. **Sans clé d'API, Google refuse presque toujours** (quota anonyme commun épuisé) : renseigner une clé gratuite dans « Connexions » (section 9).
- `moccam-en-ligne.fr` : web services Moccam, seulement si un abonnement est renseigné dans « Connexions ». Facultatif.

## 2. Dépendances

L'application n'utilise **aucune bibliothèque externe** : seulement .NET et WPF.

| Projet | Cible | Paquets NuGet |
|---|---|---|
| `src/BnfNouveautes.App` (interface WPF) | net8.0-windows | aucun |
| `src/BnfNouveautes.Core` (moteur) | net8.0 | aucun |
| `src/BnfNouveautes.Cli` (outil console) | net8.0 | aucun |
| `tests/BnfNouveautes.Tests` (tests) | net8.0 | Microsoft.NET.Test.Sdk 17.6.0 · xunit 2.4.2 · xunit.runner.visualstudio 2.4.5 |

Les paquets des tests sont téléchargés automatiquement par `dotnet restore`, `dotnet build` ou `dotnet test`.

## 3. Installation pas à pas (PowerShell)

1. Copier le dossier `Iphigenie` sur le poste, puis s'y placer :
   ```powershell
   cd C:\chemin\vers\Iphigenie
   ```
2. Vérifier qu'un SDK 8.0 ou plus récent est présent :
   ```powershell
   dotnet --list-sdks
   ```
3. Compiler :
   ```powershell
   dotnet build BnfNouveautes.sln -c Release
   ```
4. Facultatif : lancer les tests (123 tests, quelques secondes, sans accès Internet ; un test écrit puis efface l'identifiant `BnfNouveautes:Test` dans le Gestionnaire d'identifiants Windows) :
   ```powershell
   dotnet test tests\BnfNouveautes.Tests
   ```
5. Lancer l'application :
   ```powershell
   dotnet run --project src\BnfNouveautes.App -c Release
   ```

Avec Visual Studio : ouvrir `BnfNouveautes.sln`, définir `BnfNouveautes.App` comme projet de démarrage, puis appuyer sur F5.

## 4. Premier lancement et mises à jour

- **Premier lancement** : l'application télécharge les **10 000 derniers livres** de la Bibliographie nationale française. Cela prend environ **7 à 8 minutes** ; une barre indique « x / 10 000 » et le temps restant. En cas d'annulation, rien n'est enregistré.
- **Lancements suivants** : la liste locale s'affiche aussitôt (environ 0,2 s). L'application ne demande ensuite à la BnF que les notices créées ou modifiées depuis la dernière fois, ce qui prend généralement **moins d'une seconde**.
- **Rechargement complet automatique** : il a lieu si plus de 5 000 notices ont changé depuis la dernière mise à jour (en pratique, après 2 à 3 semaines sans ouvrir l'application), ou si le catalogue local est absent ou d'un ancien format.
- **« Forcer la mise à jour »** : relance un rechargement complet. Si on l'annule ou s'il échoue, la base précédente est conservée.
- **Sudoc et Google Books** (case « Compléter avec Sudoc et Google Books », cochée par défaut) : après la mise à jour BnF, en tâche de fond et sans bloquer l'affichage :
  - **Livres ajoutés** : une fois par semaine (et à chaque « Forcer la mise à jour »), l'application cherche dans le Sudoc les livres en français de l'année, avec un ISBN valide, publiés depuis le début de la période BnF et **absents de la BnF**. Ils s'ajoutent à la liste avec la source « Sudoc » (au plus 5 000, les plus récents). Cette recherche prend environ un quart d'heure.
  - **Compléments** : pour chaque livre (le livre sélectionné d'abord, puis la liste affichée, puis le reste), l'application cherche le résumé, les sujets, le nombre de pages, le prix, les catégories Google et le **nombre de bibliothèques Sudoc** qui le possèdent. Les valeurs ne remplissent **que les champs vides** : la notice BnF n'est jamais modifiée. Le détail du livre les montre dans « Compléments », avec leur source. Débit : 3 requêtes par seconde pour le Sudoc (environ 1 h 45 pour 10 000 livres la première fois, ensuite seulement les livres à revérifier), 1 par seconde pour Google Books ; nouvelle vérification au bout de 30 jours (14 jours si le livre était absent).
  - La barre d'état indique discrètement l'avancement. Les colonnes « Source » et « Biblio. Sudoc » et le filtre « Source » apparaissent dans la liste ; l'export CSV des paniers contient aussi ces deux colonnes.
- **Notices Moccam ou fichiers UNIMARC** (bouton « Notices ») : voir la section 9.

## 5. Créer un exécutable autonome (sans .NET sur le poste cible)

```powershell
dotnet publish src\BnfNouveautes.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

- Cela produit un seul fichier, `publish\Iphigenie.exe` (environ **72 Mo**), à copier où l'on veut, accompagné du fichier `LICENSE` (texte de la licence AGPL v3, affiché par la fenêtre « À propos »). Les fichiers `.pdb` servent seulement au débogage.
- Sans `-p:EnableCompressionInSingleFile=true`, le fichier pèse environ 154 Mo mais démarre un peu plus vite.
- Aucune installation ni droits d'administrateur ne sont nécessaires. Au premier lancement, Windows SmartScreen peut avertir que l'éditeur est inconnu : cliquer sur « Informations complémentaires », puis « Exécuter quand même ».

## 6. Données locales

Tout est rangé dans `%LOCALAPPDATA%\BnfNouveautes`, c'est-à-dire `C:\Users\<nom>\AppData\Local\BnfNouveautes`. Ce dossier, comme les identifiants `BnfNouveautes:…` et les variables `BNFNOUVEAUTES_…`, garde le nom d'origine du logiciel pour que les postes déjà installés retrouvent leurs données après le passage au nom Iphigénie.

| Fichier / dossier | Contenu |
|---|---|
| `catalogue.json` | Les livres (environ 15 Mo pour 10 000 livres visibles), avec la date de la dernière mise à jour. |
| `paniers.json` | Les paniers : noms, couleurs, ordre, livres, quantités et remises. |
| `panier.json` | Ancien panier unique, lu une seule fois pour la migration. Il est conservé tel quel. |
| `preferences.json` | Préférences : classification en 12 genres, sources externes, adresse du service Moccam. **Aucun mot de passe ni clé.** |
| `enrichissements.json` | Compléments Sudoc / Google Books / Moccam par EAN, avec leur date et leur statut (trouvé, absent, erreur). Peut être supprimé : les compléments seront recherchés à nouveau. |
| `livres-externes.json` | Livres absents de la BnF : découverts dans le Sudoc, ou importés (Moccam, fichiers UNIMARC). Supprimer ce fichier retire ces livres de la liste (ceux du Sudoc reviennent à la découverte suivante). |
| `couvertures\` | Miniatures en cache. Le dossier peut être supprimé sans risque : les images seront retéléchargées. |
| `journal.txt` | Journal des lancements, des mises à jour et des erreurs. |
| `catalogue.avant-*.json` | Sauvegardes faites avant des changements importants. Elles peuvent être supprimées. |

- **Autre dossier** : on peut utiliser un autre dossier de données en définissant la variable d'environnement `BNFNOUVEAUTES_DOSSIER` (utile pour essayer sur une copie, ou pour un dossier partagé) :
  ```powershell
  $env:BNFNOUVEAUTES_DOSSIER = "D:\Donnees\BnfNouveautes"; .\Iphigenie.exe
  ```
- **Repartir de zéro** : fermer l'application, puis supprimer `catalogue.json` (seuls les livres seront retéléchargés) ou tout le dossier (cela efface aussi les paniers et les préférences).

## 7. Outil en ligne de commande

Cet outil fait le même travail que l'application, sans interface (utile pour vérifier l'accès à la BnF ou préparer le catalogue) :

```powershell
dotnet run --project src\BnfNouveautes.Cli -c Release                 # rechargement complet (10 000 livres) + résumé
dotnet run --project src\BnfNouveautes.Cli -c Release -- 500          # autre objectif (500 livres)
dotnet run --project src\BnfNouveautes.Cli -c Release -- incremental  # mise à jour comme au lancement de l'application
dotnet run --project src\BnfNouveautes.Cli -c Release -- stats        # statistiques du catalogue local, sans téléchargement
dotnet run --project src\BnfNouveautes.Cli -c Release -- enrichir 200 # compléments Sudoc / Google Books pour 200 livres + taux par source
dotnet run --project src\BnfNouveautes.Cli -c Release -- decouvrir    # livres du Sudoc absents de la BnF (livres-externes.json)
```

Pour Google Books en ligne de commande, la clé se donne par la variable d'environnement `BNFNOUVEAUTES_CLE_GOOGLE`.

Un chemin de fichier peut être ajouté en second argument, par exemple `-- stats D:\copie\catalogue.json`. L'exécutable compilé s'appelle `bnf-nouveautes.exe`.

## 8. Dépannage

- **Aucune fenêtre** : vérifier que le .NET 8 Desktop Runtime est installé (inutile avec l'exécutable autonome), puis lancer depuis PowerShell avec `dotnet run --project src\BnfNouveautes.App` pour voir l'erreur.
- **Fenêtre « Erreur inattendue »** : l'application reste ouverte. Noter le message ; `journal.txt` (dans le dossier de données) indique le déroulé des derniers lancements et mises à jour, ainsi que les erreurs de l'animation d'ajout au panier.
- **« Mise à jour impossible » au lancement** : la BnF est injoignable (réseau, maintenance). La base locale reste affichée ; réessayer plus tard avec « Forcer la mise à jour ».
- **Proxy d'entreprise ou antivirus** : autoriser les connexions HTTPS vers les adresses de la section 1. Un antivirus peut retarder le premier lancement de l'exécutable autonome, le temps de l'analyser.
- **Pas de couvertures** : vérifier l'accès à Open Library et à Google Books. Google Books limite le nombre d'appels par jour ; quand le quota est dépassé, l'application attend son renouvellement (minuit, heure du Pacifique, soit 9 h à Paris) et réessaie ensuite. Une clé d'API (section 9) règle le problème.
- **« Google Books en pause jusqu'à … (sans clé) »** dans la barre d'état : même cause, même solution.
- **Export CSV dans Excel** : le fichier est en UTF-8 avec séparateur « ; ». Un double-clic l'ouvre correctement dans un Excel en français. Avec un Excel réglé en anglais, utiliser « Données > À partir d'un fichier texte/CSV » et choisir le séparateur « ; ».
- **« Le fichier local est illisible »** : `catalogue.json` est abîmé. L'application le reconstruit. On peut aussi restaurer une sauvegarde `catalogue.avant-*.json` en la renommant en `catalogue.json`. Elle s'affiche tout de suite ; si elle date d'avant le passage à 10 000 livres, un rechargement complet suit.

## 9. Connexions, Moccam et import de notices

Pas à pas complet pour la connexion Moccam gratuite (conditions, compte, saisie, usage, dépannage) : [docs/MOCCAM.md](docs/MOCCAM.md).

### Fenêtre « Connexions » (bouton clé, en haut à droite)

- **Google Books** : coller une clé d'API puis « Enregistrer ». Pour en créer une : [console Google Cloud](https://console.cloud.google.com/apis/credentials) › créer un projet › « Créer des identifiants › Clé API », puis activer « Books API » dans la bibliothèque d'API du projet. Gratuit jusqu'à 1 000 requêtes par jour. « Tester » interroge Google avec un ISBN connu. La clé sert aux compléments et aux couvertures.
- **Moccam** : identifiant, mot de passe et adresse du service (par défaut `https://moccam-en-ligne.fr/rechercher/`). « Tester » affiche « OK, n paniers ». Si l'adresse est en `http://`, un avertissement rouge rappelle que Moccam reçoit l'identifiant et le mot de passe **dans l'adresse de chaque requête** : en http, ils circulent en clair.
- **Effacer** supprime la clé ou les identifiants.

### Où sont stockés les secrets

Dans le **Gestionnaire d'identifiants Windows**, chiffrés par Windows pour votre session : rien dans `preferences.json`, `journal.txt` ni dans les messages d'erreur (le mot de passe est masqué). Pour les voir ou les supprimer sans l'application : Panneau de configuration › Gestionnaire d'identifiants › **Informations d'identification Windows** › « Informations d'identification génériques », entrées `BnfNouveautes:GoogleBooks` et `BnfNouveautes:Moccam`. En PowerShell :

```powershell
cmdkey /list:BnfNouveautes*
cmdkey /delete:BnfNouveautes:Moccam
cmdkey /delete:BnfNouveautes:GoogleBooks
```

### Menu « Notices »

- **Importer des notices (Moccam, UNIMARC ISO)…** : lit un fichier de notices UNIMARC au format ISO 2709 (`.iso`, `.mrc`…), en UTF-8, ISO 5426 ou ISO-8859-1. Les notices illisibles sont ignorées. Fusion par EAN, BnF d'abord : un livre déjà présent est seulement **complété** (champs vides) ; un livre absent est **ajouté** avec la source « Moccam ». Un bilan indique les notices lues, ajoutées, complétées et ignorées.
- **Importer un panier Moccam…** : choisit un panier du compte Moccam et importe ses notices de la même façon.
- **Compléter … via Moccam** : demande à Moccam la notice du livre sélectionné ou des livres d'un panier (aussi par clic droit sur l'onglet du panier), à une requête par seconde. Il n'y a volontairement **pas de balayage automatique** des 10 000 livres : selon Moccam, un ISBN qu'il ne connaît pas encore peut être ajouté à la liste de veille du compte.
- **Exporter les EAN affichés (.txt)…** : un EAN par ligne, pour constituer un panier par lot dans Moccam ou un autre outil.
