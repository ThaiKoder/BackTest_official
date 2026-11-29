# Conventions de développement

## État actuel

Le dépôt possède désormais un `.editorconfig` commun. Le périmètre de navigation
modifié suit les conventions ci-dessous : API en `PascalCase`, gestion explicite
des ressources et hooks de tests limités à des membres `internal`. La solution
compile sans avertissement.

Le code historique n'a pas été reformaté en masse : quelques fichiers combinent
encore namespaces classiques et file-scoped, blocs expérimentaux ou commentaires
anciens. Les nettoyer avec le composant concerné, dans un changement séparé, afin
de conserver des différences révisables.

## Convention cible pour le nouveau code

- Utiliser quatre espaces, les accolades sur une nouvelle ligne et un type
  principal par fichier lorsque cela reste pratique.
- Préférer les namespaces file-scoped dans les nouveaux fichiers ; ne pas
  convertir un fichier existant uniquement pour le style pendant une correction.
- Utiliser `PascalCase` pour types, propriétés, méthodes, événements et constantes,
  `camelCase` pour paramètres et variables, `_camelCase` pour champs privés.
- Suffixer les méthodes asynchrones par `Async` et propager le
  `CancellationToken` quand l'opération effectue des entrées/sorties.
- Conserver `Nullable` activé et traiter les avertissements sans opérateur `!`
  injustifié.
- Employer `using`/`await using` pour toute ressource `IDisposable`, notamment les
  fichiers et vues mémoire mappées.
- Valider les arguments aux frontières publiques et produire des exceptions
  précises (`ArgumentException`, `InvalidDataException`, `FormatException`).
- Séparer les calculs métier purs de l'UI, du système de fichiers et de `Debug`
  pour permettre des tests déterministes.
- Éviter les méthodes publiques uniquement destinées aux tests. Si une observation
  est nécessaire, préférer un résultat métier immuable ou un membre `internal`
  limité par `InternalsVisibleTo`.
- Supprimer le code mort au lieu de le commenter ; l'historique Git conserve les
  anciennes versions.

## Conventions de tests

- Nommer les tests `Methode_Scenario_ResultatAttendu`.
- Structurer clairement préparation, action et assertions sans commentaires
  cérémoniels lorsque le code est explicite.
- Vérifier le résultat métier complet utile, pas seulement l'absence d'exception
  ou la non-nullité d'un constructeur.
- Utiliser des données synthétiques, des dates UTC fixes et des fichiers
  temporaires. Ne pas dépendre de `data/bin` ou de l'ordre du système de fichiers.
- Couvrir cas nominal, bornes, erreurs et régression. Pour la navigation, vérifier
  ordre, quantité, unicité et tous les champs OHLCV/symbole.
- Consulter [TESTING.md](TESTING.md) pour la matrice de couverture et les commandes.

## Mise en application

- `.editorconfig` centralise encodage, indentation et conventions de nommage.
- Les règles de style restent des suggestions tant que le code historique n'est
  pas nettoyé ; les activer progressivement comme erreurs.
- La CI devra exécuter la compilation et les 130 tests, puis vérifier le format
  sans modifier automatiquement le dépôt.

## Caches de timeframes

- La minute reste la source de vérité dans `data/bin`.
- Le bouton `Convert data` permet de générer plusieurs timeframes en une seule
  lecture : 3, 5, 10, 15 et 30 minutes, 1, 2 et 4 heures, ou 1 jour.
- Les caches sont stockés dans `data/bin/timeframes/<timeframe>` avec le même
  format binaire de 45 octets par bougie et un index local.
- Une bougie agrégée utilise le premier open, le plus haut high, le plus bas low,
  le dernier close et la somme des volumes. Les timestamps sont alignés sur UTC.
- Les trous ne sont pas comblés artificiellement et les doublons aux frontières
  de fichiers sont ignorés.
- Les fichiers `.tmp` sont publiés seulement après une conversion complète ; une
  annulation préserve les caches existants.
- Le sélecteur de timeframe n'affiche que la minute et les caches locaux valides.
