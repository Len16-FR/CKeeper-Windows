# CKeeper

Gestionnaire d'historique du presse-papiers pour Windows, **léger** et **chiffré**.

![Démonstration de CKeeper](docs/demo.gif)

- Un seul exécutable, sans installateur ni dépendance (.NET Framework 4.x, inclus dans Windows 10/11).
- Historique chiffré sur le disque (AES-256 + HMAC-SHA256, clé protégée par DPAPI), avec une **clé de récupération** exportable.
- Liste qui suit la souris, avec sélection à la molette. Fenêtre de recherche au clavier.
- **Saisie automatique** : saisit un texte dans les applications où le collage n'est pas disponible.
- Les copies marquées « sensibles » par les gestionnaires de mots de passe sont ignorées.

---

## Compilation

Aucun outil à installer : Windows fournit le compilateur C# du .NET Framework.

    build.cmd

Le programme est créé dans `bin\CKeeper.exe`.

---

## Utilisation

### Liste molette
**Double appui sur Ctrl** (ou `Ctrl+Shift+V` par défaut) : la liste apparaît à côté du curseur et **le suit**. Elle ne prend jamais le focus : la fenêtre où vous travaillez reste active.

| Action | Geste |
|---|---|
| Choisir un élément | **molette** (l'élément est placé dans le presse-papiers) |
| Coller | **Ctrl+V** comme d'habitude, ou Ctrl+Entrée |
| Fermer | **clic molette**, Échap ou à nouveau Ctrl Ctrl |
| Épingler / désépingler | Maj+clic molette |
| Supprimer l'élément | Ctrl+clic molette ou Ctrl+Suppr |
| Tout supprimer (sauf épinglés) | Ctrl+Maj+clic molette ou Ctrl+Maj+Suppr |
| Aperçu | Ctrl+→ / Ctrl+← ; Ctrl+molette fait défiler l'aperçu |
| Navigation au clavier | Ctrl+↑ / Ctrl+↓ |

La molette et le clic molette ne sont captés que pendant que la liste est ouverte.

### Fenêtre de recherche
**Ctrl+Alt+V** (par défaut) ou clic sur l'icône : recherche dès la frappe, ↑/↓, **Entrée** colle, Maj+Entrée copie seulement, Ctrl+1…9 colle directement, Ctrl+P épingle, Ctrl+Suppr supprime, Tab affiche l'aperçu.

Types gérés : texte, liens, couleurs (`#RRGGBB`, `0xRRGGBB`), images (stockées en PNG) et fichiers copiés depuis l'Explorateur.

### Saisie automatique
Pour les applications où le collage n'est pas disponible, CKeeper peut saisir le texte caractère par caractère dans la fenêtre active.

| Depuis | Comment |
|---|---|
| N'importe où | cliquer dans la fenêtre cible, puis **Ctrl+Alt+T** (par défaut) : saisit le **contenu du presse-papiers** |
| Liste molette | choisir l'élément à la molette puis **Ctrl+Alt+T** |
| Fenêtre de recherche | **Ctrl+Entrée** ou clic droit > « Saisie automatique » |
| Menu de l'icône | « Saisie automatique du presse-papiers (dans 3 s) » |

- **Arrêt** : Échap, nouvel appui sur le raccourci, ou changement de fenêtre active (la saisie ne continue jamais dans une autre fenêtre).
- Les caractères sont envoyés comme des **codes de balayage**, comme un clavier physique. Retour à la ligne = Entrée, tabulation = Tab.
- La saisie démarre une fois Ctrl/Alt/Maj relâchés.
- **Disposition** : « Disposition du poste » par défaut. Choisir « QWERTY US » si l'application cible attend un clavier US.
- Caractères perdus : augmenter la pause entre deux touches (40 à 80 ms).
- Windows bloque la saisie vers une application lancée **en administrateur** si CKeeper ne l'est pas.

### Menu de l'icône
Pause de la capture, affichage, clé de récupération et transfert (export / import), démarrage avec Windows, **Paramètres…**, **À propos**.

---

## Paramètres

Clic droit sur l'icône > **Paramètres…**. Les changements s'appliquent dès « OK » ou « Appliquer ».

| Onglet | Réglages |
|---|---|
| Général | démarrage avec Windows, double Ctrl, raccourcis, collage direct, thème |
| Affichage | détails sous chaque entrée, ordre (récents ou anciens en haut), vitesse de la molette, lignes visibles, aperçu |
| Historique | conservation sur disque, nombre maximum, durée de conservation, images, fichiers, tailles maximales, applications exclues |
| Saisie automatique | raccourci, disposition du clavier, pause entre deux touches, longueur maximale |

Les paramètres sont enregistrés dans `%LOCALAPPDATA%\CKeeper\CKeeper.ini`.

---

## Sécurité

| | |
|---|---|
| Stockage | `%LOCALAPPDATA%\CKeeper\historique.ckdb`, **chiffré** |
| Chiffrement | AES-256-CBC + HMAC-SHA256 (chiffrer puis authentifier) |
| Clé | clé maître de 512 bits protégée par **DPAPI** (compte Windows) **et** par une **clé de récupération** optionnelle |
| Clé en mémoire | DPAPI n'est appelé qu'au démarrage ; la clé reste ensuite chiffrée en mémoire (`ProtectedMemory`) |
| Intégrité | un fichier modifié ou corrompu est détecté et mis de côté |
| Données sensibles | ignorées : formats Windows « ne pas historiser » + liste d'applications exclues |
| Rétention | 7 jours par défaut (hors épinglés), 100 éléments maximum |
| Mode sans disque | décocher « Conserver l'historique sur le disque » |
| Entrées | hook souris **uniquement pendant que la liste molette est ouverte** ; aucun hook clavier ; double Ctrl détecté via `GetLastInputInfo` et l'état de la seule touche Ctrl (les autres touches ne sont jamais lues) |
| Comportement | aucun accès réseau, aucune élévation, aucun import automatique ; le registre n'est modifié que par l'option « Démarrer avec Windows » (`HKCU\…\Run`) |

### Clé de récupération
Menu de l'icône > **Clé de récupération et transfert > Créer une clé de récupération…**

- CKeeper affiche un code de 55 caractères (256 bits aléatoires + somme de contrôle) et son **identifiant**.
- Rangez-le dans un **gestionnaire de mots de passe**. Le bouton « Copier » ne passe pas par l'historique (ni CKeeper, ni Win+V, ni le cloud) et le presse-papiers est vidé au bout de 60 s.
- Le code n'est affiché qu'une fois. En cas de perte, « Remplacer la clé de récupération » en crée une nouvelle.

Si la session Windows ne peut plus ouvrir l'historique (profil recréé, nouveau poste, mot de passe d'un compte local réinitialisé), CKeeper demande la clé de récupération au démarrage, puis ré-associe l'historique à la nouvelle session.

**Changer de poste** : « Exporter l'historique… » sur l'ancien poste (fichier `.ckdb`, toujours chiffré), puis « Importer un historique… » sur le nouveau avec la clé de récupération. Les éléments sont fusionnés, sans doublon.

### Limites
- Un programme malveillant exécuté sous la session de l'utilisateur peut lire le presse-papiers et appeler DPAPI, comme pour tout gestionnaire de presse-papiers.
- La clé de récupération donne accès à l'historique : protégez-la comme un mot de passe.
- Si DPAPI échoue et qu'aucune clé de récupération n'existe, l'historique est mis de côté (`.illisible-…`) et un nouveau démarre.

---

## Architecture

src/
  Program.cs          point d'entrée, instance unique
  TrayApp.cs          icône, historique, purge, persistance, liste molette, saisie automatique
  HistoryPopup.cs     fenêtre de recherche (clavier)
  WheelPopup.cs       liste qui suit la souris, sans prise de focus
  AutoType.cs         saisie automatique (codes de balayage, disposition du poste / US)
  Input.cs            hook molette (liste ouverte seulement) + détection du double Ctrl
  ItemRenderer.cs     dessin d'une ligne (partagé)
  KeyRing.cs          clé maître, enveloppes DPAPI / récupération, format du code
  RecoveryDialogs.cs  création / saisie de la clé de récupération
  SettingsForm.cs     fenêtre des paramètres
  Ui.cs               mise en page automatique des boîtes de dialogue, saisie de raccourci, À propos
  Clipboard.cs        écoute du presse-papiers, filtrage des données sensibles
  SecureStore.cs      format chiffré .ckdb (AES-256 + HMAC-SHA256, écriture atomique)
  ClipItem.cs         modèle d'un élément
  Settings.cs         paramètres (.ini)
  Theme.cs            thème clair / sombre, icône dessinée
  Native.cs           appels Win32

Format `historique.ckdb` (version 3) :
`"CKDB" | 3 | KeyId(16) | len + DPAPI(clé maître) | len + Récupération(clé maître) | IV(16) | len + AES-256-CBC(Deflate(données)) | HMAC-SHA256(tout ce qui précède)`

Enveloppe de récupération : `2 | IV | AES-256-CBC(clé maître) | HMAC-SHA256(KeyId | …)`, clés dérivées du code par HMAC-SHA256.

---

## Développement & Licence

Les versions publiées sont compilées par GitHub Actions ([`build.yml`](.github/workflows/build.yml)) à partir du tag correspondant, avec la même commande `build.cmd`. Chaque release fournit :

- `SHA256SUMS.txt` : empreintes SHA-256 de `CKeeper.exe` et `CKeeper.zip` ;
- une **attestation de provenance** GitHub, qui prouve que l'exe vient de ce dépôt et de ce workflow :
  `gh attestation verify CKeeper.exe --repo Len16-FR/CKeeper-Windows`

Tant que la signature numérique n'est pas en place, Windows SmartScreen peut afficher un avertissement au premier lancement. Vous pouvez aussi inspecter ou compiler les sources vous-même via `build.cmd`.

### Code signing policy

Free code signing for Windows releases is requested from [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

| Rôle | Membres |
|---|---|
| Committers and reviewers | [Len16-FR](https://github.com/Len16-FR) |
| Approvers | [Len16-FR](https://github.com/Len16-FR) |

Seuls les binaires compilés par le workflow GitHub Actions de ce dépôt, à partir de ses propres sources, sont signés. Chaque signature est approuvée manuellement.

**Privacy policy** : ce programme ne transfère aucune information vers un autre système en réseau, sauf demande explicite de l'utilisateur ou de la personne qui l'installe ou l'utilise. *This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.*

Développé avec l'assistance d'une IA et testé localement.

Distribué sous licence [MIT](LICENSE).