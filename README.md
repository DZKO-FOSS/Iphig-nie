# Iphigénie – prototype (C# / .NET 8 / WPF)

*Iphigénie s'appelait auparavant « Nouveautés BnF ». Seuls les noms des projets du code (`BnfNouveautes.*`) gardent l'ancien nom.*

Application Windows qui récupère les **10 000 dernières notices de livres** de la
*Bibliographie nationale française* (BnF), les garde dans un fichier local et les
affiche dans une grille avec une barre de recherche et des filtres par
**titre, auteur, maison d'édition, genre et public**, avec plusieurs paniers exportables en CSV.

**Code source : <https://github.com/DZKO-FOSS/Iphig-nie>** (logiciel libre, licence AGPL v3).

**Installation détaillée (prérequis, dépendances, exécutable autonome, données locales, dépannage) : voir [INSTALL.md](INSTALL.md).**

## Prérequis

- Windows 10 ou 11
- [SDK .NET 8](https://dotnet.microsoft.com/download/dotnet/8.0) (ou Visual Studio 2022 17.8+ avec la charge « Développement .NET Desktop »)
- Un accès Internet vers `catalogue.bnf.fr` (aucune clé d'API nécessaire) ; facultatif : Sudoc, Google Books (clé d'API conseillée), Moccam (abonnement). Voir [INSTALL.md](INSTALL.md).

## Compiler et lancer

En ligne de commande, depuis le dossier qui contient `BnfNouveautes.sln` :

```powershell
dotnet test tests\BnfNouveautes.Tests       # 123 tests du moteur (parseur, recherche, paniers, mise à jour, Sudoc, ISO 2709, Moccam, stockage)
dotnet run --project src\BnfNouveautes.App    # lance l'application
```

Ou avec Visual Studio : ouvrir `BnfNouveautes.sln`, choisir `BnfNouveautes.App`
comme projet de démarrage, puis F5.

Pour produire un exécutable à copier sur un autre poste :

```powershell
dotnet publish src\BnfNouveautes.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

`publish\Iphigenie.exe` (un seul fichier d'environ 68 Mo) fonctionne alors sans installer .NET.

## Utilisation

- **À chaque lancement** : la base locale s'affiche immédiatement, puis l'application
  récupère en arrière-plan les seules notices créées ou modifiées depuis la dernière fois
  (en général moins d'une seconde ; le rechargement complet des 10 000 livres prend 7 à 8 minutes).
  On peut consulter la grille pendant ce temps. Si la BnF est injoignable, un message
  discret le signale et la base locale reste affichée. Pas de tâche planifiée ni de service.
- **Premier lancement** : pas encore de base locale, la grille se remplit à la fin du chargement.
- **« Forcer la mise à jour »** : relance le chargement à tout moment.
  En cas d'erreur ou d'annulation, la base précédente est conservée.
- **Livres masqués par défaut** : les guides touristiques et les livres en langue
  étrangère sont masqués ; deux cases à cocher les réaffichent. Les « 1000 derniers
  livres » sont comptés **après** masquage : la grille en montre toujours 1000 par défaut.
- **Barre de recherche** : cherche tous les mots saisis dans le titre, les auteurs et
  contributeurs, l'éditeur, la collection, le genre, les sujets et l'ISBN
  (avec ou sans tirets). Accents et majuscules sont ignorés (« fute » trouve « Futé »).
- **Filtres** : Titre, Auteur, Maison d'édition (liste ou saisie libre) et Genre
  (liste des rubriques présentes avec leur nombre de livres). Les filtres se cumulent.
- **Miniatures** : chaque ligne affiche la couverture. Sources, dans l'ordre : BnF (quand
  elle l'a numérisée), Open Library, puis Google Books, par ISBN. Les images sont réduites
  et gardées dans `%LOCALAPPDATA%\Iphigenie\couvertures` ; un livre sans couverture
  affiche un emplacement neutre (nouvel essai au bout de 7 jours). Seules les lignes
  visibles déclenchent un téléchargement.
- **Fiche** : cliquer une ligne affiche la couverture en grand,
  les contributeurs, la collection, les sujets, le résumé et le prix déclaré.
  Double-clic : ouvre la notice sur catalogue.bnf.fr (ou sur le Sudoc pour un livre venu du Sudoc).
- **Autres sources** (case « Compléter avec Sudoc et Google Books », cochée par défaut) :
  les livres du Sudoc absents de la BnF s'ajoutent à la liste (source « Sudoc »), et chaque
  notice est complétée, sans jamais écraser la BnF, par le résumé, les sujets, les pages, le prix,
  les catégories Google et le nombre de bibliothèques Sudoc. Colonnes « Source » et « Biblio. Sudoc »,
  filtre par source, section « Compléments » dans la fiche, avancement dans la barre d'état.
  La découverte Sudoc lit tous les livres en français de l'année, page par page : la première fois, elle
  prend environ un quart d'heure.
- **Chargements BnF et Sudoc** : ils tournent en même temps, chacun avec sa barre de progression. Les deux
  sources se comportent de la même façon : les livres reçus s'affichent au fur et à mesure, et si
  l'application est fermée avant la fin, le chargement reprend au lancement suivant là où il s'était arrêté.
  « À propos » donne, pour le plaisir, le nombre de livres du Sudoc absents de la BnF.
- **Moccam** : grisé pour l'instant, le site bloquant les appels des programmes (voir [docs/MOCCAM.md](docs/MOCCAM.md)) ;
  les paniers exportés à la main restent importables.
- **Notices** (bouton) : import de fichiers UNIMARC ISO 2709 et de paniers Moccam, compléments
  Moccam d'un livre ou d'un panier, export des EAN affichés. **Connexions** (bouton clé) : clé Google
  Books et identifiants Moccam, gardés dans le Gestionnaire d'identifiants Windows.
  Mise en place de Moccam : voir le tutoriel [docs/MOCCAM.md](docs/MOCCAM.md).

## Organisation du code

```
src/BnfNouveautes.Core   Bibliothèque sans interface (testable, réutilisable)
  Bnf/BnfSruClient.cs        Appels à l'API SRU de la BnF (pagination, nouvelles tentatives)
  Bnf/UnimarcParser.cs       Conversion des notices UNIMARC (XML) en objets Book
  Bnf/CatalogueUpdater.cs    Construction de la liste des 1000 derniers livres
  Bnf/CadreClassement.cs     Libellés des rubriques de genre de la BnF
  Storage/CatalogueStore.cs  Lecture / écriture du fichier JSON local
  Covers/CouvertureService.cs  Couvertures : BnF, Open Library, Google Books + cache disque
  Enrichissement/            Sudoc (compléments + découverte SRU), Google Books, limiteur de débit,
                             lecteur UNIMARC ISO 2709, import de notices, client Moccam
  Storage/CoffreIdentifiants.cs  Gestionnaire d'identifiants Windows (clé Google, Moccam)
  Search/RechercheLivres.cs  Recherche et filtres en mémoire
  Models/Book.cs             Le modèle « livre »
src/BnfNouveautes.App    Interface WPF (MainWindow.xaml + MainViewModel)
src/BnfNouveautes.Cli    Outil console pour tester la récupération sans interface
tests/BnfNouveautes.Tests  Tests xUnit sur de vraies notices BnF
```

## Choix faits pour ce prototype

| Sujet | Choix | Pourquoi |
|---|---|---|
| Source | Notices **validées** de la Bibliographie nationale française (`bib.FrenchNationalBibliography all "Books"`) | Notices complètes (auteur, éditeur, genre, prix). Les notices brutes du dépôt légal sont plus fraîches mais souvent sans éditeur ni genre. |
| « Derniers parus » | Les 1000 notices les plus **récemment créées** dans le catalogue | L'API SRU ne sait pas trier : l'application remonte le temps par tranches de 14 jours puis trie localement. Retard d'environ 4 à 8 semaines sur la sortie en librairie. |
| Genre | Rubrique du **cadre de classement de la Bibliographie nationale** (zone UNIMARC 686), ex. « 803 – Romans et fiction romanesque » | Présente sur 100 % des notices. Le genre/forme RAMEAU (zone 608) est affiché en complément dans la fiche. |
| Auteur | Zones 700/701/710/711 (auteurs) ; 702 (traducteur, illustrateur…) affichés à part mais trouvés par le filtre Auteur | Le filtre trouve aussi un traducteur ou un illustrateur. |
| Prix | Prix **déclaré au dépôt légal** (zone 010$d) | Présent sur ~96 % des notices, mais ce n'est pas le prix de référence officiel (Dilicom / Electre). |
| Masquage | Guides touristiques et livres en langue étrangère masqués par défaut, comptés hors des 1000 | Choix du projet ; réaffichables par case à cocher. |
| Mise à jour | Automatique à chaque lancement + bouton « Forcer la mise à jour » | Choix du projet ; pas de tâche planifiée pour l'instant. |
| Stockage | **Fichier JSON** `%LOCALAPPDATA%\Iphigenie\catalogue.json`, aucune base SQL | Suffisant pour 1000 livres (~1,5 Mo), lisible à l'œil, sans dépendance. |
| Dépendances | Aucune bibliothèque externe dans l'application | Installation et maintenance simples. |

## Limites connues

- Le code « AE » du classement BnF n'est pas documenté dans le cadre publié ;
  il apparaît sur des livres d'autoédition et de petits éditeurs, affiché
  « Non classé (autoédition / petits éditeurs) ».
- Les guides touristiques pèsent lourd dans les nouveautés BnF (~20 %), car la BnF
  catalogue chaque mise à jour annuelle comme un nouveau livre : ils sont masqués par défaut
  (repérés par le genre/forme RAMEAU « Guides touristiques et de visite »).
- Langue : un livre est considéré en français si sa zone 101 contient « fre »
  (les bilingues sont donc gardés) ou si la langue n'est pas renseignée.
- Open Library et Google Books sont des services tiers gratuits, sans garantie de
  disponibilité ; sans clé d'API, Google Books refuse en pratique presque tous les appels
  (quota anonyme commun épuisé) : renseigner une clé dans « Connexions ».
- Sudoc : licence Etalab (ABES). La découverte se limite aux livres en français de l'année,
  ISBN 978-2 et 979-10, au plus 5 000 livres.
- Données BnF sous Licence Ouverte / Etalab : la mention de la source est affichée en bas de la fenêtre.

## Tester la récupération sans interface

```powershell
dotnet run --project src\BnfNouveautes.Cli -- 1000
```

Affiche la progression, puis un résumé (période couverte, taux de remplissage
des champs, genres les plus représentés, 5 derniers livres).

## Licence

Iphigénie – Copyright (C) 2026 DZKO

Ce programme est un logiciel libre : vous pouvez le redistribuer et/ou le modifier selon les termes de la
GNU Affero General Public License publiée par la Free Software Foundation, soit la version 3 de la licence,
soit (à votre choix) toute version ultérieure (`AGPL-3.0-or-later`).
Le code source est publié sur <https://github.com/DZKO-FOSS/Iphig-nie>.

Ce programme est distribué dans l'espoir qu'il sera utile, mais SANS AUCUNE GARANTIE, sans même la garantie
implicite de QUALITÉ MARCHANDE ou d'ADÉQUATION À UN USAGE PARTICULIER. Voir la GNU Affero General Public License
pour plus de détails. Le texte complet est dans le fichier [LICENSE](LICENSE)
(voir aussi <https://www.gnu.org/licenses/>).

Données et contenus tiers :

- les notices de la BnF (Bibliographie nationale française) et du Sudoc (ABES) sont sous **Licence Ouverte / Etalab** ;
- les couvertures et les données Google Books restent soumises aux droits de leurs auteurs : elles ne sont pas redistribuées avec le logiciel ;
- le cache local (`%LOCALAPPDATA%\Iphigenie` : catalogue, compléments, couvertures, paniers) est propre à chaque poste et ne doit pas être publié.
