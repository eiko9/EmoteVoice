# EmoteVoice

EmoteVoice is a Dalamud plugin that prepares **real Penumbra audio replacements**. It does not play audio locally. Listeners receive the resulting files through the normal Penumbra / Lightless mod synchronization workflow; they do not need EmoteVoice installed.

## Installation depuis Dalamud

Dépôt personnalisé :

```text
https://raw.githubusercontent.com/eiko9/EmoteVoice/main/repo.json
```

Dans FFXIV : `/xlsettings` → Expérimental → Dépôts de plugins personnalisés.
Ajoute cette URL et enregistre. Ouvre ensuite `/xlplugins`, recherche EmoteVoice
et installe-le. Si une DLL de développement est encore chargée, désactive uniquement
son entrée de développement (ne supprime pas ta configuration).

Le dépôt reste vide tant que la première compilation et publication GitHub Actions
n'a pas réussi. La version installée sera ensuite mise à jour par Dalamud sans
copier manuellement de DLL. Penumbra, FFmpeg et le modèle MSADPCM restent nécessaires
lors de la génération du mod ; voir le [guide](GUIDE-FR.md).

## Version 0.7.0

- Sélection directe de la race, du sexe et du numéro de voix (1 à 12). Les anciens ID connus sont reconnus sans modifier les associations. Le bouton « Utiliser mon personnage » lit la voix locale ; un profil initial vierge peut être rempli automatiquement. Vérifie la sélection en cas d'apparence modifiée par Glamourer.
- La correspondance de banques vient du [référentiel Voice Pack Creator](https://github.com/ratikalXIV/FFXIVVoicePackCreatorCD/blob/master/FFXIVVoiceClipNameGuesser/bin/Release/res/racialVoiceList.txt) et l'identifiant en jeu des données [CharaMakeType](https://github.com/xivapi/ffxiv-datamining/blob/master/csv/en/CharaMakeType.csv). Les banques des femmes Roegadyn et Hrothgar sont des candidats non confirmés : l'existence des fichiers est vérifiée mais le numéro doit être validé en jeu, sans sélection automatique. L'ID manuel reste accessible en cas de besoin.
- Correction du son aigu/accéléré : FFmpeg force le mono 44 100 Hz ; le SCD annonce la fréquence réelle, la longueur du flux audio seul et la taille réelle du fichier. Les blocs ADPCM de 256 octets sont copiés intégralement, avec le format et le padding adaptés au modèle. Référence de la structure : [vgmstream](https://github.com/vgmstream/vgmstream/blob/master/src/meta/sqex_scd.c).
- L'injection TMB de 0.6.0 est inchangée. Il faut regénérer les mods déjà créés avec l'ancien encodeur ; ne laisse pas l'ancien mod en conflit avec le nouveau dans Penumbra.
- Les lignes vocales et les sons ajoutés sont réunis sous « Émotes personnalisées ». Les anciens emplacements entièrement vides sont retirés, les associations conservées.
- Les tests audio locaux et les tests C# de CI vérifient la structure, les blocs et la correspondance des banques. La lecture en jeu et la détection sur le personnage restent à vérifier.

## Version 0.6.0 (ajout de son expérimental)

- Le menu **Créer** contient le profil de voix, les lignes configurées et le menu d'icônes « Ajouter une émote ». Cliquer une icône ouvre le choix du fichier audio ; le fichier choisi est automatiquement inclus. Le choix technique d'une ressource n'apparaît que si plusieurs sons existants sont détectés. Retirer une ligne exclut son son ; les anciennes associations désactivées restent désactivées et peuvent être réincluses individuellement.
- Suppression du panneau SCD manuel pour les nouvelles lignes, des boutons de cochage groupé, des cases par ligne, de l'onglet bibliothèque redondant et des étapes répétées. Les anciens chemins SCD restent exploitables.
- Pour une émote sans SCD directement identifiable (ex. /choc, /shocked), le catalogue examine la timeline principale. La nouvelle méthode ajoute un événement sonore C063 au début d'une timeline simple et crée un SCD à chemin virtuel unique. Le mod contient les redirections TMB et SCD, sans lecteur audio local ni dépendance à EmoteVoice chez les amis.
- Seules les structures TMB reconnues (un acteur, pistes non conditionnelles, références valides, pas de courbes ni types inconnus) sont admises ; aucune timeline partagée par plusieurs entrées du catalogue n'est modifiée. La version debout est la première cible ; les variantes assises, les PAP intégrés, les timelines complexes et la compatibilité avec d'autres mods d'animation ne sont pas garanties.
- L'ajout est **expérimental** : la présence du chemin virtuel et le déclenchement dans FFXIV, ainsi que l'envoi des deux ressources par Lightless, doivent être testés en jeu. Si /choc n'apparaît pas après l'analyse, utilise `/emotevoice check shock` pour voir le résultat de détection ; ne force pas l'export.
- Références format : [VFXEditor TMB](https://github.com/0ceal0t/Dalamud-VFXEditor/tree/main/VFXEditor/Formats/TmbFormat) (MIT), [données ActionTimeline](https://github.com/xivapi/ffxiv-datamining/blob/master/csv/en/ActionTimeline.csv) : ligne 729, emote/shocked. Aucun fichier propriétaire n'est fourni. Le générateur utilise uniquement les données locales du joueur.
- Les fixtures C# synthétiques sont exécutées par GitHub Actions avant la compilation Dalamud. Elles vérifient les offsets, le maintien des références et le refus de formats inconnus ; elles ne remplacent pas un test FFXIV.

## Version 0.5.1

- Le menu déroulant affiche une grille d'icônes chargées depuis les fichiers du jeu via le fournisseur de textures de Dalamud. Survole une icône pour lire son nom et sa commande ; la recherche en français ou en anglais reste disponible.
- Seules les commandes vocales documentées et les autres émotes dont une référence SCD directe existante est détectée sont proposées. Une fois l'ID de voix renseigné, les fichiers de la banque sélectionnée sont également vérifiés.
- L'analyse des références TMB se fait en arrière-plan, une seule fois par chargement du plugin, et réutilise les résultats des timelines partagées. Les 14 commandes vocales connues restent sélectionnables pendant l'analyse (si la banque choisie contient leur ressource ou n'est pas encore renseignée).
- Les émotes silencieuses ou dont le son ne peut pas être retrouvé directement sont masquées du sélecteur. Les anciennes associations et la saisie manuelle avancée restent disponibles ; aucun ajout de déclencheur d'animation n'est effectué.
- Un SCD détecté peut être partagé ou dépendre de la race/animation : seule la présence d'une référence existante est vérifiée automatiquement. Les tests de déclenchement en jeu restent nécessaires.

## Version 0.5.0

- Catalogue local des émotes et expressions (y compris les émotes non débloquées), avec recherche par nom et commande en langue du jeu ou en anglais.
- Une ligne par remplacement choisi ; possibilité de la retirer ou d'en ajouter d'autres, sans afficher tous les événements techniques.
- Les 14 commandes vocales documentées utilisent toujours le profil de voix et les offsets existants. Les deux autres slots historiques restent accessibles sous leur nom technique.
- Pour les autres émotes, EmoteVoice propose les chemins SCD existants détectés dans les références directes des timelines TMB. Ils doivent être sélectionnés par l'utilisateur : une ressource peut être partagée, ou contenir plusieurs sons.
- Les sons sans référence directe peuvent être associés via un chemin SCD manuel. Ajouter un déclencheur sonore à une émote silencieuse requiert un changement d'animation (TMB/PAP) et n'est pas encore implémenté.
- Conservation des associations de voix et des chemins SCD déjà enregistrés ; export bloqué si une association active n'a pas de ressource valide.

Références : [schémas Emote/TextCommand](https://github.com/xivdev/EXDSchema), [VFXEditor](https://github.com/0ceal0t/Dalamud-VFXEditor) (structure des timelines et distinction TMB/PAP), [correspondances vocales](https://www.xivmodarchive.com/modid/67714). Les chemins du jeu sont lus localement et vérifiés à l'export ; aucune ressource propriétaire n'est livrée.

## Version 0.4.0

- Nouveaux profils décochés par défaut et conservation des associations existantes.
- La sélection d'un fichier audio active directement l'événement correspondant.
- Fond opaque par défaut ; Glasswork reste optionnel et expérimental.
- Génération réutilisant les conversions identiques.
- Voir la [revue technique](REVIEW-0.4.0-FR.md) pour les limites et vérifications.

## Publication / maintenance

GitHub Actions compile sous Windows avec .NET 10 et les bibliothèques officielles
de Dalamud API 15, puis vérifie le ZIP produit par DalamudPackager. Après succès
des tests, un nouveau numéro de version dans `EmoteVoice.csproj` provoque une
nouvelle release et la mise à jour de `repo.json`. Les commits sans nouveau numéro
de version sont compilés sans remplacer la release existante.
Ne modifie pas `repo.json` manuellement : il est généré depuis le manifeste compilé.

- [Compilation et publication](https://github.com/eiko9/EmoteVoice/actions)
- [Versions publiées](https://github.com/eiko9/EmoteVoice/releases)

La compilation automatique ne remplace pas un test de chargement dans FFXIV.

## What's new in 0.3.1

- Fixed the Dalamud API 15 ImGui `InputText` overload mismatch in the export settings: the shared text-setting helper now accepts an `int` buffer length, matching the API calls already used by the other text fields.

## What's new in 0.3.0

- Main UI is registered through both `OpenMainUi` and `OpenConfigUi` (removes Dalamud's missing-main-UI warning).
- The window is managed by Dalamud `WindowSystem` / `Window` instead of manually calling `ImGui.Begin` and `ImGui.End`.
- Glasswork integration: pinned `Glasswork.Dalamud` `0.1.0-beta.5`. The host is created through Dalamud's documented `IDalamudPluginInterface.Create<T>()` service-aware factory first; constructor-based fallback is retained for compatibility. Glasswork supplies the refracting glass surface, theme and Dalamud accent following. If the host cannot initialize, EmoteVoice keeps a normal Dalamud window.
- Repeated legacy sound rows are migrated into **voice profiles**. Each profile contains one copy of each of the 16 events. Existing file paths are preserved.
- Profiles can be renamed, added, removed and given their own base voice-bank ID. IDs are never guessed.
- New workflow: `Créer un remplacement` → choose a voice profile → choose the event → choose an audio file. `Mes sons` shows the configured library. `Exporter le mod` contains the one-time setup.
- A separate advanced area remains for custom SCD resource paths, including facial-expression sound replacements when the exact game resource is known.

## Utilisation

1. Ouvre `/emotevoice`.
2. Dans **Créer**, choisis la race, le sexe et le numéro de voix, ou clique **Utiliser mon personnage**, puis applique la sélection. Les anciens profils sont conservés.
3. Clique **+ Ajouter une émote**, recherche sa commande ou choisis son icône, puis sélectionne le fichier audio (WAV, MP3, OGG, FLAC, M4A, AAC).
4. Répète pour les autres émotes. Crée un profil supplémentaire uniquement si tu souhaites cibler une autre banque de voix.
5. Dans **Exporter**, configure le dossier de mods Penumbra, `MSADPCM.bin` et FFmpeg si nécessaire. Génère, redécouvre puis active le mod dans Penumbra.

## Voice profiles and migration

Older EmoteVoice configurations stored all event rows in one flat list. 0.3.0 groups rows by event offset and creates one profile for each repeated set. For instance, three rows for each of the 16 offsets become three profiles, each showing the events once. The existing audio paths are copied to their corresponding profile. Only the first profile inherits the old base ID; the other profiles start at `0` because EmoteVoice cannot safely guess their real bank IDs. Configure and rename them before export.

This grouping matches the upstream Voice Pack Creator workflow, which lets users select which character voices a generated pack affects. Since 0.7.0, known bank IDs are displayed as race, sex and voice number.

## Custom emotes / facial expressions

The **Action / expression avancée** page accepts a friendly name and the exact in-game `.scd` resource path. A label such as `/simper` or `/beam` is not enough on its own to identify the resource. Do not enter a guessed path. Once an exact game resource is known, EmoteVoice verifies it against the local game data before export.

## Build

Requirements: Windows, .NET 10 SDK, Dalamud API 15 development assemblies, NuGet access to restore Glasswork, and FFmpeg for runtime audio conversion.

```powershell
dotnet restore .\EmoteVoice.csproj
dotnet build .\EmoteVoice.csproj -c Release
```

Expected DLL:

```text
bin\Release\net10.0-windows\EmoteVoice.dll
```

## Notes on Glasswork

Glasswork is a prerelease UI toolkit. This build pins `Glasswork.Dalamud` `0.1.0-beta.5`. The host is discovered and initialized at plugin startup; delegates are cached so there is no reflection discovery in the per-frame draw path. If Glasswork cannot initialize, EmoteVoice falls back to a normal Dalamud window rather than failing to load. The first integration uses Glasswork's glass window material; the controls remain regular ImGui controls for now, avoiding an all-at-once dependency on pre-release widget APIs.

## Historical validation status (0.3.0/0.3.1)

- Static source checks and profile migration-shape checks are included in `qa/`.
- The existing FFmpeg / synthetic SCD smoke test still runs, but it does not prove that the generated SCD is accepted by the live game.
- The source was not compiled in the build environment used to prepare this archive because .NET / Dalamud SDK is unavailable there. Please build on the Windows machine with Dalamud installed. The Glasswork NuGet package must restore successfully. The first 0.3.0 Glasswork pass uses its glass material and Look/theming layer; the existing controls are still ImGui controls. Glasswork widgets will be migrated in a later pass rather than calling undocumented prerelease APIs.
- Glasswork initialization, UI display, actual SCD playback and Lightless synchronization still require an in-game check.

## Upstream references

- Glasswork package and usage: https://www.nuget.org/packages/Glasswork.Dalamud and https://github.com/XeldarAlz/FFXIV-Glasswork
- Dalamud `WindowSystem` and `UiBuilder.OpenMainUi`: https://dalamud.dev/api/Dalamud.Interface.Windowing/Interfaces/IWindowSystem/ and https://dalamud.dev/api/Dalamud.Interface/Classes/UiBuilder/
- Voice Pack Creator CD (voice target selection, SCD generation and Penumbra export): https://github.com/ratikalXIV/FFXIVVoicePackCreatorCD
