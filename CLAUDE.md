# Consignes pour les agents

## Périmètre du dépôt

Solution .NET 8 composée de `BacktestApp` (interface Avalonia), `DatasetTool`
(outil console), `MarketData.Core` (bibliothèque partagée) et
`TestUnit_DatasetTool` (tests xUnit). Limiter l'exploration et les modifications
au projet concerné et à ses dépendances directes.

## Règles de travail

- Avant toute intervention, lire la section « Checklist permanente » de
  [GIT_WORKFLOW.md](GIT_WORKFLOW.md), puis vérifier `git status --short --branch`,
  la branche active et les modifications locales préexistantes.
- Préserver tout travail existant : ne jamais écraser, annuler ou inclure hors
  périmètre une modification de l'utilisateur.
- Faire des changements atomiques, cohérents, réversibles et limités à la
  demande. Ne pas mêler des fonctionnalités indépendantes.
- Rechercher les tests associés, compiler les projets impactés et exécuter les
  tests ciblés. Étendre la validation si un composant partagé ou critique change.
- Distinguer les échecs préexistants des régressions introduites. Une tâche
  affectée par un échec non résolu n'est pas entièrement validée.
- Ne jamais supprimer, désactiver ou affaiblir un test pour masquer un défaut.
- Lorsqu'un type de production est créé, renommé, déplacé ou supprimé, mettre à
  jour son entrée dans `ARCHITECTURE.md` dans le même changement.
- Ne pas versionner de secret, cache, fichier temporaire ou artefact généré.
- Avant tout commit ou push autorisé, mettre à jour spontanément la documentation
  affectée par le changement (`DEVELOPMENT.md`, `TESTING.md` ou documentation
  fonctionnelle), puis vérifier que comportements, commandes et chiffres ne sont
  pas devenus obsolètes. Cette mise à jour ne nécessite pas une demande séparée.
- Avant tout commit autorisé, contrôler `git diff --stat`, puis les différences
  ciblées, la compilation, les tests et la liste exacte des fichiers indexés.
- Sans autorisation explicite, ne pas committer, pousser, fusionner, rebaser,
  changer/supprimer une branche, modifier un tag ou une version, nettoyer le
  dépôt, forcer une opération ou réécrire l'historique.
- À la fin de chaque intervention, résumer les validations réellement exécutées,
  signaler les limites et proposer un message de commit sans l'exécuter.

## Économie de contexte

Consulter d'abord les statistiques (`git diff --stat`) et l'historique récent ;
ouvrir seulement les différences et fichiers utiles. Ne pas charger tout
l'historique ni tous les tests pour une modification locale.

## Documentation

- [DEVELOPMENT.md](DEVELOPMENT.md) : conventions C# cibles et état de leur
  harmonisation.
- [ARCHITECTURE.md](ARCHITECTURE.md) : règles de conception objet, architecture
  graphique et registre des types de production ajoutés.
- [GIT_WORKFLOW.md](GIT_WORKFLOW.md) : conventions Git, sécurité, checklist et
  stratégie de versionnement proposée.
- [TESTING.md](TESTING.md) : cartographie, commandes, conventions et lacunes de
  la suite de tests.

## Autorisation permanente de commit

Les commits sont autorisés sans demande de confirmation préalable : committer
directement une fois la compilation et les tests ciblés validés, en n'indexant
que les fichiers du périmètre de la tâche. Cette autorisation couvre
uniquement `git commit` ; push, merge, rebase, branches, tags, nettoyage et
réécriture d'historique restent soumis à une autorisation explicite.
