# Coffre-Fort personnel

Gestionnaire de mots de passe personnel, local-first, construit avec Lagoon Toolkit 4.3 (.NET 10). C'est une PWA Blazor WebAssembly autonome : elle s'installe sur PC et sur mobile, fonctionne hors ligne et ne dépend d'aucun serveur applicatif. L'interface est en français uniquement.

La solution `Vault.sln` contient :

- `Core/Vault.Core` : modèle, règles métier (phrase secrète, recherche, enregistrement, import), contrats de stockage et de chiffrement, sans dépendance à l'interface ;
- `Client/Vault.Client` : application Blazor WebAssembly, composants Lagoon, interop navigateur (Web Crypto, IndexedDB) et PWA ;
- `Tests/Vault.Tests` : tests .NET, plus les tests et outils JavaScript de `Tests/JavaScript`.

## Fonctionnalités

- **Création du coffre** : phrase secrète saisie deux fois, d'au moins 6 caractères (`VaultPassphrasePolicy.MinimumLength`), avec un indicateur de robustesse.
- **Déverrouillage** : le coffre déchiffré reste en mémoire ; un rechargement de la page ou le bouton cadenas du menu le verrouille.
- **Ouverture par biométrie** (facultative) : empreinte, visage ou Windows Hello à la place de la phrase secrète, activée pour un coffre sur un appareil. Voir [Ouverture par biométrie](#ouverture-par-biométrie).
- **Fiches** : nom, adresse web, identifiant, mot de passe, description ; recherche instantanée ; liste triée par nom, puis de la plus récente à la plus ancienne ; « Ouvrir le site » ouvre l'adresse dans un nouvel onglet, sans accès à la page du coffre (`noopener`).
- **Générateur de mot de passe** : sur une nouvelle fiche, le dé à côté du mot de passe en tire un au hasard. L'œil du champ, maintenu appuyé, le montre. Les règles sont dans `VaultPasswordGenerator` (voir [Règles des mots de passe générés](#règles-des-mots-de-passe-générés)).
- **Nouvelle fiche à partir d'une autre** : le bouton « Nouvelle » d'une fiche en ouvre une autre avec les mêmes champs, sauf le mot de passe.
- **Sauvegarde** : export d'un fichier chiffré `.enc`. L'export et l'import sont dans la fenêtre « Sauvegarde et synchronisation » (le nuage de l'en-tête ; sur téléphone, dans le menu ☰), onglet « Manuel (.enc) » ; l'import est aussi proposé sur l'écran d'ouverture.
- **Import** : choix du fichier `.enc` puis de sa phrase secrète. Le fichier est déchiffré avant toute confirmation ; s'il existe déjà un coffre sur l'appareil, son remplacement est confirmé avec le nombre de fiches importées. Après l'import, la phrase secrète du fichier devient celle du coffre.
- **Synchronisation** (facultative) : les mêmes fiches sur plusieurs appareils, par un dossier WebDAV du réseau de la maison qui ne reçoit que des fichiers chiffrés. Voir [Synchronisation entre appareils](#synchronisation-entre-appareils).
- **Partage d'une fiche** : le bouton « Partager » envoie une copie chiffrée à une autre personne qui a son coffre sur le même routeur. Voir [Partager une fiche](#partager-une-fiche).
- **Changement de phrase secrète** : la clé de l'en-tête demande la phrase actuelle puis deux fois la nouvelle. Le coffre est chiffré à nouveau avec une nouvelle clé. Les fichiers `.enc` déjà exportés gardent l'ancienne phrase : en exporter un nouveau, et supprimer les anciens si l'ancienne phrase est connue de quelqu'un.
- **Verrouillage automatique** : après 5 minutes d'inactivité ou 60 secondes page masquée (`VaultAutoLock` dans `Client/wwwroot/appsettings.json`, `0` pour désactiver une règle). Le bouton pause, à droite de l'en-tête, suspend les deux délais jusqu'au prochain verrouillage. Une fiche en cours de saisie non enregistrée est perdue au verrouillage.
- **Presse-papiers** : un mot de passe copié est effacé après 30 secondes (`VaultClipboard` dans `Client/wwwroot/appsettings.json`, `0` pour désactiver), ou au retour ou au clic suivant sur la page si le navigateur refuse l'accès avant. Si la lecture du presse-papiers est autorisée, un autre contenu copié entre-temps est conservé ; sinon il est effacé aussi. Rien n'est effacé si la page est fermée ou rechargée, et l'historique du presse-papiers de Windows (Windows + V) n'est pas concerné.
- **Gestionnaire de mots de passe du navigateur** : le navigateur peut proposer d'enregistrer la phrase secrète ou le mot de passe d'une fiche, `autocomplete="off"` ne l'empêche pas. Choisir « Jamais » pour ce site, sinon une copie sort du coffre ; l'écran d'ouverture le rappelle.
- **Plusieurs onglets** : un enregistrement est refusé si un autre onglet a modifié le coffre entre-temps ; l'onglet recharge alors le coffre et garde la saisie en cours.

### Règles des mots de passe générés

Section `VaultPasswordGenerator` de `Client/wwwroot/appsettings.json` :

| Réglage | Valeur par défaut | Rôle |
|---|---|---|
| `Length` | `20` | Nombre de caractères, de 4 à 128 ; au-delà, la limite la plus proche est utilisée. En dessous de 12, un mot de passe est facile à deviner par essais |
| `Lowercase`, `Uppercase`, `Digits` | `true` | Minuscules, majuscules, chiffres |
| `Symbols` | `!#$%&*+-=?@_` | Caractères spéciaux utilisés ; vide pour aucun |
| `AvoidSimilarCharacters` | `true` | Écarte `I`, `l`, `1`, `O`, `o` et `0`, faciles à confondre |

Chaque mot de passe contient au moins un caractère de chaque sorte choisie. Un réglage absent ou illisible prend sa valeur par défaut. Recharger la page après une modification. Ces règles ne concernent pas la phrase secrète du coffre.

## Prérequis

- SDK .NET 10 (voir `global.json`)
- Feed NuGet Lagoon configuré par `NuGet.Config` (aucun identifiant dans le dépôt)
- Node.js pour les tests JavaScript, la vérification PWA et la synchronisation en développement
- Google Chrome pour `pwa-check.mjs`

## Développement

```powershell
dotnet restore Vault.sln
dotnet run --project Client --launch-profile Kestrel.Client
```

Ouvrir `http://localhost:5100` : cette seule adresse sert l'application et un dossier de synchronisation local. Ctrl+C arrête tout. Sans Node.js, l'application démarre sans la synchronisation. `localhost` est un contexte sécurisé accepté par Web Crypto. En Debug, le service worker est un simple bouchon, pour que les modifications ne soient pas masquées par le cache.

Arrêter `dotnet run` avant de recompiler : les fichiers sont verrouillés. Après une modification SCSS, recharger avec Ctrl+F5.

### Synchronisation en développement

Compte WebDAV : `dev`, mot de passe `dev`. Le dossier `/sync/` suit les règles du routeur.

- Le serveur de développement de Blazor ne sait que servir des fichiers. `dotnet run` le lance donc derrière `Tests/JavaScript/dev-sync-server.mjs`, sur un port interne choisi automatiquement.
- Les fichiers chiffrés sont dans `Client/obj/dev-sync`, ignoré par Git. Supprimer ce dossier remet la synchronisation à zéro.
- Pour simuler un deuxième appareil, ouvrir la même adresse dans une fenêtre privée ou un autre navigateur, avec le même prénom et une sauvegarde importée.

## Publication

```powershell
dotnet publish Client -c Release -o publish
```

La sortie se termine par deux lignes de `Tools/PrepareStaticSite.cs` (`index.html: base href ...` et `service-worker-assets.js: N files cached offline ...`). Le livrable est le contenu de `publish/wwwroot`, environ 30 Mo : il ne demande ni .NET ni base de données sur l'hébergement.

- Pour un sous-chemin, ajouter par exemple `-p:StandaloneBaseHref=/coffre/` (avec les deux `/`).
- Pour livrer une nouvelle version, incrémenter `<Version>` dans `Client/Vault.Client.csproj` et remplacer **tout** le contenu hébergé. À la visite suivante, la nouvelle version se télécharge en arrière-plan et le bandeau « Une nouvelle version de l'application est disponible. Recharger » permet de l'activer. Le coffre enregistré est conservé.

## Hébergement

- Le site doit être servi en **HTTPS** (ou sur `localhost`) : Web Crypto et le service worker l'exigent. Ouvrir `index.html` directement en `file://` ne fonctionne pas.
- N'importe quel serveur de fichiers statiques convient (NAS, Caddy, Nginx, IIS…).
- Le premier chargement doit être en ligne pour remplir le cache ; ensuite l'application démarre hors ligne, et peut être installée depuis Chrome ou Edge (« Installer l'application »).
- Il y a **un coffre par prénom, par origine et par navigateur** (base IndexedDB `coffre-vault`). Le prénom choisit le coffre sur la page d'accueil et reste enregistré en clair dans le navigateur ; seule la phrase secrète protège le coffre. Majuscules et accents ne comptent pas (`Élodie` = `elodie`). Le même site ouvert dans un autre navigateur, un autre profil ou sur un autre appareil a son propre coffre : passer de l'un à l'autre par export / import d'un fichier `.enc`, ou par la [synchronisation](#synchronisation-entre-appareils).
- Effacer les données du navigateur sans sauvegarde détruit le coffre local : exporter régulièrement un fichier `.enc` vers une sauvegarde indépendante.

### En-têtes recommandés

La « Content-Security-Policy » est déjà dans `index.html`. Trois protections ne sont possibles que par un en-tête HTTP : interdire l'affichage du coffre dans la page d'un autre site (`frame-ancestors`), imposer les types de fichiers (`nosniff`) et ne transmettre aucune adresse de provenance (`Referrer-Policy`).

Nginx, dans le bloc `server` (ou dans chaque `location` qui a déjà ses propres `add_header`) :

```nginx
add_header Content-Security-Policy "frame-ancestors 'none'" always;
add_header X-Content-Type-Options "nosniff" always;
add_header Referrer-Policy "no-referrer" always;
```

Cloudflare Pages, dans un fichier `_headers` à la racine du site publié :

```text
/*
  Content-Security-Policy: frame-ancestors 'none'
  X-Content-Type-Options: nosniff
  Referrer-Policy: no-referrer
```

Avec `nosniff`, le serveur doit envoyer les bons types, en particulier `text/javascript` pour `.js` et `text/css` pour `.css`.

### Sur un routeur GL.iNet

Installation vérifiée sur un GL-AXT1800 (firmware 4.8.5) avec une carte SD. L'application n'est accessible que depuis le réseau local ; rien n'est ouvert sur Internet. Les scripts de `Tools/Router` s'exécutent **sur le routeur** et remettent la configuration précédente si le site ou l'administration ne répond plus.

Préparation, à faire une fois :

1. Sauvegarder la configuration du routeur (LuCI → « System » → « Backup / Flash Firmware » → « Generate archive »). Ce fichier contient des secrets : le garder hors du dépôt.
2. Sur [duckdns.org](https://www.duckdns.org), créer un nom dont l'adresse est l'adresse **locale** du routeur (`192.168.8.1`).
3. Dans « Network Storage », activer WebDAV en HTTPS, sans accès depuis le WAN ni accès anonyme. Partager le dossier des fichiers chiffrés avec un compte dédié. Seul le compte personnel doit pouvoir écrire dans le dossier de l'application : la modifier permettrait de voler la phrase secrète.
4. Copier `Tools/Router/settings.example.sh` en `Tools/Router/settings.sh` (ignoré par Git) et l'adapter. L'adresse `SITE` ne doit plus changer ensuite : les navigateurs y attachent le coffre.

Puis, depuis le PC, à la racine du projet (PowerShell 7) :

```powershell
pwsh Tools/Router/deploy.ps1
```

Ce script publie l'application dans `publish`, la copie sur la carte SD, obtient le certificat s'il manque, configure le site et vérifie qu'il répond. Il demande deux fois le mot de passe d'administration du routeur et, la première fois, le token DuckDNS. En cas d'arrêt, corriger la cause affichée puis le relancer.

- Il publie la **dernière version livrable** : le dernier commit qui a changé `<Version>` dans `Client/Vault.Client.csproj`, jamais les fichiers en cours de modification. Pour livrer une nouvelle version, incrémenter `<Version>`, faire le commit, puis lancer le script. `-Revision <commit>` en choisit une autre.
- `-PublishOnly` remplit seulement `publish`, sans contacter le routeur.
- Le dossier de l'application est entièrement remplacé ; celui des fichiers chiffrés n'est pas touché.
- Le certificat est vérifié chaque nuit et renouvelé si besoin ; le résultat est dans `/etc/coffre/renouvellement.log`.
- Après une mise à jour du routeur, vérifier que le site répond ; sinon, relancer `deploy.ps1`.
- `Tools/Router/check-sync.mjs` vérifie le dossier des fichiers chiffrés (`/sync/`, ou `/sync/<prénom>/` pour celui d'une personne) avec le compte WebDAV, et que ce compte ne peut pas modifier l'application.
- Pour tout retirer : supprimer `/etc/nginx/conf.d/zz-coffre.conf`, lancer `nginx -s reload`, enlever la ligne `acme.sh` avec `crontab -e`, puis supprimer `/etc/coffre`.

#### Après une réinitialisation du routeur

Une réinitialisation efface la configuration (réglages, comptes, partages, certificat, site), mais normalement pas la carte SD. Les coffres des appareils ne sont pas touchés.

1. Refaire la configuration initiale du routeur, avec la même adresse locale et un mot de passe d'administration.
2. Refaire l'étape 3 de la préparation (« Network Storage ») : WebDAV, partage et compte dédié. Reprendre le même compte et le même mot de passe évite de les ressaisir sur chaque appareil.
3. Le routeur a une nouvelle identité SSH, que le PC refuse. Seulement si la réinitialisation est bien la vôtre, oublier l'ancienne : `ssh-keygen -R 192.168.8.1`.
4. Lancer `pwsh Tools/Router/deploy.ps1`.

Garder hors du routeur une copie de `Tools/Router/settings.sh`, qui n'est pas dans Git, et le token DuckDNS (aussi affiché sur duckdns.org). `SITE` doit rester la même.

Plus rapide encore : une sauvegarde de la configuration (étape 1 de la préparation) faite **après** l'installation contient aussi le certificat et le site. La restaurer sur le même firmware peut suffire ; vérifier que le site répond, sinon suivre les étapes ci-dessus.

## Synchronisation entre appareils

Chaque appareil garde son coffre complet et fonctionne sans réseau. À la maison, il dépose son fichier chiffré sur le routeur, lit ceux des autres appareils et réunit les fiches lui-même. L'installation du dossier est décrite dans [Sur un routeur GL.iNet](#sur-un-routeur-glinet). Un autre serveur convient s'il relaie un dossier WebDAV sous `/sync/`, à la même adresse que l'application, avec création de sous-dossiers (`MKCOL`).

Chaque prénom a son sous-dossier, créé par l'application à la première synchronisation (`/sync/elodie/`). Seuls les appareils où l'on a saisi **le même prénom** échangent leurs fiches ; rien ne passe d'une personne à l'autre, sauf les copies envoyées avec « Partager ». Le compte WebDAV est commun à tous : une personne qui le connaît peut copier, supprimer ou remplacer les fichiers des autres, mais pas les lire.

### Activer

1. Mettre **tous** les appareils à jour : une ancienne version refuse les fichiers écrits par une plus récente.
2. Exporter une sauvegarde `.enc`, puis l'importer sur les autres appareils : ils ont ainsi la même phrase secrète. Saisir le même prénom sur chacun. Des coffres créés séparément peuvent aussi être réunis (voir plus bas).
3. Sur chaque appareil, coffre ouvert, cliquer sur le nuage de l'en-tête, choisir l'onglet « WebDAV », vérifier le nom de l'appareil, puis saisir le compte WebDAV et son mot de passe.

L'échange se fait ensuite à l'ouverture du coffre, après chaque enregistrement et avec les flèches à droite de l'en-tête (« Synchroniser maintenant »). Les changements d'un autre appareil n'arrivent donc pas tout seuls dans un coffre déjà ouvert. Loin de la maison, rien ne change : l'échange suivant rattrape tout.

### Cas particuliers

- **Même fiche modifiée sur deux appareils** avant leur synchronisation : les versions sont gardées, la fiche passe en haut de la liste et l'on choisit celle à garder.
- **Fiche supprimée** : elle disparaît aussi des autres appareils, sauf si elle y a été modifiée entre-temps.
- **Phrase secrète différente** : la fenêtre de synchronisation signale le fichier et demande sa phrase. Les fiches sont réunies, et cette phrase devient celle du coffre de l'appareil où elle est saisie.
- **Changer de prénom** : fenêtre de la clé, sur **un seul** appareil et à la maison, car il faut vérifier que le prénom est libre sur le routeur. Les autres appareils prennent le nouveau prénom et changent de dossier à leur prochaine synchronisation. Le dernier appareil à quitter l'ancien dossier le supprime, sauf s'il contient autre chose. Attendre que tous aient suivi avant de donner l'ancien prénom à quelqu'un d'autre. Saisir un autre prénom sur l'écran d'accueil ne renomme rien : cela ouvre un autre coffre.
- **Changer la phrase secrète** : la changer sur **un seul** appareil, coffre synchronisé. Sur chacun des autres, ouvrir le coffre avec l'ancienne phrase, puis saisir la nouvelle dans la fenêtre de synchronisation (« Saisir sa phrase secrète »). D'ici là, les deux appareils ne s'échangent plus leurs fiches, mais rien n'est perdu.
- **Ancienne sauvegarde** : l'importer n'annule pas les changements récents, que la synchronisation ramène. Pour revenir réellement en arrière : désactiver la synchronisation sur tous les appareils, supprimer leurs fichiers du routeur, importer la sauvegarde partout, puis réactiver.
- **Mise à jour depuis la version 1.2.0** : le premier prénom saisi avec la phrase secrète est donné au coffre existant. Saisir le même sur tous les appareils : chacun déplace alors son fichier dans le dossier de ce prénom. Entre-temps, un appareil à jour et un autre qui ne l'est pas ne s'échangent plus leurs fiches, mais rien n'est perdu.
- **Appareil qui ne sert plus** : le retirer de la liste « Autres appareils » ; son fichier est fusionné une dernière fois, puis supprimé. Ne pas retirer un appareil encore utilisé qui « n'a pas encore pris le nouveau prénom » : il garderait l'ancien et ne se synchroniserait plus.

### Appareil perdu ou volé

Le retirer de la liste ne suffit pas : il garde son coffre chiffré et l'accès au dossier.

1. Changer le mot de passe du compte WebDAV sur le routeur, puis le saisir sur les autres appareils (« Changer le compte »).
2. Retirer l'appareil perdu de la liste.
3. Son coffre n'est protégé que par la phrase secrète. Si elle est courte ou connue de quelqu'un, ou si le coffre était ouvert, changer les mots de passe importants sur les sites eux-mêmes. Changer la phrase du coffre ne protège pas une copie déjà volée.

### Ce que le routeur voit

| Le routeur voit | Le routeur ne voit pas |
|---|---|
| Le prénom des utilisateurs, le nom des fichiers, donc celui des appareils | Les fiches et leurs noms (la taille du fichier donne une idée de leur nombre) |
| La taille des fichiers et les dates d'enregistrement | Les mots de passe enregistrés |
| Qui reçoit une copie, et quand | Qui l'a envoyée et ce qu'elle contient |
| Les paramètres de chiffrement (`Docs/FORMAT.md`) | La phrase secrète et la clé du coffre |
| Le compte WebDAV et son mot de passe, à chaque échange | |

- Une personne qui copie ces fichiers peut essayer des phrases secrètes sans limite : seule une phrase longue et unique les protège.
- Un fichier abîmé, supprimé ou remplacé par une ancienne copie ne fait rien perdre aux coffres des appareils.
- **Le routeur distribue aussi l'application.** Une personne qui en prend le contrôle pourrait la modifier et capturer la phrase secrète à la prochaine ouverture. Garder un mot de passe d'administration solide, le firmware à jour et l'accès depuis Internet fermé.
- La synchronisation n'est pas une sauvegarde : une suppression se propage. Continuer à exporter régulièrement un fichier `.enc` hors du routeur.

## Partager une fiche

Le bouton « Partager » d'une fiche dépose sur le routeur une copie que seul le destinataire peut ouvrir. Il faut deux coffres de prénoms différents, synchronisés avec le même routeur ; le bouton n'apparaît que si la synchronisation est activée.

1. **Envoyer** : choisir la personne. La description, qui peut contenir des notes personnelles, n'est envoyée que si on le demande.
2. **Recevoir** : la copie apparaît au-dessus de la liste après la synchronisation suivante. « Voir » permet de l'ajouter au coffre ou de la refuser.

- C'est une copie : les modifications suivantes ne sont pas transmises. Partager à nouveau la même fiche permet au destinataire de mettre la sienne à jour, ou de garder les deux.
- Un envoi ne peut pas être annulé, et l'expéditeur ne sait pas s'il a été accepté. Pour retirer l'accès à quelqu'un, changer le mot de passe sur le site lui-même.
- **Premier échange avec une personne** : rien à vérifier, l'application retient ses clés. Des clés remplacées avant ce premier échange, par quelqu'un qui connaît le compte WebDAV, ne seraient pas remarquées : ne donner ce compte qu'à ses proches.
- **Si l'application signale que le code d'une personne a changé**, ou qu'elle porte un autre prénom, l'envoi et l'ajout sont bloqués jusqu'à la comparaison du code. Lui demander son code de vive voix ou par téléphone : elle le lit dans « Sauvegarde et synchronisation », onglet « WebDAV », champ « Votre code de partage ». C'est normal quand son coffre a été recréé ou qu'elle a changé de prénom. Sinon, quelqu'un a pu remplacer ses clés pour recevoir les mots de passe à sa place.
- Une personne qui connaît le compte WebDAV peut supprimer un envoi, mais ni le lire, ni en faire un au nom d'une personne déjà connue sans déclencher cet avertissement.
- Tous les appareils doivent avoir la version 1.5.0 ou une plus récente : une ancienne refuse les coffres enregistrés par celle-ci, même sans partage.

## Récupérer une sauvegarde sans l'application

`Tools/recover-vault.mjs` ouvre un fichier `.enc` avec sa phrase secrète, sans l'application ni connexion. Il ne demande que [Node.js](https://nodejs.org) :

```powershell
node Tools/recover-vault.mjs coffre-20261229.enc
```

- Les fiches s'affichent à l'écran, **mots de passe compris** : à n'utiliser que sur un ordinateur de confiance, et fermer le terminal ensuite.
- `--output fiches.json` les écrit dans un nouveau fichier, **non chiffré** : le supprimer dès que possible.
- Garder une copie de ce script et de `Docs/FORMAT.md` avec les sauvegardes. `Docs/FORMAT.md` décrit le format complet, pour écrire un autre outil si besoin.

## Ouverture par biométrie

1. Ouvrir le coffre avec la phrase secrète.
2. Dans l'en-tête, ouvrir « Ouverture par biométrie » (l'empreinte ; sur téléphone, dans le menu ☰), saisir la phrase secrète puis « Activer ». L'appareil demande une ou deux vérifications.
3. L'écran d'ouverture propose alors « Ouvrir avec la biométrie ».

- Le réglage vaut pour un coffre, sur un appareil et un navigateur. Il n'apparaît que si l'appareil a un lecteur configuré (Windows Hello, empreinte ou visage) et si le navigateur gère l'extension `prf` ; sinon un message le dit à l'activation.
- La phrase secrète reste utilisable et indispensable : elle est redemandée tous les 14 jours (`VaultBiometrics:PassphraseDays` dans `Client/wwwroot/appsettings.json`, `0` pour ne jamais la redemander).
- Après un changement de phrase secrète, la biométrie est à réactiver.
- Le code de l'appareil peut remplacer la biométrie : la personne qui le connaît peut ouvrir le coffre. Ne pas l'activer sur un appareil dont le code est partagé.
- Changer l'adresse du site rend la biométrie inutilisable : l'ouvrir à la nouvelle adresse et la réactiver.
- Après la désactivation, la clé d'accès peut rester visible dans les réglages de l'appareil ; elle n'ouvre plus rien et peut y être supprimée.

## Données et sécurité

- La page n'exécute que les scripts du site et ne communique qu'avec lui (« Content-Security-Policy » de `Client/wwwroot/index.html`). Pour appeler un autre site, il faudrait l'ajouter à `connect-src`. Au démarrage, la console signale un `eval` bloqué dans `AuthenticationService.js` : c'est attendu et sans effet.
- Le journal d'erreurs de Lagoon est désactivé (`Client/Main.cs`) : sans serveur, il gardait les erreurs en clair dans le navigateur. Une erreur inattendue n'apparaît que dans la console du navigateur ; elle n'est ni envoyée ni enregistrée.
- IndexedDB reçoit uniquement l'enveloppe chiffrée et, si la synchronisation est activée, ses réglages : nom du fichier de l'appareil, compte WebDAV et son mot de passe, chiffré avec la clé du coffre. Ces réglages ne sont ni dans le coffre, ni dans ses sauvegardes ; les fiches déchiffrées restent en mémoire tant que le coffre est ouvert, et disparaissent au verrouillage ou au rechargement.
- La phrase secrète ne sert qu'à l'ouverture : elle donne une clé non extractible, gardée par le module `vaultCrypto.js` jusqu'au verrouillage. L'application ne conserve pas la phrase.
- Si l'ouverture par biométrie est activée, IndexedDB garde aussi la clé du coffre, chiffrée par un secret que l'appareil ne donne qu'après une vérification (extension `prf` de WebAuthn, puis HKDF-SHA-256 et AES-256-GCM). Cette clé chiffrée n'est ni dans le coffre, ni dans ses sauvegardes, ni sur le routeur.
- Web Crypto utilise PBKDF2-SHA-256, 600 000 itérations par défaut (configurables dans `Client/wwwroot/appsettings.json`), un salt de 16 octets propre à chaque coffre et AES-256-GCM avec un IV neuf de 12 octets à chaque chiffrement.
- Le fichier `.enc` n'expose que les métadonnées KDF / cipher / date ; les fiches sont dans le ciphertext authentifié.
- Le contenu chiffré porte un numéro de version (`Core/VaultPayload.cs`). Les premiers fichiers, sans numéro, restent lisibles et sont convertis au premier enregistrement. Un contenu écrit par une version plus récente de l'application est refusé sans être modifié : mettre à jour l'application sur tous les appareils.
- La recherche ignore casse et accents et ne porte que sur le nom, l'identifiant, l'adresse web et la description, jamais sur le mot de passe.
- La phrase secrète n'est ni enregistrée ni envoyée à un service : si elle est oubliée, le coffre ne peut pas être ouvert. Choisir une phrase longue et unique.
- Aucun serveur applicatif, aucun SDK analytique, aucun journal de données personnelles.

Le chiffrement protège les données au repos, mais ne protège ni un appareil compromis, ni une page d'origine malveillante, ni un coffre laissé déverrouillé.

## Tests

```powershell
dotnet test Vault.sln
node --test Tests/JavaScript/vaultCrypto.test.mjs Tests/JavaScript/vaultSharing.test.mjs Tests/JavaScript/vaultClipboard.test.mjs Tests/JavaScript/recoverVault.test.mjs Tests/JavaScript/vaultRemote.test.mjs
```

- Les tests .NET couvrent la recherche (dont l'exclusion du mot de passe), la politique de phrase secrète, le verrouillage (manuel et automatique) et la persistance, la vérification d'un import sans effet de bord, les conflits entre deux onglets, et la synchronisation (fusion, dont des scénarios aléatoires à trois appareils, échange et réglages), et le partage (faux expéditeur, fichier modifié, copie acceptée deux fois).
- Les tests Node couvrent le format crypto, le round-trip, le salt fixe et l'IV neuf à chaque enregistrement, la clé non extractible et sa libération, le rejet des altérations, et les échanges WebDAV avec un petit serveur local. Ils ouvrent aussi les fichiers d'exemple de `Tests/Vectors`, avec l'application et avec le script de récupération : ces fichiers ne doivent jamais être modifiés.

Vérification du site publié (service worker, cache, installabilité, démarrage et création d'un coffre hors ligne), dans un Chrome headless isolé avec un profil temporaire :

```powershell
node Tests/JavaScript/static-server.mjs publish/wwwroot
node Tests/JavaScript/pwa-check.mjs http://127.0.0.1:4173/
```

Pour vérifier aussi la mise à jour, passer en deuxième argument une commande de publication d'une autre version (`"dotnet publish Client -c Release -o publish -p:Version=9.9.9"`) et en troisième le dossier du dépôt (`.`), puis republier normalement.

## Suivi

Le plan de durcissement et son avancement sont dans `Docs/Plans/Vault-Hardening-Plan.md`.
