# Workflow Git et versionnement

## État de référence

Analyse réalisée le 29 novembre 2026, limitée aux informations récentes utiles.

- Branche active : `master`, alignée sur `origin/master` lors de l'analyse.
- Branches visibles : uniquement `master` et sa branche distante. Faute
  d'exemples, aucune convention de nommage de branches ne peut être déduite.
- Arbre de travail : propre au début de l'analyse.
- Dépôt distant : `origin` sur GitHub ; branche distante par défaut `master`.
- Tags : aucun tag présent.
- CI/CD : aucun workflow GitHub Actions, Azure Pipelines, GitLab CI ou Jenkins
  détecté dans le dépôt.
- Version applicative : aucune propriété de version explicite dans les `.csproj`,
  aucun `Directory.Build.props`, aucun outil de versionnement et aucun tag de
  version. Les projets ciblent .NET 8 et utilisent donc les valeurs de version
  par défaut du SDK.
- `.gitignore` : modèle Visual Studio complet couvrant notamment `.vs/`, `bin/`,
  `obj/`, résultats de tests, journaux, caches, paquets et profils de publication.
  Aucun de ces artefacts usuels n'était suivi lors de l'analyse. Les secrets
  doivent néanmoins être contrôlés avant indexation : un nom de fichier non
  prévu par ce modèle (par exemple un futur fichier d'environnement) peut ne pas
  être ignoré.

## Conventions observées

Les messages récents sont courts mais irréguliers, en anglais ou en français,
avec des libellés descriptifs tels que `Silver bullet`, `Add crosshair` ou
`Test unitaire`. Des fautes et marqueurs de vérification apparaissent aussi dans
les deux derniers commits (`Refactory To check`, `Refectory to check:`). Il
n'existe donc pas de convention de commit stable identifiable.

En l'absence de convention établie, utiliser Conventional Commits pour les
prochains commits :

- `feat:` nouvelle fonctionnalité ;
- `fix:` correction de bug ;
- `refactor:` restructuration sans changement fonctionnel ;
- `test:` création ou correction de tests ;
- `docs:` documentation ;
- `perf:` amélioration des performances ;
- `chore:` maintenance technique ;
- `build:` compilation ou dépendances ;
- `ci:` intégration continue.

Le sujet reste court, précis et représentatif d'un seul changement cohérent.
Exemple : `docs: document Git workflow and versioning`.

Aucune convention de branche n'est imposée tant que le projet reste sur sa seule
branche. Si des branches de travail sont introduites, convenir de leur format
avec le mainteneur avant de créer la première plutôt que de déduire une règle.

## Activité récente et points à confirmer

L'historique récent montre principalement :

- l'ajout de tests d'intégrité des fichiers de bougies et des index de fichiers ;
- une refonte des parcours précédent/suivant dans le graphique ;
- des corrections autour des sessions `Killzones` traversant minuit ;
- l'indicateur Silver Bullet/IFVG, des indicateurs de graphique et un crosshair.

Les libellés « to check » des deux derniers commits indiquent une intention de
vérification, mais ne prouvent pas qu'un travail est incomplet. Le commit
précédent a supprimé deux suites de tests de chargement et les a remplacées en
partie par de nouveaux tests de navigation ; le dernier commit a ajouté des tests
d'intégrité. Avant de poursuivre ce chantier, vérifier les objectifs et exécuter
les tests concernés pour déterminer ce qui reste réellement à faire.

## Checklist permanente

### Avant toute intervention

1. Exécuter `git status --short --branch` et identifier la branche active.
2. Noter les fichiers modifiés, indexés ou non suivis déjà présents.
3. Délimiter la demande et préserver les changements de l'utilisateur.
4. Consulter uniquement l'historique et la documentation nécessaires.

### Pendant le développement

1. Limiter les modifications au périmètre demandé.
2. Garder chaque changement atomique, cohérent et facilement réversible.
3. Ne pas mélanger plusieurs fonctionnalités indépendantes.
4. Respecter les conventions existantes du code et les conventions Git décrites
   ici.
5. Ne jamais ajouter de secret, fichier temporaire ou artefact généré inutile.
6. Identifier et adapter les tests unitaires correspondant au comportement
   modifié ; ajouter un test de non-régression pour un bug lorsque possible.

### Commits locaux automatiques

À la fin de chaque intervention qui modifie le dépôt, effectuer les contrôles
ci-dessous puis créer les commits locaux sans demander de confirmation, sauf
consigne contraire de l'utilisateur. Réserver chaque commit à un changement
cohérent de l'agent. Préserver le travail préexistant, y compris dans l'index.
Ne pas créer de commit vide.

1. Examiner d'abord `git diff --stat`, puis `git diff -- <fichiers concernés>`.
2. Mettre à jour sans demande supplémentaire la documentation affectée, puis
   vérifier les exemples, commandes, comportements décrits et chiffres de tests.
3. Compiler les projets impactés.
4. Exécuter les tests concernés et élargir le périmètre selon les dépendances.
5. Distinguer clairement tout échec préexistant d'une nouvelle régression.
6. Vérifier que seuls les fichiers pertinents sont indexés avec
   `git diff --cached --name-only` et relire leur différence indexée.
7. Créer le commit local, vérifier `git status --short --branch` et communiquer
   son identifiant et son sujet. Signaler les limites de validation éventuelles.

### Avant tout push autorisé

1. Vérifier que le commit à pousser correspond au périmètre autorisé.
2. Relire la documentation associée et corriger toute information devenue
   obsolète depuis la dernière validation, sans attendre une nouvelle demande.
3. Vérifier l'état Git, la branche et le résultat des validations concernées.
4. Pousser sans réécrire l'historique, sauf autorisation explicite distincte.

Un changement n'est pas entièrement validé si sa compilation, ses tests
pertinents ou une régression associée restent en échec.

## Opérations interdites sans autorisation explicite

Ne pas effectuer de push, merge, rebase, changement ou suppression de
branche, ni modification de tag ou de version. Ne pas utiliser `git reset
--hard`, `git clean`, un force push ou toute autre réécriture d'historique. Ne
jamais annuler le travail existant de l'utilisateur.

## Stratégie de versionnement proposée, non appliquée

Le dépôt ne possède actuellement aucune stratégie observable. Si le mainteneur
souhaite publier des versions, adopter Semantic Versioning `MAJOR.MINOR.PATCH` :

- `MAJOR` pour une incompatibilité publique ou de format de données ;
- `MINOR` pour une fonctionnalité rétrocompatible ;
- `PATCH` pour une correction rétrocompatible.

Une mise en place cohérente pourrait centraliser `VersionPrefix` dans un
`Directory.Build.props`, réserver `VersionSuffix` aux préversions et créer des
tags annotés `vMAJOR.MINOR.PATCH` depuis une révision validée. Le pipeline de
publication, s'il est ajouté, devrait compiler et tester la solution avant de
produire les artefacts. Cette proposition ne doit pas être appliquée sans accord
explicite, notamment parce que les applications et la bibliothèque peuvent
nécessiter des cycles de version distincts.
