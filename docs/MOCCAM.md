# Tutoriel – Mettre en place la connexion Moccam gratuite

Ce tutoriel permet de brancher Iphigénie sur les web services de Moccam (moccam-en-ligne.fr) **sans payer d'abonnement**, en s'appuyant sur la règle « logiciel libre » des conditions de Moccam.

> **À savoir.** Tout ce qui suit vient de la documentation officielle des web services, [mel_api.pdf](https://www.moccam-en-ligne.fr/mel_api.pdf) (à ouvrir dans un navigateur : le site refuse les téléchargements automatiques). Ce document est une version 1.0 datée du 23/12/2015 : faites confirmer votre cas par écrit (étape 3) avant tout usage en production.

> **⚠ État au 11/12/2026 : les web services sont bloqués pour les programmes.** Le site moccam-en-ligne.fr est désormais protégé par un filtre anti-robots (Cloudflare). Toute requête qui ne vient pas d'un navigateur reçoit une page de vérification (HTTP 403, en-tête `cf-mitigated: challenge`) au lieu de la réponse du web service. C'est le cas même avec le compte de démonstration de la documentation : **ce n'est donc ni un problème d'identifiants, ni un problème d'adresse, ni un réglage du compte.** Seul Moccam peut lever ce blocage, en exemptant ses web services du filtre : c'est l'objet de la demande de l'étape 3. Iphigénie le détecte et affiche « Moccam bloque les appels des programmes ». En attendant, utilisez l'import manuel (étape 5, « Importer des notices »).

## 1. Vérifier que vous remplissez les conditions de gratuité

D'après la section VII de la documentation :

| Situation | Payant ? |
|---|---|
| Développement et tests des web services | Gratuit |
| Logiciel libre : l'entreprise ou l'association qui le développe | Gratuit |
| Bibliothèque qui télécharge et installe elle-même le logiciel libre, sans prestataire commercial | Gratuit |
| Entreprise qui **vend** l'installation ou la maintenance du logiciel libre à ses clients | Payant (abonnement) |
| Logiciel proposé en ligne (SaaS) avec facturation du support ou de l'hébergement | Payant (abonnement) |
| Éditeur d'un logiciel non libre | 1 500 € TTC par an et par logiciel |

Pour rester dans la gratuité, il faut donc :

- que le logiciel soit **réellement libre**, c'est-à-dire publié avec son code source sous une licence libre (étape 2) ;
- que chaque bibliothèque **l'installe elle-même**, à partir de l'exécutable ou du code source, sans prestation payante d'installation, de maintenance ou d'hébergement.

## 2. Publier Iphigénie sous licence libre (AGPL v3)

Le projet est placé sous **GNU Affero General Public License v3.0 ou ultérieure** (AGPL-3.0-or-later) :

- le texte complet de la licence est dans le fichier `LICENSE` à la racine du projet ;
- le README et la fenêtre « À propos » de l'application (bouton « ? ») rappellent la licence.

Pour que la licence ait un sens vis-à-vis de Moccam, le code source doit être **accessible publiquement**. C'est le cas : il est publié sur **<https://github.com/DZKO-FOSS/Iphig-nie>**. Cette adresse figure aussi dans le README et dans la fenêtre « À propos » (constante `UrlCodeSource` de `src/BnfNouveautes.App/AProposWindow.xaml.cs`), et c'est elle qu'il faut indiquer à Moccam à l'étape 3.

Pour une nouvelle version :

1. Déposez le dossier `Iphigenie` sur le dépôt (le `.gitignore` exclut déjà les fichiers compilés ; les données locales sont rangées hors du dossier du projet, dans `%LOCALAPPDATA%\Iphigenie`).
2. Publiez l'exécutable `Iphigenie.exe` (voir INSTALL.md, section 5) dans une « release » du dépôt, avec le fichier `LICENSE` et le lien vers le code source.
3. Si vous publiez un dérivé ailleurs (Framagit, Codeberg…), remplacez l'adresse dans `UrlCodeSource` et dans le README.

**Ne publiez jamais d'identifiants.** Ceux de Moccam et la clé Google Books sont stockés dans le Gestionnaire d'identifiants Windows, pas dans le dossier du projet. Vérifiez quand même qu'aucun fichier de `%LOCALAPPDATA%\Iphigenie` ne se trouve dans le dépôt.

## 3. Créer un compte Moccam et écrire à Moccam

1. Sur [moccam-en-ligne.fr](https://www.moccam-en-ligne.fr), créez un compte gratuit. Chaque bibliothèque doit avoir **ses propres identifiants**. La documentation fournit aussi un compte de démonstration public (identifiant et mot de passe `testws`), réservé aux essais des développeurs.
2. **Aucun réglage du compte n'est nécessaire** pour les trois web services utilisés par Iphigénie : un compte ordinaire suffit. Les réglages décrits dans la section V de la documentation (« Forme de récupération des notices » = WebService, « URL du WebService ») servent seulement au monitoring automatique, où Moccam appelle lui-même un serveur du logiciel accessible sur Internet. Iphigénie étant une application de bureau, laissez ces champs tels quels (réception par e-mail).
3. Écrivez au contact indiqué dans la documentation, **moccam@free.fr** (Quentin Chevillon, association des utilisateurs du logiciel Moccam), pour faire confirmer la gratuité et demander le déblocage des web services. Exemple de message :

   > Objet : Web services Moccam – logiciel libre « Iphigénie »
   >
   > Bonjour,
   >
   > Je développe « Iphigénie », un logiciel libre et gratuit d'aide aux acquisitions pour bibliothèques, publié sous licence AGPL v3 : https://github.com/DZKO-FOSS/Iphig-nie
   >
   > Il utilise les web services Moccam (exporter_ean.php, ws_liste_paniers.php, ws_exporter_pan.php) avec les identifiants propres à chaque bibliothèque. Les bibliothèques l'installent elles-mêmes, sans prestation payante.
   >
   > D'après la section VII de votre documentation mel_api.pdf (version 1.0 du 23/12/2015), cet usage est gratuit. Pouvez-vous me le confirmer et me dire si ces conditions sont toujours à jour ?
   >
   > Par ailleurs, les web services ne sont plus joignables par un programme : le site moccam-en-ligne.fr répond à chaque appel (même avec le compte de démonstration testws) par la page de vérification anti-robots de Cloudflare (HTTP 403, « cf-mitigated: challenge »). Serait-il possible d'exempter de cette vérification les adresses des web services (/rechercher/exporter_ean.php, /rechercher/ws_liste_paniers.php, /rechercher/ws_exporter_pan.php) et les fichiers d'export (/download/), par exemple par une règle de pare-feu Cloudflare sur ces chemins ? À défaut, y a-t-il une autre adresse prévue pour les web services ?
   >
   > Mon identifiant Moccam : [identifiant]
   >
   > Merci d'avance, [nom, établissement]

4. Conservez la réponse avec les documents du projet. Si Moccam indique une autre adresse pour les web services, saisissez-la dans « Connexions » (étape 4).

## 4. Saisir les identifiants dans l'application

1. Lancez Iphigénie.
2. Cliquez sur le bouton **clé « Connexions »** (en haut à droite).
3. Dans la section **Moccam en ligne**, remplissez :
   - **Identifiant** et **mot de passe** de votre compte Moccam ;
   - **Adresse du service** : laissez la valeur proposée (`https://moccam-en-ligne.fr/rechercher/`). La documentation de 2015 donne la même adresse en `http://` ; le site répond aujourd'hui aussi en `https://`, qui évite de faire circuler le mot de passe en clair. Si vous mettez une adresse en `http://`, un avertissement rouge le rappelle.
4. Cliquez sur **Enregistrer**, puis sur **Tester**. Le résultat attendu est « **OK, n panier(s)** », où n est le nombre de paniers de votre compte Moccam, suivi du temps de réponse. Tant que Moccam n'a pas levé le filtre anti-robots, le test affiche « Moccam bloque les appels des programmes » (voir l'encadré en haut de page).

Pour information, les trois web services utilisés (section III et IV de la documentation) :

| Web service | Paramètres | Réponse |
|---|---|---|
| `exporter_ean.php` | `field_login_mel_utilisateur`, `field_pwd_mel_utilisateur`, `EAN` (ISBN 10 ou 13, avec ou sans tirets) | La notice UNIMARC ISO 2709, enrichie du résumé. Un EAN introuvable à la BnF part dans la veille (« monitoring ») du compte. |
| `ws_liste_paniers.php` | `field_login_mel_utilisateur`, `field_pwd_mel_utilisateur` | Liste JSON des paniers : `ID_panier`, `date_creation`, `description`, `nb_notices`. |
| `ws_exporter_pan.php` | les deux identifiants et `cookie_panier` (= `ID_panier`) | JSON avec `nb_notices` et des liens de téléchargement : `biblio` (notices bibliographiques, importées par Iphigénie) et `autorites` (notices d'autorité, ignorées). |

Les identifiants sont enregistrés dans le **Gestionnaire d'identifiants Windows**, sous le nom `Iphigenie:Moccam`. Ils n'apparaissent ni dans les fichiers de l'application ni dans `journal.txt`.

## 5. Utiliser Moccam au quotidien

Toutes ces actions se trouvent dans le bouton **« Notices »** :

| Action | Effet |
|---|---|
| **Importer un panier Moccam…** | Liste les paniers de votre compte, puis importe celui que vous choisissez. Les livres absents de la liste sont ajoutés avec la source « Moccam » ; les autres sont complétés. |
| **Compléter le livre sélectionné via Moccam** / **Compléter un panier via Moccam** | Complète le livre sélectionné, ou tous les livres d'un panier choisi dans le sous-menu. Aussi par clic droit sur l'onglet d'un panier : **Compléter via Moccam…** |
| **Importer des notices (Moccam, UNIMARC ISO)…** | Importe un export fait à la main sur le site Moccam (fichier `.pan`, `.iso`, `.mrc`, `.dat` ou `.txt`). Fonctionne même sans identifiants dans « Connexions ». |
| **Exporter les EAN affichés (.txt)…** | Crée un fichier avec un ISBN (EAN à 13 chiffres) par ligne, à coller sur le site Moccam dans « Rechercher » > « lot d'ISBN ». |

Règles appliquées à chaque fois :

- la notice BnF prime toujours ; Moccam remplit seulement les champs vides ;
- l'application envoie au plus une requête par seconde à Moccam ;
- il n'y a **pas de passage automatique sur toute la liste** : Moccam ajoute à la veille de votre compte chaque ISBN qu'il ne trouve pas. Lancez donc les compléments sur une sélection ou un panier.

## 6. Dépannage

| Symptôme | Cause probable et solution |
|---|---|
| « Moccam bloque les appels des programmes » | Le filtre anti-robots du site (Cloudflare) intercepte l'appel avant le web service. Rien à corriger dans Iphigénie ni dans le compte : seul Moccam peut lever ce blocage (étape 3). En attendant, exportez le panier sur le site Moccam et importez le fichier par « Notices » > « Importer des notices ». |
| « Moccam refuse les identifiants (identifiant ou mot de passe incorrect) » | Vérifiez l'identifiant et le mot de passe en vous connectant sur le site moccam-en-ligne.fr. |
| « Moccam refuse l'accès (HTTP 403) » sans mention du filtre | Le web service lui-même refuse la requête : identifiants incorrects ou compte sans accès. Vérifiez vos identifiants ; si l'erreur persiste, signalez-la à moccam@free.fr en précisant que l'appel vient d'« Iphigénie ». |
| Erreur de certificat ou « Moccam injoignable » en `https://` | Essayez l'adresse de la documentation, `http://moccam-en-ligne.fr/rechercher/`, dans « Connexions », en tenant compte de l'avertissement sur le mot de passe en clair. |
| Liste de veille Moccam qui se remplit | Ce sont les ISBN que Moccam n'a pas trouvés. Évitez de compléter de très gros lots de nouveautés très récentes, que Moccam ne connaît pas encore. |
| Effacer les identifiants | « Connexions » > **Effacer** (section Moccam en ligne), ou Panneau de configuration > Gestionnaire d'identifiants > Informations d'identification Windows > `Iphigenie:Moccam` > Supprimer. |
