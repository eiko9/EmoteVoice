# EmoteVoice 0.4.0 — revue technique et améliorations

Base : archive EmoteVoice-0.3.2-source.zip (conservée). Cette archive 0.4.0 contient le code source, pas une DLL compilée.

## Correctifs réellement apportés

1. **Préservation de la configuration** : l'ancienne migration 0.3.2 désactivait tous les événements au premier lancement. La migration 0.4.0 ne réinitialise plus les cases existantes ; les nouveaux profils restent décochés par défaut. Les chemins audio sont conservés.
2. **Choix d'un son = activation de l'événement choisi** : on peut désormais sélectionner un fichier pour une seule émote sans cocher manuellement une case supplémentaire. Le retrait du fichier désactive l'événement.
3. **Sélection en masse** : boutons « Tout décocher » et « Activer les sons associés » pour le profil sélectionné.
4. **Lisibilité** : fond opaque standard de Dalamud par défaut. Fond Glasswork activable dans Apparence, explicitement marqué expérimental. Les thèmes Glasswork ne sont pas annoncés comme s'appliquant aux contrôles ImGui natifs.
5. **Export** : bouton désactivé si aucun son n'est sélectionné, si un profil actif n'a pas d'ID, ou si le dossier de sortie / modèle SCD est manquant. Les validations de fichiers et ressources du jeu restent dans l'export.
6. **Performance de génération** : un fichier audio utilisé par plusieurs événements n'est converti qu'une fois pendant un export ; le SCD généré est copié pour chaque destination. Les WAV temporaires sont supprimés même si la conversion échoue.

## Revue des points encore à améliorer

- **Audio** : le grésillement en fin de son n'est pas définitivement diagnostiqué. Le fondu 25 ms + silence 60 ms de 0.3.2 est conservé. Le parseur WAV/SCD historique utilise une recherche de marqueur `data` simplifiée et un décalage spécifique de deux octets : à comparer sur des fichiers SCD de référence avant de le modifier. Il ne faut pas annoncer que le son est corrigé sans test en jeu.
- **Glasswork** : le pont existant utilise de la réflexion et n'adopte pas les contrôles natifs Glasswork ; les thèmes ne peuvent donc pas recolorer intégralement l'UI. Le mode opaque évite la transparence gênante en attendant une intégration vérifiée.
- **Sélection des voix** : les identifiants de banque sont toujours manuels, faute de table de correspondance vérifiée pour race/genre/voix. Aucune valeur n'a été inventée.
- **FFmpeg / MSADPCM** : les dépendances restent à fournir sur Windows ; pas d'installation silencieuse ni téléchargement automatique.
- **Lightless** : synchronisation effective à valider avec un mod Penumbra et un second joueur.

## Vérifications exécutées

- `qa/profile_migration_test.py` : contrôles statiques et simulation de migration, OK.
- `qa/smoke_test.py` : 16 conversions FFmpeg et génération SCD avec **modèle synthétique**, OK. Ce test n'exerce pas le générateur C# compilé ni un véritable SCD du jeu.
- `qa/review_040.py` : invariants source 0.4.0, OK.

**Limites** : .NET SDK, Dalamud et FFXIV indisponibles dans l'environnement de vérification. Pas de compilation C#, pas de validation de rendu Glasswork et pas d'essai sonore en jeu. Les résultats des scripts Python ne sont pas des preuves de compatibilité en jeu.

## Références publiques examinées

- Dalamud technical considerations : https://dalamud.dev/plugin-development/technical-considerations/
- Dalamud API 15 : https://dalamud.dev/versions/v15/
- FFXIV Voice Pack Creator CD : https://github.com/ratikalXIV/FFXIVVoicePackCreatorCD
- FFXIV Voice Pack Creator : https://github.com/Sebane1/FFXIVVoicePackCreator
- Mass SCD Creator : https://github.com/AEBus/MassSCDCreator
