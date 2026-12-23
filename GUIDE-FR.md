# EmoteVoice 0.3.1 — Guide rapide (français)

## Ce qui change

- L'avertissement Dalamud « main UI callback » est traité : `OpenMainUi` et `OpenConfigUi` ouvrent maintenant la fenêtre principale.
- La fenêtre est gérée par le `WindowSystem` de Dalamud.
- Glasswork `0.1.0-beta.5` ajoute son matériau de verre et ses thèmes (Eorzea, Liquid, Minimal, etc.). Les contrôles sont encore des contrôles ImGui classiques dans cette première étape ; ils seront remplacés progressivement par les widgets Glasswork après validation en jeu.
- Les anciennes lignes répétées sont regroupées par événement en profils de voix séparés. Exemple : trois exemplaires des événements 1 à 16 deviennent trois profils, chacun avec 16 événements. Les chemins audio existants sont conservés.
- Les identifiants des profils supplémentaires restent à zéro tant qu'ils ne sont pas renseignés : EmoteVoice ne devine jamais la race, le genre ou le numéro de voix.

## Compiler sur Windows

Prérequis : .NET 10 SDK, Dalamud API 15 disponible via XIVLauncher, et accès à NuGet pour restaurer Glasswork.

Dans PowerShell, depuis le dossier contenant `EmoteVoice.csproj` :

```powershell
dotnet restore .\EmoteVoice.csproj
dotnet build .\EmoteVoice.csproj -c Release
```

La DLL est produite dans :

```text
bin\Release\net10.0-windows\EmoteVoice.dll
```

Conserve les autres DLL et fichiers générés à côté de `EmoteVoice.dll` : ils peuvent inclure les dépendances NuGet de Glasswork. Pour un plugin de développement, ajoute le chemin de `EmoteVoice.dll` à Dalamud.

## Utilisation

1. Ouvre `/emotevoice`.
2. Dans **Créer un remplacement**, nomme le profil de voix pour t'y retrouver (par exemple « Viera — Femme — Voix 1 »).
3. Pour chaque événement à remplacer, clique sur **Choisir un fichier audio**. Les autres sons du jeu restent inchangés.
4. Dans **Exporter le mod**, choisis le dossier de sortie de tes mods Penumbra, le modèle `MSADPCM.bin` de Voice Pack Creator et, si nécessaire, `ffmpeg.exe`.
5. Vérifie que chaque profil utilisé possède son identifiant de banque correct dans **Paramètres avancés**. Les ID ne sont pas déduits automatiquement.
6. Clique sur **Créer mon mod Penumbra**, puis redécouvre les mods dans Penumbra et active le résultat.

Les actions et expressions faciales personnalisées restent dans **Action / expression avancée** : elles nécessitent encore le chemin SCD exact de la ressource du jeu. Un nom d'expression seul, comme `/simper`, ne suffit pas à identifier ce fichier de manière sûre.

## À savoir

- Ce projet génère un vrai mod Penumbra ; il ne joue pas de son localement.
- Les amis n'ont pas besoin d'installer EmoteVoice : ils reçoivent le mod via leur synchronisation de mods habituelle, si leur configuration Lightless/Penumbra synchronise bien ce mod.
- La compilation n'a pas été effectuée dans l'environnement de préparation. Glasswork est une dépendance NuGet en préversion et doit être restaurée lors de `dotnet restore`.
- Si Glasswork ne parvient pas à démarrer, le plugin conserve une fenêtre Dalamud standard au lieu de bloquer son chargement.
- Le test de génération inclus dans `qa/` utilise un modèle SCD synthétique ; ce n'est pas une validation de lecture réelle dans FFXIV. Utilise le vrai `MSADPCM.bin` fourni par Voice Pack Creator.
