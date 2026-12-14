# Architecture et registre des types

## Règle de tenue du registre

Toute création d'une classe, interface, structure ou record de production doit
mettre à jour ce document dans le même changement. Avant d'ajouter un type :

1. rechercher un type existant portant déjà la responsabilité ;
2. privilégier son adaptation, la composition ou une sous-classe lorsque la
   relation métier le justifie ;
3. créer un nouveau type uniquement s'il possède une responsabilité, un contrat,
   un état ou un cycle de vie identifiable ;
4. inscrire son nom, son emplacement, sa responsabilité et sa justification dans
   le registre ci-dessous.

Les petits types privés imbriqués peuvent être regroupés avec leur classe
propriétaire lorsqu'ils ne constituent pas un contrat réutilisable. Les types de
tests ne sont pas répertoriés ici, sauf s'ils forment une infrastructure commune.
Renommer, déplacer ou supprimer un type impose également la mise à jour du
registre.

## Architecture des éléments graphiques

- Une fonctionnalité graphique qui possède un état, un comportement ou un cycle
  de vie propre doit être portée par un objet dédié plutôt que par une suite de
  méthodes ajoutées à la fenêtre principale.
- Les contrôles interactifs réutilisables dérivent d'un contrôle Avalonia ou
  composent des contrôles existants. Leur état reste encapsulé dans l'instance.
- Les indicateurs du graphique implémentent `IGraphIndicator`. Un nouvel
  indicateur doit être une classe distincte et ne doit pas ajouter de branche
  spécifique dans le moteur de rendu principal.
- Les outils graphiques tels qu'un curseur, une sélection, une annotation ou un
  outil de dessin doivent devenir des objets distincts dès qu'ils possèdent leur
  propre état ou plusieurs comportements. Les objets de rendu reçoivent leurs
  dépendances et ne lisent pas de variable globale mutable.
- La structure visuelle et les styles déclaratifs restent dans XAML. Les couleurs
  partagées proviennent des ressources `Palette.*`; `ChartPalette` fait le pont
  avec le rendu C#.
- `MainWindow` orchestre les interactions de haut niveau. Elle ne doit pas porter
  les calculs métier, les formats de données ou les algorithmes de rendu.

## Registre des types ajoutés depuis l'adoption de cette règle

### Socle Price Action

Tous les types suivants appartiennent à `MarketData.Core/PriceAction` et restent
indépendants d'Avalonia :

| Type | Fichier | Responsabilité et justification |
|---|---|---|
| `IndicatorValueType`, `IndicatorValue` | `DomainValues.cs` | Identifier le contrat d'un port et transporter une valeur valide ou une erreur explicite. |
| `PriceDirection`, `ConfirmationState` | `DomainValues.cs` | Partager une direction symétrique et distinguer provisoire, confirmé et invalidé. |
| `PriceActionCandle` | `DomainValues.cs` | Représenter une bougie décimale, horodatée et éventuellement encore ouverte sans dépendre du stockage binaire. |
| `PricePoint`, `TimeSeries` | `DomainValues.cs` | Porter un point prix/temps et une série typée réutilisables par les indicateurs. |
| `PricePivot`, `PriceSegment` | `DomainValues.cs` | Porter respectivement un extremum avec confirmation et un mouvement entre deux points. |
| `PriceLevel`, `PriceZone` | `DomainValues.cs` | Décrire une cible horizontale ponctuelle ou bornée avec identité, début et fin temporelle facultative. |
| `PriceLine`, `PriceCurve` | `DomainValues.cs` | Décrire les primitives géométriques évaluables sans objet graphique. |
| `PriceActionEvent`, `EventSequence` | `DomainValues.cs` | Conserver formation, détection, confirmation, invalidation et références des détections atomiques puis composées. |
| `IndicatorCategory`, `IndicatorPortDefinition`, `IndicatorDescriptor` | `IndicatorContracts.cs` | Décrire de manière immuable l'identité, les ports, paramètres, dépendances et besoins historiques d'un indicateur. |
| `IndicatorInitializationContext`, `IndicatorUpdateContext`, `IndicatorResult` | `IndicatorContracts.cs` | Séparer le contexte stable, l'entrée d'un pas et ses sorties horodatées. |
| `IPriceActionIndicator` | `IndicatorContracts.cs` | Imposer initialisation, historique, mise à jour incrémentale et reset sans rendu. |
| `IndicatorDisplayKind`, `IndicatorLineStyle`, `IndicatorLabelPosition`, `IndicatorDisplayConfiguration` | `IndicatorContracts.cs` | Décrire sortie, type, style, position, visibilité, extensions, longueur en barres, rétention historique et filtres d'état sans introduire Avalonia dans le calcul. |
| `IndicatorRegistry`, `PriceActionIndicatorCatalog` | `IndicatorContracts.cs` | Garantir des identifiants uniques, créer des instances indépendantes et exposer le catalogue intégré. |
| `IndicatorHistory` | `IndicatorContracts.cs` | Exécuter uniformément un historique d'indicateur, avec validation et reset optionnel. |
| `IndicatorParameterKind`, `MeasurementUnit`, `ConfirmationMode` | `IndicatorParameters.cs` | Centraliser les vocabulaires de paramètres, unités et confirmation. |
| `IndicatorParameterDefinition`, `IndicatorParameterSet` | `IndicatorParameters.cs` | Déclarer valeurs par défaut/types et produire une configuration fermée, validée et sérialisable. |
| `MeasurementConverter` | `MeasurementConverter.cs` | Convertir prix et durées depuis une source unique utilisant le tick réel et les références explicites. |
| `MathematicalOperators` | `MathematicalOperators.cs` | Centraliser les formules mathématiques pures et leurs cas indéfinis. |
| `ComparisonOperators` | `ComparisonOperators.cs` | Centraliser les comparaisons simples, approximatives et de tendance. |
| `LogicalOperators`, `TemporalOperators` | `TemporalOperators.cs` | Combiner conditions et événements, y compris lorsqu'ils appartiennent à des bougies différentes. |
| `IndicatorInputReference`, `IndicatorConnection`, `IndicatorGraphResult` | `IndicatorGraph.cs` | Identifier les entrées externes, connexions et résultats complets d'un pas du graphe. |
| `IndicatorGraphBuilder` | `IndicatorGraph.cs` | Valider les ports et construire un ordre sans dépendance circulaire. |
| `IndicatorGraph` | `IndicatorGraph.cs` | Exécuter historique/incrémental et mutualiser les calculs strictement identiques. |
| `IndicatorGraphNode` | `IndicatorGraph.cs` | Regrouper en interne l'instance et ses paramètres validés pour l'exécution. |
| `CandleMetricKeys`, `CandleMetricsIndicator`, `SelectedCandleMetricsIndicator` | `CandleMetricsIndicator.cs` | Nommer et calculer en un seul passage les 16 caractéristiques atomiques OHLC, dont le true range incrémental, depuis la bougie courante ou une bougie explicitement sélectionnée. |
| `IntervalNormalization`, `PriceInterval`, `IntervalRelations` | `IntervalRelations.cs` | Représenter corps/amplitude et centraliser inclusion, englobement, chevauchement, intersection, distance, similarité, franchissement et différence d'amplitude. |
| `CandlePriceSource`, `ExtremaOutputKeys`, `RollingExtremaIndicator` | `RollingExtremaIndicator.cs` | Sélectionner une source OHLC et publier extrema/indexes sur une fenêtre bornée configurable. |
| `PricePlateauPolicy`, `LocalPivotOptions`, `PivotDetectionResult`, `LocalPivotDetector` | `PivotDetectors.cs` | Configurer les égalités et confirmer un extremum local uniquement après disponibilité des barres droites. |
| `ReversalDetectionMethod`, `ReversalPivotOptions`, `ReversalPivotDetector` | `PivotDetectors.cs` | Mutualiser ZigZag et Directional Change, leurs seuils et le cycle provisoire/confirmé. |
| `PivotIdentity` | `PivotDetectors.cs` | Produire en interne des identifiants de pivots déterministes à partir de leur timestamp, direction et méthode. |
| `PivotOutputKeys`, `LocalPivotIndicator`, `ReversalPivotIndicator` | `PivotIndicators.cs` | Adapter les détecteurs au graphe et exposer séparément leurs sorties confirmée et provisoire. |
| `PivotRelation`, `PivotStrengthMethod`, `PivotCharacteristics`, `PivotAnalysis` | `PivotAnalysis.cs` | Décrire prix/type/âge/prominence/force/distance/durée/similarité et sélectionner ou comparer les pivots sans score arbitraire. |
| `PriceMovement`, `MovementSimilarityOptions`, `MovementMetrics`, `MovementAnalysis` | `MovementAnalysis.cs` | Porter un segment avec son chemin de clôtures et centraliser les 14 mesures de mouvement sans trajet intrabougie inventé. |
| `MovementOutputKeys`, `MovementMetricsIndicator` | `MovementMetricsIndicator.cs` | Exposer les mesures de mouvement comme sorties typées composables, avec valeurs optionnelles invalides explicitement. |
| `VolatilityReferenceSource`, `VolatilityReferenceMethod`, `VolatilitySmoothingMethod` | `VolatilityIndicator.cs` | Déclarer la série, l'agrégat de référence et le lissage optionnel sans seuil caché. |
| `VolatilityOptions`, `VolatilityMetrics`, `VolatilityOutputKeys` | `VolatilityIndicator.cs` | Porter la configuration immuable, les onze résultats et leurs identifiants stables. |
| `VolatilityCalculator` | `VolatilityIndicator.cs` | Calculer incrémentalement ranges, true ranges, returns et statistiques sur une mémoire bornée. |
| `VolatilityIndicator` | `VolatilityIndicator.cs` | Publier les métriques de volatilité dans le graphe avec invalidité explicite des résultats indisponibles. |
| `TemporalPeriodKind`, `TemporalPeriodDefinition`, `PeriodAggregationResult`, `PeriodAggregator` | `TemporalAggregation.cs` | Définir et agréger les périodes fixes, journalières, hebdomadaires ou mensuelles avec précédentes terminées. |
| `MarketSessionKind`, `SessionTemplate`, `MarketSessionSchedule`, `SessionAggregationResult`, `SessionAggregator` | `TemporalAggregation.cs` | Décrire Custom/RTH/ETH et agréger une session active ou terminée, y compris overnight. |
| `MarketCalendarOverride`, `IMarketCalendar`, `WeekdayMarketCalendar` | `TemporalAggregation.cs` | Injecter jours actifs, jours fériés et horaires écourtés sans calendrier implicite. |
| `MarketTimeZones` | `TemporalAggregation.cs` | Résoudre identifiants IANA/Windows et centraliser la compatibilité des fuseaux. |
| `OhlcPeriod` | `TemporalAggregation.cs` | Porter un agrégat OHLCV avec bornes, nombre de barres et état complet/incomplet explicite. |
| `MutablePeriod`, `TemporalTimestamp` | `TemporalAggregation.cs` | Encapsuler en interne l'accumulation OHLCV et les conversions UTC nanoseconde. |
| `PeriodOutputKeys`, `PeriodIndicator` | `TemporalIndicators.cs` | Publier OHLC, range, milieu, temps écoulé, nombre de barres et période précédente dans le graphe. |
| `SessionOutputKeys`, `SessionIndicator` | `TemporalIndicators.cs` | Publier OHLC/range, état actif et zone prix/temps stable d'une session selon un calendrier identifiable et injectable. |
| `PeriodPriceSelector`, `PriceLevelFactory`, `PriceZoneFactory` | `LevelZoneAnalysis.cs` | Créer niveaux et zones déterministes depuis les sources de prix déjà disponibles. |
| `PriceClusterCenterMethod`, `WeightedPricePoint`, `PriceClusterOptions`, `PriceCluster` | `LevelZoneAnalysis.cs` | Décrire un regroupement de prix pondéré, borné par ancienneté, tolérance et largeur. |
| `IPriceClusteringMethod`, `TolerancePriceClustering` | `LevelZoneAnalysis.cs` | Fournir une stratégie déterministe initiale tout en laissant un point d'extension pour DBSCAN. |
| `LevelInteractionSummary`, `LevelMetrics`, `ZoneMetrics`, `LevelZoneAnalysis` | `LevelZoneAnalysis.cs` | Calculer âge, distances, position et métriques dérivées de l'historique d'interactions génériques. |
| `PriceObjectIdentity` | `LevelZoneAnalysis.cs` | Produire en interne des identifiants déterministes de niveaux et zones. |
| `LevelZoneOutputKeys`, `LevelGeneratorIndicator`, `ZoneGeneratorIndicator` | `LevelZoneIndicators.cs` | Créer des niveaux/zones depuis des ports typés du graphe. |
| `LevelMetricsIndicator`, `ZoneMetricsIndicator` | `LevelZoneIndicators.cs` | Publier les métriques spatiales et, lorsqu'elle est fournie, la synthèse typée des interactions. |
| `GeometryPoint`, `LineFit`, `QuadraticFit`, `LineRelationMetrics` | `GeometryAnalysis.cs` | Porter points numériques, résultats d'ajustement et relations mesurées sans objet graphique. |
| `LineGeometry`, `LineRelations` | `GeometryAnalysis.cs` | Construire/projeter/ajuster les droites et mesurer contacts, violations, parallélisme, convergence, intersection et canaux. |
| `CurveGeometry` | `GeometryAnalysis.cs` | Ajuster une quadratique normalisée et exposer erreur, courbure, convexité/concavité et sommet. |
| `ShapeSimilarity` | `ShapeSimilarity.cs` | Normaliser, rééchantillonner et comparer déterministement des séquences sans Machine Learning. |
| `GeometryOutputKeys`, `LineGeneratorIndicator`, `LineMetricsIndicator` | `GeometryIndicators.cs` | Créer une droite temporelle et publier projection, distance et pente dans le graphe. |
| `LinearRegressionIndicator`, `QuadraticCurveIndicator` | `GeometryIndicators.cs` | Ajuster droites et courbes depuis une série typée et publier leur erreur. |
| `InteractionEventKinds`, `InteractionTargetRange`, `IPriceInteractionTarget` | `InteractionAnalysis.cs` | Unifier les événements et l'évaluation temporelle de toute cible par une plage de prix. |
| `HorizontalInteractionTarget`, `ZoneInteractionTarget`, `LineInteractionTarget`, `CurveInteractionTarget` | `InteractionAnalysis.cs` | Adapter niveaux, zones, droites et courbes au même contrat sans dupliquer la détection. |
| `InteractionPriceSource`, `InteractionOptions`, `InteractionUpdateResult` | `InteractionAnalysis.cs` | Porter explicitement source, tolérances, direction, profondeurs, durées, confirmation et mesures courantes. |
| `PriceInteractionDetector` | `InteractionAnalysis.cs` | Détecter incrémentalement contacts, approches, éloignements, franchissements, retours, rejets et persistance sans alerte répétée hors transition. |
| `InteractionSummaries` | `InteractionAnalysis.cs` | Transformer l'historique d'événements en comptes et réaction réutilisables par les métriques de niveaux/zones. |
| `InteractionOutputKeys`, `LevelInteractionTargetIndicator`, `ZoneInteractionTargetIndicator`, `LineInteractionTargetIndicator`, `CurveInteractionTargetIndicator` | `InteractionIndicators.cs` | Adapter les quatre cibles dans le graphe avec un port commun fortement typé. |
| `PriceInteractionIndicator` | `InteractionIndicators.cs` | Publier la séquence d'événements, profondeur, excursion, durées intérieure/extérieure et état courant. |
| `PriceGapKind`, `PriceGap`, `GapMetrics`, `GapDetectionResult` | `GapAnalysis.cs` | Distinguer gaps d'ouverture/amplitude et porter zone initiale, direction, remplissage maximal, reste et dates. |
| `PriceGapDetector` | `GapAnalysis.cs` | Détecter séparément les discontinuités ouverture–clôture et entre amplitudes avec seuil explicite. |
| `PriceGapTracker` | `GapAnalysis.cs` | Suivre monotonement la pénétration OHLC observée, borner le remplissage et conserver l'instant du premier comblement. |
| `GapEngineResult`, `PriceGapEngine` | `GapAnalysis.cs` | Maintenir simultanément les gaps identifiables et persistants, puis sélectionner déterministement le plus récent encore actif. |
| `GapOutputKeys`, `GapIndicator` | `GapIndicator.cs` | Publier nouveaux gaps typés, zone composable et métriques persistantes dans le graphe. |
| `SequenceState`, `SequenceTerminalTransition` | `SequenceAnalysis.cs` | Déclarer les six états génériques et la priorité explicite des issues simultanées. |
| `SequenceStepDefinition`, `SequenceDefinition` | `SequenceAnalysis.cs` | Décrire étapes nommées, événements admis, répétitions, facultativité, consécutivité, distances, délais et conditions terminales. |
| `SequenceInstance`, `SequenceEngineResult` | `SequenceAnalysis.cs` | Exposer l'état et les horodatages propres à chaque instance ainsi que ses références d'événements par étape. |
| `PriceSequenceEngine` | `SequenceAnalysis.cs` | Faire progresser plusieurs définitions et instances concurrentes sans mélanger leurs captures ni antidater les transitions. |
| `SequenceIdentity` | `SequenceAnalysis.cs` | Produire en interne un identifiant d'instance déterministe depuis la définition et son premier événement. |
| `SequenceOutputKeys`, `SequenceMatcherIndicator` | `SequenceIndicator.cs` | Consommer une séquence cumulative, dédupliquer les événements et publier instances et comptes d'états dans le graphe. |
| `CompositePresetCategory`, `CompositeBias`, `CompositeComparison` | `CompositePresets.cs` | Déclarer catégorie, symétrie directionnelle et opérateurs communs aux presets sans logique spécialisée par figure. |
| `CompositeParameterDefinition`, `CompositeCriterion`, `CompositeObservation`, `CompositePreset` | `CompositePresets.cs` | Porter seuils bornés, critères atomiques, contexte partagé et définition versionnée/documentée. |
| `CompositePresetEvaluator`, `CompositePresetRegistry` | `CompositePresets.cs` | Résoudre les paramètres utilisateur, réutiliser comparaisons/séquences et enregistrer plusieurs définitions par concept. |
| `DefaultCompositePresets` | `DefaultCompositePresets.cs` | Construire le catalogue de structure, régimes et réactions avec fabriques symétriques partagées. |
| `CompositeOutputKeys`, `CompositePresetIndicator` | `CompositePresetIndicator.cs` | Évaluer un preset choisi sur un contexte typé et publier correspondance, biais, version et nombre de critères. |
| `NumericBuilderOperation`, `ComparisonBuilderOperation`, `LogicalBuilderOperation` | `BuilderOperatorIndicators.cs` | Déclarer les seules opérations que le constructeur peut exécuter, sans interpréter de code utilisateur. |
| `NumericBuilderOperatorIndicator`, `ComparisonBuilderOperatorIndicator`, `LogicalBuilderOperatorIndicator` | `BuilderOperatorIndicators.cs` | Exposer calculs, comparaisons et groupes logiques comme nœuds fortement typés du graphe. |
| `NamedNumericPresetIndicator` | `BuilderOperatorIndicators.cs` | Nommer une sortie numérique du graphe comme preset mathématique stable et réutilisable, sans recopier ni réinterpréter son expression amont. |
| `LogicalNotBuilderIndicator` | `BuilderOperatorIndicators.cs` | Nier une condition booléenne unique tout en propageant explicitement les erreurs d'évaluation au lieu de les convertir en résultat valide. |
| `NamedBooleanFilterIndicator` | `BuilderOperatorIndicators.cs` | Nommer une condition booléenne composée afin de la réutiliser par identifiant stable dans les patterns et groupes logiques. |
| `CommonMathematicalPreset`, `PriceActionMathematicalPresetTemplates` | `BacktestApp/Controls/PriceActionMathematicalPresetTemplates.cs` | Instancier les 23 caractéristiques OHLC communes et historiques comme graphes typés composés des mêmes sources, fenêtres, constantes et opérateurs éditables que les formules utilisateur. |
| `CandleSelectionMode`, `CandleBuilderOutputKeys`, `CurrentCandleIndicator`, `HistoricalCandleSelectorIndicator`, `MatchingCandleSelectorIndicator` | `BuilderSourceIndicators.cs` | Exposer OHLCV et points dessinables, puis choisir une bougie courante, décalée, datée, extrême ou conforme à une condition connectée. |
| `ConditionalCandleSequenceIndicator` | `BuilderSourceIndicators.cs` | Enregistrer le preset visuel de séquence dans le graphe existant et exposer la bougie courante sans introduire un moteur de calcul parallèle. |
| `CandleDirectionConstraint`, `CandleInteractionZone`, `CandleCharacteristic` | `CandleSequencePreview.cs` | Distinguer la restriction directionnelle, la zone physique interactive et la caractéristique OHLC résolue. |
| `CandlePreviewConfiguration`, `CandleSequencePreview`, `CandlePreviewPriceScale`, `CandleZoneSelection` | `CandleSequencePreview.cs` | Porter identités, références `BarsAgo`, OHLC de prévisualisation, redimensionnement déterministe, échelle commune et charge utile des interactions sans dépendance Avalonia. |
| `UnaryNumericOperation`, `RollingNumericOperation`, `NumericConstantIndicator`, `UnaryNumericBuilderIndicator`, `NumericLagIndicator`, `RollingNumericWindowIndicator` | `BuilderWindowIndicators.cs` | Fournir constantes, transformations, valeurs précédentes, séries et agrégations glissantes nécessaires aux formules personnalisées. |
| `PointFromNumberIndicator`, `SegmentFromPointsIndicator`, `RectangleFromPointsIndicator`, `ConditionalRectangleFromPointsIndicator` | `BuilderDrawingIndicators.cs` | Convertir un calcul en point et construire segments ou rectangles typés, éventuellement filtrés par une condition booléenne connectée. |
| `PriceActionCatalogItemKind`, `PriceActionParameterMetadata`, `PriceActionCatalogEntry` | `BacktestApp/Controls/PriceActionWorkspaceCatalog.cs` | Unifier les métadonnées éditables des indicateurs atomiques et presets composites dans la fenêtre. |
| `PriceActionCatalogFamily` | `BacktestApp/Controls/PriceActionWorkspaceCatalog.cs` | Regrouper le catalogue du Studio par intention : données, sélection, mathématiques, dessin, structure et interactions. |
| `PriceActionWorkspaceCatalog` | `BacktestApp/Controls/PriceActionWorkspaceCatalog.cs` | Construire le catalogue UI depuis les registres métier, sans recopier manuellement leurs entrées. |
| `PriceActionNodeVisual` | `BacktestApp/Controls/PriceActionWorkspaceCatalog.cs` | Conserver la position, la largeur, l'état réduit et l'ordre d'affichage d'un nœud du canvas visuel. |
| `PriceActionNodeCanvas` | `BacktestApp/Controls/PriceActionNodeCanvas.axaml(.cs)` | Afficher et manipuler les nœuds, ports humains et connexions typées tout en déléguant calcul et validation au graphe Price Action existant. |
| `PriceActionCandleSequenceControl`, `CandlePreviewGeometrySnapshot` | `BacktestApp/Controls/PriceActionCandleSequenceControl.cs` | Dessiner une séquence OHLC sur une échelle commune, conserver sa géométrie locale et résoudre de façon déterministe survols et clics. |
| `PriceActionPatternBuilderCanvas` | `BacktestApp/Controls/PriceActionPatternBuilderCanvas.axaml(.cs)` | Fournir au nouvel onglet Pattern Builder une surface sans axes ni quadrillage, avec navigation indépendante et une bougie courante N initiale en mode Both. |
| `PatternTermKind`, `PatternTerm`, `PatternPreset`, `PatternPresetLibrary` | `BacktestApp/Controls/PatternPresetLibrary.cs` | Décrire les expressions immuables et leurs références temporelles, gérer par surface les 23 définitions initiales et les presets utilisateur, vérifier les dépendances avant modification. |
| `PatternPresetWindow` | `BacktestApp/Views/PatternPresetWindow.cs` | Consulter la bibliothèque et éditer les expressions par sélecteurs imbriqués dans une fenêtre modale du Pattern Builder. |
| `WidthMode`, `HeightMode`, `ExtensionMode`, `StrokePattern` | `BacktestApp/Controls/RectangleOptions.cs` | Identifier les modes de dimensions, de prolongement et de contour. |
| `RectangleStyle`, `RectangleBranch`, `RectangleFormula`, `RectangleExtension`, `RectangleInvalidation`, `RectangleOptions` | `BacktestApp/Controls/RectangleOptions.cs` | Conserver et valider les règles graphiques indépendantes de la détection. Les cas ordonnés utilisent les expressions et groupes du Pattern Builder. |
| `RectangleBounds`, `RectangleGeometry` | `BacktestApp/Controls/RectangleOptions.cs` | Résoudre la géométrie initiale et effective de l’aperçu. Une limite ouverte reste sans valeur numérique. |
| `RectanglePrices` | `BacktestApp/Controls/RectangleOptions.cs` | Conserver les niveaux initiaux et effectifs calculés par le résolveur de prix commun au marché et à l’aperçu. |
| `RectangleMoment`, `RectangleTimes` | `BacktestApp/Controls/RectangleTimes.cs` | Distinguer dates définitives, rangs et échéances en attente et limites ouvertes. |
| `RectangleMetrics`, `RectangleState`, `MarketRectangle`, `RectangleLayer` | `BacktestApp/Controls/RectangleLayer.cs` | Créer les occurrences confirmées et suivre les états individuels, restaurations, échéances et blocs visibles. |
| `PatternRectangleRuntime`, `PatternRectangleSession` | `BacktestApp/Controls/PatternRectangleRuntime.cs` | Partager la série clôturée, alimenter le détecteur et ses représentations et gérer les changements de configuration. Raccordement et rendu dans `CandleChartControl.Rectangles.cs`. |
| `PatternDrawingKind` | `BacktestApp/Controls/RectangleOptions.cs` | Identifier les rectangles et les lignes horizontales dans la collection de dessins partagée. Les deux extrémités d’une ligne utilisent un niveau commun. |
| `RectangleTime`, `RectanglePreviewAxis` | `BacktestApp/Controls/PatternRectangle.cs` | Distinguer une date UTC ou un décalage en minutes d’une position en bougies. Projeter les dates sur l’axe simulé commun à l’aperçu. |
| `PatternRectangle`, `RectangleLevel`, `RectangleAnchors` | `BacktestApp/Controls/PatternRectangle.cs` | Décrire un rectangle en positions relatives à N et en niveaux de bougies, valider ses références, résoudre ses prix et remapper ses identifiants. |
| `PatternInstance`, `PatternDefinitionStore` (partie catalogue) | `BacktestApp/Controls/PatternDefinitionStore.Catalog.cs` | Indexer les définitions sauvegardées, partager les notifications par bibliothèque et conserver les références des graphiques par emplacement. |
| `PatternChartIndicators` | `BacktestApp/Controls/PatternChartIndicators.cs` | Associer les instances à la série et à la session de dessin du graphique, gérer visibilité, mises à jour, restauration et libération. |
| `PatternIndicatorPicker` | `BacktestApp/Views/PatternIndicatorPicker.cs` | Rechercher et gérer les indicateurs depuis le graphique et ouvrir le canevas Pattern Builder. |
| `PatternDefinitionStore`, `SavedPatternDefinition`, `PatternDefinitionStore.Library` | `BacktestApp/Controls/PatternDefinitionStore.cs` | Conserver les définitions et catégories de Pattern Builder sans état d’activation. Relire le format installé et résoudre un indicateur enregistré par identifiant. |
| `PatternDocument` | `BacktestApp/Controls/PatternDocument.cs` | Conserver la séquence de référence, les presets, les conditions et la vue dans un document versionné. Valider les liens et remapper les identifiants à la duplication. |
| `PatternHistoryWindow` | `BacktestApp/Views/PatternHistoryWindow.cs` | Présenter et filtrer les résultats du §57. Le graphique fournit une copie chronologique des bougies clôturées. `PatternPreviewEvaluator.EvaluateHistory` décale N et réinitialise les caches à chaque bougie, sans dépendance au rendu. |
| `PatternLibraryWindow` | `BacktestApp/Views/PatternLibraryWindow.cs` | Gérer les patterns enregistrés et confirmer les remplacements et suppressions. Le canevas restaure les documents et gère son historique dans `PriceActionPatternBuilderCanvas.Patterns.cs`. |
| `PatternTermEditor` | `BacktestApp/Views/PatternTermEditor.cs` | Construire les termes numériques imbriqués des presets et des deux membres d'une comparaison. |
| `PatternComparison`, `PatternRule` | `BacktestApp/Controls/PatternRule.cs` | Conserver une comparaison par filtre, son contexte temporel et les groupes logiques immuables du pattern. |
| `PatternRuleWindow` | `BacktestApp/Views/PatternRuleWindow.cs` | Éditer une copie des conditions globales et la retourner uniquement à la validation. |
| `PatternPreviewEvaluator`, `PatternResult<T>` | `BacktestApp/Controls/PatternPreviewEvaluator.cs` | Évaluer les arbres numériques et logiques sur un instantané OHLC sans dépendance au rendu. Distinguer une valeur, une erreur et un historique insuffisant. Limiter les caches aux définitions et bougies de cet instantané. |
| `PatternGeometrySolver`, `GeometryResult`, `GeometryStatus` | `BacktestApp/Controls/PatternGeometrySolver.cs` | Traduire les contraintes de prévisualisation en un problème Z3, optimiser les quatre deltas (position de la base du corps, corps et deux mèches), reconstruire les OHLC et revérifier la solution avec le moteur décimal. Le canevas conserve séparément la séquence configurée. |
| `PriceActionWorkspaceConfiguration`, `PriceActionWorkspaceConnection`, `PriceActionConfigurationStore` | `BacktestApp/Controls/PriceActionWorkspaceCatalog.cs` | Conserver nœuds, connexions, paramètres, calcul et affichage indépendants, notifier chaque modification et protéger les définitions nommées référencées par le graphe ou une bougie. |
| `PriceActionWorkspaceNodeDocument`, `PriceActionWorkspaceOutputDocument`, `PriceActionWorkspaceDocument` | `BacktestApp/Controls/PriceActionWorkspaceDocument.cs` | Porter le schéma JSON versionné : identité, nœuds, connexions, références, conditions, sorties et affichage. |
| `PriceActionWorkspaceDocumentSerializer`, `PriceActionWorkspaceValidator` | `BacktestApp/Controls/PriceActionWorkspaceDocument.cs` | Importer uniquement des composants enregistrés, restaurer leurs types déclarés et rejeter ports invalides, doublons et cycles. |
| `SavedPriceActionWorkspace`, `PriceActionWorkspacePersistence` | `BacktestApp/Controls/PriceActionWorkspacePersistence.cs` | Conserver une bibliothèque locale versionnée de documents Price Action, écrire atomiquement et désigner la configuration restaurée au démarrage. |
| `PriceActionRenderPoint`, `PriceActionRenderItem`, `PriceActionGraphIndicatorAdapter` | `BacktestApp/Indicators/PriceActionGraphIndicatorAdapter.cs` | Adapter les sorties publiées aux treize rendus `IGraphIndicator`, avec filtrage provisoire/confirmé/invalidé et aucun calcul métier dans le rendu. |
| `PriceActionWorkspacePreview`, `PriceActionWorkspaceRuntime` | `BacktestApp/Indicators/PriceActionWorkspaceRuntime.cs` | Exécuter incrémentalement le graphe sûr avant le rendu, convertir toutes les sorties affichables, publier les composites et borner événements/objets conservés. |
| `PriceActionWorkspaceGraph` | `BacktestApp/Indicators/PriceActionWorkspaceGraph.cs` | Isoler le store, le runtime et les adaptateurs d'une combinaison Price Action sauvegardée afin que plusieurs graphes puissent être calculés et rendus simultanément. |
| `PriceActionManagerWindow` | `BacktestApp/Views/PriceActionManagerWindow.axaml(.cs)` | Rechercher les composants/presets, éditer paramètres et affichage, relier les ports, dupliquer/valider/prévisualiser le graphe et gérer son JSON versionné. |
| `PreviousCandleCountWindow` | `BacktestApp/Views/PreviousCandleCountWindow.cs` | Saisir et valider le nombre non négatif de bougies historiques demandé depuis le menu contextuel de N. |
| `CandlePreviewSettingsWindow` | `BacktestApp/Views/CandlePreviewSettingsWindow.cs` | Éditer direction, OHLC et filtres booléens attachés à une bougie, valider les invariants physiques et annuler sans modifier le store. |

### Types existants enregistrés

| Type | Projet et fichier | Responsabilité | Justification |
|---|---|---|---|
| `MarketDataFormat` | `MarketData.Core/MarketDataFormat.cs` | Centraliser les unités, l'échelle fixed-point et les tailles des formats binaires partagés. | Supprime les littéraux dupliqués entre conversion, stockage et affichage. |
| `DatasetImportUtilities`, `ImportedCandle` | `DatasetTool/DatasetImportUtilities.cs` | Mutualiser la sélection des transactions, l'agrégation OHLCV, l'écriture des bougies et les conventions d'identification des imports. | Garantit un comportement identique aux importeurs MBO et MBP-10 sans recopier leur pipeline commun. |
| `ChartPalette` | `BacktestApp/Controls/ChartPalette.cs` | Exposer au rendu C# les couleurs globales du thème et les couleurs spécialisées des indicateurs. | Évite les couleurs codées en dur dispersées tout en conservant `App.axaml` comme source du thème. |
| `ChartIndicatorPlacement` | `BacktestApp/Controls/ChartIndicatorCatalog.cs` | Distinguer un indicateur superposé au graphique d'un indicateur rendu dans un panneau. | Évite de déduire l'emplacement depuis un nom ou un type graphique. |
| `ChartIndicatorDefinition` | `BacktestApp/Controls/ChartIndicatorCatalog.cs` | Décrire la clé, le nom, l'emplacement et la fabrique optionnelle d'un indicateur. | Le catalogue expose des métadonnées immuables et ne conserve aucune instance active. |
| `ChartIndicatorCatalog` | `BacktestApp/Controls/ChartIndicatorCatalog.cs` | Répertorier les indicateurs disponibles et centraliser leurs fabriques. | Permet au menu et au graphique de partager une seule liste sans branches dupliquées. |
| `ActiveIndicatorListControl` | `BacktestApp/Controls/ActiveIndicatorListControl.axaml.cs` | Afficher une colonne compacte, réductible et défilable d'indicateurs actifs avec suppression individuelle. | Réutilise exactement le même composant sur le graphique et dans le panneau d'indicateurs. |
| `ChartCrosshair` | `BacktestApp/Controls/ChartCrosshair.cs` | Encapsuler le mode, la position, la visibilité, la bougie survolée et le rendu du guide de pointeur. | Le crosshair et Rewind partagent un état conservé mais possèdent des comportements de rendu distincts. |
| `ChartCrosshairMode` | `BacktestApp/Controls/ChartCrosshair.cs` | Définir explicitement les modes `Standard` et `Rewind`. | Remplace un booléen de rendu dispersé par un état métier explicite et extensible. |
| `ChartCrosshairStyle` | `BacktestApp/Controls/ChartCrosshair.cs` | Décrire de façon immuable les axes, le trait, la palette du libellé et le voile latéral rendus pour un mode. | Fournit un contrat observable et testable sans exposer les objets de dessin internes. |
| `ChartReplayState` | `BacktestApp/Controls/ChartReplayState.cs` | Encapsuler la limite temporelle visible du replay sans tronquer le buffer chargé. | Empêche toute donnée future d'atteindre le rendu, le survol, l'auto-échelle ou les indicateurs après un saut Rewind. |
| `ChartCandleWindowPolicy` | `BacktestApp/Controls/ChartCandleWindowPolicy.cs` | Centraliser la cible normale, la limite visible exceptionnelle, les marges de préchargement et les calculs de zoom lors d'une bascule de timeframe. | Évite de disperser les valeurs 1 024/6 144/512 entre le buffer, le rendu et la navigation, tout en gardant les calculs testables sans interface. |
| `ChartTimeViewport` | `BacktestApp/Controls/ChartTimeViewport.cs` | Porter le centre temporel et l'échelle horizontale partagés par plusieurs graphiques alignés. | Synchronise OHLCV et CVD sans coupler leurs échelles verticales ni recopier leurs états de pan/zoom. |
| `ChartPlotLayout` | `BacktestApp/Controls/ChartPlotLayout.cs` | Centraliser la géométrie commune des axes X/Y et de la zone de tracé. | Garantit l'alignement temporel de deux graphiques superposés et évite des constantes de layout divergentes. |
| `ReplayTimeline` | `BacktestApp/Controls/ReplayTimeline.cs` | Lire la timeline OHLCV source la plus fine, agréger une bougie partielle ou émettre séquentiellement les agrégats d'un pas. | Sépare les accès binaires et le calcul OHLCV de l'orchestration graphique, avec une seule lecture source même lorsque le pas contient plusieurs bougies d'évaluation. |
| `ReplayPlaybackController` | `BacktestApp/Controls/ReplayPlaybackController.cs` | Cadencer l'action Next du replay et porter son état Play/Pause ainsi que sa vitesse. | Isole la planification Avalonia de la fenêtre et réutilise l'unique logique temporelle de `CandleChartControl.StepReplay`. |
| `ChartAxisLabelVariant` | `BacktestApp/Controls/ChartAxisLabelRenderer.cs` | Identifier les variantes standard, accentuée, neutre, jaune et verte des étiquettes du graphique. | Conserve les différences de palette sans dupliquer leur géométrie. |
| `ChartAxisLabelStyle` | `BacktestApp/Controls/ChartAxisLabelRenderer.cs` | Décrire immuablement couleurs, typographie, espacements et rayon d'une étiquette d'axe. | Rend les variantes observables et testables sans valeurs dispersées. |
| `ChartAxisLabelRenderer` | `BacktestApp/Controls/ChartAxisLabelRenderer.cs` | Mesurer et dessiner toutes les étiquettes d'axe avec une géométrie arrondie commune et un texte noir/blanc contrasté. | Uniformise le prix courant, le crosshair, Rewind et les ordres tout en dérivant le fond de la couleur de leur axe. |
| `ChartAxisValueFormatter` | `BacktestApp/Controls/ChartAxisValueFormatter.cs` | Centraliser les formats temporels UTC et les prix affichés sur les axes. | Évite les cultures et formats dispersés : jour/date/heure sur X, espaces de milliers et deux décimales avec virgule sur Y. |
| `NqFuturesContract` | `BacktestApp/Controls/NqFuturesContract.cs` | Centraliser le tick NQ de 0,25, sa valeur de 5 USD et le calcul/formatage du résultat potentiel. | Le ticket, le placement des protections et leurs libellés partagent les mêmes paramètres de contrat sans littéraux dupliqués. |
| `SimulatedOrderKind` | `BacktestApp/Controls/SimulatedOrderOverlay.cs` | Distinguer explicitement les simulations Market et Limit. | Évite des branches fondées sur les libellés et porte leurs différences de comportement. |
| `SimulatedOrderSide` | `BacktestApp/Controls/SimulatedOrderOverlay.cs` | Porter la direction Buy ou Sell avec une valeur signée compacte. | Permet de calculer le résultat directionnel sans booléen ambigu. |
| `SimulatedOrderValueState` | `BacktestApp/Controls/SimulatedOrderOverlay.cs` | Représenter l'état latent négatif, neutre ou positif sur un octet signé. | Évite de recalculer le signe du résultat lors du rendu futur. |
| `SimulatedOrderStatus` | `BacktestApp/Controls/SimulatedOrderOverlay.cs` | Distinguer un brouillon Limit, un ordre en attente et un ordre actif sur un octet signé. | Empêche l'évaluation avant confirmation et verrouille le déplacement après franchissement sans confondre type et cycle de vie. |
| `SimulatedOrderTriggerDirection` | `BacktestApp/Controls/SimulatedOrderOverlay.cs` | Mémoriser si un Limit attend une traversée au-dessus ou en dessous du prix courant. | Découple le sens de déclenchement de la direction Buy/Sell et permet de placer chaque type des deux côtés du cours. |
| `SimulatedOrderOutcome` | `BacktestApp/Controls/SimulatedOrderOverlay.cs` | Encoder `Invalid=-1`, `StopLoss=0`, `TakeProfit=1` et la clôture manuelle. | Fournit un résultat métier compact, explicite et stable pour l'historique. |
| `SimulatedOrder` | `BacktestApp/Controls/SimulatedOrderOverlay.cs` | Représenter immuablement un ordre simulé avec identité, type, direction, état, prix et résultat latent fixed-point. | Préserve les invariants : Market actif et fixe, Limit déplaçable uniquement tant qu'il est en attente. |
| `CompletedSimulatedOrder` | `BacktestApp/Controls/SimulatedOrderOverlay.cs` | Conserver le type, l'entrée, la sortie, le résultat réalisé et la cause de fin d'un ordre actif. | Enregistre SL, TP, état invalide ou clôture manuelle après le retrait de l'overlay. |
| `SimulatedOrderStatistics` | `BacktestApp/Controls/SimulatedOrderOverlay.cs` | Exposer un instantané immuable des nombres et pourcentages SL, TP et invalides ainsi que de la valeur nette SL/TP fixed-point. | Permet à l'interface de présenter le bilan sans reparcourir l'historique des ordres à chaque pas de replay. |
| `StrategyConditionField` | `BacktestApp/Controls/StrategyBuilder.cs` | Identifier les champs OHLCV utilisables par une expression. | Évite d'interpréter des libellés UI dans le moteur logique. |
| `StrategyComparisonOperator` | `BacktestApp/Controls/StrategyBuilder.cs` | Encoder `<`, `>`, `<=`, `>=` et `=` indépendamment de leur affichage. | Fournit des comparaisons compactes et directement évaluables. |
| `StrategyLogicalOperator` | `BacktestApp/Controls/StrategyBuilder.cs` | Distinguer les groupes logiques AND et OR. | Représente explicitement les parenthèses logiques imbriquées. |
| `StrategyEvaluationContext` | `BacktestApp/Controls/StrategyBuilder.cs` | Fournir les valeurs OHLCV entières évaluées par un arbre de stratégie. | Conserve prix fixed-point et volume brut sans conversion pendant l'évaluation. |
| `StrategyExpression` | `BacktestApp/Controls/StrategyBuilder.cs` | Définir le contrat immuable commun des nœuds de l'arbre logique. | Permet de composer récursivement feuilles et groupes sans branches UI. |
| `StrategyComparisonExpression` | `BacktestApp/Controls/StrategyBuilder.cs` | Comparer un champ OHLCV à un seuil. | Porte une condition simple pouvant rester seule ou appartenir à tout groupe. |
| `StrategyBetweenExpression` | `BacktestApp/Controls/StrategyBuilder.cs` | Vérifier qu'un champ appartient à un intervalle inclusif validé. | Modélise BETWEEN comme une feuille atomique avec deux bornes ordonnées. |
| `StrategyGroupExpression` | `BacktestApp/Controls/StrategyBuilder.cs` | Regrouper et nommer récursivement des expressions avec AND ou OR. | Chaque groupe équivaut à une paire de parenthèses et peut contenir d'autres groupes. |
| `StrategyDefinition` | `BacktestApp/Controls/StrategyBuilder.cs` | Représenter une stratégie nommée et la racine immuable de son expression. | La définition validée reste indépendante des modifications ultérieures de l'éditeur. |
| `StrategyBuilder` | `BacktestApp/Controls/StrategyBuilder.cs` | Ajouter, éditer, déplacer, retirer, réinitialiser et valider des expressions dans n'importe quel groupe. | Reconstruit immuablement les branches modifiées, refuse les cycles et protège les instantanés créés. |
| `StrategyTreeControl` | `BacktestApp/Controls/StrategyTreeControl.axaml.cs` | Rendre et réordonner l'arbre sous forme de groupes repliables, indentés, nommables et configurables AND/OR. | Isole la représentation récursive, la sélection et les intentions de glisser-déposer du moteur logique. |
| `SimulatedOrderAxisKind` | `BacktestApp/Controls/SimulatedOrderOverlay.cs` | Distinguer les axes enfants Stop Loss jaune et Take Profit vert. | Fournit une identité stable pour valider, déplacer ou supprimer chaque limite sans duplication. |
| `SimulatedOrderAxis` | `BacktestApp/Controls/SimulatedOrderOverlay.cs` | Conserver immuablement l'ordre parent, le rôle SL/TP et le prix fixed-point d'un axe auxiliaire. | Rend explicite la propriété des limites et permet leur suppression en cascade avec l'ordre bleu. |
| `SimulatedOrderOverlay` | `BacktestApp/Controls/SimulatedOrderOverlay.cs` | Gérer, évaluer, rendre, déplacer et fermer les ordres et leurs limites à partir des prix OHLC déjà chargés. | Isole le cycle de vie des ordres sans recalculer les données de marché ni conserver des zones de clic obsolètes. |

| `OrderTicketType` | `BacktestApp/Controls/OrderTicketControl.cs` | Identifier les modes Market, Limit et Stop sélectionnables dans le ticket d'ordre. | Remplace des libellés interprétés par un état compact et explicite. |
| `OrderTicketControl` | `BacktestApp/Controls/OrderTicketControl.cs` | Porter l'état, les zones interactives, le déplacement et le rendu dessiné du ticket d'ordre Buy/Sell. | Une seule instance réutilisable conserve la charte du graphique sans dupliquer une fenêtre ou disperser son état dans `MainWindow`; elle délègue l'exécution au moteur d'ordres existant. |
| `DockableBottomPanelController` | `BacktestApp/Controls/DockableBottomPanelController.cs` | Déplacer, réduire ou masquer une même instance de panneau, puis restaurer sa hauteur et son séparateur. | Encapsule le cycle détacher/rattacher/réduire sans dupliquer le contenu ni charger cette responsabilité dans `MainWindow`. |
| `DockableWorkspacePanel` | `BacktestApp/Controls/DockableWorkspacePanel.axaml.cs` | Fournir l'en-tête, les icônes Lucide, la réduction et la surface communes des panneaux ancrables. | Le panneau inférieur et le panneau d'indicateurs partagent la même coque et les mêmes évolutions de charte. |
| `CvdChartControl` | `BacktestApp/Controls/CvdChartControl.cs` | Dessiner les bougies CVD, ses axes et son état de chargement, avec un Y autonome et le viewport X partagé. | Remplace le placeholder par un graphique performant qui ne parcourt que les bougies temporellement visibles. |
| `CvdDatasetLoader` | `BacktestApp/Controls/CvdDatasetLoader.cs` | Lire séquentiellement les binaires MBO ou MBP-10 et produire la série CVD d'un unique instrument. | Raccorde le moteur CVD existant à l'interface sans JSON, sans mélange de schémas ni d'échéances. |
| `CvdCandleAggregator` | `BacktestApp/Controls/CvdCandleAggregator.cs` | Agréger la série CVD de base à 1 seconde vers la timeframe d'affichage sans recalculer le cumul. | Évite toute relecture des volumineux binaires MBO/MBP-10 lors d'un changement de timeframe et permet d'annuler une projection obsolète. |
| `StrategyBuilderControl` | `BacktestApp/Views/StrategyBuilderControl.axaml.cs` | Présenter l'édition d'un nom et d'une liste dynamique de conditions OHLCV. | Le composant graphique orchestre `StrategyBuilder` sans porter les futures règles d'exécution. |
| `CvdSourceSchema` | `DatasetTool/CvdModels.cs` | Distinguer une source MBO d'une source MBP-10. | Interdit de cumuler deux schémas couvrant les mêmes transactions. |
| `CvdResetMode` | `DatasetTool/CvdModels.cs` | Décrire les resets aucun, journalier, hebdomadaire, RTH, ETH ou personnalisé. | Rend la frontière de cumul explicite et testable. |
| `CvdDisplayMode` | `DatasetTool/CvdModels.cs` | Choisir courbe de clôtures ou bougies OHLC. | Sépare la donnée CVD de son rendu. |
| `CvdRolloverPolicy` | `DatasetTool/CvdModels.cs` | Choisir contrats séparés, reset au rollover ou conservation du cumul. | Empêche tout mélange implicite d'échéances Futures. |
| `DatabentoFlags` | `DatasetTool/CvdModels.cs` | Nommer les bits de qualité et de nature Databento. | Évite de comparer un champ de bits à une valeur unique. |
| `CvdInstrumentKey` | `DatasetTool/CvdModels.cs` | Identifier une série par publisher, instrument et symbole. | Respecte la portée réelle de `instrument_id`. |
| `CvdMarketEvent` | `DatasetTool/CvdModels.cs` | Porter l'événement minimal normalisé nécessaire au CVD. | Découple le calcul des structures MBO et MBP-10. |
| `CvdOptions` | `DatasetTool/CvdModels.cs` | Valider timeframe, reset, fuseau, rendu, déduplication et rollover. | Centralise les invariants de configuration. |
| `CvdTimeZones` | `DatasetTool/CvdModels.cs` | Résoudre les quatre fuseaux IANA supportés avec repli Windows. | Garde des resets identiques entre plateformes .NET. |
| `CvdCandle` | `DatasetTool/CvdModels.cs` | Conserver OHLC du cumul, volumes classifiés, delta, compte et qualité. | Porte et valide toutes les égalités métier du CVD. |
| `CvdDataQualityIssueKind` | `DatasetTool/CvdModels.cs` | Classer gaps, flags qualité et événements tardifs. | Fournit des diagnostics compacts. |
| `CvdDataQualityIssue` | `DatasetTool/CvdModels.cs` | Signaler instrument, timestamp, séquence et cause d'une anomalie. | Identifie les périodes potentiellement incomplètes. |
| `CvdEventNormalizer` | `DatasetTool/CvdEventNormalizer.cs` | Normaliser MBO, MBP-10 et JSON en `CvdMarketEvent`. | Préserve les nanosecondes et unifie historique et temps réel. |
| `CumulativeVolumeDeltaProcessor` | `DatasetTool/CumulativeVolumeDeltaProcessor.cs` | Orchestrer cumul, resets, agrégation, gaps, déduplication et qualité. | Maintient un état borné sans charger les transactions et plafonne à 4 096 les descriptions d'anomalies conservées, tout en comptant leur total. |
| `CvdTradeFilter` | `DatasetTool/CumulativeVolumeDeltaProcessor.cs` | Accepter exclusivement `action=T`. | Écarte explicitement Add, Cancel, Modify, Reset et Fill. |
| `CvdDeltaCalculator` | `DatasetTool/CumulativeVolumeDeltaProcessor.cs` | Transformer B/A/N en delta positif, négatif ou nul. | N'infère jamais l'agresseur depuis le prix. |
| `CvdSourceReader` | `DatasetTool/CvdSourceReader.cs` | Lire séquentiellement JSON, MBO binaire ou MBP-10 binaire et publier sa progression. | Offre un chemin incrémental commun au backtest et au live; le chemin CVD MBP-10 ignore sans allocation les dix niveaux de profondeur. |

## Objets graphiques structurants existants

La surface du graphique, ses axes et le panneau d'indicateurs appartiennent à
`ChartAndAxesGroup`. Ce groupe appartient à `ChartWorkspaceRegion` avec la barre
de replay placée juste dessous sur une ligne fixe de 31 px. Le séparateur du
panneau inférieur redimensionne donc le conteneur complet et non la barre
isolément. Les deux panneaux utilisent `DockableWorkspacePanel`; le contenu
détachable inférieur est organisé en onglets, avec `Résumé` comme première vue.

| Type | Responsabilité graphique |
|---|---|
| `CandleChartControl` | Contrôle Avalonia du graphique, découpé en fichiers partiels par responsabilité technique. |
| `ChartCrosshair` | Objet avec état chargé du crosshair standard, du mode Rewind, du voile temporel et du libellé de l'axe X. |
| `ChartReplayState` | Filtre temporel avec état séparant les données préchargées des bougies autorisées à l'affichage. |
| `ReplayTimeline` | Source locale du replay permettant de reconstruire une bougie partielle sans exposer ses données futures. |
| `ReplayPlaybackController` | Contrôleur de lecture continue qui transforme une vitesse en cadence de pas Next, sans logique de marché dupliquée. |
| `ChartAxisLabelRenderer` | Objet partagé des étiquettes d'axe, avec rayon commun et variantes de palette explicites. |
| `ChartAxisValueFormatter` | Objet statique partagé des conventions textuelles des axes X et Y. |
| `SimulatedOrderOverlay` | Objet graphique avec état chargé des lignes Market/Limit, des axes auxiliaires jaune/vert, de leurs libellés et de leurs interactions. |
| `OrderTicketControl` | Contrôle Avalonia dessiné et déplaçable qui présente, édite et valide un ticket Buy/Sell unique au-dessus du graphique. |
| `DockableBottomPanelController` | Contrôleur du panneau inférieur pleine largeur, redimensionnable lorsqu'il est ancré et déplaçable lorsqu'il est détaché. |
| `DockableWorkspacePanel` | Coque graphique réutilisée par les panneaux `WORKSPACE` et `INDICATORS`. |
| `StrategyBuilderControl` | Éditeur graphique de stratégie qui produit une `StrategyDefinition` validée; `MainWindow` l'évalue sur la dernière bougie affichée et publie le résultat dans Debug. |
| `IGraphIndicator` | Contrat commun d'alimentation, de remise à zéro et de rendu des indicateurs. |
| `SessionHighLowIndicator` | Calcul et rendu des zones haut/bas de session. |
| `SilverBulletIfvgTargetIndicator` | Calcul et rendu du scénario Silver Bullet, des IFVG, cibles et stops. |
| `FvgIndicator` | Calcul et rendu des fair value gaps. |
| `LiquidityLevelsIndicator` | Calcul et rendu des niveaux de liquidité. |
