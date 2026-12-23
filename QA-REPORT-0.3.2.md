# EmoteVoice 0.3.2 — rapport de contrôle

## Modifications

- Nouveaux événements vocaux décochés par défaut. À la première ouverture après la mise à jour, les événements des profils existants sont aussi décochés une seule fois ; les chemins des fichiers audio restent conservés.
- Onglets renommés et numérotés : Créer, Bibliothèque, Exporter. Les associations personnalisées sont maintenant dans une section avancée repliable, sans second niveau d'onglets.
- Le Look Glasswork sélectionné n'est plus écrasé par le style global de Dalamud ; l'opacité de la surface vitrée est augmentée de 0,48 à 0,92.
- Conversion audio : fondu de fin de 25 ms et ajout de 60 ms de silence pour réduire les clics/grésillements liés à une fin de clip abrupte dans le dernier bloc MS-ADPCM.

## Vérifications exécutées ici

- Audit statique : PASS (nouvelles assertions incluses).
- Test de migration des profils : PASS (3 profils × 16 événements).
- Test FFmpeg synthétique : PASS ; le filtre de fin produit un WAV MS-ADPCM de 1,06 s à partir d'un signal de 1 s.

## Non vérifié

- Compilation C# : impossible dans cet environnement, car le SDK .NET/Dalamud n'est pas installé.
- Rendu réel des Looks Glasswork : non testable sans lancer Dalamud/FFXIV sur le PC du joueur.
- Lecture du SCD généré en jeu : non testée. Le test FFmpeg ne valide pas le conteneur SCD ni le résultat audio dans FFXIV.
- Le fondu peut atténuer un artefact de coupure, mais si le grésillement vient du formatage SCD ou du modèle MSADPCM.bin, il faudra analyser le WAV source et le SCD généré.
