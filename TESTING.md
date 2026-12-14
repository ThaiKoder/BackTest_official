# Tests automatisés

## Principes

La suite xUnit doit être rapide, déterministe et exécutable depuis un clone sans
dataset privé. Chaque test vérifie un comportement observable ou un invariant
métier précis. Ne pas conserver un test sans assertion utile, un test qui
réimplémente l'algorithme de production, ni plusieurs tests qui répètent
exactement le même parcours.

Pour une nouvelle fonctionnalité, couvrir au minimum le cas nominal, les limites
pertinentes, les entrées invalides et la récupération après erreur. Une
correction de bug doit recevoir un test de non-régression qui échoue sans la
correction. Les fichiers, dates, heures et données de marché utilisés par les
tests doivent être synthétiques et maîtrisés.

## Outils et organisation

- Projet : `TestUnit_DatasetTool/DatasetToolTest.csproj`.
- Framework : xUnit 2.5.3 avec `Microsoft.NET.Test.Sdk` 17.8.0.
- Couverture : `coverlet.collector` 6.0.0, format Cobertura.
- `TestInfrastructure/TemporaryBinaryDataset.cs` crée des fichiers binaires
  isolés dans le répertoire temporaire du système et les supprime après chaque
  test.
- Les membres `internal` de `DatasetTool` et `BacktestApp` sont accessibles au
  projet de tests via `InternalsVisibleTo`.

La suite ne dépend pas de `data/bin`, d'un réseau, d'une base de données, d'une
horloge locale ou d'un ordre d'énumération du système de fichiers.

## Matrice de couverture fonctionnelle

| Périmètre | État | Garantie actuelle | Manque principal |
| --- | --- | --- | --- |
| Lecture binaire et mémoire mappée | Couvert | Formats, champs, bornes, corruption, 50 cycles ouverture/navigation/libération puis suppression des fichiers | Pas de mesure par profileur natif ni d'accès concurrent |
| `CandleIndex` / `FileIndex` `Next` et `Previous` | Couvert | Bornes, deltas, curseurs invalides et parcours multi-fichiers dans les deux sens | — |
| Absence de doublons | Couvert | Unicité globale des timestamps, ordre exact et égalité de tous les champs OHLCV/symbole, jusqu’à 21 000 candles autour d’un `Jump` | — |
| Ring buffer de `CandleChartControl.Sequence` | Couvert | Wrap-around, capacité, ordre logique et conservation de tous les champs | — |
| Continuité entre fichiers pendant la navigation | Couvert | Trois fichiers, passages de toutes les frontières dans les deux sens, y compris après `Jump`, absence de perte et de doublon | — |
| `ContinuityChecker` | Couvert | Rapport métier, continuité inter-fichiers/inter-jours, ruptures, symboles et limites | — |
| Fonctionnalités métier directes | Couvert | Conversion, validation, index, sessions, FVG, liquidité, Silver Bullet et navigation | Les futures fonctionnalités doivent ajouter leurs scénarios |
| Appels publics `LoadNext()` / `LoadPrevious()` | Couvert | Aller-retour et restauration exacte de la fenêtre initiale | — |
| Gestionnaires de navigation | Couvert | Fenêtre Avalonia headless, vrais boutons XAML `Previous`, `Rewind`, `Next`, `Jump to date`, reprise bidirectionnelle sans déplacer le centre temporel ni réinitialiser zoom ou axes | — |
| Parcours UI complet | Partiel | Chargement et clics de navigation, y compris une régression de rendu découverte par le test | Pan/zoom et validation visuelle pixel par pixel |

« Couvert » signifie que les invariants listés sont automatisés ; cela ne remplace
pas un profileur mémoire natif ni une recette visuelle complète.

## Cartographie actuelle

### DatasetTool

- `BinaryTests` : lecture exacte des records de 45 octets, ordre, bornes et
  fichiers manquants/corrompus.
- `JsonToBinaryIndexTests` : extraction et validation des dates des noms,
  classement, publication atomique, annulation, lecture, corruption et recherche
  du meilleur intervalle.
- `JsonValidatorTests` : JSONL mixte, CRLF, lignes vides, dernière ligne sans
  saut, timestamps invalides, limites `UInt32` et annulation.
- `ReadCandleTests` : champs obligatoires, ordre libre, valeurs imbriquées
  inconnues, types invalides et distinction entre valeur zéro et champ absent.
- `ParseLongMaybeStringTests` : nombres texte/natifs, bornes `Int64`, overflow et
  tokens incompatibles.
- `ParseIsoToEpochNsTests` : précision nanoseconde, troncature, fuseaux et formats
  invalides.
- `ConvertJsonTests` : conversion complète, doublons, filtrage du contrat,
  rollover trimestriel, remplacement atomique, diagnostic de ligne et annulation.
- `BinaryTimeframeConverterTests` : agrégation OHLCV, trous temporels,
  multi-conversion, doublons inter-fichiers, overflow et timeframes invalides.

### BacktestApp

- `FileIndexTests` et `CandleIndexTests` : format binaire, lecture, accès hors
  limites, fenêtres avant/arrière, deltas incrémentaux et curseurs invalides.
- `SessionHighLowIndicatorTests` : bornes inclusives/exclusives, session dans la
  journée, traversée de minuit, historique précédent/dernier et reset.
- `FvgIndicatorTests` : FVG haussier/baissier, structures invalides, échelle et
  reset.
- `SilverBulletIfvgTargetIndicatorTests` : sweep, premier IFVG, retour dans la
  zone, target, priorité du stop-loss, sweep ambigu et reset.
- `PriceActionCandleSequenceTests` : présence du nouveau preset sans retrait des
  cartes Candle, géométrie OHLC commune, résolution des zones interactives,
  charge utile `N - X` et identifiant d'instance, contrôle spécialisé, quatre
  zones de survol, menu contextuel multi-bougies, fenêtre Apply/Cancel,
  déplacement/zoom, vrai éditeur de `previousCandleCount`, Undo/Redo et refus
  d'une réduction référencée. L'éditeur accepte aussi les valeurs supérieures à
  l'ancienne borne de 20. Les tests couvrent l'attachement d'un filtre booléen
  réutilisable à une bougie et le refus de supprimer cette dépendance. Ils
  couvrent aussi le round-trip du schéma 3, les
  migrations 1/2, la sauvegarde locale puis réouverture et le rejet d'OHLC ou
  d'identifiants invalides.
- `PatternPresetLibraryTests` vérifie les 23 définitions du Pattern Builder,
  les dépendances, les périodes et le parcours Avalonia de création, copie,
  suppression et réouverture avec références temporelles mixtes.
- `PriceActionRuleTests` couvre les dépendances des filtres, les pourcentages,
  la tolérance, le regroupement, OR, NOT, la réouverture, l'annulation et le
  refus de retirer une bougie référencée.
- `PriceActionPreviewTests` vérifie les 23 presets, les moyennes imbriquées,
  les références relatives et globales, les sept comparateurs, les groupes,
  les erreurs numériques et les données manquantes. `PriceActionRuleTests`
  vérifie aussi le résultat affiché après changement de direction.
- `PriceActionGeometryTests` vérifie les contraintes simultanées du corps et des
  mèches, les bougies historiques, les directions, OR, les intervalles étroits,
  les contradictions et les limites du solveur. `PriceActionRuleTests` vérifie
  aussi l'adaptation et le retour aux valeurs configurées après suppression.
  Ces tests nécessitent la bibliothèque native Z3 (testée sur Windows x64).
  Restaurer les dépendances avec `dotnet restore TestUnit_DatasetTool/DatasetToolTest.csproj`
  avant une première exécution avec `--no-restore`.
- `PriceActionDeltaTests` complète `PriceActionGeometryTests` et
  `PriceActionRuleTests` pour les 22 cas de la spécification Delta (§34).
  Vérifier la translation exacte, les variations indépendantes, les proportions,
  les orientations, les écarts imposés et la stabilité après recalcul et zoom.
  Exécuter `dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj -c Release --filter "FullyQualifiedName~PriceActionDeltaTests|FullyQualifiedName~PriceActionGeometryTests|FullyQualifiedName~PriceActionRuleTests"`.
  Pour la recette visuelle, comparer trois bougies Bullish avant et après
  `High(N) < High(N-1)`, puis vérifier l'inclusion, l'englobement, le gap,
  le Doji et le retour à la référence à la suppression. Le mode de test
  headless standard ne valide pas les pixels. Utiliser un rendu Skia effectif.
- §56 — `PriceActionPreviewTests` et `CandleChartNavigationTests` vérifient
  les prix réels, les références relatives, les directions, l’ATR, le bouton
  du Pattern Builder et les coupures de replay sur des fichiers temporaires.
  Exécuter `dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj -c Release --filter "FullyQualifiedName~PriceActionMarket|FullyQualifiedName~MarketPriceAction"`.
- §57 — Exécuter `dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj -c Release --filter FullyQualifiedName~PriceActionHistory`.
  Les tests comparent chaque résultat à une évaluation ponctuelle limitée à la
  même date, modifient une bougie future et vérifient les erreurs, l’annulation,
  la limite du replay et les filtres de la fenêtre d’historique.
- §58 et phase 4 — `PriceActionHorizontalLineTests` vérifie les clics A et B,
  la sélection directe sur les deux bords du corps, le changement de prix seul,
  le rappel du premier ancrage pendant le choix du second,
  le niveau commun, les huit modes de largeur, les dates, les expressions,
  la sauvegarde mixte, le retour arrière, le changement de couleur et l’arrêt
  à la clôture. Les mesures sur 100, 1 000 et 10 000 lignes incluent les
  éléments hors champ et 20 rendus Avalonia en mémoire par volume.
  Exécuter `dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj -c Release --filter FullyQualifiedName~PriceActionHorizontalLine --logger "console;verbosity=detailed"`.
- §58 et phase 3 des rectangles — `PriceActionMarketRectangleTests` couvre
  l’activation, les clôtures, le replay, les décalages en bougies, les dates,
  les corrections, les invalidations indépendantes et la sélection visible.
  Exécuter `dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj -c Release --filter FullyQualifiedName~PriceActionMarketRectangleTests --logger "console;verbosity=detailed"`.
  Le scénario de charge ajoute 100, 1 000 puis 10 000 bougies synthétiques à
  deux patterns. Le premier crée une zone de deux minutes ouverte en prix,
  le second une zone ouverte à droite supprimée à la clôture suivante.
  Les mesures distinguent rejet des entrées partielles, traitement des clôtures,
  enregistrement de 20 rendus Avalonia en mémoire, allocations du fil et
  variation du tas géré. Les temps dépendent de la machine, du JIT et du GC.
  Ils excluent l’affichage matériel et la réception réseau.
- `PriceActionReferenceTests` couvre le §45 avec les douze exemples des §60 à §71.
  Le test applique les expressions au Pattern Builder, réévalue les conditions
  et vérifie sur une échelle commune les quatre coordonnées de chaque bougie.
  Le §68 utilise une tolérance de 0,2. Un autre test parcourt les cinq onglets
  et vérifie l’indépendance des deux zooms et la conservation de la vue.
  Exécuter `dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj -c Release --filter FullyQualifiedName~PriceActionReferenceTests`.
  Pour la recette manuelle, construire le Hammer puis l’Inside Bar dans
  **Conditions**, enregistrer, rouvrir et vérifier les proportions. Ajouter
  `Body > Range`, vérifier le signalement de contradiction, puis retirer cette
  condition et contrôler le retour à la géométrie précédente.
- `CategoriesSurviveRenameReloadAndCopyWithoutChangingPatternDefinitions`
  parcourt les commandes de classement de **Patterns…**, le renommage, les
  noms invalides, le tri, la duplication, le retrait et la relecture du fichier.
- §27.19 — `PriceActionCustomIndicatorTests` couvre le menu commun **Indicateurs**,
  la sélection et la désélection par nom, le retrait par la croix sur le graphique,
  la recherche, la création du catalogue, les brouillons, les entrées
  invalides, les changements sauvegardés et la réouverture (cas 1–7, 13, 17–18).
  Deux graphiques avec des limites de replay distinctes vérifient les clôtures,
  les occurrences, le masquage, le retrait, les couches conservées, les changements
  de style, d’ancrage et de règles et la libération ciblée (cas 8–16 et 19–20).
  Le test de suppression inclut les fenêtres fermées et les références absentes.
  Les tests du menu de l’éditeur et du stockage complètent ces parcours.
  Pour les cas 21–22, inclure les tests historiques et le contrôle des signatures.
  Exécuter `dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj -c Release --filter "FullyQualifiedName~PriceActionCustomIndicatorTests|FullyQualifiedName~PriceActionPatternStorageTests|FullyQualifiedName~PriceActionMarketRectangleTests|FullyQualifiedName~IndicatorManagementTests|FullyQualifiedName~BackTestApp.Indicators" --logger "console;verbosity=detailed"`.
- §27.1–7 et §27.17 — `PriceActionPatternStorageTests` vérifie la reprise des fichiers avec
  catégories et anciens champs d’activation. Le contrôle par réflexion porte sur les
  champs et signatures des contrats, sans analyse du corps des méthodes.
  `PriceActionMarketRectangleTests` vérifie le refus du brouillon, l’activation
  de la version enregistrée, le retrait, l’annulation et la suppression confirmée.
- `PriceActionPatternStorageTests` vérifie la sauvegarde et la relecture depuis
  un dossier temporaire, la séparation du graphe, les presets renommés,
  les références, les versions inconnues et les erreurs de chargement.
  Les parcours Avalonia couvrent aussi les commandes de bibliothèque,
  l'annulation, le rétablissement, la vue et le recalcul depuis les OHLC configurés.
- `PriceActionPatternBuilderTests` : présence et sélection initiale du nouvel
  onglet, unique bougie `N` avec `X = 0` en mode Both, véritable géométrie OHLC
  sans axes ni grille, zoom et déplacements successifs stables sur la nouvelle surface,
  menu contextuel de `N`, validation de `X`, création de `N - X` et conservation
  des identifiants et références temporelles lors des redimensionnements. Ils
  couvrent aussi les modes Both/Bullish/Bearish, leurs couleurs et invariants
  OHLC, le reflow vertical déterministe, le retour à Both, les annotations et la
  sélection de la direction dans les paramètres de la bougie ciblée. Les tests
  de direction et de géométrie appliquent les mêmes paramètres que la fenêtre,
  en conservant les prix configurés avant adaptation. Les tests de
  pointeur vérifient les quatre zones après zoom et déplacement, la référence
  affichée, les événements et les candidats superposés d'une bougie plate.
  Le test Avalonia `SettingsValidateApplyAndCancelForTheClickedCandle` vérifie
  le ciblage de N et N - 1, le rejet de prix incohérents, l'application,
  l'annulation et le clic droit hors bougie dans le Pattern Builder.
- `PriceActionBuilderPhaseTests` couvre aussi la bibliothèque de presets
  mathématiques nommés : création, renommage, duplication de la connexion
  d'expression et refus de suppression tant qu'un consommateur existe.

### MarketData.Core — prévisualisation Price Action

- `CandleSequencePreviewTests` : invariants OHLC, références `BarsAgo`,
  identifiants stables au redimensionnement, reflow déterministe des directions,
  refus de retirer une bougie référencée, retour en Both, extension du domaine
  commun et résolution BodyHigh/BodyLow.
- `BuilderOperatorIndicatorTests` et `CandleMetricsIndicatorTests` vérifient le
  passthrough numérique nommé et le composant dédié appliquant les métriques à
  une bougie explicitement sélectionnée, sans modifier la bougie du contexte ni
  empêcher la mutualisation des métriques courantes. Ils couvrent
  aussi `Sign`, la conversion `30 % → 0,30`, NOT unaire et la propagation des
  erreurs booléennes. Les 23 modèles mathématiques OHLC communs ou historiques
  sont validés comme graphes complets et leur calcul est contrôlé sur des
  bougies connues, y compris les moyennes, tailles relatives, True Range et ATR.
  Les filtres booléens nommés couvrent aussi le passthrough strict, la
  duplication de leur condition et la protection des dépendances.
- `LiquidityLevelsIndicatorTests` : niveaux journaliers, rotations de swings,
  échelle de prix et reset.
- `CandleChartNavigationTests` : buffer circulaire, continuité multi-fichiers,
  absence de doublon, champs complets, reprise après `Jump`, frontières dans les
  deux sens, conservation du centre/zoom et clic sans effet aux bornes. Le mode
  `Rewind` contrôle aussi la ligne verticale seule, continue, bleue et accrochée
  à la même bougie que le libellé de date X. Un test objet vérifie que le passage
  de `Standard` à `Rewind` conserve position, visibilité et bougie survolée,
  puis applique un fond bleu et un texte blanc au libellé X. Il contrôle aussi
  que le voile noir semi-transparent apparaît uniquement à droite en mode
  Rewind et reste absent en mode standard. Trois scénarios de clic vérifient le
  saut à la fin de la bougie précédente dans le même fichier, à travers une
  frontière de fichiers et l'absence de déplacement à la première bougie. Un
  test de `ChartReplayState` et les tests d'intégration confirment que les
  timestamps futurs restent chargés mais ne sont plus affichables.
- `MainWindowNavigationTests` : clics headless sur les vrais boutons XAML de
  navigation, y compris le saut de date, et bascule 1m/3m depuis les boutons du
  graphique avec mise à jour des bougies et du libellé lisible. Un scénario
  contrôle aussi que le dataset et les timeframes restent visibles lorsque les
  réglages sont fermés, que le dataset expose instrument, contrat, nom et
  intervalle (`NQ / NQZ26 (mbo 1s)`), que leur style reste arrondi sans bordure
  décorative et que le readout OHLCV est vertical et aligné à gauche.
  Un clic sur les boutons de timeframe supérieurs vérifie leur génération
  dynamique, leur position après le dataset, leur style identique au sélecteur
  de dataset et la bascule réelle `1m → 3m`.
  Un test de convention instancie aussi les contrôles Avalonia existants
  (`Button`, `ComboBox`, `TextBox`, `NumericUpDown`) et vérifie le rayon global
  ainsi que l'absence de bordure.
  Le dock inférieur vérifie l'ordre `Rewind/Previous/Play/Next`, les clics
  fonctionnels de Previous et Next, la lecture continue `Play/Pause`, la
  désactivation de Next pendant Play, les sélecteurs
  indépendants reprenant le style du dataset, l'état actif de Rewind et
  l'absence des anciens textes
  `TIMEFRAME` et d'aide Settings. Les glyphes Lucide du rewind, du play et du
  calendrier sont également vérifiés. Le bouton Lucide
  `Bug` et son panneau sont testés séparément : seuls `DebugPreviousButton` et
  `DebugNextButton` chargent les fenêtres de fichiers dans les deux sens, y
  compris après un Jump. Les commandes de fenêtre vérifient aussi les composants
  Lucide `Minus`, `Square` et `X`.
- Quatre tests de replay couvrent les rapports entre le pas inférieur et le
  timeframe affiché : égal (une bougie), supérieur (plusieurs bougies), inférieur
  (OHLCV partiel évolutif sans fuite future) et retour Previous sans recentrage.
  Un test headless sélectionne aussi 3 minutes dans la liste inférieure alors que
  le graphique reste en 1 minute, puis vérifie que Next révèle bien trois minutes
  et que deux pas Play réutilisent exactement la même progression.
  Un cinquième scénario traverse une frontière de fichiers avec Next puis
  Previous et vérifie que la bougie exacte est conservée dans les deux sens.
  Deux non-régressions conservent en plus le cutoff exact lors d'une bascule de
  timeframe et maintiennent Play actif lors du changement de timeframe affichée
  ou du pas de replay ; l'avance suivante repart du même timestamp.
- Le parcours `Jump to date` ouvre les vrais contrôles Avalonia `Calendar` et
  `TimePicker`, sélectionne une date et une heure UTC, puis contrôle la présence
  de la première bougie à partir de cet instant. Le cas d'une heure entre deux
  bougies cible la suivante. Une date située dans un trou de l'index est refusée
  sans changer la fenêtre courante.
- `TimeframeConversionWindowTests` : choix multiples, clic réel de conversion et
  blocage sans dataset.
- `CandleChartNavigationTests` vérifie aussi le chargement exact d'un cache 3m.
- La bascule `1m → 5m → 1m` vérifie la conservation exacte du centre, du zoom X,
  de la vue Y et le rapport de largeur temporelle `5:1` entre les bougies.
- Les tests de `ChartCandleWindowPolicy` figent la cible normale de 1 024, la
  limite visible de 6 144, les préchargements de 512 par côté et la capacité de
  7 168. Deux scénarios Avalonia vérifient aussi qu'une timeframe inférieure
  conserve une vue normale devenue exceptionnelle, ramène une vue déjà
  exceptionnelle à 1 024 et plafonne un saut 15m → 1m à 6 144.
- Un test Avalonia headless glisse réellement l'axe X dans les deux sens et
  vérifie l'étirement/compression, l'ancrage temporel et l'absence d'effet sur Y.
- Un test de cadrage initial vérifie géométriquement 1 024 bougies visibles sur
  90 % de la largeur, la dernière bougie à 90 % de l'axe X et des marges de
  15 % au-dessus et au-dessous des extrêmes visibles. Un pic volontairement
  placé hors écran garantit que le reste du buffer n'influence pas l'échelle Y.
  Après une modification artificielle du pan et des deux zooms, le même test
  vérifie que `ResetViewport` restaure exactement le cadrage de démarrage.
- Les tests de fenêtre vérifient que le menu contextuel expose ce recentrage en
  première action, que les boutons supérieurs changent le timeframe affiché,
  que les sélecteurs inférieurs de vitesse et de pas restent indépendants et
  que les icônes de lecture utilisent les glyphes Lucide attendus.
- `ReplayPlaybackControllerTests` vérifie les cadences exactes de `x0.2` à
  `x100`, la réutilisation répétée de Next, l'arrêt automatique en fin de données
  et le rejet des vitesses hors de la plage affichée.
- `ChartAxisLabelRendererTests` impose un rayon arrondi commun aux variantes
  standard, accentuée, neutre, jaune et verte, leur fond issu de l'axe et un
  contraste minimal de 4,5:1 obtenu avec un texte strictement noir ou blanc.
- `CandleChartNavigationTests` verrouille aussi les formats d'axe : jour/date/
  heure UTC sur X et prix Y avec espaces de milliers, virgule et deux décimales.
- `SimulatedOrderOverlayTests` vérifie la conservation exacte du prix fixed-point,
  les types, identifiants et libellés, le style bleu continu, la fermeture ciblée
  et la fermeture globale. Les tests headless vérifient aussi Market fixe au
  dernier prix affiché, Limit au prix exact du clic droit, les commandes du menu,
  le bouton `X`, le déplacement de Limit exclusivement depuis son nom, l'alignement
  du groupe à gauche et la création/déplacement sans doublon des axes jaune et vert
  au prix exact du curseur. Ils couvrent aussi leurs libellés déplaçables, leur
  fermeture individuelle, la suppression en cascade par le `X` parent et la
  recoloration effective des traits issus des géométries Lucide. Une vérification
  dédiée impose au `X` deux diagonales non nulles, contenues dans son bouton, avec
  une épaisseur visible de 3 px.
  La suite vérifie aussi les libellés potentiels `SL -500 USD` et
  `TP +500 USD` pour Market/Limit et Buy/Sell, puis leur recalcul après le
  déplacement d'un axe.
- `SimulatedOrderLifecycleTests` couvre les signes opposés des résultats Buy/Sell,
  les placements SL/TP valides et invalides des deux côtés (égalité comprise),
  leur caractère optionnel, les déclenchements par `H`/`L`, l'état invalide
  lorsque les deux limites sont touchées dans la même bougie, l'encodage compact
  sur un octet signé, ainsi que l'enregistrement
  du résultat lors d'une fermeture manuelle. Les tests d'intégration imposent
  que l'évaluation ait lieu après l'avance positive de `StepReplay`, sur la
  bougie nouvellement révélée : sa mèche déclenche immédiatement un TP Market ou
  un Limit dans le même clic. Le scénario de timeframe inférieur vérifie aussi
  ce comportement sur la première évolution d'une bougie partielle. Ce chemin
  est partagé par Next et Play. Deux non-régressions supplémentaires placent SL
  et TP dans la même bougie HTF affichée : Market et Limit sont évalués sur les
  bougies de la timeframe LTF sélectionnée dans la liste de replay, sans tenir
  compte des extrêmes HTF survenus avant leur création.
  Un scénario symétrique utilise un graphique 5m avec un pas 1h : Market et
  Limit se résolvent chronologiquement sur les agrégats 5m, de sorte qu'un TP
  antérieur au SL reste un TP au lieu de devenir `Invalid` sur l'agrégat 1h.
  Les scénarios Limit vérifient en plus le placement Buy et Sell des deux côtés
  du prix courant, le refus de l'égalité, le non-déclenchement avant franchissement,
  l'activation par `H` pour une ligne au-dessus et par `L` pour une ligne en
  dessous, l'inversion du déclenchement après déplacement à travers le cours,
  leur cycle SL symétrique, le verrouillage du déplacement après activation, le report de
  l'évaluation d'une protection unique à la bougie suivante, le rejet immédiat
  en `Invalid` d'un Limit pending dont la bougie d'activation touche à la fois
  SL et TP, et la distinction entre annulation d'un
  ordre en attente et clôture d'un ordre actif. Un test d'intégration confirme
  aussi l'activation dans le chemin Next/Play et la publication immédiate du
  nouveau récapitulatif après une clôture. Un test de rendu impose que la
  cible du `X` reste dans le graphique lorsque son prix est hors écran.
  Un test headless reproduit enfin le parcours utilisateur complet des deux côtés
  du cours : clic droit, capture du prix puis clic sur l'élément réel `Buy limit`.
- `ContinuityCheckerTests` : rapport de continuité, frontières et limites.
- `JsonDatasetImporterTests` : import d'un dossier multi-fichiers, exclusion des
  JSON annexes, intervalles `1s`/`1m`/personnalisés, Unix nanoseconde, prix
  fixed-point `Int64`, métadonnées et index, dédoublonnage, publication atomique,
  non-écrasement et agrégation d'une base seconde vers la minute.
- `MboJsonDatasetImporterTests` : détection distincte de MBO et OHLCV,
  conservation exacte de chaque champ, table des symboles, contrat NQ actif,
  journée sans transaction, rejet explicite de l'ancien format CSV, corruption
  JSON et fichiers désordonnés. La suite vérifie aussi le marquage partiel quand
  la limite de `metadata.json` est atteinte ou que la taille/le SHA-256 réel ne
  correspond pas à `manifest.json`, ainsi que l'avertissement UI. Le dossier de
  référence `bin/Debug/net8.0/data/mbo` contrôle en plus les tailles et SHA-256
  du manifeste, puis compare après conversion chacun de ses 907 213 événements
  JSON avec chaque enregistrement binaire relu.
- `CumulativeVolumeDeltaTests` couvre le filtrage exclusif des Trades, le rejet
  de Fill/Add/Reset, les côtés B/A/N, les invariants OHLC-volume-delta, les
  intervalles vides, l'indépendance de timeframe et d'instrument, les six modes
  de reset, les quatre fuseaux, les trois politiques de rollover et le refus de
  mélanger MBO avec MBP-10. Les tests comparent les deux schémas, préservent les
  timestamps ISO/Unix à la nanoseconde, lisent un vrai binaire MBO et vérifient
  déduplication, gaps, flags et événements tardifs. Un test de charge traite
  exactement 1 000 000 Trades avec seulement 2 048 empreintes conservées. Une
  non-régression multi-jours garantit aussi qu'un cumul antérieur ne traverse
  aucune frontière de reset pendant une période sans transaction.
- `CvdChartControlTests` vérifie la lecture d'un binaire MBO sans compter les
  Fill, les valeurs OHLC du CVD, le filtrage du contrat physique, le rendu dans
  un panneau redimensionnable et le pan X partagé. Les non-régressions de
  timeframe imposent aussi l'agrégation locale 1 seconde vers 5 minutes, la
  conservation de la série de base et l'absence de nouvelle lecture de source.
  La lecture binaire est testée pour MBO et MBP-10, avec une progression qui doit
  atteindre 100 %. Un test de charge à séquences discontinues vérifie que le
  nombre total d'anomalies reste exact sans conserver plus de 4 096 objets.
  `ChartTimeViewportTests` couvre la notification atomique du pan et le rejet
  d'une échelle invalide.
- Un test de crosshair vérifie que le prix sous la ligne horizontale standard
  utilise l'étiquette Y commune, tout en conservant la couleur et le pointillé
  existants. Le test de composition de `MainWindow` impose que les graphiques
  OHLCV et CVD partagent exactement la même instance de viewport temporel.
- Les tests de `FvgIndicator`, `LiquidityLevelsIndicator`,
  `SessionHighLowIndicator` et `SilverBulletIfvgTargetIndicator` utilisent les
  attributs headless Avalonia : leurs brushes et ressources sont ainsi créés sur
  le dispatcher UI même lorsque le test CVD de charge s'exécute en parallèle.
- `Mbp10DatasetImporterTests` : conservation exacte des dix niveaux et des prix
  nullable, timestamps Unix à la nanoseconde, prix fixed-point, sélection du
  contrat NQ trimestriel actif et bougies 1 seconde. Les scénarios couvrent aussi
  le filtrage par taille du manifeste, les jours incomplets ou absents, le rejet
  atomique d'un SHA-256 invalide, la progression et l'adaptation du nombre de
  workers aux ressources CPU/mémoire. Lorsque
  `D:\main\Documents\Dev\Data\ftp\ftp` existe, un contrôle léger lit également
  son manifeste et une vraie ligne Databento sans parcourir les gros fichiers.
- La conversion NQ compare octet par octet l'import de dossier avec le pipeline
  historique `Program.cs`/`ConvertJson`, y compris lorsque plusieurs contrats et
  un spread partagent le même timestamp. Le rendu teste aussi une vraie échelle
  de prix NQ proche de `30 000 × 10^9`.
- `MainWindowNavigationTests` vérifie aussi la sélection d'un dataset importé
  comme base réelle du graphique; `TimeframeConversionWindowTests` clique sur le
  vrai bouton d'import pour OHLCV, MBO et MBP-10, puis confirme le stockage des
  événements/de la profondeur et la création d'une base graphique sélectionnable.
- `OrderTicketControlTests` vérifie la réutilisation d'un ticket dessiné unique,
  la présélection Buy/Sell, le changement de type Market/Limit, les sorties TP/SL
  et la fermeture. La suite couvre aussi le déplacement par l'en-tête, les
  curseurs contextuels, la saisie des distances en ticks et le refus de valider
  Stop. Le ticket Limit vérifie son champ de prix fixed-point et sa validation.
  `MainWindowNavigationTests` contrôle en complément que les deux
  boutons précèdent les timeframes, ouvrent la même instance et créent l'ordre
  Market existant avec ses axes SL/TP optionnels. Un test métier vérifie les
  quatre directions de prix des sorties Buy/Sell à partir du tick fixed-point.
  Le parcours Limit vérifie la création d'un brouillon non évalué, la
  synchronisation champ/axe dans les deux sens, son annulation sans historique,
  la création et la fermeture synchronisées de SL/TP, la conservation de leurs
  distances lorsque l'entrée bouge, le retour des ticks après déplacement réel
  d'un axe, sa confirmation au prix exact et son activation immédiate au cours
  courant. L'unicité `(ordre parent, type d'axe)` est contrôlée avant et après
  confirmation afin d'interdire tout doublon d'ordre, de SL ou de TP.
- `MainWindowNavigationTests` vérifie que le panneau `WORKSPACE` et son
  séparateur occupent toute la largeur, que le détachement transfère exactement
  la même instance dans une fenêtre appartenant à `MainWindow`, puis que le
  rattachement restaure le panneau et le séparateur dans la grille principale.
  Le test couvre aussi l'appartenance du groupe de contrôles et du graphique à
  une même région dont la ligne de commandes reste fixe à 31 px, les quatre
  lignes seulement de la grille principale, l'onglet `Résumé`, ses compteurs
  récapitulatifs initiaux, le bouton de remise à zéro et la présence de l'onglet
  `Stratégie`, ainsi que l'appartenance du panneau `INDICATORS` au groupe
  graphique/axes et son détachement avec la même coque réutilisable. Le test
  couvre le repli temporaire pendant un ticket
  d'ordre et la restauration du dock à sa fermeture. Les tests de cycle de vie
  vérifient séparément les nombres, pourcentages, la valeur nette SL/TP et le
  redémarrage des compteurs sans suppression de l'historique.
- `IndicatorManagementTests` impose un démarrage sans aucun indicateur, l'icône
  Lucide `ChartNoAxesCombined`, l'ajout et le retrait séparés d'un overlay FVG et
  du CVD, ainsi que l'arrêt complet du panneau lorsque sa liste devient vide.
  Il vérifie aussi la colonne active de huit overlays, sa hauteur maximale, son
  scroll automatique, sa réduction, la réduction du panneau et le détachement
  dans une fenêtre système redimensionnable.
- `StrategyBuilderTests` construit et évalue un arbre racine AND contenant un
  groupe OR nommé et un BETWEEN inclusif. Il vérifie l'instantané immuable, le
  rejet des groupes imbriqués de moins de deux éléments et les quatre frontières
  de BETWEEN. Il couvre aussi les noms automatiques `Imbrication X`, l'édition
  AND/OR de la racine et des groupes, le réordonnancement, le déplacement entre
  groupes, le refus des cycles et le Reset. Le parcours headless ajoute un groupe,
  deux comparaisons puis un BETWEEN par les sélecteurs imbriqués; il impose quatre
  nœuds, deux niveaux visuels, la conversion fixed-point et la création de l'arbre
  attendu. Un test de non-régression envoie un vrai geste pointeur
  `MouseDown → MouseMove → MouseUp` sur une condition sans groupe et vérifie que
  l'ordre du modèle est effectivement modifié. Un test d'intégration `MainWindow`
  vérifie enfin que la stratégie est
  évaluée par le vrai moteur sur la dernière bougie affichée et publiée dans le
  panneau Debug.
- La suppression complète vérifie la double confirmation UI, le retour sur NQ,
  la libération puis la disparition des `.bin`, de l'index et des caches, la
  protection des chemins extérieurs et la conservation du JSON source.

## Commandes

Le socle Price Action se valide de façon ciblée avec :

```powershell
dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj --filter "FullyQualifiedName~PriceAction"
```

Ces tests couvrent les opérateurs, les conversions utilisant le tick de
l'instrument, les combinaisons temporelles entre bougies, la validation des
paramètres, le registre, le typage du graphe, les cycles, la mutualisation,
l'équivalence des chemins historique et incrémental, les 16 métriques OHLC et
les relations d'intervalles. La phase pivots ajoute extrema avec offset,
confirmation retardée, politiques de plateaux, seuils de retournement, identité
stable, invariance par préfixe, relations HH/HL/LH/LL et compositions de sommets
ou creux similaires. La phase mouvements vérifie déplacement, durée,
vitesse/accélération cohérentes, chemin de clôtures, efficacité, sens du
retracement, extension, chevauchement, similarité et sorties optionnelles. La
phase volatilité couvre exclusion/inclusion de la valeur courante, true range
avec gap, unités, lissages, dispersion nulle, reproductibilité après reset et
composition compression/expansion.
La phase temporelle vérifie périodes fixes et précédentes, rétention historique,
sessions overnight, jours fériés, clôtures anticipées, indicateurs composables et
journées locales de 23/25 heures lors des transitions DST américaines.
Le socle niveaux/zones vérifie les sources de génération, les identifiants
stables, les quatre méthodes de centre, l'ancienneté, la largeur anti-chaînage,
les métriques spatiales, les comptes issus des interactions et l'indisponibilité
explicite de ces comptes lorsqu'aucun historique n'est fourni.
La phase géométrique couvre grandes valeurs de timestamps, régressions exactes,
contacts/violations, parallélisme, convergence, intersections, ordre des canaux,
quadratiques, sommet/courbure, symétries et invariance de forme après changement
d'échelle et rééchantillonnage.
La phase interactions couvre le contrat commun aux niveaux, zones, droites et
courbes, l'unicité des transitions, contacts configurables, mèches et clôtures,
profondeur minimale différée, rejets bornés dans le temps, persistance, retour,
réintégration, confirmation provisoire, durées, excursions et composition avec
les métriques de niveaux.
La phase gaps vérifie la distinction ouverture/amplitude, les deux directions,
les bornes propres à chaque définition, les identifiants stables, le seuil
minimal, la persistance simultanée, le remplissage monotone et borné, la durée de
comblement, l'absence de remplissage inféré hors zone et l'équivalence entre
calcul historique et mises à jour incrémentales.
La phase séquences couvre étapes ordonnées et nommées, références accessibles,
instances chevauchantes, événements facultatifs, répétitions, consécutivité,
distance minimale, délai et expiration, priorité simultanée, déduplication,
identifiants reproductibles, reset, horodatages non antidatés et intégration au
catalogue et au graphe.
La phase composites vérifie les trois familles et leurs 40 presets, leur version/documentation, la symétrie partagée, les seuils modifiables
et bornés, l'absence de valeur implicite pour une métrique manquante, l'ordre des
événements, les définitions multiples par concept, le registre extensible et
l'indicateur générique.
Le catalogue visible est aussi contrôlé par signature fonctionnelle complète :
deux presets ne peuvent plus exposer simultanément les mêmes critères,
paramètres, séquence, version et biais. L’alias de retest reste disponible pour la relecture.
Les tests de persistance vérifient qu’un composant retiré ne bloque pas les
autres graphes et que les documents enregistrés restent intacts.
La phase affichage vérifie la position du bouton Price Action à côté du bouton
Indicateurs, l'ouverture singleton d'une fenêtre redimensionnable, la présence
des catalogues atomique et composite, les treize types de rendu, l'ajout, la
modification et la suppression de configurations, l'édition JSON structurée,
la synchronisation avec les adaptateurs du graphique, les filtres d'état et
l'indépendance entre visibilité et calcul. Les tests de navigation et de gestion
des indicateurs existants sont relancés avec ces scénarios.
La phase constructeur vérifie le catalogue des opérateurs sûrs, leur composition
typée, la division par zéro explicite, le rejet des types incompatibles et des
cycles, le round-trip JSON de schéma 1, le refus d'un composant non enregistré,
les commandes de nœuds/connexions/duplication/preview du studio et la publication
réelle d'un label HH après deux sommets confirmés sur une série synthétique.
Les primitives avancées vérifient OHLC et points historiques, sélection par date
UTC ou condition mathématique, rectangle entre deux coins, formule RSI composée
et fenêtres min/max nécessaires au Stoch RSI.
Un graphe FVG trois bougies relie explicitement OHLC, comparaison et rectangle
conditionnel, puis vérifie qu'aucune zone n'est publiée quand le critère est faux.
Les tests du Studio vérifient aussi la restauration de la géométrie visuelle,
la migration du schéma 1, le déplacement avec annulation et les libellés de ports
humains. Une réouverture en culture française avec positions décimales et
connexion protège le parsing invariant des courbes. L'opérateur de comparaison
couvre notamment le choix `NotEqual`.
Le même parcours vérifie les quatre ancres Candle, leur résolution automatique
en Number ou Point et la modification du symbole du comparateur compact.
Un test UI saisit aussi `previousSessions` (`Int32`) et `reversalAmount`
(`Decimal`) afin de garantir que l'éditeur numérique conserve le type déclaré.
Il vérifie également les libellés explicites `Session name` et `Chart label`.
Le renommage d'un nœud est contrôlé dans la liste du graphe, les sélecteurs de
connexions et l'adaptateur déjà attaché au graphique.
La persistance du studio vérifie l'ajout, la mise à jour, la restauration au
démarrage, le reset non destructif et la suppression depuis la bibliothèque des
indicateurs. Le catalogue historique vérifie aussi l'absence des cinq anciennes
entrées de sessions.
Elle vérifie également le renommage immédiat dans la liste active et l'action
`Save as new`, qui conserve deux combinaisons possédant des identifiants distincts
tout en sélectionnant la plus récente pour le prochain démarrage.
Un scénario charge aussi deux combinaisons Price Action simultanément, vérifie
leurs deux entrées actives, en désactive une et contrôle que cette sélection
multiple est conservée dans la bibliothèque.
La compilation XAML garantit que ces choix utilisent le style terminal des
`ToggleButton` sans exposer de contrôle `CheckBox`.
Elle valide aussi les styles du présentateur, de la surface, des sections et de
l'action de suppression du panneau flottant.
La réadaptation de l'affichage vérifie le choix du port rendu, les sorties
`session.zone` et `gap.zone`, la fin temporelle, la longueur en barres, l'identité
stable sans rectangles superposés et la validation de la limite historique.
La phase performances traite 20 000 bougies incrémentalement sous un seuil de
dix secondes, conserve seulement 64 objets configurés et borne la fenêtre du
détecteur de pivots après 50 000 bougies. La phase backtesting rejoue une série
HH à l'identique après reset, puis confirme qu'une correction supprimant le
HH retire aussi son ancien rendu.

Depuis la racine :

```powershell
dotnet build BackTest_official.sln
dotnet test BackTest_official.sln --no-build --logger "console;verbosity=minimal"
```

Tests ciblés par classe ou fonctionnalité :

```powershell
dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj --filter "FullyQualifiedName~JsonValidatorTests"
dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj --filter "FullyQualifiedName~SilverBullet"
```

Couverture :

```powershell
dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj --collect:"XPlat Code Coverage" --results-directory TestResults
```

`TestResults/` est ignoré par Git. La couverture guide l'analyse mais n'est pas
un objectif numérique : une assertion métier forte vaut mieux que plusieurs
tests superficiels.

## État de référence du 12 décembre 2026

- 552 réussis, 0 échoué, 0 ignoré.
- Durée observée : environ quatorze secondes hors compilation.
- Les pourcentages de couverture précédents ne sont plus publiés ici tant qu'un
  nouveau rapport Cobertura n'a pas été généré après l'ajout de l'import JSON et
  de la gestion dynamique des caches.

## Lacunes prioritaires

- Automatiser pan/zoom et les contrôles de fenêtre si ces parcours deviennent
  fonctionnels, puis ajouter au besoin des captures de référence.
- Employer un profileur natif pour mesurer mémoire et handles lors d'un test de
  charge ; la suite actuelle prouve surtout la libération déterministe des fichiers.
- Compléter Silver Bullet lors de l'ajout de nouveaux scénarios métier.
- `DatasetTool/Program.cs` mélange orchestration et expérimentation. Extraire les
  nouvelles règles dans des services testables plutôt que de tester la méthode
  d'entrée console.

Les anciens tests dépendant du dataset local, les tests composites redondants,
le test de constructeur sans comportement et les backtests exploratoires qui
recopiaient la logique de production ont été retirés. Une validation exhaustive
d'un dataset réel peut être conservée comme outil explicite hors de la suite
unitaire, avec un dataset versionné ou fourni par configuration.
