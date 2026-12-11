# Tutoriel – Mettre en place la connexion Moccam gratuite

Ce tutoriel permet de brancher Nouveautés BnF sur les web services de Moccam (moccam-en-ligne.fr) **sans payer d'abonnement**, en s'appuyant sur la règle « logiciel libre » des conditions de Moccam.

> **À savoir.** Les conditions citées viennent de la documentation officielle des web services, [mel_api.pdf](https://www.moccam-en-ligne.fr/mel_api.pdf), section VII « Tarification et conditions d'utilisation » (page 12). Ce document est une version 1.0 datée du 23/12/2015 : faites confirmer votre cas par écrit (étape 3) avant tout usage en production.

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

## 2. Publier Nouveautés BnF sous licence libre (AGPL v3)

Le projet est placé sous **GNU Affero General Public License v3.0 ou ultérieure** (AGPL-3.0-or-later) :

- le texte complet de la licence est dans le fichier `LICENSE` à la racine du projet ;
- le README et la fenêtre « À propos » de l'application (bouton « ? ») rappellent la licence.

Pour que la licence ait un sens vis-à-vis de Moccam, le code source doit être **accessible publiquement**. C'est le cas : il est publié sur **<https://github.com/DZKO-FOSS/Iphig-nie>**. Cette adresse figure aussi dans le README et dans la fenêtre « À propos » (constante `UrlCodeSource` de `src/BnfNouveautes.App/AProposWindow.xaml.cs`), et c'est elle qu'il faut indiquer à Moccam à l'étape 3.

Pour une nouvelle version :

1. Déposez le dossier `BnfNouveautes` sur le dépôt (le `.gitignore` exclut déjà les fichiers compilés ; les données locales sont rangées hors du dossier du projet, dans `%LOCALAPPDATA%\BnfNouveautes`).
2. Publiez l'exécutable `BnfNouveautes.exe` (voir INSTALL.md, section 5) dans une « release » du dépôt, avec le fichier `LICENSE` et le lien vers le code source.
3. Si vous publiez un dérivé ailleurs (Framagit, Codeberg…), remplacez l'adresse dans `UrlCodeSource` et dans le README.

**Ne publiez jamais d'identifiants.** Ceux de Moccam et la clé Google Books sont stockés dans le Gestionnaire d'identifiants Windows, pas dans le dossier du projet. Vérifiez quand même qu'aucun fichier de `%LOCALAPPDATA%\BnfNouveautes` ne se trouve dans le dépôt.

## 3. Créer un compte Moccam et demander une confirmation écrite

1. Sur [moccam-en-ligne.fr](https://www.moccam-en-ligne.fr), créez un compte (rubrique « Mon compte » > « Paramètres »). Chaque bibliothèque doit avoir **ses propres identifiants** : le compte de test public de la documentation ne sert qu'aux développeurs.
2. Écrivez au contact indiqué dans la documentation, **moccam@free.fr**, pour faire confirmer la gratuité dans votre cas. Exemple de message :

   > Objet : Web services Moccam – logiciel libre « Nouveautés BnF »
   >
   > Bonjour,
   >
   > Je développe « Nouveautés BnF », un logiciel libre et gratuit d'aide aux acquisitions pour bibliothèques, publié sous licence AGPL v3 : https://github.com/DZKO-FOSS/Iphig-nie
   >
   > Il utilise les web services Moccam (exporter_ean.php, ws_liste_paniers.php, ws_exporter_pan.php) avec les identifiants propres à chaque bibliothèque. Les bibliothèques l'installent elles-mêmes, sans prestation payante.
   >
   > D'après la section VII de votre documentation mel_api.pdf (version 1.0 du 23/12/2015), cet usage est gratuit. Pouvez-vous me le confirmer et me dire si ces conditions sont toujours à jour ?
   >
   > Mon identifiant Moccam : [identifiant]
   >
   > Merci d'avance, [nom, établissement]

3. Conservez la réponse avec les documents du projet.

## 4. Saisir les identifiants dans l'application

1. Lancez Nouveautés BnF.
2. Cliquez sur le bouton **clé « Connexions »** (en haut à droite).
3. Dans la section **Moccam en ligne**, remplissez :
   - **Identifiant** et **mot de passe** de votre compte Moccam ;
   - **Adresse du service** : laissez la valeur proposée (`https://moccam-en-ligne.fr/rechercher/`). Si vous devez mettre une adresse en `http://`, un avertissement rouge s'affiche, car le mot de passe circule alors en clair dans l'adresse.
4. Cliquez sur **Enregistrer**, puis sur **Tester**. Le résultat attendu est « **OK, n panier(s)** », où n est le nombre de paniers de votre compte Moccam, suivi du temps de réponse.

Les identifiants sont enregistrés dans le **Gestionnaire d'identifiants Windows**, sous le nom `BnfNouveautes:Moccam`. Ils n'apparaissent ni dans les fichiers de l'application ni dans `journal.txt`.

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
| « Moccam refuse les identifiants (identifiant ou mot de passe incorrect) » | Vérifiez l'identifiant et le mot de passe en vous connectant sur le site moccam-en-ligne.fr. |
| « Moccam refuse l'accès (HTTP 403) » | Le site Moccam refuse la requête : identifiants incorrects, compte sans accès aux web services, ou blocage des requêtes automatiques (c'est ce qui s'est produit lors des essais sans identifiants sur le poste de développement). Vérifiez vos identifiants ; si l'erreur persiste, signalez-la à moccam@free.fr en précisant que l'appel vient de « Nouveautés BnF ». |
| Erreur de certificat ou « Moccam injoignable » en `https://` | Le service ne répond peut-être qu'en `http://`. Changez l'adresse dans « Connexions », en tenant compte de l'avertissement sur le mot de passe en clair. |
| Liste de veille Moccam qui se remplit | Ce sont les ISBN que Moccam n'a pas trouvés. Évitez de compléter de très gros lots de nouveautés très récentes, que Moccam ne connaît pas encore. |
| Effacer les identifiants | « Connexions » > **Effacer** (section Moccam en ligne), ou Panneau de configuration > Gestionnaire d'identifiants > Informations d'identification Windows > `BnfNouveautes:Moccam` > Supprimer. |
