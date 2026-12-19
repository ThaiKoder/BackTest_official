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
(`PatternPresetWindow`), patterns (Pattern Builder) et stratégies (Strategy
Builder). Le Strategy Builder reçoit un **graphique de scénario
commun X/Y** construit exclusivement avec les composants existants :

```text
 StrategyDocument (métier, inchangé, source unique) ── StrategyDefinitionStore (strategies.json)
        │                                   ▲
        │ lecture                          │ commandes explicites (ajout, comparaison, ordre…)
        ▼                                   │
 StrategyScenario.Build ◄── StrategyScenarioLayout (présentation seule) ── StrategyScenarioLayoutStore (strategy-layouts.json)
   │  bougies : PatternDocument.Sequence + PatternGeometrySolver (Delta) + alignement automatique (non enregistré)
   │  axes : temps en ns (proportionnel ou compressé), prix illustratifs communs
   │  comparaisons : PatternIllustrationBuilder.Characteristic → points / tirets / mesures
   ▼
 StrategyScenarioChart (Avalonia) : PatternAnnotationRenderer, caméra zoom/déplacement, en-têtes d'étapes
   │
   └─ Simulation graphique : StrategyScenario.ToBaseSeries → StrategyRunner + StrategyFastBacktest (moteur réel)
```

Les bougies vertes et rouges dont l'utilisateur n'a pas fixé l'OHLC sont
dessinées avec les proportions des « Presets mathématiques » (longue mèche haute
pour une verte, basse pour une rouge, corps d'environ un quart de la hauteur,
corps étroit d'au plus 25 px). C'est un affichage : le pattern enregistré n'est
pas modifié, et si ces proportions empêchent de satisfaire les conditions, les
prix d'origine sont utilisés. Les vignettes du catalogue de patterns suivent la
même règle.

Principes :

1. **Métier et présentation séparés.** La disposition (positions illustratives,
   translations, mode d'affichage) est enregistrée dans un
   fichier distinct, indexé par l'identifiant de stratégie. Elle n'entre ni dans
   `strategies.json`, ni dans l'empreinte des résultats, ni dans le moteur.
2. **Aucun second moteur.** Les valeurs affichées viennent de
   `PatternPreviewEvaluator` ; la simulation graphique exécute le vrai
   `StrategyRunner` sur une série synthétique ; le moteur ne lit jamais de pixels.
3. **Aucune condition implicite.** Déplacer une étape ne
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
| 5 | Retouches de bougies (4 Deltas, translation de l'étape) et réinitialisation — retouches supprimées par la refonte §21 | `CandleSequencePreview`, invariants OHLC |
| 6–8 | Points bleus, comparaisons graphiques réelles, formule texte dans les stratégies | `PatternIllustrationBuilder`, `PatternExpressionSyntax`, `StrategyComparison` |
| 7 | Étape depuis un pattern de la bibliothèque (grille) | `PatternIllustrationControl`, `GalleryTile` |
| 9 | Rectangles et lignes des patterns affichés sur le graphique commun (leur création sur ce graphique est **exclue** à la demande de l'utilisateur) | `PatternDocument.Rectangles` |
| 10 | Axe proportionnel ou compressé, bougies simultanées | `TimeframeCatalog` |
| 11 | Solveur : Z3 par pattern, alignement automatique (translation puis un Delta ciblé) pour illustrer les comparaisons | `PatternGeometrySolver` |
| 12 | Ordre métier explicite, connexions, incohérence ordre/position | `StrategyDocument.MoveStep` |
| 13 | Déclencheur et RR sur le graphique | `StrategyPositionPlan`, `FuturesInstrument` |
| 14–15 | Persistance de la disposition, simulation sur le moteur réel | `StrategyRunner`, `StrategyFastBacktest` |
| 16–17 | Nettoyage, documentation, validation | — |

## 4. Utilisation du graphique de scénario (phases 3 à 15)

Le mode **Graphique** de la fenêtre Strategy Builder montre le scénario seul, à
côté de sa barre d'outils verticale ; le mode **Manuel** montre les étapes sous
forme de cartes. Le scénario est toujours **reconstruit** à partir de la stratégie
et de sa disposition ; il ne réécrit jamais une condition sans action explicite.

### 4.0 Fenêtre et emplacement des commandes (refonte minimaliste)

Le Strategy Builder n'est plus un onglet : le bouton « Strategy Builder » de la
barre du graphique principal (avant les timeframes) ouvre une fenêtre non modale,
redimensionnable, réductible et maximisable. Une seule instance existe ; un
nouveau clic la réactive. **Chaque ouverture démarre sur une « Nouvelle
construction »**, non marquée comme modifiée tant qu'elle n'est pas éditée ; les
constructions enregistrées restent dans le sélecteur. Exception, pour ne rien
perdre : des modifications non enregistrées (avec leur historique), un éditeur
d'étape ouvert ou une exécution en cours sont retrouvés tels quels à la
réouverture, comme le mode. Par défaut, aucun panneau
n'est ouvert : le graphique occupe la fenêtre, sous une barre unique (celle de
la fenêtre) et au-dessus d'une barre d'état d'une ligne (dernier message).

Les modes Graphique et Manuel affichent le **même** document : étapes, ordre,
conditions, patterns, timeframes, position, anomalies, sélection et historique
Annuler/Rétablir sont communs ; changer de mode ne réinitialise rien. « Voir sur
le graphique » d'une carte revient au mode Graphique et cadre l'étape.

Une nouvelle construction et l’ajout de bougies libres laissent la sélection vide.
Le premier bouton de la barre verticale, **Sélectionner**, permet de cliquer sur
un objet ou de tracer un rectangle depuis le fond ou une bougie. Ctrl+clic ajoute
ou retire un objet. Ctrl+glisser ajoute les objets du rectangle, même sans activer
l’outil. La barre propose alors **Créer un pattern**, **Créer une étape** et
**Créer une stratégie** selon les objets sélectionnés. Un clic sur le fond efface la sélection
dans cet outil. Échap quitte aussi l’outil. Faire glisser un en-tête d’étape
conserve la possibilité de modifier l’ordre d’exécution.

Avec **Sélectionner**, viser une bougie pour la choisir individuellement,
le badge d’une comparaison, une ligne, un rectangle ou la zone RR pour les
ajouter à la sélection. Viser l’en-tête pour choisir l’ensemble, ou le nom
d’un groupe pour le cibler directement. Un double-clic sur l’en-tête du groupe
sélectionné permet d’entrer dans ce groupe. Le cadrage de la sélection tient
compte des composants choisis.

**Objets graphiques.** La barre verticale n’a qu’un bouton pour tous les objets
graphiques. Un clic montre **Ligne** et **Rectangle** ; un second clic, Échap ou un
clic ailleurs referme le menu. Choisir un outil l’active et referme le menu : le
bouton prend alors son icône et la couleur d’accent.

**Dessiner un rectangle.** Choisir **Objets graphiques**, **Rectangle**. Choisir la séquence dans le volet si plusieurs sont disponibles.
Le dessin appartient à une séquence libre ou au pattern local d’une étape.
Pour dessiner sur un pattern de bibliothèque, utiliser d’abord « Rendre le
pattern local ». Le preset d’origine reste intact.

1. Relier deux niveaux sur les bougies de cette séquence, par deux clics ou
   en glissant du premier au second. L’outil retient la caractéristique la plus
   proche. Les champs du volet permettent de préciser la référence, notamment
   quand plusieurs niveaux se superposent.
2. **Ajouter** devient disponible après le choix de deux points distincts
   et valides. L’outil détecte la diagonale quel que soit le sens du geste.
   Deux niveaux de la même bougie définissent un bord vertical. La largeur
   initiale est d’une bougie vers la droite, ou vers la gauche sur la dernière
   bougie d’une série. Deux points au même prix sur des bougies différentes
   définissent un bord horizontal. L’autre bord reprend l’extrême opposé de
   la première bougie. Le volet permet ensuite d’ajuster les bornes, les unités,
   et les expressions. Le style, les prolongements et l’invalidation se règlent
   ensuite dans **Paramètres**.
3. Vérifier le brouillon sur le graphique et cliquer sur **Ajouter** ou
   **Appliquer**. Échap ou Fermer abandonne le brouillon. Appliquer avant de
   changer de séquence, de dessin ou de mode.
4. L’outil crée toujours un nouveau rectangle. Pour modifier un rectangle créé,
   cliquer dessus : son volet de configuration s’ouvre. Son identifiant est conservé. Une référence dans une
   condition ou une position bloque la suppression. Les dessins appliqués sont
   annulables et enregistrés avec la construction.

**Tracer une ligne horizontale.** Choisir **Objets graphiques**, **Ligne**.
L’outil partage le volet de Price Action Studio et les mêmes règles de sauvegarde
que Rectangle. Choisir une séquence libre ou le pattern local d’une étape.

- Sur plusieurs bougies, glisser de gauche à droite ou cliquer sur deux
  bougies successivement. A fixe le début et le niveau dynamique. B fixe la
  fin et garde le prix de A, même si le pointeur a changé de hauteur.
- Sur une bougie seule, cliquer sur le niveau souhaité. La ligne va par défaut
  de N à N+1. Si la largeur est calculée ou ouverte, un clic de prix conserve
  cette largeur.
- Utiliser **X de A**, **X de B** ou **Prix** pour changer une seule référence.
  Le volet permet de régler la largeur et l’expression de prix. Cliquer sur
  **Ajouter** pour valider.
- Pour modifier une ligne créée, cliquer dessus.
  **Appliquer** conserve son identifiant. Échap abandonne le brouillon.

**Paramètres d’un dessin.** Clic droit sur un rectangle ou une ligne, puis
**Paramètres…** : un popup réunit l’apparence, les prolongements et l’invalidation,
avec aperçu sur le graphique. **Appliquer** enregistre le dessin ; **Annuler** ou
la fermeture rétablit les valeurs précédentes. Sur un bord ou une ligne, le même
menu propose aussi la comparaison et les niveaux SL, TP et entrée limite, que le
clic gauche n’ouvre plus (il les désigne encore en mode Comparer ou pendant le
remplacement d’un opérande). Les dessins d’un pattern de bibliothèque ne sont pas
configurables ici : rendre d’abord le pattern local.

Une création à partir d’une partie de séquence libre conserve les autres
bougies en séquences distinctes. Les portions sélectionnées sont réunies dans
l’ordre du graphique pour un pattern. Une condition qui traverse la découpe
bloque l’opération. Étendre alors la sélection aux bougies liées. Les dessins
restent attachés au pattern et les étapes existantes gardent leurs conditions.
Si le choix impose d’inclure un ensemble plus large, la fenêtre le nomme et
demande de cocher **Inclure les dépendances**. Enregistrer uniquement un preset
laisse le document de départ intact, même avec la structuration en étapes.

| Fonction (ancien emplacement) | Nouvel emplacement |
|---|---|
| Colonne STRATÉGIES : liste, Nouvelle, Nouvelle construction, Dupliquer, Supprimer | Sélecteur de la barre, réservé aux **constructions** (nom, « non enregistrée », ● modifications non enregistrées) : recherche, liste, Nouvelle construction, Dupliquer, Propriétés…, Supprimer la construction (second clic pour confirmer). Les presets de patterns et de stratégies n'y figurent pas. Avec des modifications non enregistrées, ouvrir ou créer une construction propose dans le sélecteur : Enregistrer puis continuer, Abandonner les modifications et continuer, Annuler |
| Champs Nom et Description | Propriétés… (sélecteur ou « ⋯ ») |
| Enregistrer / Annuler les modifications | Icône Enregistrer (Ctrl+S) / « ⋯ » → Annuler les modifications |
| Définir comme pattern / comme stratégie, Ajouter aux indicateurs | « ⋯ » → section PRESETS : Enregistrer comme preset de stratégie, Ajouter aux indicateurs. Un pattern se publie depuis la sélection (« Créer un pattern » → Enregistrer dans les presets) ou le menu d'étape (« Enregistrer comme pattern de la bibliothèque ») |
| ↶ Annuler / ↷ Rétablir | Icônes de la barre (Ctrl+Z / Ctrl+Y hors champ de saisie) |
| + Étape, + Étape bougies | Outil Construction (+), double-clic ou clic droit sur le vide ; Manuel : boutons sous les cartes |
| — | Outil Construction → Ajouter une bougie historique (étape sélectionnée à pattern local) |
| Patterns…, Presets mathématiques | Outil Patterns ; il propose aussi, pour l'étape sélectionnée, Rendre le pattern local, Enregistrer comme pattern de la bibliothèque, Créer une variante dans la bibliothèque (également dans le menu d'étape) |
| Comparer | Outil Comparaison (bascule, accentuée quand elle est active ; Échap pour quitter) |
| Déclencheur, Configurer / Retirer la position | Outil Position (Configurer la position…, Retirer la position, Centrer le RR), clic droit sur la zone RR ; Manuel : carte « Exécution de la position » |
| Tout afficher, Centrer l'étape / la sélection / le RR | Outil Cadrage (touche F inchangée) ; clic droit sur le vide |
| Temps proportionnel / compressé, filtre des comparaisons, Détaillé, Alignement auto, Grille, Référence de prix | Outil Affichage ; « ⋯ » → Paramètres d'affichage… ; bascules rapides au clic droit sur le vide |
| Simuler, Construction | Menu ▷ de la barre → SCÉNARIO |
| Carte « Backtest visuel… » : Exécuter sur le Replay, Backtest rapide, Arrêter, état | Menu ▷ → DONNÉES DU GRAPHIQUE PRINCIPAL ; pendant une exécution, indicateur ● et bouton d'arrêt dans la barre |
| Carte « Journal et statistiques » | Panneau inférieur rétractable et redimensionnable (menu ▷ ou « ⋯ » ; ouvert automatiquement quand une exécution s'arrête ou qu'un backtest rapide se termine) ; contenu, filtres et navigation inchangés |
| Bandeau et liste des anomalies | Indicateur de la barre (✓ ou ⚠ et nombre) ; sa liste propose « Localiser » pour une anomalie d'étape ; Manuel : bandeau et anomalies des cartes. Les blocages d'exécution et de publication sont inchangés |
| Cartes d'étapes (✎ Modifier, ⌖ Voir sur le graphique, 🗑 Supprimer, glisser pour réordonner) | Mode Manuel : cartes compactes (déclencheur, timeframe, validation, invalidation) ; ⌄ détails (description, timeframes, délai, persistance, conflit, références) ; ✎, ⌖, ⧉ Dupliquer, ⋯ menu d'étape complet, 🗑 ; glisser-déposer conservé. Section **CONSTRUCTION LIBRE** (refonte §22) : une carte par objet libre (Paramètres…, Créer une étape, Dupliquer, Supprimer) et par groupe (Dissocier, Enregistrer dans les presets, Dupliquer, Supprimer), mêmes commandes et même document que le graphique ; « + Bougies libres » |
| Éditeurs d'étape, de comparaison et de position (à la place de la liste) | Panneau latéral temporaire et redimensionnable à droite, dans les deux modes : le graphique reste visible et cliquable (insertion d'une caractéristique dans la formule active) ; « × » ou Échap annule, la comparaison revient à son étape |
| Menus du clic droit (étape, bougie, comparaison, caractéristique) | Refondus (refonte §16–18, voir §4.4) : actions essentielles seulement, valeurs en champs et sélecteurs ; menus vide (ajouter des bougies libres, une étape ici), zone RR (configurer, retirer), objet libre et groupe |

Les commandes qui dépendent de l'étape sélectionnée restent visibles mais sont
désactivées, avec leur motif en infobulle, lorsqu'elles ne s'appliquent pas.
Pendant l'édition d'une étape, aucune autre édition (étape, position,
suppression) ne la remplace : la barre d'état demande de la terminer.

### 4.1 Axes, caméra et en-têtes (phases 3–4, 10)

- Axe X : temps illustratif (origine 2024-01-03 14:00 UTC, heures affichées à New
  York). Axe Y : prix illustratifs communs à toutes les étapes.
- **Temps proportionnel** : une bougie M15 est quinze fois plus large qu'une M1.
  **Temps compressé** : chaque bougie occupe une case et une attente se réduit à
  une case. Les horodatages métier ne changent pas.
- Comme le graphique principal, l'axe des prix est **à gauche** (même largeur) :
  glisser dessus zoome verticalement autour du prix pressé, glisser l'axe du temps
  (en bas) zoome horizontalement autour de l'instant pressé (même loi
  exponentielle, curseurs de redimensionnement) ; glisser le fond déplace la vue.
  Ces gestes ne modifient jamais les données ni la disposition.
- Molette : zoom horizontal ; Ctrl + molette : zoom vertical ; Maj + molette ou
  glisser le fond : déplacement. Outil Cadrage : « Tout afficher » (touche F),
  « Centrer l'étape », « Centrer la sélection » (bougie, caractéristique ou
  comparaison sélectionnée), « Centrer le RR ». Outil Affichage : « Référence de
  prix » décale toute l'échelle ; « Grille » affiche ou masque la grille.
- Chaque étape a un en-tête « n · Nom · TF » (`*` : timeframe illustratif, `⚠` :
  solveur en échec, `⇅` : aperçu aligné automatiquement).
  Les en-têtes sont répartis sur deux rangées pour qu'une zone horaire et les
  étapes qu'elle contient restent lisibles. Sélectionner une étape résume dans la
  barre d'état son type, son alignement et ses limites
  d'illustration. Glisser l'en-tête déplace l'étape en X/Y (Maj : un seul axe) ;
  la position est alignée sur le timeframe de l'étape, le prix arrondi au tick.
- Déplacer une étape sur le graphique **change l'ordre d'exécution** dès qu'elle
  passe une autre étape sur l'axe du temps (une étape simultanée, comme une zone
  horaire et sa première étape, garde son rang). Position et ordre forment une
  seule action annulable ; les conditions ne sont jamais réécrites et les
  références devenues invalides sont signalées. Les flèches entre en-têtes
  suivent l'ordre métier.
- Dans la liste sous le graphique, une carte d'étape se **glisse verticalement**
  (clic n'importe où sur la carte hors boutons, poignée ⋮⋮) : elle suit le
  pointeur au-dessus des autres, les cartes qu'elle dépasse glissent (animation)
  pour ouvrir sa nouvelle place, et au relâchement elle s'y pose en douceur. Un
  simple clic sélectionne l'étape. Ses commandes sont des icônes Lucide
  (Modifier, Voir sur le graphique, Supprimer) avec infobulle ; il n'y a plus de
  boutons Monter / Descendre (le menu d'étape du graphique les garde). Après un changement d'ordre
  par la liste, l'étape déplacée reprend son placement automatique sur le
  graphique ; si des positions manuelles contredisent encore l'ordre, toutes
  sont remises en placement automatique.
- Une étape horaire (fenêtre `TimeOfDay`) est une zone qui contient les étapes
  suivantes. Deux étapes dessinées sur la même période sont signalées.

- **Textes sans chevauchement** : badges de comparaison, libellés d'objets, de
  fenêtre horaire, du RR, des niveaux et marqueurs de simulation sont placés
  après le dessin, par priorité (RR, simulation, comparaisons, libellés), chacun à
  la première place libre près de son point ; un texte déplacé garde un trait
  vers son point. Les noms de bougies (N, N-1…) sont masqués plutôt que
  superposés.

### 4.2 Bougies et alignement (phase 5, exigence Both)

- Les bougies viennent du solveur Delta (Z3) pour une étape à pattern, de la
  prévisualisation de Price Action Studio pour une étape à conditions de bougies.
- Bullish (vert), Bearish (rouge) et Both (bleu `Palette.CandleBoth`) ont la même
  géométrie ; les points d'annotation ont un liseré sombre lisible sur le bleu.
- **Ancien aperçu supprimé** (refonte, `STRATEGY_BUILDER_REFONTE.md` §21) : les
  retouches manuelles (glisser une bougie, poignées de mèches et de corps,
  retouches numériques DeltaY/Body/Wicks), l'inversion visuelle d'une bougie
  Both, le verrou d'aperçu, les bougies précédentes illustratives et
  « Réinitialiser l'aperçu » n'existent plus. Une disposition enregistrée avec
  ces propriétés se charge en gardant le placement des étapes ; elles
  disparaissent à la sauvegarde suivante. Les bougies historiques réelles se
  règlent dans le pattern local (menu de bougie).
- **Direction** : elle se choisit seulement en cliquant la bougie (barre du haut).
  Les paramètres de la bougie n'ont plus de second sélecteur.
- **Contrainte temporelle** (Paramètres de la bougie, champ « Temps ») : aucune,
  heure, date, ou date et heure, dans un fuseau explicite. Le fuseau
  proposé est celui déjà utilisé par le pattern ou la construction, sinon **UTC**,
  l'heure affichée par le graphique principal (l'axe illustratif du Strategy
  Builder est, lui, en heure de New York).
  - Une bougie est désignée par son **ouverture** ; une heure désigne la bougie qui
    la contient, quel que soit le timeframe. Les dates sont celles du calendrier du
    fuseau, y compris dans une session de nuit.
  - Une heure peut être cherchée **avant** ou **après** une autre bougie, choisie
    dans la liste ou cliquée sur le graphique (Échap annule). C'est l'occurrence
    compatible la plus proche, pas la barre voisine : 01:00 après 20:00 est le
    lendemain. La référence est un identifiant : elle suit les changements de la
    bougie, les copies et les groupes. Une bougie qui sert de référence ne peut pas
    être retirée.
  - Références possibles : bougies du même pattern, des étapes **précédentes** à
    pattern local et, pour un objet libre, des autres objets. Une référence
    supprimée ou placée après est signalée dans les anomalies.
  - Un trou d'au moins une heure dans les données est une fermeture du marché :
    l'occurrence suivante est cherchée (10 jours au plus). Un trou plus court est
    une bougie manquante : le pattern n'est pas détecté et rien n'est inventé.
  - Les bougies sans contrainte restent contiguës à leurs voisines. Les conditions
    du pattern (`High(N − 1)`…) lisent les bougies ainsi placées ; les décalages
    internes aux presets et aux moyennes comptent des barres consécutives.
  - L'indication (`20:00`, `01:00 +1J`, `18/12/2026 20:00`) est en UTC ; un autre
    fuseau y est toujours nommé (`09:00 NY`). Elle est dessinée au-dessus
    de la bougie ; un clic dessus ouvre les mêmes paramètres. En mode Manuel, une
    entrée par bougie ouvre aussi cette fenêtre.
- **Alignement automatique** (case « Alignement auto », activée par défaut) : les
  comparaisons obligatoires entre étapes (branches ET ; pour un OU, la première
  branche seulement ; les négations et `!=` ne sont pas forcées) sont d'abord
  résolues **ensemble** (§94–95) : une translation verticale par étape, la plus
  petite possible, l'étape qui porte une comparaison fausse
  bougeant de préférence (poids 1) et les autres seulement si nécessaire (poids 4,
  par exemple quand trois étapes se contraignent mutuellement). Aucune continuité Open/Close n'est imposée entre deux
  étapes, dont l'écart temporel n'est pas spécifié (§96), et l'ordre métier ne
  change pas. Ensuite, pour chaque étape dans l'ordre métier, ce qui reste faux est
  illustré par la plus petite translation de l'étape la plus tardive, puis si besoin par **un** Delta ciblé
  (corps, puis mèche haute, puis mèche basse) d'une bougie lue par la comparaison.
  Les bougies d'un pattern restent celles du solveur Z3 : seules les bougies de
  contexte ajoutées avant lui (lues en N − x) sont ajustées. Ce qui reste non
  illustrable est signalé : la condition reste valide et sera évaluée par le
  moteur. Les ajustements automatiques ne sont pas enregistrés et ne modifient
  jamais une condition.

### 4.3 Comparaisons graphiques et formule (phases 6–8)

- Les caractéristiques (High, Low, Close, Body…) sont des points bleus, affichés
  au survol et à la sélection **seulement en mode Comparer** (ou pendant le
  remplacement d'un opérande, et pendant le placement d'un dessin) ; ailleurs ils
  restent cliquables sans être dessinés. Une
  comparaison existante est tracée en tirets entre ses deux points, avec un badge
  ✓ / ✗ / ? selon les prix illustratifs. Filtre : toutes, celles de l'étape, celles
  de la bougie sélectionnée, aucune.
- Cliquer (ou clic droit sur) le badge d'une comparaison ouvre son menu
  (refonte §16, §18–19) : **sélecteur compact de l'opérateur** (tous les
  opérateurs supportés), **sélecteur Validation / Invalidation**, Inverser les
  opérandes (opérateur miroir, règle `StrategyComparisonEditing` commune aux
  éditions graphique et manuelle), **Remplacer l'opérande gauche / droit…** (le
  clic suivant sur une caractéristique devient la nouvelle référence : même nœud,
  même opérateur, même groupe logique, vérifié comme une création ; Échap
  annule ; un objet libre est refusé), Modifier dans l'éditeur…, Supprimer.
  Chaque changement est annulable. Hors mode Comparer, cliquer une
  caractéristique ouvre un menu : comparer à partir d'ici, **Définir le SL… / le
  TP… / une entrée limite…** (refonte §20). Ces commandes ouvrent **le ticket
  d'ordre du graphique principal** (même contrôle, pas de seconde popup) en mode
  « référence dynamique » : l'en-tête et le champ d'entrée montrent la
  caractéristique (« FVG · Bottom »), jamais un prix figé, et ne sont pas
  éditables ; BUY / SELL fixe la direction, MARKET / LIMIT le type d'entrée,
  les bascules et valeurs TP / SL le décalage en ticks au-delà de la référence
  (0 permis : sur la référence ; SL contre le trade, TP avec lui). APPLY écrit
  les expressions (lues à la dernière étape) en une modification annulable,
  vérifiée par le diagnostic de position ; fermer le ticket n'applique rien. Les
  niveaux restent déplaçables sur le graphique comme avant.
- **Presets mathématiques** ouvre exactement la fenêtre du même bouton de Price
  Action Studio, sur les presets du pattern local de l'étape sélectionnée (ou de la
  première étape). Chaque modification s'applique aussitôt au pattern local et
  s'annule comme les autres ; la bibliothèque n'est pas modifiée. Comme dans
  Price Action Studio, la fenêtre s'ouvre toujours : un pattern enregistré est
  d'abord rendu local (copie annulable, original intact) et, sans étape, une
  construction est démarrée.
- « Ajouter une étape » ouvre l'éditeur d'étape existant. Outil **Comparaison** (Échap pour
  annuler) : cliquer une caractéristique, puis une
  seconde : un sélecteur compact propose tous les opérateurs (celui observé est
  présélectionné) et le rôle Validation / Invalidation, puis « Créer la
  comparaison ». La comparaison est ajoutée **en ET**
  à l'étape la plus tardive des deux, validée par `StrategyExpressionEvaluator`
  avant tout enregistrement. Une feuille ou un groupe OU existant est enveloppé
  dans un nouveau ET : son sens ne change pas.
- Exception : si les deux caractéristiques appartiennent aux bougies d'une même
  étape dont le pattern est local (construction, « + Étape bougies », copie
  locale), la comparaison de validation suit le chemin de « Ajouter une
  comparaison… » du menu de bougie. Elle devient une condition du pattern local
  (en ET), le solveur Delta adapte les bougies, et Annuler la retire. Une
  comparaison d'invalidation, entre deux étapes, sur un dessin ou sur un pattern
  enregistré reste une comparaison de l'étape.
- Une bougie d'une étape sans pattern n'est lisible que par sa propre étape ; une
  caractéristique d'une étape à pattern est lue depuis une étape suivante comme
  occurrence retenue (`Step[…]`). Un cas non exprimable est refusé avec un message.
- Dans l'éditeur d'étape, chaque prix a une zone **Formule** (syntaxe des presets,
  ex. `N-1.Low + 2 * 0.25`). Une formule valide met à jour l'arbre ; une formule
  invalide reste en brouillon avec son diagnostic et ne modifie pas l'arbre ; « ↻ »
  réécrit la formule depuis l'arbre. Hors mode Comparer, cliquer une caractéristique
  de l'étape en cours d'édition l'insère au curseur de la dernière formule active.

### 4.4 Patterns, objets et étapes (phases 7, 9, 12)

- **Patterns…** ouvre exactement la fenêtre « Patterns enregistrés » de Price
  Action Studio (recherche, catégories, renommer, supprimer, nouveau). Le pattern
  ouvert devient celui de l'étape sélectionnée (ou de la première étape), sous la
  forme d'une copie locale ; « Enregistrer » met à jour le pattern enregistré. Sans
  construction, une nouvelle construction est créée pour l'accueillir. Un double
  clic sur le fond crée une étape à cet instant (position illustrative ; aucune
  condition horaire n'est créée).
- Sur le marché, chaque détection a son rectangle : si ses deux niveaux sont
  inversés (Low de N au-dessus du High de N−1, par exemple), ils sont échangés et
  Top reste le plus haut ; deux niveaux égaux donnent un rectangle plat. Dans
  l'aperçu, des niveaux inversés restent refusés comme une erreur de définition.
- Les rectangles et lignes horizontales des patterns sont dessinés avec leur
  prolongement estompé ; leurs bords (Top, Bottom) sont des caractéristiques
  comparables depuis une étape suivante (`ObjectField`).
- Menu d'étape (clic droit sur l'en-tête) : Modifier (aussi double clic),
  Dupliquer (nouveaux identifiants, placée après l'originale), **Ordre
  d'exécution** (liste déroulante « En premier / Après « … » », qui remplace
  Monter, Descendre et Placer après…), Dissocier (rend ses bougies libres quand
  c'est compatible), Placer automatiquement (efface aussi la translation), puis à
  plat les commandes du pattern, **Créer une variante locale du pattern** (copie enregistrée
  sous un nouveau nom ; l'étape et ses références `Step[…]` passent à la variante,
  l'original n'est pas modifié), Supprimer (deux confirmations ; les étapes et la position qui la référencent
  sont nommées et resteront signalées comme invalides). Le cadrage (Centrer)
  est dans la barre d'outils, son emplacement de référence.
- Commandes du pattern (à plat, sans sous-menu) : « Rendre le pattern local » (copie à nouveaux
  identifiants gardée **dans la stratégie**, références `Step[…]` suivies, pattern
  enregistré inchangé) ; pour un pattern local,
  « Enregistrer comme pattern de la bibliothèque » (l'étape garde sa copie) ; pour un
  pattern ouvert depuis la bibliothèque, la commande devient « Mettre à jour « nom »
  dans la bibliothèque ».
- Menu d'un **objet libre** : Nom (champ, validé par Entrée), Placer
  automatiquement, Dupliquer, Supprimer. Menu d'un **groupe sélectionné** :
  Modifier (entrer dans le groupe, aussi par double clic sur un de ses en-têtes),
  Dupliquer, Dissocier, Enregistrer dans les presets (copie indépendante ; une
  stratégie non exécutable est refusée avec son diagnostic), Supprimer.
- Menu du vide : Ajouter des bougies libres, Ajouter une étape ici, Conditions
  du pattern (pattern local de l'étape visée). Menu de la
  zone RR : Configurer la position…, Retirer la position. Cadrage, grille,
  alignement, détail, compression et paramètres d'affichage ne sont plus dupliqués
  dans les menus : ils restent dans la barre d'outils (et le raccourci F).
- La barre contextuelle de sélection et sa popup de création sont par défaut en
  bas du graphique, au-dessus des numéros de bougies (N, N-1…). Elle ne nomme pas
  l'élément sélectionné (seul le nombre est affiché à partir de deux).
- Une seconde barre, identique, apparaît **en haut** (sous les en-têtes) pour la
  bougie cliquée d'un pattern local : direction et nombre de bougies précédentes.
- Chaque barre se déplace par sa poignée « ⠿ » (position gardée pendant la
  session, sans sortir du graphique).

### 4.4 bis Construction commune (phases 7–14)

- **Nouvelle construction** (seule façon de commencer, refonte §6) : un espace
  libre portant un **objet de bougies libre** d'une seule bougie N Both
  (sélectionné), sans étape, sans condition, sans déclencheur ni position. Il
  devient une étape par « Créer une étape » (barre contextuelle) ; le même pattern
  local porte alors l'étape.
- Les bougies d'un pattern local se construisent sur le graphique de scénario avec
  **la barre du haut** (clic sur une bougie) : la **Direction** est un
  sélecteur segmenté Both / Bullish / Bearish et le nombre de **bougies
  précédentes** un champ numérique (il remplace « Nombre de bougies
  précédentes… » et ajouter / retirer une bougie historique, mêmes contrôles) ;
  Le **menu de bougie** (clic droit) ouvre les fenêtres du Pattern Builder :
  « Paramètres » (direction et quatre prix configurés, avec ses boutons de
  conditions) et « Ajouter une comparaison… ». « Conditions du pattern », dans le
  menu du vide, ouvre l'éditeur de règles (opérateurs dont `≈` avec tolérance,
  groupes ET/OU, NOT, presets, références N − x).
  Une bougie lue par une condition ou un dessin n'est jamais retirée. Le numéro
  (N, N-1…) d'une bougie modifiée s'affiche en ambre : direction autre que Both,
  prix configurés, bougie lue par une condition (comme le Pattern Builder). Ces
  changements modifient la définition du pattern local, donc la détection ;
  Annuler / Rétablir les couvrent.
- **+ Étape bougies** (barre du graphique) ajoute une étape construite à la main
  comme un pattern (N Both, pattern local), sans pattern enregistré ; **+ Étape**
  reste l'étape à conditions seules. Dupliquer une étape copie son pattern local ; la
  supprimer retire son pattern local s'il n'est plus utilisé.
- Un pattern local s'édite **entièrement sur le graphique** (bougies, conditions,
  presets, rectangles, lignes) : l'éditeur complet de Price Action Studio ne
  s'ouvre plus depuis le Strategy Builder. La bibliothèque n'est modifiée que par
  « Enregistrer » (pattern chargé) ou une publication.
- **Tester sur le marché** (bascule de la barre d'outils, remplace « Évaluer sur
  le graphique » et « Historique… ») : le pattern visé (étape ou bougies
  sélectionnées, sinon le premier), même incomplet ou enregistré, est évalué sur
  les bougies clôturées chargées du graphique principal, à l'unité de temps
  affichée. Une barre déplaçable donne l'état de la bougie actuelle (OHLC et heure
  en info-bulle), les résultats avec leur nombre (Détectés, Non détectés,
  Indisponibles, Invalides ; un clic choisit ceux qui sont dessinés) et
  Précédente / Suivante. Le graphique principal marque chaque N d'un triangle et
  encadre les bougies N - x … N de celle parcourue, centrée. Le test suit chaque
  modification, le Replay (jamais au-delà du curseur) et l'unité de temps ; il ne
  modifie ni la construction ni la bibliothèque.
- **Sauvegardes indépendantes** (refonte §14) : « Enregistrer » écrit la
  construction seule (`constructions.json`), même incomplète ; elle ne publie
  jamais de preset. À la première ouverture, les documents de `strategies.json`
  sont copiés comme constructions (mêmes identifiants : dispositions et résultats
  suivent) ; `strategies.json` n'est pas modifié et ne contient ensuite que les
  presets.
- **Enregistrer comme preset de stratégie** (« ⋯ » → PRESETS) : le diagnostic
  complet doit être vide ; la construction est écrite dans les presets de
  stratégies sous son identifiant, sans espace libre ni pattern local inutilisé.
  Une stratégie sans position reste une détection utilisable comme indicateur.
  Republier est la mise à jour explicite du même preset ; enregistrer la
  construction ne le modifie jamais.
- **Patterns** : publiés seulement sur demande, par « Créer un pattern » →
  Enregistrer dans les presets, ou par « Enregistrer comme pattern de la
  bibliothèque » (copie indépendante ; l'étape garde sa copie locale). Un nom
  déjà pris n'est jamais écrasé en silence : « Voulez-vous le remplacer ? » est
  demandé (même identifiant ensuite : les indicateurs qui l'affichent suivent).
- **Pattern chargé** : un pattern ouvert avec « Patterns… » garde un lien avec la
  bibliothèque (`origin`, enregistré avec la construction). « Enregistrer » (Ctrl+S)
  le met à jour s'il a changé ; s'il a aussi été modifié ailleurs entre-temps, le
  remplacement est demandé ; supprimé, il n'est pas recréé. « Rendre le pattern
  local » et les constructions antérieures à ce lien donnent une copie indépendante.
- **Éditions en cours** : « Enregistrer » applique d'abord l'étape, la position ou le
  dessin existant en cours d'édition ; si c'est impossible, ou si un nouveau dessin
  n'est pas terminé, rien n'est perdu et le message l'explique.
- Les anciens « Définir comme pattern / comme stratégie » sont retirés : ils
  doublaient ces commandes.
- **Ajouter aux indicateurs** : le preset de stratégie publié depuis la
  construction est ajouté comme indicateur de stratégie du graphique principal ;
  refusé tant qu'il n'est pas publié. Les patterns s'ajoutent depuis le menu
  Indicateurs, leur emplacement de référence.
- Persistance : `localPatterns` et `construction` ne sont écrits que s'ils sont
  définis ; une stratégie existante garde exactement son fichier et l'empreinte de
  ses résultats.

### 4.5 Déclencheur et RR (phase 13)

« Déclencheur » ouvre la configuration existante de la position. Le plan est
illustré après la dernière étape par l'objet `ManualRiskReward` du graphique
principal (entrée, SL, TP, ratio, montants NQ) : entrée au marché ≈ dernière
clôture, entrée limite, TP par expression ou par RR. Les niveaux non calculables
sur le scénario sont indiqués.

Les niveaux se définissent aussi **sur le graphique** : le menu d'une
caractéristique (ou d'un bord de rectangle) en fait le SL (un plan est créé si
besoin, sens déduit de la dernière clôture, RR 2), le TP ou l'entrée limite, avec
un décalage en ticks (`TickSize`). Glisser verticalement une ligne Entrée, SL ou
TP : un niveau constant prend le prix déposé, un TP en mode RR recalcule le ratio ;
un niveau défini par une expression dynamique ou une entrée au marché n'est pas
modifié (message explicatif). Chaque modification passe par le diagnostic de la
position.

### 4.6 Annuler, persistance, simulation (phases 14–15)

- **Annuler / Rétablir** (icônes de la barre, Ctrl+Z, Ctrl+Y) couvrent les changements de
  stratégie et de disposition faits depuis le chargement.
- La disposition est enregistrée avec « Enregistrer » dans
  `Strategies/strategy-layouts.json`, à côté de `strategies.json` mais dans un
  fichier distinct : jamais lu par le moteur ni inclus dans l'empreinte des
  résultats. Elle suit la duplication de la stratégie, est élaguée des étapes
  supprimées et supprimée avec la stratégie. Un fichier illisible est ignoré.
- **Simuler** exécute le vrai `StrategyRunner` (via `StrategyFastBacktest`) sur une
  série synthétique tirée du scénario : intervalle de base = PGCD des timeframes,
  chaque bougie découpée en barres qui se réagrègent exactement, périodes vides en
  barres plates. Les marqueurs ✓/✗ et le RR calculé par le moteur sont affichés
  avec le bandeau « SIMULATION ». C'est une illustration de la configuration, pas
  un résultat statistique ; aucune donnée historique n'est utilisée ou modifiée.
  « Revenir en mode construction » (menu ▷) ou toute modification revient au mode
  construction.

### 4.7 Stratégie comme indicateur du graphique principal

- Menu **Indicateurs** → section « STRATEGY BUILDER » : chaque stratégie enregistrée
  peut être ajoutée au graphique principal, avec ou sans position (une stratégie sans
  position est une détection séquentielle). Elle apparaît dans la liste des
  indicateurs actifs sous « Nom [stratégie] », peut être dupliquée, masquée, retirée
  et limitée à ses N dernières occurrences (tentatives entières, jamais tronquées)
  depuis **Paramètres** ; chaque étape garde le timeframe défini dans la stratégie.
- L'instance exécute le même `StrategyRunner` que le backtest visuel : les 5 000
  dernières bougies de base clôturées sont parcourues à l'ajout (chacune sans voir
  les suivantes), puis l'indicateur suit le Replay en avant et en arrière.
- Une stratégie incomplète ou dont un pattern manque est signalée dans la liste
  (« Nom [stratégie] · motif ») et n'est pas exécutée ; elle n'est jamais modifiée.
  Supprimer la stratégie retire ses instances. Les instances sont enregistrées dans
  `Strategies/strategy-indicators.json`.

## 5. Limites connues

- Une seule détection de pattern par étape (moteur) : un pattern supplémentaire
  devient la condition « occurrence sur N » (`BarTime == OpenTime(N)`).
- Les bougies d'une étape sans pattern ne sont pas référençables depuis une autre
  étape ; seul son instant de validation l'est. Pour les rendre référençables,
  donner un pattern local à l'étape (ses bougies deviennent celles de l'occurrence).
- Le solveur Z3 travaille pattern par pattern pour la forme des bougies ; entre
  étapes, seules des translations verticales sont résolues ensemble, puis un
  Delta ciblé par comparaison est essayé étape par étape. Une comparaison non
  linéaire entre étapes (produit de deux mesures de deux étapes) n'est résolue
  globalement que si sa mesure locale suffit ; un OU n'illustre que sa première
  branche. Un cas non couvert est signalé comme non illustrable (la règle reste
  valide).
- Les barres plates de remplissage de la simulation peuvent elles-mêmes valider un
  pattern sans condition ; la position reste ouverte faute de barres après le
  scénario (aucun prix futur n'est inventé au-delà de la marge finale).
- Pas de lignes inclinées (décision D2), un seul instrument (NQ).
- **Phase 9 exclue** à la demande de l'utilisateur : pas de création de rectangle
  ou de ligne directement sur le graphique de scénario (ni magnétisme Ctrl). Les
  objets des patterns restent affichés et comparables.
- **Créer un preset depuis une stratégie** (§71) n'est pas implémenté : les presets
  sont enregistrés dans chaque pattern (`PatternDocument.Presets`), il n'existe pas
  de bibliothèque globale. Il faudrait un magasin de presets partagé, versionné et
  sa migration ; en attendant, un preset se crée dans Price Action Studio et
  devient disponible dans le Strategy Builder via les patterns enregistrés.
- Le mode backtest visuel sur données réelles reste celui du graphique principal
  (Replay et journal existants) ; le graphique de scénario ne montre que la
  simulation sur bougies synthétiques.
- Les prix et heures du mode construction sont illustratifs : des bougies à
  contrainte temporelle restent dessinées côte à côte, leur heure est donnée par
  l'indication, pas par l'axe.
- L'application n'a pas de calendrier de fermetures : fermeture et bougie manquante
  sont distinguées par la durée du trou (une heure). Une panne de données d'une
  heure ou plus est donc prise pour une fermeture.
- Un pattern qui dépend d'une bougie d'un autre objet ne se teste pas seul sur le
  marché et ne s'enregistre pas dans la bibliothèque. Price Action Studio conserve
  les contraintes temporelles d'un pattern mais ne permet pas de les éditer.

## 6. Validation

Build Debug de `BacktestApp` et du projet de tests sans erreur ; suite complète
`dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj` : 930/930 réussis.
Tests dédiés : `StrategyScenarioTests`, `StrategyScenarioViewTests`,
`CandleDirectionRenderingTests` (filtre `FullyQualifiedName~StrategyScenario`),
dont un test de performance (30 étapes construites et alignées, borne 2 s ;
environ 0,2 s mesuré).

Validation visuelle : en plus des tests headless (événements souris réels), le
graphique a été rendu par Skia (Avalonia headless, `UseHeadlessDrawing = false`)
sur l'exemple FVG de New York (séance, FVG M15, retour M5, confirmation M1, SL
sous le FVG − 2 ticks, TP 2R) en construction, bougie sélectionnée et simulation,
et les captures ont été inspectées. Elles ont fait corriger le chevauchement des
en-têtes, la zone de gain du RR (rectangle de hauteur négative non dessiné) et
l'absence de bougie de contexte pour une comparaison en N − 1 sur une étape à
pattern. Ces captures ne sont pas des tests automatisés de non-régression.
Corrections faites en chemin : un en-tête resynchronisé ne marque plus la
stratégie modifiée au chargement (`TextChanged` différé d'Avalonia) ; supprimer une
stratégie jamais exécutée n'échoue plus sur un dossier de résultats absent.
