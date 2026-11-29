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
- La CI devra exécuter la compilation et toute la suite de tests, puis vérifier le format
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
- Une bascule de timeframe recharge les bougies autour du timestamp central
  courant et conserve le centre temporel, les secondes par pixel et la vue Y.
  Les largeurs restent proportionnelles au temps : à zoom identique, la cellule
  d'une bougie 5 minutes occupe exactement cinq fois celle d'une bougie 1 minute,
  dans les deux sens, sans recentrage automatique.
- Un glisser horizontal directement sur l'axe X étire ou comprime l'échelle du
  temps. Le timestamp situé sous le point d'ancrage reste fixe, comme avec la
  molette, et la vue Y n'est pas modifiée. Un glisser dans la zone du graphique
  conserve son rôle de déplacement horizontal et vertical.
- `Jump to date` utilise les contrôles Avalonia natifs `Calendar` et `TimePicker`
  (format 24 heures), bornés par la première et la dernière date de l'index
  actif. Après validation, la recherche binaire cible la première bougie UTC à
  partir de la date et de l'heure choisies. Une sélection sans bougie disponible
  ensuite le même jour est refusée sans déplacer le graphique.

## Jeux de données JSON locaux

- `Import JSON` ouvre le sélecteur de dossiers natif. Le dossier peut être situé
  n'importe où sur l'ordinateur et contenir plusieurs journées de données.
- Seuls les fichiers `*.ohlcv-<intervalle>.json` sont convertis. Les fichiers
  annexes tels que `condition.json`, `manifest.json` et `metadata.json` sont
  volontairement ignorés.
- Le format attendu est un objet OHLCV par ligne avec `hd.ts_event`, `open`,
  `high`, `low`, `close` et `volume`; `symbol` est facultatif. Tous les fichiers
  sources restent inchangés.
- L'intervalle est détecté depuis les noms de fichiers puis reste modifiable dans
  l'interface. Il devient la base du dataset et peut être `1s`, `1m`, `5m` ou
  toute autre valeur valide jusqu'à sept jours.
- Le contrat binaire utilise un `Int64` Unix en nanosecondes pour X. Les prix
  OHLC sont conservés comme `Int64` fixed-point pour Y avec une échelle `10^9`;
  aucune conversion en flottant n'intervient pendant l'import ou l'agrégation.
  Le graphique réutilise directement ces timestamps depuis la mémoire mappée et
  ne produit les libellés UTC lisibles (`HH:mm`, date et heure, ou
  `jj/MM/aaaa` au dézoom maximal) qu'au
  moment du rendu. La conversion en pixels reste uniquement une opération UI.
- Pour un dossier dont `metadata.json` déclare `NQ.FUT`, l'import réutilise le
  mode historique de `Program.cs`/`ConvertJson` : le contrat trimestriel actif
  est sélectionné avant le dédoublonnage des timestamps. Les spreads et contrats
  hors trimestre ne peuvent donc pas remplacer une bougie du contrat actif. Le
  mode générique reste utilisé pour les autres instruments.
- Le filtre anti-corruption du graphique accepte les prix fixed-point réalistes
  jusqu'à `1 000 000 × 10^9` et contrôle la cohérence complète de OHLC. L'ancien
  plafond brut `10^13`, trop faible pour NQ, ne doit pas être réintroduit.
- Les imports sont publiés atomiquement sous `data/datasets/<nom>` avec le format
  binaire de 45 octets, un `.bin` par fichier journalier, `_index.bin` et
  `dataset.json`. Un échec ou une annulation
  ne conserve aucun import partiel et un nouvel import n'écrase jamais l'ancien.
- Le sélecteur de dataset de la barre principale permet d'utiliser immédiatement
  l'import comme base du graphique. `Convert data` agrège ensuite cette base vers
  des minutes supérieures uniquement si la cible est divisible par l'intervalle
  source.
- Les timeframes sont saisis dynamiquement et plusieurs cibles peuvent être
  converties ensemble. Les caches sélectionnés peuvent être supprimés depuis la
  même fenêtre; le dataset source et le cache actif sont protégés.
- `Delete local` supprime entièrement le dataset importé sélectionné après une
  double confirmation : fichiers `.bin`, `_index.bin`, manifeste et tous ses
  caches de timeframes. Le graphique revient d'abord sur NQ afin de libérer les
  fichiers mémoire-mappés. Le dataset NQ d'origine et les JSON sources restent
  toujours protégés.
