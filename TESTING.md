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
| Indicator Preset (moteur, presets fournis, trades, fenêtre) | Couvert | Références numériques MMA/SMA/EMA/RSI/Stoch RSI/VWAP/CVD, temps réel = historique sans double comptage, provisoire puis validé, fréquences, cycles, invalides, fenêtres contre calcul brut, réinitialisations et heure d'été, suppression puis reconstruction des presets fournis, extraction MBO/MBP-10 et cache, fenêtre (aperçu, catalogue, sauvegarde, trades), graphique principal (superposition, panneau synchronisé, suivi de la bibliothèque) | Pas de valeurs provisoires distinctes pour la bougie en formation du Replay ; rendu vérifié sans comparaison d'image |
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
- `TradeTapeCacheTests` : extraction des trades (action `T`) des magasins MBP-10
  et MBO avec leur propre disposition, côté agresseur B/A/N conservé, doublons
  retirés, cache écrit à côté de la source et invalidé quand elle change,
  sélection par symbole et intervalle, concaténation ordonnée.
- `TradesDatasetImporterTests` : import de trois jours relu champ par champ dans
  l'ordre source à travers les trois magasins `*.trades.bin`, bougies 1 seconde
  recalculées indépendamment depuis les trades (un fichier par jour, `_index.bin`
  ordonné), prix décimaux et nanounités brutes équivalents, sélection du front NQ
  avec spreads et autre échéance conservés, manifeste (fichiers incomplets ou
  absents ignorés, `IsPartial`, jours `condition.json` non disponibles signalés),
  rejet atomique d'un SHA-256 faux, d'une ligne invalide (fichier et ligne cités),
  d'un chevauchement de journées et d'un `metadata.json` d'un autre schéma,
  détection et refus des dossiers mixtes, refus des magasins tronqués, à en-tête
  corrompu ou sans table de symboles, lecture du cache de trades jour par jour et
  invalidation quand un magasin est remplacé. Lorsque
  `D:\main\Documents\Dev\Data\trade\Nouveau dossier` existe, 1 000 vraies
  lignes Databento sont analysées.
- `TradesDatasetChartTests` : parcours complet d'un dataset trades dans le vrai
  `CandleChartControl` (Avalonia headless) : quatre jours au-delà de la fenêtre de
  7 168 bougies parcourus par Next puis Previous sans perte ni doublon, `Jump` sur
  une frontière de jour puis changement de fichier exact de part et d'autre,
  conversions 1 et 5 minutes identiques à l'agrégation des trades et relues par
  le graphique, CVD classé par côté agresseur (minutes vides à plat), fills
  identiques comptés pareil par bougies, cache de trades et CVD, vrai bouton
  d'import puis sélection du dataset dans `MainWindow` et lecture de toutes ses
  bougies.

### BacktestApp

- `FileIndexTests` et `CandleIndexTests` : format binaire, lecture, accès hors
  limites, fenêtres avant/arrière, deltas incrémentaux et curseurs invalides.
- `SessionHighLowIndicatorTests` : bornes inclusives/exclusives, session dans la
  journée, traversée de minuit, historique précédent/dernier et reset.
- `FvgIndicatorTests` : FVG haussier/baissier, structures invalides, échelle et
  reset.
- `SilverBulletIfvgTargetIndicatorTests` : sweep, premier IFVG, retour dans la
  zone, target, priorité du stop-loss, sweep ambigu et reset.
- `PriceActionStudioTests` vérifie la position du bouton et l’ouverture unique
  de la fenêtre redimensionnable directement sur le canevas relié au graphique.
- `PriceActionCandleSequenceTests` vérifie les quatre cibles OHLC, leurs coordonnées,
  les annotations, le survol, les clics, les valeurs superposées et les actions
  Appliquer et Annuler de la fenêtre des paramètres.
- `PatternPresetLibraryTests` vérifie les 23 définitions du Pattern Builder,
  les dépendances, les périodes et le parcours Avalonia de création, copie,
  suppression et réouverture avec références temporelles mixtes.
- `PatternExpressionSyntaxTests` vérifie l'aller-retour texte ↔ arbre des 23
  presets (même arbre, même valeur avec `PatternPreviewEvaluator`), les
  priorités et parenthèses, les groupes explicites, les littéraux signés, les
  références `N-X`/`E-X` (jamais lues comme une soustraction), les diagnostics
  localisés, les opérateurs Unicode, l'autocomplétion et la validation existante.
- `CandleDirectionRenderingTests` vérifie que Bullish, Bearish et Both partagent
  la même géométrie, que Both utilise `Palette.CandleBoth` (luminance comparable
  au vert et au rouge, distincte du bleu des annotations) et que les points
  d'annotation gardent un liseré sombre lisible sur une bougie bleue.
- `PatternLibraryGalleryTests` vérifie les vignettes de la bibliothèque de
  patterns (bougies enregistrées, couleurs bleue, verte et rouge selon la
  direction, proportions de mèches et de corps des presets mathématiques,
  légende de l'aperçu), la recherche par nom ou catégorie, le pattern
  en cours, la définition illisible signalée, le classement par le menu de
  tuile et le chargement au clavier.
- `PatternExpressionEditorTests` construit `(Avg * 2 + 5) * 6 + N-1.Low` au
  clavier, à la souris sur la grille et sur le graphique, puis l'enregistre ;
  vérifie l'insertion au curseur ou sur la sélection, l'annulation, la barre
  d'outils, chaque caractéristique de N, N-1 et N-5 (haussière et baissière,
  choix Open/Close ou BodyHigh/BodyLow), l'ancre E, l'extension de l'historique,
  la génération des vignettes (une ou plusieurs bougies, moyennes, extrêmes,
  écarts, expressions complexes, preset sans bougie, fenêtre condensée), la
  recherche, les états, le rafraîchissement ciblé et l'enregistrement sans
  modification des 23 presets existants. Le rendu visuel a été contrôlé par
  captures Skia hors dépôt ; ces tests ne comparent pas de pixels.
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
- `PriceActionContinuityTests` vérifie la continuité globale du solveur :
  règle chronologique (une condition ne déplace jamais les bougies antérieures
  à sa plus ancienne bougie, la plus récente s'adapte), bougies intermédiaires
  qui accompagnent `N-5.High < N-10.Low`, bougies bleues suivantes maintenues
  au nouveau niveau, retournement avec `N.Low > N-5.High`, séquences mixtes Both, Bullish
  et Bearish, contraintes croisées, absence de tendance pour des conditions de
  dimensions, FVG conservé, contradiction diagnostiquée, recalculs identiques et
  temps de résolution sur 11 et 31 bougies (scénarios C à G et P).
  `PriceActionLibrarySolverTests` résout deux fois les 118 patterns de
  `Patterns/PriceAction/price-action-workspaces.json` : chacun doit rester vrai,
  garder ses directions et sa définition enregistrée, avec un résultat identique.
  Filtre : `FullyQualifiedName~PriceActionContinuityTests|FullyQualifiedName~PriceActionLibrarySolverTests`.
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
  les corrections, les invalidations indépendantes et la sélection visible, ainsi
  qu’un rectangle à chaque détection quand les niveaux sont inversés ou égaux.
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
  Le §68 utilise une tolérance de 0,2. Le redimensionnement de la fenêtre doit
  conserver le zoom, la position et la séquence du pattern.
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
  un dossier temporaire, l’isolation de la bibliothèque de patterns, les presets renommés,
  les références, les versions inconnues et les erreurs de chargement.
  Les parcours Avalonia couvrent aussi les commandes de bibliothèque,
  l'annulation, le rétablissement, la vue et le recalcul depuis les OHLC configurés.
- `PriceActionOccurrenceLimitTests` vérifie la limite d’occurrences affichées :
  décompte par occurrence avec plusieurs rectangles et lignes, FIFO chronologique,
  indépendance entre patterns, mode illimité, hausse/baisse de la limite sans
  recalcul, replay avec retour arrière, recalcul sans doublon, détections
  inchangées, persistance (anciens fichiers illimités, valeur nulle refusée),
  rendu réel du graphique et champs du sélecteur, et un pattern sans dessin
  détecté, limité, listé au catalogue et chargé comme indicateur (scénario A).
  Exécuter `dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj -c Release --filter FullyQualifiedName~PriceActionOccurrenceLimitTests`.
- `PriceActionPatternBuilderTests` vérifie l’accès direct au canevas,
  une seule bougie `N` avec `X = 0` en mode Both, la géométrie OHLC
  sans axes ni grille, zoom et déplacements successifs stables sur la nouvelle surface,
  menu contextuel de `N`, validation de `X`, création de `N - X` et conservation
  des identifiants et références temporelles lors des redimensionnements. Ils
  couvrent aussi les modes Both/Bullish/Bearish, leurs couleurs (bleu pour
  Both, vert pour Bullish, rouge pour Bearish) et invariants
  OHLC, le reflow vertical déterministe, le retour à Both, les annotations et la
  sélection de la direction dans les paramètres de la bougie ciblée. Les tests
  de direction et de géométrie appliquent les mêmes paramètres que la fenêtre,
  en conservant les prix configurés avant adaptation. Les tests de
  pointeur vérifient les quatre zones après zoom et déplacement, la référence
  affichée, les événements et les candidats superposés d'une bougie plate.
  Le test Avalonia `SettingsValidateApplyAndCancelForTheClickedCandle` vérifie
  le ciblage de N et N - 1, le rejet de prix incohérents, l'application,
  l'annulation et le clic droit hors bougie dans le Pattern Builder.

- `WindowManagerTests` vérifient le système de fenêtres : ouverture immédiate et
  non modale, parent issu de la fenêtre appelante et non du focus, hiérarchie à
  plusieurs niveaux, fermeture récursive limitée à la branche, fermeture
  complète depuis la racine, refus d'ouverture depuis une fenêtre fermée, en
  cours de fermeture ou détachée, unicité par clé, nettoyage idempotent et
  fermeture depuis un autre thread. Ils contrôlent aussi l'exécution hors thread
  UI, l'annulation des tâches à la fermeture, la file d'une tâche à la fois par
  fenêtre sans blocage entre fenêtres, la réactivité du thread UI et d'une
  fenêtre sœur pendant un calcul lourd (seuil généreux de 200 ms) et le
  confinement d'une exception. Deux parcours du Pattern Builder vérifient qu'un
  résultat calculé sur une révision dépassée est ignoré et que les éditeurs liés
  au document se ferment lors d'une annulation.

### BacktestApp — Indicator Preset

Dossier `TestUnit_DatasetTool/BackTestApp/IndicatorPresets`, marché synthétique
déterministe `IndicatorTestMarket` (trades puis bougies d'une minute, minutes
sans trade, côté inconnu, passage de session Globex).

- `IndicatorPresetReferenceTests` : presets fournis déclaratifs et compilés par
  le moteur générique ; MMA, SMA, EMA, RSI (dont série plate = 50), Stochastic
  RSI, VWAP et bandes avec réinitialisation de session, VWAP sans trades
  (avertissement), CVD (côté réel, volume inconnu à part, bougies génériques) ;
  temps réel identique à l'historique (tolérance 0) et RSI provisoire.
- `IndicatorEngineTests` : compositions de la spécification
  (`RSI(CVD(Session), 14)`, etc.), mélange de fréquences refusé, formules
  invalides positionnées, récursion par `PREV` et cycles, division par zéro,
  `NZ`, `IS_VALID`, logique à trois valeurs, fenêtres glissantes contre calcul
  brut avec invalides, cumuls et réinitialisations, calendrier et heure d'été,
  mutualisation, paramètres typés, suppression puis reconstruction des presets
  fournis, renommage, restauration, persistance, pont Math Preset, coloration et
  complétion, performance (plus de 900 000 trades en moins de 10 s).
- `IndicatorPresetWindowTests` : aperçu avec panneau, dernier résultat valide
  conservé pendant une formule invalide, catalogue (catégories, recherche,
  tuiles indisponibles, insertion au curseur), suppression et rajout des presets
  par défaut depuis la fenêtre, création et sauvegarde d'un indicateur
  personnalisé, lecture des trades d'un magasin MBP-10 de dataset pour le CVD,
  rendu de tous les types de tracé, ouverture unique depuis la barre principale.
- `IndicatorPresetChartTests` : instance du graphique principal égale au moteur
  et sans cumul d'un passage à l'autre, trades utilisés seulement sur les jours
  couverts (jours manquants invalides et demandés une seule fois), ajout depuis
  la fenêtre principale (superposition, panneau partageant le viewport du
  graphique, suivi d'une modification de la bibliothèque, retrait), bouton
  « Ajouter au graphique principal » de l'éditeur.

### MarketData.Core — prévisualisation Price Action

- `CandleSequencePreviewTests` : invariants OHLC, références `BarsAgo`,
  identifiants stables au redimensionnement, reflow déterministe des directions,
  refus de retirer une bougie référencée, retour en Both, extension du domaine
  commun et résolution BodyHigh/BodyLow.
- `LiquidityLevelsIndicatorTests` : niveaux journaliers, rotations de swings,
  échelle de prix et reset.
- `CandleChartNavigationTests` : buffer circulaire, continuité multi-fichiers,
  absence de doublon, champs complets, reprise après `Jump`, frontières dans les
  deux sens, conservation du centre/zoom et clic sans effet aux bornes.
  `CenterOnTimestamp` (« Voir sur le graphique ») charge l'historique hors de la
  fenêtre sans déplacer le curseur Replay, recale l'échelle des prix, refuse un
  instant postérieur au curseur, et le pas Replay suivant recharge la fenêtre
  autour du curseur. Le mode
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
  vrai bouton d'import pour OHLCV, MBO et MBP-10 (trades : `TradesDatasetChartTests`), puis confirme le stockage des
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
- `ManualDrawingControllerTests` et `CandleSnapResolverTests` valident sans
  interface la création en deux points, les orientations, l'annulation, le
  hit-testing (segment, tolérance, épaisseur, priorité, points de contrôle), le
  déplacement des extrémités, les styles, la suppression protégée, l'isolation par
  contexte, le suivi de CTRL gauche/droite et l'accroche aux niveaux High, Low,
  BodyHigh et BodyLow (haussière, baissière, Doji, sans mèche, limite du Replay).
  `ManualLineChartTests` pilote un vrai `CandleChartControl` en headless : deux
  clics, positionnement libre, accroche CTRL exacte, bascule de CTRL sans
  mouvement de souris, déplacement avec CTRL, annulation par clic droit (sans menu
  contextuel) et Échap, axes ignorés, sélection, Suppr (hors champ de saisie), menu
  contextuel, stabilité après zoom/pan/Replay et rendu sans exception.
  `ManualDrawingCompatibilityTests` couvre l'indépendance vis-à-vis des patterns
  (limite d'occurrences, nouvelles occurrences par avancement du Replay, retrait du
  pattern, suppression réciproque), le changement de timeframe et de dataset
  pendant un dessin ou un déplacement, CTRL gauche et droite simultanés, la perte
  de focus réelle de la fenêtre, et l'absence d'interception des raccourcis CTRL.
  `ManualRectangleTests` (modèle et contrôleur) et `ManualRectangleChartTests`
  (headless, via `TestInfrastructure/ManualDrawingHarness`) couvrent le Rectangle :
  quatre orientations, aperçu dynamique, annulation, rectangle nul refusé, coin
  glissé avec coin opposé fixe et franchissement, accroche CTRL sur chaque coin,
  bascule de CTRL sans mouvement, limite du Replay, sélection bord/intérieur,
  ligne dans un rectangle, menu (contour, fond, opacité, texte), Suppr hors champ
  de saisie, stabilité zoom/pan/Replay et rendu sans exception.
  `ManualRiskRewardTests` (modèle, sans interface, plus hit-test et disposition du
  libellé) et `ManualRiskRewardChartTests` (headless) couvrent le RR : création à un
  clic à 25 ticks et ratio 1:1, aperçu, annulation, tick invalide, quatre coins avec
  la souris, entrée par point central ou ligne, cadenas (capture du ratio exact,
  1:1, 1:2, 1:2.5, 1:3, ratio inférieur à 1, rattrapage de cotation sans dérive sur
  de nombreux déplacements), changement de direction, valorisation NQ/MNQ/ES/GC,
  quantité, valeur de tick absente, libellé, menu, Suppr, accroche CTRL (création,
  coin verrouillé, correction non annoncée comme exacte), Replay et rendu sans
  exception. Les tests sur MNQ, ES et GC utilisent des `FuturesInstrument` de test :
  l'application ne connaît que NQ.
  `ManualFibonacciTests` (modèle, contrôleur et sérialisation, sans interface) et
  `ManualFibonacciChartTests` (headless) couvrent le Fibonacci : niveaux par défaut,
  prix des niveaux en haussier, baissier et inversé (ratios négatifs et supérieurs à
  1), recalcul au déplacement d'un ancrage, libellés et leur cache, décimales de
  l'instrument, ordre des niveaux actifs, saisie de ratio, hit-test (niveaux,
  prolongement, ligne de tendance, fond), plusieurs Fibonacci, aperçu, plages nulles
  refusées, verrouillage, géométrie dégénérée restaurée, modification ciblée,
  aller-retour JSON et rejets ; à la souris : création dans les deux sens avec
  correspondance pixel, zoom et défilement, glissement d'un ancrage et du corps,
  menu (niveaux, réglages globaux, verrouillage), Échap, clic droit, Suppr et rendu
  sans exception.
  `ManualObjectMoveTests` vérifie le déplacement de l'objet entier pour Ligne,
  Rectangle, RR et Fibonacci (translation exacte, annulation, tick, souris réelle,
  clic simple sans effet, absence d'accroche).
  `ManualObjectColorPickerTests` vérifie que le thème de l'application fournit
  un modèle au `ColorView` du choix de couleur « Custom… ». Sans le `StyleInclude`
  du paquet `Avalonia.Controls.ColorPicker`, la fenêtre s'ouvrait vide.
  `DrawingToolsBarTests` vérifie la position et l'état des quatre boutons. Le
  rendu réel Skia, le curseur et les menus ne sont pas observés par ces tests.
- `StrategyExpressionTests` (sans interface) couvre les expressions typées du
  Strategy Builder : fenêtre 09:30–11:00 New York avant et après le passage à l'heure
  d'été américaine, écart Paris/New York entre les deux changements d'heure, date et
  jour de la semaine selon le fuseau, fuseau explicite obligatoire et mélange refusé,
  types prix/instant/durée, durées entre événements, horloge simulée, bougie future
  refusée, historique insuffisant classé indisponible, presets réutilisés, sources
  de l'instrument, logique à trois valeurs, erreurs numériques et libellés.
  `StrategyEvaluationTests` couvre les modes d'évaluation : fenêtre horaire vraie dès
  l'ouverture de 09:30, pattern temporel sans OHLC ni bougie, lectures de N refusées à
  l'ouverture (High, Close, presets Body/ATR, moyenne incluant N, CloseTime) et rendues
  indisponibles à l'exécution, analyse des presets ancrés, bougie précédente non
  clôturée refusée, détecteur de pattern identique à la détection du graphique,
  sans dessin, déterministe, avec rang des horodatages égaux, refus à l'ouverture,
  état déjà vrai au démarrage, réarmement d'un état sur deux séances, événement ni
  rétroactif ni réutilisé, recul du registre d'événements et blocs de conditions.
  `StrategyRectangleTests` utilise de vrais rectangles produits par le moteur de
  Price Action Studio : caractéristiques, deux dessins d'une occurrence, conditions
  sur l'axe des prix (intérieur, extérieur, bougie entière, intersection, au-dessus,
  en dessous), sur l'axe du temps (avant, pendant, après, durées, intervalles des
  bougies), combinaison des axes, états capturé et actuel, borne ouverte ou en
  attente, absence d'occurrence, ancienne occurrence lisible malgré une limite
  d'affichage et validation des références.
  `StrategyLineTests` vérifie la géométrie (horizontale, ascendante, descendante,
  points inversés, verticale, prolongements, côtés ouverts) puis de vraies lignes de
  pattern : caractéristiques, `PriceAt` borné ou prolongé, clôture et ouverture
  au-dessus ou en dessous, franchissements du corps, mèche au-dessus, franchissement
  entre deux clôtures, distance, refus d'un rectangle et typage.
  `StrategyReferenceTests` vérifie qu'une étape garde son occurrence quand une plus
  récente apparaît, l'état capturé à la validation face à l'état actuel, les prix
  attachés à la bougie de l'occurrence, l'instant de validation, les liaisons
  absentes, futures ou incohérentes, le recul du flux identique à un flux recalculé
  et le diagnostic des références (pattern, dessin, forme, ordre des étapes).
  `StrategyRunnerTests` vérifie le moteur séquentiel : attente non enregistrée,
  cascade au même instant, pattern horaire en fuseau New York explicite, événements
  de pattern jamais rétroactifs mais valables à la clôture d'activation,
  invalidation et réarmement d'un état, délais en bougies, durée et date, étape
  persistante, priorité en cas de conflit, donnée indisponible et erreur sans
  invalidation, mode ouverture, front d'un événement de condition, recul identique
  à un recalcul puis reprise déterministe, et refus d'une stratégie diagnostiquée.
  `StrategyPositionTests` vérifie l'entrée au marché à l'ouverture suivante, le TP à
  2 R et son PnL, le SL avec quantité, SL et TP dans la même bougie (ambigu, sans
  PnL), la vente, les refus (côté, RR minimum, SL indisponible, gap), l'ordre limite
  exécuté puis expiré, l'absence de nouvelle tentative pendant une position, le recul
  identique et le diagnostic, la duplication et l'enregistrement du plan.
  `StrategyReplaySessionTests` vérifie le préchauffage sans tentative, le suivi en
  avant, le recul du Replay et la reprise identique à une exécution continue ;
  `StrategyReplayIntegrationTests` lance une stratégie depuis l'onglet dans la vraie
  fenêtre, avance et recule le Replay par ses boutons et vérifie le calque du graphique ;
  il ajoute aussi une stratégie enregistrée comme indicateur (liste active, calque,
  duplication, retrait). `StrategyChartIndicatorsTests` vérifie qu'un indicateur de
  stratégie sans position parcourt l'historique comme un suivi bougie par bougie,
  donne les tentatives du backtest visuel et recule avec le Replay ; la limite
  d'occurrences garde des tentatives entières sans les modifier ; persistance,
  duplication, oubli avec la stratégie supprimée, diagnostic d'une stratégie
  incomplète et refus d'un brouillon ou d'une construction définie comme pattern.
  `StrategyFastBacktestTests` compare sur 1 500 bougies (pattern, retour en zone,
  invalidation, position) le backtest rapide au backtest visuel avancé bougie par
  bougie : tentatives et statistiques identiques ; refus d'une bougie en formation et
  annulation. Le test d'intégration lance aussi le backtest rapide depuis l'onglet
  et vérifie que le fichier lu jusqu'au curseur égale l'historique clôturé affiché.
  `StrategyStatisticsTests` vérifie les quatre résultats principaux, l'entonnoir, les
  motifs d'échec et les statistiques financières (ordre de sortie, drawdown, profit
  factor, espérance, RR moyen, cas vides).
  `StrategyResultStoreTests` vérifie l'aller-retour des résultats (références sans
  géométrie), l'obsolescence (stratégie, pattern modifié ou supprimé, filtres ignorés),
  la suppression et le refus d'un schéma inconnu.
  `StrategyDocumentTests` vérifie une stratégie séquentielle valide, le diagnostic
  sans réparation après déplacement ou suppression d'étape, les patterns, dessins,
  modes et délais invalides, la duplication avec nouveaux identifiants, l'aller-retour
  JSON complet et atomique du stockage, le refus des fichiers corrompus et la
  conversion d'heures locales à fuseau explicite (heure inexistante ou ambiguë refusée).
  Exécuter `dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj --filter FullyQualifiedName~BackTestApp.Strategy`.
- `IndicatorManagementTests` impose un démarrage sans aucun indicateur, l'icône
  Lucide `ChartNoAxesCombined`, l'ajout et le retrait séparés d'un overlay FVG et
  du CVD, ainsi que l'arrêt complet du panneau lorsque sa liste devient vide.
  Il vérifie aussi la colonne active de huit overlays, sa hauteur maximale, son
  scroll automatique, sa réduction, la réduction du panneau et le détachement
  dans une fenêtre système redimensionnable.
- `StrategyBuilderWindowTests` (headless) vérifie la coque minimaliste : fenêtre
  unique dont la barre de titre porte la barre de la vue, rendue à la fermeture,
  et réouverture avec le travail en cours (modifications, éditeur, mode) ;
  nouvelle construction non modifiée et sans historique à chaque ouverture ; modes
  Graphique et Manuel sur le même document, la même sélection et le même
  historique, graphique occupant la largeur, détails des cartes à la demande ;
  éditeurs dans le panneau latéral (graphique visible, retour de la comparaison
  à l'étape, aucune édition remplacée, Échap) ; indicateur d'anomalies et
  blocage de l'exécution ; recherche du sélecteur et, avec des modifications non
  enregistrées, choix Enregistrer / Abandonner / Annuler avant de changer de
  construction ou d'en créer une (seule « Nouvelle construction », sans « Nouvelle
  stratégie ») ; outils contextuels désactivés avec leur motif ;
  journal à la demande. `StrategyScenarioViewTests` couvre aussi les clics droits
  sur la zone RR et sur le vide (actions exactes, cadrage et affichage restés
  dans la barre d'outils), et `StrategyReplayIntegrationTests` ouvre la
  fenêtre par le bouton du graphique principal.
- `StrategyBuilderViewTests` pilote le Strategy Builder en headless par ses vrais
  boutons (glisser-déposer des cartes en mode Manuel) : création, ajout de deux étapes avec comparaison, réordonnancement,
  enregistrement, rechargement par une nouvelle vue, modification annulée,
  duplication, suppression d'étape et suppression confirmée d'une stratégie ;
  étape à pattern déclencheur issue de la bibliothèque, diagnostic après
  suppression du pattern sans réécriture de la référence ; refus explicite d'une
  comparaison mal typée ;
  configuration, refus et retrait de la position ; journal d'une exécution
  (statistiques, sélection, navigation vers le graphique, filtres) ; résultats et
  filtres conservés après réouverture, obsolescence signalée, suppression des résultats ;
  backtest rapide hors thread d'interface, résultats enregistrés identiques à
  l'exécution visuelle, marqueurs remplacés par une nouvelle exécution visuelle.
- `StrategyScenarioTests` (sans interface) couvre le scénario commun X/Y du
  Strategy Builder : placement des étapes sur un seul axe temps avec leurs propres
  timeframes (fenêtre horaire qui contient les suivantes), échelle de prix commune
  et stratégie inchangée par la disposition, ajustements d'alignement à quatre
  Deltas sur Bullish, Bearish et Both (OHLC toujours valides),
  lien inter-étapes qui suit la translation, expression complexe, rectangles des
  patterns et liens `ObjectField`, plan de position illustré en RR (long et court,
  mêmes niveaux que `ManualRiskReward.FromLevels`), `StrategyCondition.And` sans
  changement de sens, duplication d'étape, série synthétique réagrégée exécutée
  par le vrai `StrategyRunner`, stockage séparé de la disposition, lecture d'une
  disposition de l'ancien aperçu (placement conservé, retouches, verrou et
  bougies illustratives ignorés puis absents de la sauvegarde suivante) ; alignement
  automatique (plus petite translation de l'étape la plus tardive, Delta ciblé
  quand la translation ne suffit pas, bougie de contexte d'une étape à pattern
  seule retouchée, première branche d'un OU, comparaisons de trois étapes
  résolues ensemble en déplaçant une étape
  qui ne porte aucune comparaison) et test
  de performance (30 étapes construites et alignées sous 2 s).
- `PriceActionCompatibilityTests` relit une stratégie écrite au format antérieur
  (littéral) : type stratégie, réécriture octet pour octet, empreinte de résultats
  inchangée, exécution identique, passage par le magasin ; charge les 118 patterns
  versionnés et vérifie qu'ils sont tous proposés comme indicateurs.
- `StrategyConstructionTests` (sans interface) couvre la construction libre de la
  refonte : objets de bougies sans étape sauvegardés et restaurés incomplets,
  document sans espace de travail inchangé et empreinte indépendante de l'espace
  de travail ; sélection simple, Ctrl, rectangle, effacement, groupe entier puis
  composants après y être entré, types mélangés, capacités et descripteur
  remplacé ; « Créer un pattern » (regrouper, enregistrer, les deux, aucun),
  réunion de deux objets (identités, décalages depuis N, termes relatifs) et
  dissociation qui les restitue à l'identique, dissociation refusée par une
  condition à cheval, regroupements incompatibles et références circulaires ;
  « Créer une étape » sans stratégie ni condition inventée, insertion après une
  étape, étape issue de plusieurs objets puis dissociée ; refus de dissocier une
  étape lue ou porteuse de conditions ; « Créer une stratégie » (quatre cas, ordre
  d'exécution, preset indépendant diagnostiqué), dépendance manquante nommée,
  refusée puis incluse explicitement, comparaison et position ; objets libres
  structurés seulement sur choix explicite ; duplication de groupes (références
  internes remappées) ; suppression (références signalées, jamais réécrites) ;
  inversion des opérandes et structure ET/OU/NON conservée ; `PublishGroup`
  (groupe pattern ou stratégie enregistré plus tard comme preset indépendant,
  construction inchangée, stratégie non exécutable refusée) ; constructions
  enregistrées à part des presets de stratégies, migrées une seule fois depuis
  `strategies.json` (laissé intact), jamais recopiées depuis des presets publiés
  ensuite, rien d'écrit si la bibliothèque est illisible.
- Les tests `LineTool_` de `StrategyFreeConstructionViewTests` vérifient le tracé
  horizontal sur une ou plusieurs bougies, le prix dynamique de A, la modification
  du prix seul, la conservation de l’identifiant, le passage entre les deux outils
  de dessin, l’historique et la sauvegarde dans la construction.
- Les tests `RectangleTool_` de `StrategyFreeConstructionViewTests` vérifient les
  ancrages graphiques par clic et glissement, les diagonales dans les deux sens
  sur trois bougies, les bords verticaux et horizontaux, le rejet d’un point
  répété et l’absence de création implicite, le choix du propriétaire, le
  brouillon, les bornes invalides, les dimensions en bougies et ticks, la
  persistance locale, l’historique et la protection d’un dessin lu par un SL.
- `Drawing_ClickOpensItsPanel_AndSettingsPopupHoldsAppearanceExtensionsAndInvalidation`
  (même classe) vérifie qu’un clic sur un dessin ouvre son panneau sans liste de
  sélection, et que « Paramètres » (clic droit) ouvre l’apparence, les prolongements
  et l’invalidation dans un popup, avec « Annuler » et « Appliquer ».
- Les tests `ALoadedPattern_`, `AnotherPatternOrStrategyOfTheSameName_` et `Save_` de la
  même classe vérifient qu’« Enregistrer » met à jour le pattern chargé (aussi après
  réouverture et depuis une étape), que le remplacement d’un homonyme ou d’un pattern
  modifié ailleurs est demandé, et que les éditions en cours ne sont pas perdues.
  `ALoadedPattern_ChangedThenSaved_UpdatesTheSameDefinition`
  (`PriceActionPatternStorageTests`) vérifie le même parcours dans Price Action Studio.
- `CandleChartNavigationTests` couvre « Tester sur le marché » du Strategy Builder :
  détections sous le curseur du Replay, navigation, bougie parcourue conservée,
  mise à jour à chaque changement du pattern, arrêt de l'outil.
- `CandleTimingTests` couvre le moteur des contraintes temporelles sur des séries
  déterministes : heure, date, relations avant / après, changements de jour, de mois
  et d'année, heure d'été, fuseaux, séances de nuit, fermetures, bougie manquante,
  timeframes, conditions, dessins, références entre étapes, Replay, backtest,
  persistance, duplication, regroupement et presets.
- `StrategyTimingViewTests` (headless) couvre la famille d'outils graphiques
  (ouverture, fermetures, outil actif, ajout d'un outil), les champs temporels selon
  le mode, les indications du graphique et leur clic, la référence choisie sur le
  graphique, la synchronisation Graphique / Manuel, Annuler / Rétablir, la
  sauvegarde et l'absence de sélecteur de direction dans les paramètres.
- `StrategyFreeConstructionViewTests` (Avalonia headless) couvre la construction
  libre dans la vue : proportions de mèches et de corps des bougies vertes
  et rouges reprises des presets mathématiques, sans modifier le pattern ; objets de bougies libres dessinés sans étape, édités par les
  commandes du Pattern Builder, comparaison entre leurs caractéristiques versée
  dans les conditions de leur pattern puis annulée ; sélection par clic, Ctrl+clic,
  fond et rectangle, barre contextuelle et commandes activées selon les capacités,
  aux styles partagés de la charte (`menu-surface`, `menu-item`, `danger`,
  `popup-error`, fond `Color.Surface.Elevated`) ;
  popup « Créer un pattern » dont la validation reste désactivée sans choix,
  regroupement avec contour sur le graphique puis annulation ; preset seul publié
  sans modifier la construction ; « Créer une étape » depuis un objet, comparaison
  objet libre / étape refusée, preset de stratégie indépendant ; « une étape par
  objet » explicite ; preset de stratégie absent du sélecteur de constructions ;
  dupliquer, dissocier et supprimer depuis la barre, avec annulation ; menu d'un
  groupe sélectionné (actions exactes, enregistrement dans les presets sans
  modifier la construction, groupe stratégie publié), entrée dans le groupe ;
  menu d'un objet libre et champ numérique des bougies précédentes ; mode Manuel
  qui montre objets libres et groupes du même document (dissocier, créer une
  étape depuis une carte, effet immédiat sur le graphique, annulation).
- `StrategyLocalPatternTests` vérifie qu'une stratégie ancienne garde son fichier
  (ni `localPatterns` ni `construction`) et reste une stratégie ; qu'un pattern
  local est détecté exactement comme le même pattern enregistré, persiste dans
  `strategies.json` sans atteindre la bibliothèque ; qu'un pattern local illisible
  est diagnostiqué et jamais exécuté ; le nettoyage des patterns locaux inutilisés
  et les références d'occurrence vers un pattern local (diagnostic et scénario).
  `StrategyConstructionViewTests` (headless) crée une construction (objet libre N
  Both sélectionné, aucune étape ni « Nouvelle stratégie »), en fait une étape,
  change directions et bougies historiques par les méthodes et par
  la barre flottante de la bougie, annule ;
  enregistre la construction sans publier aucun preset, publie sur demande le
  pattern puis un preset de stratégie, vérifie qu'enregistrer la construction ne
  les modifie plus et que republier met à jour le même preset, refuse de publier
  une construction non exécutable (enregistrée quand même), rend local un pattern
  enregistré (références suivies) et le republie sous un autre nom. Il ouvre aussi par le vrai menu de bougie les
  fenêtres du Pattern Builder (nombre de bougies précédentes sur N seulement,
  Paramètres avec direction et prix, règle `≈` avec tolérance validée puis
  appliquée), ajoute aux indicateurs le preset de stratégie publié (refusé avant
  publication), crée une étape bougies, la
  duplique avec son propre pattern local et retire le pattern d'une étape
  supprimée. « Presets mathématiques » et « Patterns… » ouvrent les fenêtres de
  Price Action Studio (activées et non dupliquées) : un preset enregistré
  s'applique au pattern local et s'annule ; « Presets mathématiques » s'ouvre
  aussi sur une étape à pattern enregistré (rendu local, annulable) et sans
  stratégie (construction démarrée) ; le pattern ouvert devient une copie
  locale de l'étape sans modifier l'original. Une comparaison cliquée entre deux bougies du pattern local devient
  une condition du pattern (les bougies s'adaptent, la plus ancienne reste en
  place, Annuler la retire) ; en invalidation, elle reste une comparaison de
  l'étape. Une nouvelle construction ouverte après une stratégie lointaine est
  recadrée sur sa bougie N sans « Tout afficher », et l'enregistrement garde la
  caméra. Le numéro d'une bougie modifiée (direction) change de couleur.
  `StrategyReplayIntegrationTests` vérifie dans la vraie fenêtre qu'une
  construction définie comme pattern s'ajoute aux indicateurs du graphique.
- `StrategyScenarioViewTests` (headless) pilote le graphique par de vrais
  événements souris : glisser un en-tête ne change que la disposition (ordre et
  conditions identiques), Annuler/Rétablir, disposition enregistrée, rechargée et
  supprimée avec la stratégie ; glisser une bougie ne la retouche plus et les
  commandes de l'ancien aperçu ont disparu des menus ; comparaison par deux clics et sélecteur compact (tous les opérateurs, relation observée présélectionnée, rôle) ajoutée en ET
  à l'étape la plus tardive ; refus d'une bougie d'étape sans pattern ; menu d'étape (duplication,
  suppression confirmée en deux temps qui nomme les dépendants) ; simulation sur le
  moteur réel puis retour en construction ; formule de prix (brouillon invalide
  conservé, formule valide appliquée) et insertion au curseur ; comparaison
  modifiée, déplacée en invalidation et supprimée depuis son badge ; badge :
  sélecteurs d'opérateur et de rôle, opérandes inversés avec opérateur miroir,
  extrémité déplacée sur une autre caractéristique (même nœud), objet libre
  refusé, annulation ; ticket d'ordre du graphique principal réutilisé pour SL,
  TP et entrée limite (vrais clics et saisie des ticks, référence dynamique
  conservée, entrée non éditable, SELL qui inverse le sens, annulation,
  fermeture sans effet) ; SL et TP
  choisis sur une caractéristique puis niveaux glissés (constante, RR recalculé,
  expression dynamique refusée) ; réunion des presets sans conflit ; étape créée
  par double clic ; variante locale d'un pattern ; alignement automatique et
  résumé de sélection, ordre d'exécution par liste déroulante ; en-tête glissé
  au-delà d'une autre étape qui change l'ordre d'exécution (liste comprise) en une
  action annulable ; carte glissée dans la liste qui change l'ordre et replace le
  graphique (cartes qui glissent pendant le geste, rien de modifié avant le
  relâchement), simple clic qui sélectionne sans déplacer, vrai clic sur un
  bouton icône Lucide qui exécute sa commande sans glisser ; badges de
  comparaisons de mêmes niveaux jamais superposés ; axe des prix à gauche (largeur
  du graphique principal) dont le glissement zoome en Y (et celui de l'axe du
  temps en X) autour du point pressé sans toucher aux données.
  Filtre : `FullyQualifiedName~StrategyScenario`.
- `TimeframeSeriesTests` (multi-timeframe, phase 2) : libellés et disponibilité
  (plus fin que la base, non multiple, W1/MN1, aucun dataset), règles OHLCV,
  alignement UTC indépendant de la première bougie, bougie en formation et seau
  incomplet exclus, données manquantes non inventées, clôture au terme du seau,
  aucune bougie future exposée, partage des séries compatibles et séparation des
  incompatibles, extension incrémentale, recul puis reconstruction identique,
  jours UTC de 24 h lors d'un changement d'heure, refus d'un timeframe
  indisponible. Filtre : `FullyQualifiedName~BackTestApp.Timeframes`.
- `TimeframeClockTests` (phase 3) : ordre déterministe des clôtures et ouvertures
  simultanées indépendant de l'ordre de déclaration, bougie supérieure ni close ni
  lisible avant sa fin, bougie en formation limitée aux prix observés, ouverture
  réduite au prix d'ouverture, clôture d'un seau sans sa dernière bougie au premier
  instant suivant, événements inférieurs tous produits et supérieurs non répétés,
  recul puis reprise identique sans duplication, refus des entrées indisponibles ou
  désordonnées.
- `MultiTimeframeIndicatorTests` (phases 5 et 6) : instance M15 calculée sur sa
  série (prix et dates des bougies M15, jamais M1), occurrence visible dans le
  Replay seulement après la clôture de sa bougie M15, recul et reconstruction,
  instances d'une même définition indépendantes (timeframe, limite, retrait,
  identifiant conservé), série partagée par les consommateurs d'un timeframe,
  résultats fixes identiques après un changement du timeframe affiché et
  recalcul de l'instance qui suit le graphique, timeframe enregistré
  indisponible conservé et signalé, indicateur standard alimenté en M15 ; série
  de base fournie au moteur de stratégie sous le curseur du Replay (avance, recul,
  bougie en formation exclue).
- `StrategyMultiTimeframeTests` (phases 7 à 12, sans interface) : étape évaluée aux
  clôtures de son timeframe, résultats identiques avec un graphique M1, M5 ou M15
  pour des timeframes explicites, « graphique actuel » résolu au lancement, délai en
  bougies du timeframe de l'étape, source d'un autre timeframe lue sans anticipation
  (indisponible à l'ouverture de sa propre bougie), contrôle statique d'ouverture,
  pattern détecté dans son timeframe et même définition dans deux timeframes (clés
  distinctes), `OccurrencePrice` dans le timeframe de l'occurrence, référence
  récente à timeframe propre, clôture tardive après un trou, recul du Replay
  identique à un passage direct, accord backtest visuel / rapide et préchauffage du
  plus grand timeframe, position dans le timeframe de la dernière étape exécutée sur
  la base, timeframes indisponibles signalés sans remplacement, typage, persistance
  et relecture des anciens fichiers et clés sans timeframe.
- `StrategyTimeframeEditorTests` (headless) : sélecteurs « Timeframe de l'étape »
  (« Graphique actuel (M5) », indisponibles grisés), « en … » d'une source et
  « Timeframe du pattern » réservé aux étapes à pattern ; valeurs enregistrées et
  affichées sur la carte ; timeframe enregistré devenu indisponible conservé,
  sélectionné et diagnostiqué.
- `IndicatorSettingsWindowTests` (phase 4) : menu contextuel de la liste
  (Paramètres, Dupliquer l'instance, Supprimer), fenêtre commune (graphique
  actuel, timeframes grisés et motif, refus d'un indisponible), annulation sans
  effet ni calcul, application à la seule instance, libellé `[M15]` /
  `[M1 · graphique]`, duplication, restauration après réouverture, retrait d'une
  seule instance ; indicateur standard sans sections propres aux patterns.
- La suppression complète vérifie la double confirmation UI, le retour sur NQ,
  la libération puis la disparition des `.bin`, de l'index et des caches, la
  protection des chemins extérieurs et la conservation du JSON source.

## Commandes

Le socle Price Action se valide de façon ciblée avec :

```powershell
dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj --filter "FullyQualifiedName~PriceAction|FullyQualifiedName~PatternPresetLibraryTests|FullyQualifiedName~PatternExpression|FullyQualifiedName~PatternLibraryGallery|FullyQualifiedName~CandleDirectionRendering|FullyQualifiedName~CandleChartNavigationTests"
```

Les tests couvrent la surface et les interactions, le solveur, les calculs
mathématiques et logiques, la bibliothèque, le menu commun, le replay et la
détection sur données clôturées. Pour mesurer les coûts par clôture et par
rendu, utiliser le filtre `FullyQualifiedName~ClosedBarCostsAndRenderCounters`
avec `--logger "console;verbosity=detailed"`.

L'Indicator Preset se valide avec :

```powershell
dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj --filter "FullyQualifiedName~IndicatorPresets|FullyQualifiedName~TradeTapeCacheTests"
```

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

## État de référence

Les décomptes de tests dépendent de la révision. Utiliser le bilan de la
commande complète ci-dessus pour distinguer réussites, échecs et tests ignorés.

## Lacunes prioritaires

- `MainWindowNavigationTests.Debug_Navigation_Buttons_Drive_The_Real_Chart_Control`
  échoue en Release seulement (`FileNotFoundException` dans
  `ReplayTimeline.OpenFile`) et réussit en Debug. L'échec n'était pas visible
  avant la référence explicite à `Avalonia.Controls.ColorPicker`, puisque la
  configuration Release ne compilait pas. Cause à analyser.
- Des tests à délai d'attente borné (par exemple
  `TimeframeConversionWindowTests.Json_Import_Button_Converts_The_Selected_File_Without_Modifying_It`
  et `StrategyBuilderViewTests.FastBacktest_RunsOffTheUiThread_SavesItsResultsAndMatchesTheVisualRun`)
  ont échoué ponctuellement lors d'exécutions complètes de la suite, puis ont
  réussi isolément et lors de quatre exécutions complètes consécutives.
  Instabilité liée à la charge, à surveiller. Constaté le 2026-12-16 :
  `FastBacktest_RunsOffTheUiThread_SavesItsResultsAndMatchesTheVisualRun`
  échoue systématiquement lorsqu'il est lancé **seul** (statut `FastStatus`
  resté « en cours »), y compris sur la révision précédant l'Indicator Preset,
  et réussit dans la suite complète. `CandleDirectionRenderingTests` (test
  `[Fact]` lisant la palette) a échoué une fois dans la suite complète avec
  « Call from invalid thread » : dépendance à l'ordre des tests Avalonia.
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

## Footprint du graphique principal

```powershell
dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj -c Release --filter "FullyQualifiedName~Footprint|FullyQualifiedName~IndicatorManagementTests|FullyQualifiedName~TradeTapeCacheTests|FullyQualifiedName~Mbp10"
```

Les tests couvrent les volumes par côté et non classés, le delta, le POC,
les diagonales et les séries contiguës, le contrat NQ, les doublons MBO,
le chargement asynchrone, le recul du replay et le dessin Avalonia à deux zooms.

Pour contrôler le rendu, ouvrir un dataset importé Trades, MBO ou MBP-10
et choisir **Indicateurs → Footprint**. Agrandir les deux axes pour lire les
valeurs. Survoler un niveau, puis ouvrir **Paramètres** par clic droit sur
l'indicateur actif. Vérifier le pas de cotation (0,25 par défaut pour NQ et ES).
Le Bid à gauche cumule les ventes A et l'Ask à droite les achats B.
Les transactions N comptent dans le volume et le POC, sans modifier le delta.
À volume égal, le niveau le plus bas détermine le POC. Les ratios comparent
l'Ask au Bid inférieur et le Bid à l'Ask supérieur. Une contrepartie absente
ou nulle ne déclenche aucun signal. Les seuils initiaux sont 300 % et trois
niveaux consécutifs. Le filtre de volume masque des lignes sans changer les totaux.

Une source OHLCV seule conserve les bougies ordinaires. `FootprintSignalTests`
contrôle les seuils, le sens, les transitions, la lecture du carnet et le retour
en arrière. Pour vérifier manuellement les modes supplémentaires, utiliser
le clic droit sur Footprint puis **Paramètres**.

- **Absorption** fonctionne avec Trades, MBP-10 et MBO. Un cadre pointillé
  indique une formation, un cadre plein un rejet observé et une barre oblique
  une invalidation. La fenêtre débute au premier impact au prix exact.
  Par défaut, il faut 100 contrats, une dominance de 300 % et un rejet de
  deux ticks dans les trois secondes. Un dépassement défavorable de plus
  d'un tick invalide le signal. Le seuil adaptatif retient au minimum 1,5 fois
  la moyenne exponentielle des volumes dominants des épisodes terminés.
  Les transitions sont évaluées à la transaction suivante. Le score combine
  volume relatif, impacts, recharges et rejet.
- **MBP-10** estime un réapprovisionnement après une baisse puis une hausse
  à prix et côté constants dans la profondeur observée. La sortie du niveau
  des dix rangs interrompt le suivi. Trades seul ne renseigne pas les recharges.
- **Icebergs** demande MBO. Un cercle bordé de blanc signale une hypothèse
  native (même ID), un cercle simple une hypothèse synthétique (nouvel ID).
  Par défaut, il faut trois recharges dans un délai individuel de 250 ms,
  une taille à ±20 %, au moins 100 contrats exécutés et 300 % de la quantité
  initiale. Le score dépend du type, du nombre et de la régularité des recharges.
  Les messages F servent au suivi des exécutions passives. Seuls les T alimentent
  les volumes. Un effacement du carnet coupe les chaînes.

Survoler le niveau pour consulter l'heure UTC, le côté et les indices.
Les scores sont heuristiques et ne représentent pas des probabilités.
Le signal affiché est le dernier état observé par ligne et mode dans la bougie.
Le suivi recommence au changement de fichier ou de contrat. Les tests de
dessin ne mesurent pas la fluidité de l'application sur un flux réel.

### Contrôles de performance et de cohérence

`FootprintIncrementalTests` compare le replay de 100 000 transactions
synthétiques ES sur une seconde à dix reconstructions historiques, niveau
par niveau. Un second cas vérifie le partage des lignes inchangées et
l'invalidation des diagonales et des séries voisines, sans mutation de
la version précédente.

Pour mesurer les coûts séparément, utiliser des copies locales des fichiers
binaires et de leurs tables de symboles. Distinguer la création de la bande,
l'analyse du carnet, puis le rendu. Comparer les volumes et deltas d'une
journée aux transactions du contrat seul. Rejouer la minute la plus active
par pas de 100 ms et comparer le résultat final à la lecture historique.
Pour le dessin, mesurer 100 images après cinq images de chauffe et préciser
les dimensions, le zoom et le nombre de bougies. Un temps de dessin du seul
Footprint ne donne pas la cadence de la fenêtre complète.
