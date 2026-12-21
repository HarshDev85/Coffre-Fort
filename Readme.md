# Coffre personnel

Gestionnaire de mots de passe local-first en Blazor WebAssembly Standalone. La solution contient deux projets applicatifs : `Vault.Core` (modèle, recherche, orchestration, contrats) et `Vault.Web` (interface et adaptateurs navigateur). Le cœur ne dépend ni de Blazor ni d’un fournisseur de stockage.

## Fonctionnement

- IndexedDB contient uniquement le JSON `.enc` chiffré, jamais les fiches en clair.
- `vaultCrypto.js` utilise Web Crypto : PBKDF2-HMAC-SHA-256 (600 000 itérations par défaut) et AES-256-GCM avec un nouveau salt de 16 octets et un IV de 12 octets à chaque chiffrement.
- Les métadonnées publiques de l’enveloppe sont authentifiées comme données associées AES-GCM. Un mauvais mot de passe ou une altération empêche le déchiffrement.
- L’export et l’import utilisent le même fichier JSON autonome versionné, portant l’extension `.enc`.
- La recherche ignore la casse et les accents, et ne lit que `Label`, `Username`, `Url` et `Description`.
- Aucun service distant, SDK d’analytique ou appel de journalisation applicative n’est inclus.

## Pré-requis et lancement

Installer le SDK .NET 10, puis depuis la racine :

```powershell
dotnet restore Vault.sln
dotnet run --project Vault.Web
```

Le nombre d’itérations se règle dans `Vault.Web/wwwroot/appsettings.json`. Il doit rester entre 600 000 et 5 000 000. Les fichiers d’une publication statique se trouvent sous `Vault.Web/bin/Release/net10.0/publish/wwwroot` après `dotnet publish Vault.Web -c Release`.

## Hébergement et hors ligne

Publier le contenu de `wwwroot` sur un hôte statique prenant en charge HTTPS. Le `<base href="./">`, le manifeste et le service worker sont relatifs afin de fonctionner sous un sous-chemin comme GitHub Pages. Le service worker précharge les ressources du manifeste Blazor et ne met en cache que le shell et les ressources statiques du même site; les données utilisateur ne transitent pas par le cache HTTP.

Web Crypto exige un contexte sécurisé. HTTPS est nécessaire, y compris pour un NAS accessible via son adresse IP; `localhost` est accepté en développement. La première ouverture doit se faire en ligne pour installer l’application et remplir le cache du shell. IndexedDB est propre à chaque navigateur et appareil : exportez régulièrement une sauvegarde `.enc` vers un emplacement sûr. Effacer les données du navigateur sans sauvegarde détruit le coffre local.

Le chiffrement protège les données au repos, mais ne protège pas un appareil compromis, une page d’origine malveillante ni un coffre laissé déverrouillé. Choisissez une phrase secrète longue et unique. Les paramètres de l’enveloppe (version, KDF, coût, salt, cipher, IV et date) restent publics; les fiches sont dans le payload chiffré.