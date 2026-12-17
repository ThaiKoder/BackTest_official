# Unification Pattern Builder / Strategy Builder et solveur Delta global — Phase 1 : audit

Audit réalisé sur `master` @ `4ff39d3`. Aucun code de production n'a été modifié.
Trois fichiers non suivis préexistants (`Futures fonctionnalité.txt`,
`PHASE1_COMPLIANCE_AUDIT.md`, `Price_Action_Studio_prompt_adapte.txt`) sont
laissés intacts.

## 0. Base de référence mesurée

| Vérification | Résultat |
|---|---|
| `dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj` (Debug, compilation incluse) | **1048 / 1048 réussis**, 32 s |
| Bibliothèque versionnée `Patterns/PriceAction/price-action-workspaces.json` | 118 patterns, 304 bougies, 410 comparaisons, tous vrais avec le solveur actuel (README) |
| Vérification graphique réelle | Non effectuée dans cette phase (aucune modification à observer) |

La bibliothèque de 118 patterns constitue le corpus de non-régression naturel du
solveur (§114, §199) : chaque pattern doit rester vrai et ses détections
inchangées.

## 1. Où vivent les deux Builders

| | Pattern Builder | Strategy Builder |
|---|---|---|
| Hôte | Fenêtre `PriceActionManagerWindow` (bouton Price Action Studio) | Onglet « Stratégie » du panneau inférieur de `MainWindow` |
| Vue | `PriceActionPatternBuilderCanvas` (+ `.Options`, `.Patterns`, `.Rectangles`) | `StrategyBuilderView` (+ `.Scenario`, `.Journal`, `.FastBacktest`) |
| Graphique | `PriceActionCandleSequenceControl` : surface sans axe, zoom et déplacement propres | `StrategyScenarioChart` : axes X temps / Y prix, caméra, grille, en-têtes d'étapes |
| Modèle métier | `PatternDocument` v5 (séquence, presets, `PatternRule`, rectangles/lignes, axe simulé) | `StrategyDocument` (étapes `StrategyStep`, `StrategyCondition`, `StrategyPositionPlan`) |
| Présentation | Zoom/offset **dans** `PatternDocument` ; prix configurés **dans** la séquence | `StrategyScenarioLayout` dans `strategy-layouts.json` (séparé) |
| Persistance | `PatternDefinitionStore` → `price-action-workspaces.json` (+ `chart-N.json` par graphique) | `StrategyDefinitionStore` → `strategies.json` |

## 2. Inventaire du Pattern Builder (vérifié dans le code)

| Domaine | Fonctionnalité | Implémentation |
|---|---|---|
| Bougies | N seule à la création, type Both, domaine 0–100 | `PatternDocument.New`, `CandleSequencePreview.Create(0)` |
| | Nombre de bougies précédentes X (menu de N uniquement) ; identifiants et `BarsAgo` conservés ; refus de retirer une bougie référencée | `CandleSequencePreview.Resize` |
| | Direction Both/Bullish/Bearish, 4 prix de prévisualisation, Appliquer/Annuler | `CandlePreviewSettingsWindow`, `EnforceDirection`, `Reflow` (pas constant de 12, Both alignée sur la précédente) |
| | Couleurs bleu/vert/rouge, mèche 1 px, corps ≥ 2 px | `PatternAnnotationRenderer.DrawCandle/DirectionColor`, `Palette.CandleBoth` |
| | Survol High/Low/bords du corps, point bleu cerclé, sélection structurée (caractéristiques superposées) | `PriceActionCandleSequenceControl`, `CandleInteractionZone` → `CandleCharacteristic` |
| Conditions | « Ajouter une comparaison… » (l'ancien « Ajouter un filtre… », identique, est retiré) ; opérandes ancrés sur l'entrée **E** ou sur **N** avec décalage | `PatternRuleWindow`, `PatternTermEditor`, `PatternComparison(CandleId, …)` |
| | Opérateurs `== != > >= < <= ≈` (≈ avec tolérance) ; Percent, Negate, Group | `PatternComparison.Operators` |
| | Groupes AND/OR imbriqués, NOT par ligne, « Inclure » + « Grouper », compteur | `PatternRule(UseOr, Negated)` |
| | Références directes protégeant bougies et presets | `FilterReferences`, `PatternDocument.Link/Validate` |
| Presets | 23 définitions par défaut (17 OHLC + 6 historiques), presets utilisateur, Dupliquer, Restaurer, protection des presets utilisés, rétablissement des modèles supprimés | `PatternPresetLibrary`, `PatternPresetWindow` |
| | Éditeur « tableur » : saisie, suggestions, coloration, diagnostics, Ctrl+Z/Y, insertion graphique, `abs sign min max avg param` | `PatternExpressionEditor`, `PatternExpressionSyntax`, `PatternExpressionChart` |
| | Vignettes générées (points, tirets, mesures, badge `ƒ(x)`), grisage des cycles | `PatternPresetGallery`, `PatternIllustrationBuilder` |
| Évaluation | Moteur décimal unique, cache, cycles, `Missing` / erreur | `PatternPreviewEvaluator` |
| | Statut sous le graphique (Vrai / Faux / Invalide / Indisponible / Contradiction / Non résolu), ΔY des 8 dernières bougies au survol | `UpdatePreview` |
| Solveur | Z3, 4 Deltas, minimisation lexicographique forme → proportions → déplacements ; marges de visibilité (6 px) facultatives | `PatternGeometrySolver` (voir §5) |
| Objets | Rectangles : côtés, diagonale, choix de deux points, ancrages en bougies/minutes/date UTC, largeur/hauteur initiales, expressions conditionnelles, côtés infinis, apparence, prolongements, invalidation par M | `PriceActionPatternBuilderCanvas.Rectangles/Options`, `PatternRectangle` |
| | Lignes horizontales : ancrage A/B, prix seul, X de A/B, prolongements, invalidation | idem (`Options.IsLine`) |
| | Axe simulé (date de N, pas en minutes) | `RectanglePreviewAxis` |
| Essais | « Évaluer sur le graphique » (N = dernière bougie du tampon, replay respecté) ; « Historique… » (toutes les bougies chargées, filtres) | `PatternHistoryWindow` |
| Bibliothèque | Grille de vignettes, recherche, catégories (créer/renommer/classer), tri par nombre de bougies, Charger/Dupliquer/Supprimer, entrées illisibles estompées, « En cours d'édition » | `PatternLibraryWindow`, `GalleryTile`, `PatternIllustrationControl` |
| | Enregistrer / renommer (même identifiant), Nouveau, garde-fou de modifications non enregistrées, Annuler/Rétablir en mémoire | canevas, `PatternDocument.Save` |
| Indicateurs | Sélecteur « Pattern Builder » du menu Indicateurs, activation, œil, croix, Dupliquer l'instance, Paramètres… (timeframe fixe ou graphique, occurrences Illimité/Limité, visibilité), persistance `chart-N.json` | `PatternIndicatorPicker`, `PatternChartIndicators`, `IndicatorSettingsWindow`, `ActiveIndicatorListControl` |
| | Détection sur bougies clôturées, replay, retour arrière, reprise sur correction, couches par blocs de 64 | `PatternRectangleSession/Runtime`, `RectangleLayer` |
| Multi-timeframe | Aucun timeframe dans la définition ; timeframe porté par l'**instance** d'indicateur | `IndicatorSettings.TimeframeSeconds` |

## 3. Inventaire du Strategy Builder (vérifié dans le code)

| Domaine | Fonctionnalité | Implémentation |
|---|---|---|
| Graphique | Axe des prix à gauche, axe du temps, zoom par glisser d'axe, molette, Ctrl/Maj, Tout afficher (F), centrer étape/sélection/RR, référence de prix, grille, temps proportionnel ou compressé | `StrategyScenarioChart`, `StrategyScenarioView` |
| | En-têtes d'étapes « n · Nom · TF » (`*` `⚠` `⇅` `🔒`), deux rangées, textes sans chevauchement | idem |
| Étapes | Nouvelle, + Étape, double clic sur le fond, Modifier, Dupliquer, Supprimer (double confirmation, références signalées), Monter/Descendre, Placer après…, Placer automatiquement, glisser l'en-tête (X/Y, change l'ordre), glisser les cartes | `StrategyDocument.AddStep/DuplicateStep/MoveStep`, `StrategyBuilderView` |
| | Mode Ouverture/Clôture/Temps, signal État/Événement, persistance, conflit, délai (barres/durée/date), timeframe d'étape et de pattern | `StrategyStep` |
| | Étape temporelle (fenêtre `TimeOfDay`) dessinée comme une zone | `StrategyScenarioStepKind.Time` |
| Bougies | Étape à pattern : bougies du solveur Z3 ; étape sans pattern : N + historique lu par ses expressions (`HistoryRead`), toutes Both | `StrategyScenario.Assemble` |
| | Glisser (DeltaY), poignées mèche haute / mèche basse / corps, inverser l'orientation d'une Both, retouches numériques, réinitialiser, ajouter/retirer une bougie précédente | `StrategyCandleEdit` (couche présentation) |
| | Alignement automatique (case « Alignement auto ») | `StrategyScenario.Align` (voir §5.3) |
| Conditions | Validation et invalidation, AND/OR/NOT imbriqués ; « Comparer » (deux clics + opérateur, ajout en ET à l'étape la plus tardive) ; menu de badge (opérateur, inverser, validation/invalidation, supprimer, centrer) | `StrategyCondition`, `StrategyComparison` |
| | Expressions typées : prix (via `PatternTerm`), temps avec fuseau explicite, instrument, objets, occurrences, `StepValidatedAt` ; zone **Formule** (syntaxe des presets) | `StrategyTerm`, `StrategyTermEditor`, `StrategyExpressionEvaluator` |
| | Opérateurs `== != > >= < <=` (**pas de ≈**) | `StrategyComparison.Operators` |
| Presets | « Presets mathématiques » : fenêtre de Price Action Studio sur le pattern local de l'étape (l'ancienne galerie « Presets… » est retirée) ; union des presets des patterns enregistrés pour les formules | `PatternPresetWindow`, `PatternPresetLibrary.Union` |
| Patterns | « Patterns… » : fenêtre de Price Action Studio, le pattern ouvert devient la copie locale de l'étape (l'ancienne galerie « + Pattern… », son glisser-déposer et « Condition de l'étape » sont retirés) ; « Créer une variante locale du pattern » | `PatternLibraryWindow`, `StrategyBuilderView.Construction` |
| Objets | Rectangles et lignes des patterns dessinés et comparables (`ObjectField`, `LinePriceAt`) ; **pas de création** sur le graphique (phase 9 exclue) | `StrategyScenarioObject` |
| Position | Long/Short, marché/limite, SL, TP en expression ou RR, quantité, RR minimum, expiration ; niveaux depuis le graphique (± ticks), glisser Entrée/SL/TP ; illustration `ManualRiskReward` | `StrategyPositionPlan`, `RiskRewardPresentation` |
| Validation | Diagnostic statique complet (noms, patterns, types, disponibilité, références avant/orphelines, timeframes) | `StrategyDocument.Diagnose` |
| Exécution | Simuler (moteur réel sur série synthétique) ; backtest visuel synchronisé au Replay avec retour arrière ; backtest rapide ; journal, filtres de marqueurs, statistiques, résultats enregistrés | `StrategyRunner`, `StrategyReplaySession`, `StrategyFastBacktest`, `StrategyResultStore`, `StrategyStatistics` |
| Affichage principal | **Une seule** exécution affichée, celle du Strategy Builder, via `CandleChartControl.StrategyLayer` | `MainWindow.ApplyStrategyLayer`, `StrategyChartLayer` |
| Divers | Annuler/Rétablir (stratégie + disposition), Enregistrer, Nouvelle, Dupliquer, Supprimer ; `StrategyConditionBlock` existe dans le modèle mais **n'est exposé par aucune interface** | |

## 4. Matrice comparative

Légende risque : F faible · M moyen · É élevé.

| Fonctionnalité | PB | SB | Différence vérifiée | Réutilisation | Risque | Intégration proposée |
|---|:-:|:-:|---|---|:-:|---|
| Rendu des bougies | ✅ | ✅ | Identique (`PatternAnnotationRenderer`) | Totale | F | Conserver |
| Ajout de bougies historiques | ✅ X sur N | 🟡 +1/−1 par menu, stocké en présentation | Dans SB le nombre est une préférence d'affichage, pas une définition | `CandleSequencePreview.Resize` | M | Faire de la séquence une donnée métier de la construction |
| Direction Bullish/Bearish d'une bougie | ✅ | ❌ pour une étape sans pattern (Both seulement, inversion purement graphique) | Aucune place dans `StrategyStep` | `CandlePreviewConfiguration.Direction` | É | Voir décision Q1 |
| Paramètres OHLC d'une bougie | ✅ (dans le document) | 🟡 retouches Delta (layout) | Deux notions de « valeur de référence » | `CandleSequencePreview` + `StrategyCandleEdit` | M | Unifier en « configuré » (métier) + « retouche » (présentation) |
| Comparaisons | `PatternRule` / `PatternComparison` (ancrées sur une bougie, E/N) | `StrategyCondition` / `StrategyComparison` (`StrategyTerm` encapsule `PatternTerm`) | **Deux arbres logiques parallèles** | `PatternTerm` déjà commun | É | Ne pas fusionner les formats ; convertir à la frontière (Q1) |
| Opérateur ≈ avec tolérance | ✅ | ❌ | Absent de `StrategyComparison.Operators` | — | M | Ajouter ou conserver via condition de pattern local |
| Presets / éditeur tableur | ✅ | ✅ (zone Formule, galerie) | SB lit l'union des presets des patterns | Totale | F | Conserver ; voir Q4 pour la source des presets |
| Sélection graphique / insertion | ✅ | ✅ (Comparer, insertion au curseur) | SB : deux clics → opérateur ; PB : formulaire | `PatternExpressionChart.Find` (principes) | F | Conserver les deux parcours |
| Solveur Delta | ✅ Z3 par séquence | 🟡 Z3 par pattern + `Align` glouton | Deux mécanismes de résolution | `PatternGeometrySolver` | É | Un seul solveur global (§5) |
| Rectangles / lignes : création | ✅ éditeur complet | ❌ (exclu volontairement) | — | Panneau `.Rectangles/.Options` | É | Phase 10 : héberger l'éditeur existant |
| Rectangles / lignes : affichage et références | ✅ | ✅ | Identique | `RectangleGeometry.Preview` | F | Conserver |
| Outil RR | ❌ | ✅ | — | — | F | Conserver tel quel (§102) |
| Évaluer sur le graphique / Historique | ✅ | 🟡 (Simuler, Replay, backtest rapide) | Outils d'essai différents | `PatternHistoryWindow` | M | Rendre accessibles depuis le graphique commun |
| Bibliothèque de patterns | ✅ grille, catégories | 🟡 galerie en lecture | Même `PatternDefinitionStore` | Totale | F | Conserver la fenêtre existante |
| Annuler / Rétablir | ✅ | ✅ | Mécanismes distincts (instantanés) | — | M | Un seul historique pour la construction |
| Zoom / déplacement | ✅ (enregistré dans le pattern) | ✅ (layout) | Le zoom PB est **dans la définition métier** | — | F | Garder le champ pour compatibilité, ne plus l'utiliser |
| Pattern comme indicateur | ✅ **si au moins un rectangle ou une ligne** | — | `PatternRectangleRuntime.cs:34` refuse un pattern sans dessin ; le sélecteur ne liste que les patterns avec rectangle | `PatternChartIndicators` | É | Voir Q2 |
| Stratégie comme indicateur | — | ❌ | Seule l'exécution du Builder est affichée | `StrategyRunner`, `StrategyReplaySession`, `StrategyChartLayer`, `ActiveIndicatorListControl`, `IndicatorSettingsWindow` | É | Nouvelle clé `strategy:` dans le système existant (phase 16) |
| Limite d'occurrences | ✅ par détection | ❌ | — | `FirstDisplayed(max)` | M | Appliquer par tentative (`StrategyAttempt.Number`) |
| Multi-timeframe | Instance d'indicateur | Étape, pattern, source | Modèles complémentaires | `StrategyTimeframes`, `TimeframeCatalog` | M | Conserver les deux |
| Pattern dans une étape | — | ✅ un pattern déclencheur + « occurrence sur N » | Une étape = un `PatternId` (limite moteur) | `StrategyPatternDetector` | M | Conserver (§121) |
| Bougies d'étape sans pattern lisibles depuis une autre étape | — | ❌ seul `StepValidatedAt` | Limite documentée | `StrategyOccurrenceReference` | É | Lié à Q1 (Scénario H) |
| Construction non classifiée | ❌ | ❌ | Brouillon = pattern non enregistré, ou stratégie | — | M | Q3 |
| Stratégie sans position | — | ✅ issue `Completed` | Autorisée par `Diagnose` | `StrategyRunner` | F | Conserver |

## 5. Analyse du solveur Delta

### 5.1 `PatternGeometrySolver` (Pattern Builder, étapes à pattern)

- **Variables créées paresseusement** : `Price(index, kind)` n'introduit DeltaY,
  DeltaBody, DeltaUpperWick et DeltaLowerWick que pour une bougie **lue par une
  expression**. Une bougie non référencée n'a aucune variable et reste à sa
  position. C'est la cause directe du §29 : avec `N-5.High < N-10.Low`, seules
  N-10 et N-5 bougent ; N-9…N-6 et N-4…N restent en place.
- **Objectifs lexicographiques** : (1) forme (réduction ×5), (2) proportions,
  (3) déplacements `|DeltaY|` pondérés (1 pour la bougie propriétaire de la
  condition, 2 sinon). Aucun terme de continuité Open/Close, de régularité de
  trajectoire ou d'accompagnement des voisines.
- **Court-circuit** : si les conditions sont déjà vraies et lisibles, la
  séquence configurée est rendue telle quelle (comportement correct pour le
  §56).
- **Orientation Both** : booléen `reverse` (coût 1 dans la forme), orientation
  de référence = celle des prix configurés. Conforme au §60–61 sur le principe,
  mais le choix ne tient compte d'aucune continuité.
- **Non-linéarités** : produit de deux expressions variables refusé
  (`Unsupported`) ; division par une expression variable résolue à
  dénominateur figé (échec → `Unresolved`, jamais `Contradictory`) ; `min`,
  `max`, `abs`, `sign` par `ITE` ; `avg` déroulé.
- **Statuts** : `Satisfied`, `Contradictory` (UNSAT sans approximation),
  `Unresolved`, `Unsupported`, `Unavailable`, `Invalid`. La distinction
  contradiction / limite du solveur (§79) existe déjà. Les marges de visibilité
  ne participent jamais à une preuve de contradiction.
- **Validation finale** : `Verified` réévalue avec `PatternPreviewEvaluator`
  (§80 respecté) ; repli sur une grille décimale à 0,001.
- **Référence** : chaque appel repart de la séquence configurée (§33 respecté
  dans le Pattern Builder).
- **Déterminisme** : expiration Z3 de **500 ms par tentative**. Un résultat
  obtenu près de cette limite peut dépendre de la charge de la machine (§58).
- **Thread** : appel synchrone sur le thread UI dans les deux Builders (§166).

### 5.2 Les deux tentatives annulées (`5278157`, `060ad2b`)

Elles déplaçaient en bloc toutes les bougies Both plus récentes d'un même DeltaY
(« marche d'escalier »), l'une dans `StrategyScenario`, l'autre dans le solveur
via des sauts `DeltaStepY`. Toutes deux ont été annulées. Le besoin exprimé
maintenant est différent : accompagnement **progressif** des intermédiaires,
propagation à gauche et à droite, continuité Open/Close. Une translation en bloc
ne doit pas être réintroduite.

### 5.3 `StrategyScenario.Align` (Strategy Builder)

- Parcours **chronologique** des étapes, une seule étape modifiée par
  comparaison (la plus tardive), translation globale de l'étape puis **un**
  Delta ciblé (corps, puis mèche haute, puis mèche basse), recherche
  linéaire par sonde à t = 1.
- OR : première branche seulement ; NOT : jamais illustré.
- Les bougies du pattern restent celles de Z3 : seules les bougies de contexte
  ajoutées avant lui sont retouchées.
- Non enregistré, recalculé à chaque construction (pas de dérive).

Ce second mécanisme contredit les §45, §53, §71 et §94 (résolution séquentielle,
corrections indépendantes, pas de solution commune). Il doit être remplacé par
le solveur global, pas étendu.

### 5.4 Conformité actuelle aux exigences du solveur

| Exigence | État |
|---|---|
| §31 quatre Deltas | ✅ conservés dans les deux mécanismes |
| §33 état de référence, pas d'accumulation | ✅ |
| §34 validité OHLC | ✅ par construction (tailles ≥ 0) |
| §35–36 translation d'abord, agrandissement préféré | ✅ |
| §29, §47–51 intermédiaires, propagation, continuation | ❌ |
| §62, §65 orientation choisie par continuité, Open/Close | ❌ |
| §66–67 gaps et FVG | ✅ par les contraintes (aucune préférence ne les referme aujourd'hui) — à garantir quand la continuité sera ajoutée |
| §75–77 AND / OR / NOT | ✅ dans Z3 ; ❌ dans `Align` |
| §78–79 contradiction vs limite | ✅ dans Z3 |
| §80 validation par le moteur réel | ✅ |
| §94 plusieurs groupes résolus ensemble | ❌ |
| §58 déterminisme | 🟡 dépend de l'expiration Z3 |
| §91 indépendance d'Avalonia | 🟡 le solveur lit `PriceActionCandleSequenceControl.PlotHeight` pour sa marge de visibilité |
| §166 réactivité | 🟡 calcul synchrone sur le thread UI |

### 5.5 Piste technique pour la phase 3 (à confirmer en phase 2)

Étendre `PatternGeometrySolver` plutôt que d'en écrire un autre (§72) :
variables pour **toutes** les bougies de la construction, et nouveaux niveaux
d'objectifs linéaires (valeurs absolues en épigraphe, déjà utilisées) placés
après la forme : écart Close(k) → Open(k+1) pour des bougies réellement
consécutives, régularité de la trajectoire (différence seconde des centres), et
déplacement des bougies non contraintes. Le problème reste linéaire par
morceaux, donc dans le domaine de Z3. Les groupes de plusieurs étapes
deviennent des blocs de variables d'un même problème, sans relation Open/Close
entre étapes séparées par une durée non spécifiée (§96). `Align` disparaît.

## 6. Composants déjà mutualisés, redondances, dettes

**Déjà communs** : `PatternTerm`, `PatternPreviewEvaluator`, `PatternPresetLibrary`,
`PatternExpressionSyntax`, `PatternAnnotationRenderer`, `PatternIllustrationBuilder`,
`PatternGeometrySolver`, `CandleSequencePreview`, `RectangleGeometry`,
`PatternDefinitionStore`, `IndicatorSettingsWindow`, `ActiveIndicatorListControl`.

**Redondances** :

1. Deux résolutions graphiques (`PatternGeometrySolver` et `StrategyScenario.Align`).
2. Deux arbres logiques (`PatternRule` et `StrategyCondition`) — justifiés par
   la décision D1 de `STRATEGY_BUILDER_AUDIT.md`, qui interdisait de modifier
   Price Action Studio. **La présente demande lève implicitement D1** (voir Q5).
3. Deux graphiques de bougies (`PriceActionCandleSequenceControl` et
   `StrategyScenarioChart`) et deux historiques Annuler/Rétablir.
4. Deux notions de « bougie de référence » : prix configurés dans
   `PatternDocument` et `StrategyCandleEdit` dans le layout.

**Dettes relevées** : zoom et offset stockés dans `PatternDocument` (présentation
dans le métier, §155) ; `StrategyConditionBlock` non exposé ; un pattern sans
dessin ne peut pas être un indicateur.

## 7. Faisabilité actuelle des scénarios de la partie 19

| Scénario | Aujourd'hui | Blocage principal |
|---|---|---|
| A Doji → indicateur | ❌ | Pattern sans dessin refusé comme indicateur (Q2) |
| B FVG | ✅ dans le PB | — |
| C continuité baissière | ❌ | §5.1 variables paresseuses |
| D retournement | ❌ | idem |
| E bougies mixtes | 🟡 | directions respectées, continuité absente |
| F contraintes croisées | ✅ dans une séquence ; ❌ entre étapes | `Align` |
| G dimensions seules | ✅ | — |
| H stratégie manuelle | 🟡 | directions et bougies d'une étape non référençables (Q1) |
| I import FVG + étapes | ✅ | — |
| J pattern prolongé en stratégie | ❌ | pas de construction commune (Q3) |
| K stratégie comme indicateur | ❌ | absent |
| L stratégie sans position | 🟡 | moteur OK ; diagnostic de backtest à vérifier |
| M limite d'occurrences stratégie | ❌ | absent |
| N multi-timeframe | ✅ moteur | — |
| O backtest comparatif | à mesurer | référence à capturer avant la phase 3 |
| P contradictions vs limite | ✅ dans Z3 | — |

## 8. Risques de régression

1. **Détection des patterns (§114)** : le solveur ne doit pas toucher
   `PatternDocument.Sequence` enregistré ; seuls les OHLC de prévisualisation
   changent. Les 118 patterns doivent rester vrais et leurs détections
   identiques. Risque élevé si la séquence configurée est réécrite.
2. **Empreinte des résultats de stratégie** : tout ajout dans `StrategyDocument`
   doit être omis quand il est absent (`JsonIgnore WhenWritingNull`, déjà
   utilisé pour `Timeframe`) pour ne pas invalider les résultats enregistrés.
3. **Performance** : un problème Z3 global sur des dizaines de bougies et
   plusieurs étapes, recalculé sur le thread UI, peut geler l'interface. Il
   faudra un calcul hors thread UI et un cache par empreinte.
4. **Déterminisme** : l'expiration de 500 ms doit devenir un budget contrôlé
   avec un état explicite, sans dépendre de la charge.
5. **Undo** : réunir deux historiques distincts.
6. **Bibliothèques de presets** : chaque pattern embarque ses copies ; une
   construction non classifiée n'a pas de source unique de presets.

## 9. Décisions demandées avant la phase 2

**Q1 — Bougies d'une étape construite manuellement.** Aujourd'hui une étape sans
pattern n'a ni direction de bougie ni comparaison `≈`, et ses bougies ne sont
pas lisibles depuis une autre étape. Proposition : une étape peut porter un
**pattern local** (un `PatternDocument` incorporé, non publié dans la
bibliothèque), évalué par le même `StrategyPatternDetector` qu'un pattern
enregistré. Bougies, directions, `PatternRule`, presets et objets
deviennent communs aux deux Builders, et « enregistrer l'étape comme pattern »
(§123) devient une simple publication. Les conditions de stratégie actuelles
restent inchangées et compatibles.

**Q2 — Pattern sans dessin comme indicateur.** Le scénario A l'exige. Proposition :
un marqueur d'occurrence par défaut sur N (même limite d'occurrences, même
fenêtre de paramètres), réutilisant `PatternRectangleSession` sans couche de
dessin.

**Q3 — Construction non classifiée.** Proposition : la construction est un
`PatternDocument` tant qu'elle n'a qu'un groupe ; « Définir comme stratégie »
crée un `StrategyDocument` dont la première étape porte ce pattern local (Q1),
sans écraser le pattern s'il est déjà enregistré.

**Q4 — Source des presets.** Conserver les copies par document (statu quo,
aucune migration) ou introduire un magasin global versionné. Proposition :
statu quo, avec l'union actuelle pour la construction commune.

**Q5 — Décision D1.** Confirmer que Price Action Studio (solveur, modèles,
canevas) peut maintenant être modifié, ce qu'impose cette demande.

**Q6 — Ancien Pattern Builder.** Proposition : le garder accessible jusqu'à la
phase 17 pour les comparaisons (§159).

## 10. Bilan des phases 2 à 18

L'utilisateur a demandé d'enchaîner toutes les phases sans validation
intermédiaire. Les décisions Q1 à Q6 ont donc été prises selon les propositions
ci-dessus, avec un écart pour Q3 (voir ci-dessous).

### 10.1 Réalisé

| Phases | Commit | Contenu |
|---|---|---|
| 2–6 solveur | `617b9b3` | Deux étages dans `PatternGeometrySolver` : recherche Z3 inchangée pour les bougies lues par les conditions, puis `PlaceContext` (translation seule des autres bougies : régularité de trajectoire, déplacements pondérés, propagation à gauche et à droite) et `OrientForContinuity` (orientation des Both déplacées par continuité Open/Close, vérifiée par le moteur réel). Budget de 3 s par tentative. Scénarios C à G, FVG, contradiction, déterminisme, performance 31 bougies ; les 118 patterns de la bibliothèque restent vrais. |
| 4 (§94–96) | `1c115b3` | `StrategyScenario.Coordinate` : une translation par étape non verrouillée, toutes les comparaisons entre étapes résolues dans un seul problème Z3 ; l'étape propriétaire bouge de préférence, une étape précédente ou suivante seulement si nécessaire ; aucune continuité Open/Close imposée entre étapes, ordre métier inchangé. `Align` reste le repli étape par étape (Delta ciblé). |
| 7–14 construction | `c2ef968` | Construction non classée (`StrategyConstructionKind`), pattern local d'étape (`StrategyLocalPattern`, Q1), direction et bougies historiques sur le graphique de scénario, éditeur complet de Price Action Studio en mode local (conditions `≈`, presets, éditeur tableur, rectangles, lignes), « Rendre le pattern local », « Enregistrer comme pattern de la bibliothèque », « Définir comme pattern », « Définir comme stratégie » (prolongement sans écraser le pattern publié). |
| 10 objets | `c2ef968` | Les rectangles et lignes d'un pattern local sont dessinés et comparables sur le graphique de scénario comme ceux d'un pattern enregistré ; leur création passe par l'éditeur hébergé (la création directe sur le graphique de scénario reste exclue, décision antérieure de l'utilisateur, `STRATEGY_SCENARIO.md` §5). L'outil RR est inchangé. |
| 15 (Q2) | `df10abe` | Pattern sans dessin utilisable comme indicateur (marqueur sous N), même limite d'occurrences. |
| 16 | `20005e7` | Stratégie comme indicateur : clé `strategy:`, même moteur que le backtest visuel, historique récent parcouru puis Replay suivi, tentatives entières limitées, persistance, diagnostic. Seules les constructions de type stratégie y sont proposées. |
| 17–18 | ce commit | Tests de compatibilité (`PriceActionCompatibilityTests`), bilan et documentation. |

**Écart à Q3** : la construction n'est pas un `PatternDocument` mais un
`StrategyDocument` de type `Draft` dont l'unique étape porte un pattern local.
Le graphique commun étant celui du Strategy Builder, ce choix évite un second
format de brouillon et une conversion au moment du choix ; le pattern reste un
`PatternDocument` complet, publié tel quel par « Définir comme pattern ».

### 10.2 Compatibilité (phase 17)

- Stratégies : `localPatterns` et `construction` ne sont écrits que s'ils sont
  définis. Une stratégie au format antérieur est relue, réécrite octet pour
  octet, garde l'empreinte de ses résultats et s'exécute à l'identique.
- Patterns : format v5 inchangé ; les 118 patterns versionnés se chargent, sont
  proposés comme indicateurs (y compris sans dessin) et restent vrais avec le
  nouveau solveur.
- Presets : statu quo (Q4) ; un pattern local embarque ses presets comme un
  pattern enregistré.
- Backtests : le moteur (`StrategyRunner`, détection, exécution) n'est modifié que
  pour résoudre les patterns locaux par identifiant ; les tests d'équivalence
  backtest rapide / visuel restent verts.

### 10.3 Code redondant — suppressions proposées, non effectuées

1. « Créer une variante du pattern dans la bibliothèque » (`CreateVariant`)
   recoupe « Rendre le pattern local » ; à retirer si l'usage confirme que la
   variante locale suffit.
2. `StrategyScenario.Align` (translation de l'étape la plus tardive) est
   devenu un repli de `Coordinate` ; seule sa partie Delta ciblé reste
   indispensable.
3. `PatternDocument.Zoom/OffsetX/OffsetY` : présentation stockée dans la
   définition métier (§155), à déplacer dans un fichier de disposition avec
   migration.
4. La fenêtre Price Action Studio n'est **pas** redondante : elle héberge
   l'éditeur des patterns locaux (Q6 levée dans ce sens).

### 10.4 Limites restantes

- **Aucune vérification graphique réelle** (§192) : seuls des tests headless
  Avalonia ont été exécutés.
- Les conditions de stratégie d'une étape (arbre `StrategyCondition`) n'ont
  toujours pas `≈` ; on l'obtient dans le pattern local de l'étape.
- Les prix OHLC configurés d'une bougie de pattern local se règlent dans
  l'éditeur hébergé ; sur le graphique de scénario, les retouches restent des
  retouches de présentation (quatre Deltas), comme avant.
- Le solveur reste synchrone sur le thread UI (§166) ; budget borné à 3 s par
  tentative.
- Entre étapes, seules des translations sont coordonnées globalement ; la forme
  des bougies reste résolue pattern par pattern.
