# Coffre-Fort personnel

Gestionnaire de mots de passe local-first avec Lagoon Toolkit. La solution applicative contient `Core/Vault.Core` (modèle, règles métier, recherche, contrats) et `Client/Vault.Client` (Blazor WebAssembly, composants Lagoon, interop navigateur et PWA). Il n’y a ni API ni projet serveur. L'application est sera utilisé sur PC / Mobile.

## Prérequis

- SDK .NET 10
- Node.js pour la publication Release Lagoon
- Feed NuGet Lagoon configuré par `NuGet.Config`
- Outil global `LGN` (`dotnet tool install -g LGN`); l’outil requis dans cet environnement est déjà installé

## Développement

```powershell
dotnet restore Vault.sln
dotnet run --project Client/Vault.Client.csproj
```

Ouvre l’URL HTTPS affichée par le DevServer. `localhost` est un contexte sécurisé accepté par Web Crypto. Le service worker est activé pour Release afin de ne pas cacher les modifications pendant le développement.

## Publication statique PWA

```powershell
dotnet publish Client/Vault.Client.csproj -c Release
```

Publie le contenu de `Client/bin/Release/net10.0/publish/wwwroot` sur un hôte statique HTTPS. Pour un sous-chemin, configure par exemple `-p:VaultStaticBaseHref=/coffre/`; à la racine, la valeur relative `./` convient. La cible de publication crée un index à la racine à partir du template Lagoon `_vroot` et remplace les marqueurs d’application/base. Le service worker Lagoon met en cache les ressources statiques du shell, pas les données déchiffrées.

Le premier chargement doit être en ligne pour installer l’application et remplir le cache. IndexedDB est propre à chaque navigateur/appareil : exporter régulièrement un fichier `.enc` vers une sauvegarde indépendante. Effacer les données du navigateur sans sauvegarde détruit le coffre local.

## Données et sécurité

- IndexedDB reçoit uniquement l’enveloppe chiffrée `.enc`; les fiches déchiffrées restent en mémoire pendant le déverrouillage.
- Web Crypto utilise PBKDF2-SHA-256, 600 000 itérations par défaut (configurables dans `Client/wwwroot/appsettings.json`), un salt de 16 octets et AES-256-GCM avec un IV neuf de 12 octets à chaque chiffrement.
- La recherche locale ignore casse et accents et ne porte que sur `Label`, `Username`, `Url` et `Description`, jamais sur `Password`.
- Le mot de passe maître n’est pas enregistré ni envoyé à un service. Choisis une phrase secrète longue et unique.
- Le fichier `.enc` expose uniquement les métadonnées KDF/cipher/date; les fiches sont dans le ciphertext authentifié.
- Aucun SDK analytique ni journal applicatif de données personnelles n’est intégré.

Le chiffrement protège les données au repos, mais ne protège pas un appareil compromis, une page d’origine malveillante ni un coffre laissé déverrouillé.

## Tests

```powershell
dotnet test Vault.sln
node --test Tests/JavaScript/vaultCrypto.test.mjs
```

Les tests .NET couvrent la recherche (dont l’exclusion du mot de passe) et la logique de verrouillage/persistance. Les tests Node couvrent le format crypto, le round-trip, la fraîcheur du salt/IV et le rejet d’altérations.
