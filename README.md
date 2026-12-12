![QuickType](Premium/Assets/quicktype-logo.png)

# QuickType 2.2.0

Application Windows locale pour Ollama et le Bloc-notes. Lancez `ChatGPT-QuickType.exe`. QuickType apparaît dans la zone de notification. Le menu de l’icône ouvre la fenêtre rapide et les paramètres.

## Capture et insertion guidée

1. Avec QuickType dans la barre système, appuyez puis relâchez **Ctrl seul deux fois** en moins de 350 ms. Tapez votre demande sans fenêtre visible. **Entrée** envoie le texte au modèle Ollama configuré et déclenche un flash bleu d’une seule image. **Maj+Entrée** ajoute une ligne.
2. Le **clignotement rouge** indique que la réponse est prête. Placez le curseur sans sélection dans le **Bloc-notes**, puis appuyez deux fois sur Ctrl seul.
3. Appuyez sur une touche de caractère pour chaque élément de la réponse. Si la réponse commence par « E », appuyer sur **F** écrit « E ». L’insertion attend la prochaine frappe et s’arrête à la fin. **Échap** annule ou efface la réponse. Changer de fenêtre pendant l’insertion annule le reste.

Dans **Paramètres → Apparence → Signaux de capture**, personnalisez la couleur, l’opacité et le nombre d’images des deux flashs. Chaque signal a son propre interrupteur. Le flash de réponse peut alterner entre couleur et transparence. Dans **Paramètres → Raccourcis**, réglez le délai de double Ctrl.

Une combinaison comme **Ctrl+A** garde son comportement habituel. QuickType détecte le geste Ctrl avec l’état des touches. Il reçoit votre demande dans son champ de capture et remplace les caractères uniquement lorsqu’un éditeur vérifié est armé.

## Fenêtre et profils

1. **Paramètres → Ollama**. Sélectionnez un modèle local, puis cliquez sur **Appliquer**. **Actualiser** recharge les modèles. **Tester le modèle** demande une confirmation avant d’envoyer sa phrase d’essai.
2. Ouvrez la fenêtre QuickType depuis la barre système ou avec le raccourci affiché dans **Raccourcis**. Choisissez un profil, écrivez votre demande et cliquez sur **Générer**. Entrée valide la demande et Maj+Entrée ajoute une ligne.
3. Placez le curseur dans un document Bloc-notes compatible sans sélectionner de texte. Confirmez avec le raccourci affiché sous la réponse. Une réponse confirmée s’insère une seule fois.

Le thème, les raccourcis et le modèle peuvent changer sans redémarrage. Les réglages sont enregistrés après **Appliquer** dans `%LocalAppData%\QuickType\settings.json`. **Annuler** ferme les réglages sans valider les modifications en cours. **Réinitialiser** demande une confirmation et prépare les valeurs par défaut à enregistrer.

Pour éditer le JSON à la main, quittez QuickType, modifiez les clés voulues avec [settings.example.json](settings.example.json) comme référence, puis relancez l’application. `GenerationFlash` contrôle le signal de réponse prête. Les couleurs utilisent `#RRGGBB`, l’opacité va de 0 à 1, les flashs de 1 à 12 images, et le délai de double Ctrl de 150 à 750 ms.

## Conditions

Ollama doit être démarré sur ce PC. L’adresse par défaut est `http://127.0.0.1:11434`. QuickType filtre le catalogue local et refuse les modèles cloud et les redirections. Les demandes et réponses restent en mémoire. L’insertion utilise le contrôle Unicode vérifié du Bloc-notes sans accès au presse-papiers. Les profils sauvegardent leurs instructions système. Le fichier historique `prompt.txt` est conservé.

En mode progressif, changer de cible interrompt l’insertion. Le raccourci **Annuler** est actif dans QuickType et pendant l’insertion progressive. Si l’écriture a déjà commencé, le texte présent dans le document y reste.

## Compiler et vérifier

- L’exécutable Windows x64 inclut le runtime .NET Desktop. Le SDK .NET 10 sert à la compilation.
- Quittez QuickType, puis exécutez `build.cmd`.
- Après avoir configuré un modèle local, exécutez `tests\Check-Premium.ps1` pour vérifier une génération réelle et une insertion dans un document Bloc-notes jetable.
- Le test `tests\Check-Guided.ps1` utilise une compilation dédiée avec une réponse factice qui commence par « E ». Il envoie des frappes de test au Bloc-notes sans contacter de modèle. Compilez-la avec `dotnet publish Premium\QuickType.Premium.csproj -c Release -r win-x64 -p:DefineConstants=QUICKTYPE_TEST -o work\guided-test`.

## Restaurer ou désinstaller

Quittez QuickType. Pour revenir à une version précédente, remplacez l’exécutable avec votre copie de sauvegarde. Pour désinstaller, désactivez **Lancer avec Windows** si vous l’avez activé, quittez QuickType et supprimez le dossier de l’application. Vous pouvez également supprimer `%LocalAppData%\QuickType` pour effacer les réglages.
