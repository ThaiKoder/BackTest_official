# Strategy Builder — graphique de scénario commun X/Y

Ce document décrit la refonte graphique du Strategy Builder. Il réunit l'audit
de la phase 1, l'architecture retenue et la documentation fonctionnelle des
phases suivantes. Base auditée : `master` @ `a10e685`. Build Debug OK, 892/892
tests réussis avant toute modification.

## 1. Audit — inventaire fonctionnel (phase 1)

Légende : ✅ réutilisé tel quel · 🟡 réutilisé avec extension · 🔴 absent avant la refonte.

### 1.1 Price Action Studio, presets et patterns

| Capacité | Interface | Modèle / moteur | Persistance | Tests | Réutilisation |
|---|---|---|---|---|---|
| Rendu des bougies de prévisualisation | `PatternAnnotationRenderer.DrawCandle` (mèche 1 px, corps plein ≥ 2 px) | `CandlePreviewConfiguration` (MarketData.Core) | — | `PriceActionCandleSequenceTests`, `PatternLibraryGalleryTests` | ✅ Composant unique déjà partagé par le Pattern Builder, l'éditeur d'expressions, les vignettes de presets et de patterns |
| Couleur des directions | `PatternAnnotationRenderer.DirectionColor` | `CandleDirectionConstraint` Both/Bullish/Bearish | — | idem | 🟡 Both utilisait `Palette.Accent` (#134EC3), plus sombre que le vert et le rouge et proche des annotations bleues |
| Annotations mathématiques | points bleus, tirets, mesures à extrémités (`PatternAnnotationRenderer.Draw/DrawPoint`) | `PatternAnnotation`, `PatternIllustrationBuilder.Characteristic` | — | `PatternExpressionEditorTests` | ✅ |
| Éditeur de presets (texte + graphique) | `PatternExpressionEditor`, `PatternExpressionChart`, `PatternPresetGallery` | `PatternExpressionSyntax` (parse/format), `PatternTerm` | `PatternDocument.Presets` | `PatternExpressionEditorTests`, `PatternExpressionSyntaxTests` | ✅ Indépendant des patterns et des stratégies |
| Évaluation des presets | — | `PatternPreviewEvaluator` (decimal, cache, cycles, `Missing`) | — | nombreux | ✅ |
| Pattern Builder | `PriceActionPatternBuilderCanvas`, `PriceActionCandleSequenceControl` | `CandleSequencePreview`, `PatternRule` AND/OR/NOT, `PatternComparison` | `PatternDefinitionStore` (JSON v5) | `PriceActionPatternBuilderTests`… | ✅ |
| Bibliothèque de patterns (grille) | `PatternLibraryWindow`, `GalleryTile`, `PatternIllustrationControl` | `PatternDocument` | idem | `PatternLibraryGalleryTests` | ✅ Vignettes générées depuis les bougies enregistrées |
| Solveur Delta (Z3) | résultat sous le graphique du builder | `PatternGeometrySolver.Solve(sequence, library)` : DeltaY, DeltaBody, DeltaUpperWick, DeltaLowerWick | — | `PriceActionDeltaTests` | ✅ Par séquence ; 🔴 aucune contrainte entre séquences |
| Rectangles et lignes de patterns | panneau « Rectangles et lignes » | `PatternRectangle`, `RectangleLayer`, `RectangleState` | `PatternDocument.Rectangles` | `PriceActionRectangle*Tests` | ✅ Référencés par les stratégies via `ObjectField` / `LinePriceAt` |
| Dessins manuels et outil RR | `ManualDrawingController`, `ManualRiskReward`, `RiskRewardPresentation` | coordonnées ns + prix du graphique principal | non persistés | `ManualRiskReward*Tests` | 🟡 Liés aux projections de `CandleChartControl` ; le formatage RR est réutilisable |

### 1.2 Strategy Builder et moteur

| Capacité | Interface avant refonte | Modèle / moteur | Réutilisation |
|---|---|---|---|
| Stratégies (CRUD, duplication, suppression confirmée) | `StrategyBuilderView` (formulaires, cartes d'étapes) | `StrategyDocument` immuable, identifiants stables | ✅ Source unique de vérité |
| Étapes : pattern déclencheur, signal État/Événement, mode Ouverture/Clôture/Temps, persistance, conflit, délai, timeframe d'étape et de pattern | éditeur d'étape | `StrategyStep` | ✅ |
| Conditions de validation et d'invalidation, groupes AND/OR, NOT | arbre de conditions | `StrategyCondition`, `StrategyComparison` | ✅ |
| Expressions typées (prix, temps avec fuseau explicite, instrument, objets, occurrences, étapes) | `StrategyTermEditor` (sélecteurs) dont prix via `PatternTermEditor` | `StrategyTerm`, `StrategyExpressionEvaluator` | 🟡 L'éditeur texte « tableur » n'était pas proposé dans les stratégies |
| Références entre étapes | `OccurrencePrice`, `ObjectField`, `StepValidatedAt` | `StrategyOccurrenceReference(Selector = Step)` | ✅ Une étape **sans pattern** n'expose que son instant de validation (pas ses bougies) |
| Position : Long/Short, marché ou limite, SL, TP en expression ou en R, quantité, RR minimum, expiration | carte Position | `StrategyPositionPlan` | ✅ |
| Validation statique | liste d'anomalies | `StrategyDocument.Diagnose` | ✅ |
| Backtest visuel (Replay) et rapide | `RunCard`, journal, `StrategyChartLayer` | `StrategyRunner`, `StrategyFastBacktest`, `StrategyReplaySession` | ✅ Indépendants du rendu |
| Résultats et filtres de marqueurs | journal | `StrategyResultStore`, `StrategyStatistics` | ✅ |
| Annuler / Rétablir | 🔴 absent dans le Strategy Builder | — | à ajouter |
| Représentation graphique des étapes | 🔴 cartes textuelles uniquement | — | à ajouter |

### 1.3 Composants graphiques

- **Transformations** : `PatternChartLayout` (créneaux régulièrement espacés,
  échelle de prix unique par dessin) ; `CandlePreviewPriceScale` (domaine
  0–100) ; `ChartTimeViewport` et `ChartPlotLayout` du graphique principal
  (temps réel, non adaptés à un scénario synthétique).
- **Sélection** : `PatternExpressionChart.Find` (cercle de 9 px pour un niveau,
  bande de 5 px pour une mesure, points prioritaires sur les mesures, menu pour
  les caractéristiques superposées) — repris pour le graphique de scénario.
- **Undo/Redo** : instantanés du canevas Pattern Builder ; aucun dans les stratégies.
- **Zoom et déplacement** : canevas Pattern Builder (transformation globale) et
  graphique principal ; aucun dans les stratégies.

### 1.4 Écarts documentés / prévus seulement

- Lignes inclinées dans les patterns : reportées (décision D2 de
  `STRATEGY_BUILDER_AUDIT.md`). Seules les lignes horizontales existent.
- `OnUpdate`, sorties partielles, Break Even, Trailing Stop : non implémentés
  dans le moteur ; ils ne sont pas ajoutés par cette refonte (§180, §268).
- Un seul instrument défini (NQ) : TickSize 0,25, TickValue 5 USD.

## 2. Architecture retenue

Trois options ont été comparées :

| Option | Avantages | Inconvénients |
|---|---|---|
| 1. Intégrer le Strategy Builder dans Price Action Studio | Un seul écran | Mélange l'édition d'un pattern autonome et la composition d'une stratégie ; risque élevé sur le canevas du builder |
| **2. Interfaces distinctes partageant les composants** | Aucune régression des éditeurs existants, réutilisation directe des moteurs | Deux fenêtres |
| 3. Environnement commun à plusieurs modes | Cohérence maximale | Refactorisation lourde du canevas Pattern Builder sans gain fonctionnel |

**Choix : option 2.** Les trois capacités restent indépendantes : presets
(`PatternPresetWindow`), patterns (Pattern Builder) et stratégies (onglet
Strategy Builder). Le Strategy Builder reçoit un **graphique de scénario
commun X/Y** construit exclusivement avec les composants existants :

```text
 StrategyDocument (métier, inchangé, source unique) ── StrategyDefinitionStore (strategies.json)
        │                                   ▲
        │ lecture                          │ commandes explicites (ajout, comparaison, ordre…)
        ▼                                   │
 StrategyScenario.Build ◄── StrategyScenarioLayout (présentation seule) ── StrategyScenarioLayoutStore (strategy-layouts.json)
   │  bougies : PatternDocument.Sequence + PatternGeometrySolver (Delta) + retouches manuelles (4 Deltas)
   │  axes : temps en ns (proportionnel ou compressé), prix illustratifs communs
   │  comparaisons : PatternIllustrationBuilder.Characteristic → points / tirets / mesures
   ▼
 StrategyScenarioChart (Avalonia) : PatternAnnotationRenderer, caméra zoom/déplacement, en-têtes d'étapes
   │
   └─ Simulation graphique : StrategyScenario.ToBaseSeries → StrategyRunner + StrategyFastBacktest (moteur réel)
```

Principes :

1. **Métier et présentation séparés.** La disposition (positions illustratives,
   translations, retouches de bougies, mode d'affichage) est enregistrée dans un
   fichier distinct, indexé par l'identifiant de stratégie. Elle n'entre ni dans
   `strategies.json`, ni dans l'empreinte des résultats, ni dans le moteur.
2. **Aucun second moteur.** Les valeurs affichées viennent de
   `PatternPreviewEvaluator` ; la simulation graphique exécute le vrai
   `StrategyRunner` sur une série synthétique ; le moteur ne lit jamais de pixels.
3. **Aucune condition implicite.** Déplacer une étape ou retoucher une bougie ne
   crée, ne modifie et ne supprime aucune condition. Une comparaison n'est créée
   que par la commande explicite « Comparer ».
4. **Formulaires conservés.** Les cartes d'étapes et éditeurs détaillés restent
   la représentation structurée (§196) et le panneau de propriétés (§195).

### 2.1 Bougies Bullish, Bearish et Both (exigence complémentaire)

Le meilleur rendu existant est `PatternAnnotationRenderer`, déjà commun à tous
les éditeurs. La refonte de Both se limite donc à la couleur et au contraste :
une couleur de thème dédiée `Palette.CandleBoth`, de luminance comparable au
vert et au rouge, et un liseré sombre autour des points d'annotation pour qu'ils
restent lisibles sur une bougie bleue. Géométrie, proportions, interactions et
points de contrôle sont strictement identiques pour les trois types.

## 3. Plan des phases

| Phase | Livrable | Composants réutilisés |
|---|---|---|
| 1 | Cet audit | — |
| 2 | Palette Both, contraste des points, modèle de disposition et magasin séparé | `PatternAnnotationRenderer`, conventions de `StrategyDefinitionStore` |
| 3–4 | Graphique commun : axes, caméra, en-têtes, sélection et déplacement des étapes | `PatternChartLayout` (principes), `TimeframeCatalog` |
| 5 | Retouches de bougies (4 Deltas, translation de l'étape) et réinitialisation | `CandleSequencePreview`, invariants OHLC |
| 6–8 | Points bleus, comparaisons graphiques réelles, formule texte dans les stratégies | `PatternIllustrationBuilder`, `PatternExpressionSyntax`, `StrategyComparison` |
| 7 | Étape depuis un pattern de la bibliothèque (grille) | `PatternIllustrationControl`, `GalleryTile` |
| 9 | Rectangles et lignes des patterns sur le graphique commun | `PatternDocument.Rectangles` |
| 10 | Axe proportionnel ou compressé, bougies simultanées | `TimeframeCatalog` |
| 11 | Solveur : Z3 par pattern, translation d'étape pour l'inter-étapes | `PatternGeometrySolver` |
| 12 | Ordre métier explicite, connexions, incohérence ordre/position | `StrategyDocument.MoveStep` |
| 13 | Déclencheur et RR sur le graphique | `StrategyPositionPlan`, `FuturesInstrument` |
| 14–15 | Persistance de la disposition, simulation sur le moteur réel | `StrategyRunner`, `StrategyFastBacktest` |
| 16–17 | Nettoyage, documentation, validation | — |
