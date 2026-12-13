<img src="Premium/Assets/quicktype-logo.png" alt="Logo QuickType" width="96">

# QuickType

Utilitaire Windows qui génère du texte avec **Ollama en local** et permet de l'insérer dans le Bloc-notes après confirmation, sans utiliser le presse-papiers.

## Premier essai

1. Démarrez Ollama sur le PC. Dans le dossier du projet, lancez `build.cmd` avec le SDK .NET 10 pour produire `ChatGPT-QuickType.exe`.
2. Ouvrez l'exécutable, puis la fenêtre QuickType depuis son icône près de l'horloge.
3. Dans **Paramètres → Ollama**, sélectionnez un modèle local et cliquez sur **Appliquer**.
4. Dans la fenêtre QuickType, choisissez un profil, écrivez votre demande et cliquez sur **Générer**. Pour insérer la réponse, placez le curseur dans le Bloc-notes, sans sélection, puis utilisez le raccourci affiché sous la réponse.

Le Bloc-notes est la cible prise en charge. Testez d'abord dans un document vide.

## Réglages

- **Ollama :** l'adresse par défaut est `http://127.0.0.1:11434`. L'application refuse les modèles cloud et les redirections.
- **Raccourcis et apparence :** les paramètres permettent de régler les raccourcis et les signaux de capture. En mode progressif, changer de fenêtre interrompt l'insertion. Le texte déjà écrit reste dans le document.
- **Profils :** les profils gardent leurs instructions système. Les demandes et réponses restent en mémoire.
- **Fichier de configuration :** `%LocalAppData%\QuickType\settings.json`. Consultez [settings.example.json](settings.example.json) pour la structure du fichier. Quittez QuickType avant de l'éditer à la main.

## Compilation et tests

[`build.cmd`](build.cmd) produit un exécutable Windows x64 autonome qui inclut le runtime .NET Desktop. Quittez QuickType avant de reconstruire l'exécutable.

Après configuration d'un modèle local, [`tests/Check-Premium.ps1`](tests/Check-Premium.ps1) vérifie la génération et l'insertion dans un document Bloc-notes jetable.

Pour désinstaller QuickType, désactivez d'abord **Lancer avec Windows** si l'option était active. Quittez ensuite l'application et supprimez son dossier. Les réglages restent dans `%LocalAppData%\QuickType` tant que vous ne les effacez pas.
