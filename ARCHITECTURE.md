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

## Fenêtres secondaires

- **Ouverture unique** : toute fenêtre autre que `MainWindow` dérive de
  `PopupWindow` (ou `PopupWindow<TResult>`) et s'ouvre par `WindowManager.Open`
  (ou `OpenOrActivate`, `TryActivate`). `ShowDialog`, `Show(owner)` direct et
  `new Window` ad hoc ne sont plus employés.
- **Non modales** : `Open` affiche la fenêtre avec `Show(parent)` et retourne
  aussitôt un `PopupHandle`. Le résultat éventuel se lit par
  `PopupHandle<TResult>.Result` (valeur par défaut si la fenêtre se ferme sans
  résultat, y compris par cascade) ; l'attendre n'interdit aucune interaction.
- **Parent** : la fenêtre qui contient le contrôle appelant (pas la fenêtre
  active) devient propriétaire ; un menu ou un flyout remonte à sa fenêtre.
  Chaque fenêtre peut ouvrir des enfants, sans limite de profondeur. Une clé
  facultative rend une fenêtre unique parmi les enfants d'un même parent.
- **Cycle de vie** : fermer une fenêtre ferme ses descendants (Avalonia ferme
  d'abord les fenêtres possédées ; le gestionnaire ferme les éventuels restes),
  jamais son parent ni ses sœurs. Chaque `PopupWindow` termine une seule fois
  sa durée de vie : annulation de `Lifetime`, libération en ordre inverse des
  ressources suivies (`Track`, `OnLifetimeEnded`), désinscription de la barre de
  titre, retrait du registre puis complétion du handle. Une ouverture depuis une
  fenêtre fermée, en cours de fermeture ou non attachée est refusée et journalisée
  (`DebugMessage`), avec un handle déjà fermé.
- **Travail lourd** : `RunInBackgroundAsync` et `RunAsyncInBackground` exécutent le
  travail sur le pool de threads avec le jeton `Lifetime`. Les appels d'une même
  fenêtre passent un par un (file bornée à un thread du pool par fenêtre) ; la
  suite ne revient sur le thread UI que si la fenêtre est ouverte, sinon la tâche
  est annulée. Les erreurs remontent à l'appelant sans fermer d'autre fenêtre.
- **Thread UI unique** : Avalonia n'offre qu'un dispatcher UI ; un thread
  graphique par fenêtre n'est pas pris en charge officiellement et n'est donc
  pas utilisé. L'isolation porte sur le travail hors UI ; un gestionnaire
  d'événement qui bloque le thread UI bloque toutes les fenêtres. `Open` vérifie
  l'accès au thread UI ; les requêtes du registre et `PopupHandle.Close` sont
  sûres depuis tout thread (verrou limité à la tenue du registre).
- **Charte** : le style `Window.popup` de `App.axaml` fournit la surface, la barre
  de titre de 36 px (`PopupWindow.TitleBarHeight`, titre, `Square` si la fenêtre
  est redimensionnable, `X`) et réutilise `Button.chrome` ; les messages
  d'erreur et d'aide utilisent `TextBlock.popup-error` et `TextBlock.popup-hint`.
  Les icônes Lucide de la barre sont créées par `PopupWindow` en valeurs locales :
  posées dans un `ControlTemplate`, elles ont une priorité inférieure au style du
  contrôle Lucide et s'affichent à 0×0. `PopupWindow.TitleBarContent` place les
  commandes d'un contenu dans la barre de titre, avant les boutons de fenêtre :
  un `DockableWorkspacePanel` détaché y déplace ses boutons (réduire, rattacher)
  et masque son propre en-tête, pour n'afficher qu'une seule barre ; ils
  reviennent dans l'en-tête au rattachement. `StretchTitleBarContent` donne au
  titre sa largeur propre et le reste de la barre à ces commandes (barre unique du
  Strategy Builder) ; `ShowMinimizeButton` ajoute un bouton « Réduire » (masqué par
  défaut, les autres fenêtres sont inchangées).
- **Éditeurs du Pattern Builder** : ceux qui dépendent du document courant
  appartiennent à un `PopupScope` fermé lorsque le document est remplacé
  (chargement, annuler, rétablir) ; ceux du panneau de dessin sont fermés avec le
  panneau ou au chargement d'autres options et un seul est ouvert à la fois. Un
  résultat de Conditions ou de Paramètres calculé sur une révision antérieure du
  pattern est ignoré avec un message, au lieu d'écraser une modification faite
  entre-temps. La bibliothèque lit en direct le pattern courant et son état
  « modifié ». Le gestionnaire des presets applique chaque modification
  immédiatement et l'enregistre dans l'historique d'annulation.

## Dessin manuel sur le graphique principal (étapes 1-4 : outils Ligne, Rectangle, RR et Fibonacci)

- **Boutons** : `Ligne`, `Rectangle`, `RR` et `Fibonacci` occupent la droite de la barre
  `ReplayControlBar` (`DrawingToolsBar`). Les quatre outils sont actifs. Un seul outil est actif à
  la fois : en activer un autre abandonne proprement l'aperçu de l'ancien.
- **Séparation des responsabilités** : `ManualDrawingController` porte l'état
  (`Idle`, `DrawingAwaitingFirstPoint`, `DrawingAwaitingSecondPoint`, `Dragging`), la sélection, la suppression et le
  hit-testing sans dépendre du rendu. `CandleChartControl.ManualDrawing.cs` relie
  ces objets aux événements, aux conversions de coordonnées et au rendu existants ;
  le rendu ne modifie jamais l'état. Chaque outil est un sous-type de `ManualObject`
  (points de contrôle, `Reshape`, `BeginDrag`, `BeginMove`, test de proximité) et déclare ses
  capacités par interfaces (`IManualStroked`, `IManualFilled`, `IManualLabeled`) ;
  contrôleur, accroche, distances, rendu (`ManualObjectRenderer`) et menu
  (`ManualObjectMenu`) sont communs. Le nombre de clics dépend de l'outil
  (`ManualObjectFactory.PointsRequired` : 2 pour Ligne, Rectangle et Fibonacci, 1 pour RR) ;
  le contrôleur fournit pour tous le même cycle aperçu, validation et annulation.
- **Déplacement de l'objet entier** : caractéristique commune. Saisir le corps d'un objet (trait, surface, zone du RR) le sélectionne et le translate (`ManualObject.BeginMove`, `ManualDrawingController.BeginMove`) ; la translation est recalculée depuis la géométrie d'origine (aucune dérive), annulable, sans accroche CTRL, et alignée sur le tick pour le RR. Un clic simple ne déplace rien.
- **Rectangle** : source de vérité unique = limites normalisées (début, fin, haut,
  bas). Quatre points de contrôle (indices 0-3, opposé = 3 − i) ; le glissement
  d'un coin recalcule la géométrie depuis (coin opposé fixe, souris), ce qui
  renormalise sans saut au franchissement. Une géométrie dégénérée n'est jamais
  validée (restaurée en fin de glissement). Le texte est dessiné sous le bord
  inférieur, centré, et dérive de la géométrie. Modèle métier : `High`, `Low`,
  `Height`, `Midpoint`, durée, quatre coins. Les rectangles de patterns sont des
  objets automatiques distincts et protégés. Aucune persistance : les dessins
  vivent en mémoire de session (limite documentée).
- **RR (Risk/Reward)** : `ManualRiskReward` est un type d'objet à part entière,
  sans lien d'héritage avec le Rectangle (il n'implémente pas `IManualFilled` : il
  porte deux remplissages, un trait d'entrée (pas de contour extérieur), une couleur de
  libellé et le texte facultatif, tous immuables et propres à l'objet). Source de
  vérité : limites temporelles, trois niveaux (entrée, stop, objectif) en virgule
  fixe, direction explicite, quantité, ratio verrouillé et `FuturesInstrument`.
  Hauteur, distances, ticks, ratio, gain et perte sont dérivés. Création à un clic :
  l'aperçu complet suit la souris (largeur initiale de dix intervalles du timeframe,
  stop et objectif à 25 ticks de `FuturesInstrument.TickSizeFixed`, jamais en
  points) ; une taille de tick invalide refuse la création (`CreationRefusal`).
  Cinq points de contrôle : quatre coins (le coin opposé reste fixe) et l'entrée,
  saisissable aussi par toute la ligne (`BodyDragHandle`). Un niveau ne franchit
  jamais l'entrée (un tick minimum ; `IManualDrag.Move` retourne alors faux et
  l'accroche n'est pas annoncée). Verrouillage : le ratio exact est mémorisé et
  chaque mouvement recalcule l'extrémité opposée depuis cette référence stable
  (aucune dérive) ; l'arrondi à la grille de cotation est signalé dans le libellé
  (`cible 1:x`). Le cadenas est une commande graphique (`ManualObjectCommand`)
  prioritaire au hit-test ; sa position et celle du libellé viennent de
  `RiskRewardLayout`, partagée par rendu et hit-test. Le RR ne crée aucun ordre.
- **Fibonacci Retracement** : `ManualFibonacci` est un objet manuel à part entière
  (aucun héritage d'un autre outil). Source de vérité : deux ancrages `ChartPoint`
  (plages de prix et de temps non nulles). Le prix d'un ratio est toujours dérivé :
  0 au second ancrage, 1 au premier (convention TradingView, haussier si le second
  est au-dessus), linéaire au-delà (ratios négatifs ou supérieurs à 1) ; l'inversion
  échange ces références. Paramètres immuables `FibonacciStyle` (niveaux
  `FibonacciLevel` : visibilité, ratio, trait, opacité, ratio et prix affichés ;
  prolongement gauche/droite, remplissage entre niveaux consécutifs et son opacité,
  position des libellés, ligne de tendance et son trait, inversion), remplacés en
  bloc via `ManualDrawingController.Update`. Les niveaux par défaut sont 0, 0.236,
  0.382, 0.5, 0.618, 0.705, 0.786 et 1. L'ordre des niveaux actifs et les libellés
  (décimales de l'instrument) sont mis en cache dans l'objet et recalculés seulement
  si ancrages ou style changent ; le rendu ne fait que convertir les prix en pixels.
  Hit-test : niveau actif (étendu à l'infini du côté prolongé), ligne de tendance,
  puis intérieur si le fond est affiché. Deux points de contrôle (les ancrages) ;
  saisir un niveau, la ligne de tendance ou le fond déplace l'ensemble.
- **Verrouillage** : propriété commune `ManualObject.IsLocked` (Ligne, Rectangle, RR
  et Fibonacci), basculée par « Lock »/« Unlock » du menu via
  `ManualDrawingController.ToggleLock`. Un objet verrouillé reste sélectionnable,
  modifiable par son menu et supprimable, mais `BeginDrag` et `BeginMove` le refusent ;
  ses points de contrôle sont gris. Le cadenas de ratio du RR est un réglage distinct.
- **Curseur** : survoler un objet (mêmes priorités de détection que le clic, verrouillé
  ou non) affiche le curseur main hors dessin ; pendant un glissement il reste en main,
  en création c'est la croix, sinon le curseur par défaut.
- **Valorisation** : `FuturesInstrument` (taille et valeur du tick, devise) porte la
  conversion prix/ticks et le PnL ; `NqFuturesContract` en délègue le calcul, de sorte
  que ordres simulés et RR partagent la même formule. Seul NQ est connu de
  l'application ; une valeur de tick absente rend les montants indisponibles.
- **Coordonnées** : un point est un `ChartPoint` (horodatage UTC en ns, prix en
  virgule fixe 1e-9), jamais un pixel. Les pixels sont recalculés à chaque rendu
  avec les transformations du graphique. Le positionnement libre est continu sur
  l'axe du temps (pas d'alignement sur une bougie) et au 1e-9 sur le prix.
- **Origine et suppression** : `ChartObjectOrigin` distingue manuel, pattern et
  système. Les objets des patterns ne sont pas dans la collection manuelle ;
  `ManualDrawingController.Delete` refuse en outre tout objet non manuel ou absent
  de la collection active. Touche Suppr et menu passent par ce seul chemin.
- **Accroche** : active uniquement pendant le maintien réel de CTRL (gauche ou
  droite) et uniquement pour un point en création ou en déplacement. L'état vient de
  `ChartModifierTracker`, alimenté par les touches au niveau de la fenêtre, recalé
  sur les modificateurs de chaque événement souris et remis à zéro à la
  désactivation de la fenêtre. Un changement de CTRL recalcule immédiatement la
  position depuis la dernière position souris libre, conservée séparément du point
  accroché. `CandleSnapResolver` ne lit que les bougies affichées (limite du Replay),
  autour de la souris (recherche dichotomique puis voisinage). BodyHigh/BodyLow
  proviennent de max/min(Open, Close) ; les égalités sont départagées par distance,
  puis bougie, puis High > Low > BodyHigh > BodyLow.
- **Distances** (`ChartInteractionMetrics`, pixels indépendants de la densité) :
  sélection d'un objet 6 px (ou épaisseur/2 + 3), point de contrôle 9 px, accroche
  14 px. Elles ne dépendent ni du zoom ni de l'échelle de prix.
- **Contexte de données** : chaque ligne porte la clé du dataset (répertoire de
  base). `CandleChartControl.SwitchTimeframe` ne change de contexte que si
  `drawingContext` est fourni (`MainWindow` le fait pour un changement de dataset ;
  les caches de timeframe vivent dans d'autres répertoires et ne changent donc pas
  le contexte). Un changement de dataset n'expose que les lignes de ce dataset ; tout
  changement, y compris de timeframe, annule dessin, déplacement et accroche en
  cours, mais un changement de timeframe conserve les lignes (même temps, même prix). Le Replay ne
  modifie jamais les lignes ; `CreatedAtDataTimestampNs` mémorise la borne de
  données disponible à la création pour le futur backtest.
- **Persistance** : aucun mécanisme de sauvegarde des dessins n'existe ; les lignes
  vivent le temps de l'instance du graphique (non persistées entre sessions). Le
  Fibonacci dispose d'un contrat JSON versionné (`ManualFibonacciSerialization` :
  ancrages, identifiant, contexte, verrouillage et tous les paramètres, conventions
  de `PatternDocument`) prêt pour un futur stockage des dessins, mais non branché.
- **Menu contextuel** : un clic droit sur une ligne ouvre son menu (style, couleur,
  épaisseur, suppression) à la place du menu du graphique ; celui du Fibonacci expose
  un sous-menu par niveau (visibilité, ratio saisi, style, couleur, épaisseur,
  opacité, ratio et prix affichés, suppression), l'ajout d'un niveau personnalisé, la
  réinitialisation, les réglages globaux, puis « Lock »/« Unlock » ; pendant un dessin ou un
  déplacement, le clic droit annule et n'ouvre aucun menu.

## Registre des types ajoutés depuis l'adoption de cette règle

### Socle Price Action

Le domaine OHLC et les références temporelles vivent dans `MarketData.Core/PriceAction`.
Le canevas et les éditeurs Avalonia utilisent ces données pour la prévisualisation.
Les évaluateurs et les couches de dessin consomment les mêmes définitions, avec
des lectures de marché distinctes de la série de prévisualisation.

| Type | Fichier | Responsabilité et justification |
|---|---|---|
| `PriceActionCandle` | `PriceActionCandle.cs` | Représenter une bougie décimale, horodatée et éventuellement encore ouverte sans dépendre du stockage binaire. |
| `CandleDirectionConstraint`, `CandleInteractionZone`, `CandleCharacteristic` | `CandleSequencePreview.cs` | Distinguer la restriction directionnelle, la zone physique interactive et la caractéristique OHLC résolue. |
| `CandlePreviewConfiguration`, `CandleSequencePreview`, `CandlePreviewPriceScale`, `CandleZoneSelection` | `CandleSequencePreview.cs` | Porter identités, références `BarsAgo`, OHLC de prévisualisation, redimensionnement déterministe, échelle commune et charge utile des interactions sans dépendance Avalonia. |
| `CandleTimingMode`, `CandleTimingPosition`, `CandleTimingRelation`, `CandleTiming` | `CandleTiming.cs` | Contrainte temporelle facultative d'une bougie de pattern (heure, date ou les deux, dans un fuseau explicite) et relation avant / après une bougie désignée par son identifiant. Absente du JSON quand elle n'est pas définie : les patterns existants sont inchangés. |
| `PriceActionCandleSequenceControl`, `CandlePreviewGeometrySnapshot` | `BacktestApp/Controls/PriceActionCandleSequenceControl.cs` | Dessiner une séquence OHLC sur une échelle commune, conserver sa géométrie locale et résoudre de façon déterministe survols et clics. |
| `PriceActionPatternBuilderCanvas` | `BacktestApp/Controls/PriceActionPatternBuilderCanvas.axaml(.cs)` | Fournir à Pattern Builder une surface sans axes ni quadrillage, avec navigation indépendante et une bougie courante N initiale en mode Both. |
| `CommonMathematicalPreset`, `PatternTermKind`, `PatternTerm`, `PatternPreset`, `PatternPresetLibrary` | `BacktestApp/Controls/PatternPresetLibrary.cs` | Décrire les expressions immuables et leurs références temporelles, gérer par surface les 23 définitions initiales et les presets utilisateur, vérifier les dépendances avant modification ; `Union` réunit les presets des patterns enregistrés pour le Strategy Builder en écartant les conflits de nom ou de définition. |
| `PatternPresetWindow` | `BacktestApp/Views/PatternPresetWindow.cs` | Composer le nom du preset, l'éditeur d'expression et les commandes de la bibliothèque (nouveau, dupliquer, restaurer, supprimer, rétablir) dans une fenêtre non modale du Pattern Builder, qui annonce chaque modification appliquée et refuse d'écarter silencieusement une saisie non enregistrée. |
| `PatternExpressionSyntax`, `PatternExpressionTokenKind`, `PatternExpressionToken`, `PatternExpressionDiagnostic`, `PatternExpressionParseResult`, `PatternExpressionCompletion` | `BacktestApp/Controls/PatternExpressionSyntax.cs` | Couche d'édition texte ↔ `PatternTerm` (`N-1.Low`, `E-2.Body`, `[nom]`, `+ - * /`, `30%`, `abs sign min max avg param`). Formater puis relire rend le même arbre, groupes explicites compris ; diagnostics localisés, jetons de coloration et suggestions tirées du catalogue (prix et presets). Aucun calcul : `PatternPreviewEvaluator` reste l'unique moteur, `PatternTermEditor` ne savait pas représenter une expression sous forme de texte. |
| `PatternAnnotationKind`, `PatternAnnotation`, `PatternIllustration`, `PatternIllustrationBuilder` | `BacktestApp/Controls/PatternIllustration.cs` | Décrire génériquement ce qu'une expression lit (niveaux, extrêmes, moyennes de niveaux, mesures, fenêtres de moyenne, bougies réellement utilisées, note pour l'arithmétique non dessinable) sur des bougies illustratives déterministes ; les prix sont calculés par `PatternPreviewEvaluator`. Fournit aussi les caractéristiques d'une seule bougie cliquables dans le graphique, y compris sur des bougies fournies (scénario de stratégie), sans jamais étendre leur historique. Aucune classe par preset. `Proportioned` donne ces mêmes proportions de mèches et de corps aux bougies vertes et rouges du Strategy Builder et des vignettes du catalogue de patterns, sans modifier le pattern. |
| `PatternAnnotationStyle`, `PatternChartLayout`, `PatternAnnotationRenderer` | `BacktestApp/Controls/PatternAnnotationRenderer.cs` | Dessin commun des bougies de prévisualisation (aussi utilisé par `PriceActionCandleSequenceControl`) et des annotations : point bleu, ligne à tirets, mesure verticale à extrémités, bordure de corps ; seule l'échelle diffère entre graphique et vignettes. |
| `PatternIllustrationControl` | `BacktestApp/Controls/PatternIllustrationControl.cs` | Contrôle léger en lecture seule qui dessine une `PatternIllustration` (vignettes et aperçu agrandi), avec décompte des bougies d'une fenêtre condensée et formule pour un preset sans bougie. |
| `PatternExpressionChart` | `BacktestApp/Controls/PatternExpressionChart.cs` | Graphique épuré N - X … N de l'éditeur : sélection de bougie, survol et clic des caractéristiques du catalogue, choix explicite quand plusieurs partagent un même point, ancre N ou E, extension automatique aux bougies référencées. |
| `GalleryTile` | `BacktestApp/Views/GalleryTile.cs` | Tuile commune aux grilles de presets et de patterns (dessin, nom, légende) et styles de ses états repos, survolé et sélectionné, y compris dans une `ListBox`. |
| `PatternGalleryItem`, `PatternPresetGallery` | `BacktestApp/Views/PatternPresetGallery.cs` | Grille recherchable de vignettes générées depuis les définitions (prix puis presets, personnalisés compris), états survolé, sélectionné et indisponible, menu de commandes, cache invalidé pour un preset modifié et ses dépendants. |
| `PatternExpressionEditor` | `BacktestApp/Views/PatternExpressionEditor.cs` | Composant réutilisable d'édition d'une expression : champ partagé `ExpressionTextEditor` (insertion au curseur annulable, autocomplétion, coloration), barre d'opérateurs, validation non bloquante et valeur sur N, relié au graphique et à la bibliothèque. Il n'enregistre rien lui-même. |
| `WidthMode`, `HeightMode`, `ExtensionMode`, `StrokePattern` | `BacktestApp/Controls/RectangleOptions.cs` | Identifier les modes de dimensions, de prolongement et de contour. |
| `RectangleStyle`, `RectangleBranch`, `RectangleFormula`, `RectangleExtension`, `RectangleInvalidation`, `RectangleOptions` | `BacktestApp/Controls/RectangleOptions.cs` | Conserver et valider les règles graphiques indépendantes de la détection. Les cas ordonnés utilisent les expressions et groupes du Pattern Builder. |
| `RectangleBounds`, `RectangleGeometry` | `BacktestApp/Controls/RectangleOptions.cs` | Résoudre la géométrie initiale et effective de l’aperçu. Une limite ouverte reste sans valeur numérique. |
| `RectanglePrices` | `BacktestApp/Controls/RectangleOptions.cs` | Conserver les niveaux initiaux et effectifs calculés par le résolveur de prix commun au marché et à l’aperçu. |
| `RectangleMoment`, `RectangleTimes` | `BacktestApp/Controls/RectangleTimes.cs` | Distinguer dates définitives, rangs et échéances en attente et limites ouvertes. |
| `RectangleMetrics`, `RectangleState`, `MarketRectangle`, `RectangleLayer` | `BacktestApp/Controls/RectangleLayer.cs` | Créer les occurrences confirmées et suivre les états individuels, restaurations, échéances et blocs visibles. |
| `PatternRectangleRuntime`, `PatternRectangleSession` | `BacktestApp/Controls/PatternRectangleRuntime.cs` | Partager la série clôturée, alimenter le détecteur et ses représentations et gérer les changements de configuration. Raccordement et rendu dans `CandleChartControl.Rectangles.cs`. |
| `PatternOccurrenceLog` | `BacktestApp/Controls/PatternOccurrenceLog.cs` | Conserver les rangs chronologiques de toutes les détections valides d’un pattern dans la série clôturée et en déduire le premier rang affiché pour une limite. Sépare détection et affichage : la limite ne retire aucune détection ni couche. |
| `PatternDrawingKind` | `BacktestApp/Controls/RectangleOptions.cs` | Identifier les rectangles et les lignes horizontales dans la collection de dessins partagée. Les deux extrémités d’une ligne utilisent un niveau commun. |
| `RectangleTime`, `RectanglePreviewAxis` | `BacktestApp/Controls/PatternRectangle.cs` | Distinguer une date UTC ou un décalage en minutes d’une position en bougies. Projeter les dates sur l’axe simulé commun à l’aperçu. |
| `PatternRectangle`, `RectangleLevel`, `RectangleAnchors` | `BacktestApp/Controls/PatternRectangle.cs` | Décrire un rectangle en positions relatives à N et en niveaux de bougies, valider ses références, résoudre ses prix et remapper ses identifiants. |
| `PatternInstance`, `PatternDefinitionStore` (partie catalogue) | `BacktestApp/Controls/PatternDefinitionStore.Catalog.cs` | Indexer les définitions sauvegardées, partager les notifications par bibliothèque et conserver les références des graphiques par emplacement. Une instance porte son timeframe (`null` = suit le graphique) ; plusieurs instances peuvent partager une définition. |
| `PatternChartIndicators`, `IndicatorSettings` | `BacktestApp/Controls/PatternChartIndicators.cs` | Associer les instances à la session de leur timeframe (graphique ou fixe), gérer par instance visibilité, limite d’occurrences, timeframe, duplication, retrait, mises à jour, restauration et libération. |
| `PatternIndicatorPicker` | `BacktestApp/Views/PatternIndicatorPicker.cs` | Rechercher et gérer les indicateurs depuis le graphique et ouvrir le canevas Pattern Builder. |
| `PatternDefinitionStore`, `SavedPatternDefinition`, `PatternDefinitionStore.Library` | `BacktestApp/Controls/PatternDefinitionStore.cs` | Conserver les définitions et catégories de Pattern Builder sans état d’activation. Relire le format installé et résoudre un indicateur enregistré par identifiant. |
| `PatternDocument` | `BacktestApp/Controls/PatternDocument.cs` | Conserver la séquence de référence, les presets, les conditions et la vue dans un document versionné. Valider les liens et remapper les identifiants à la duplication. |
| `PatternHistoryWindow` | `BacktestApp/Views/PatternHistoryWindow.cs` | Présenter et filtrer les résultats du §57. Le graphique fournit une copie chronologique des bougies clôturées. `PatternPreviewEvaluator.EvaluateHistory` décale N et réinitialise les caches à chaque bougie, sans dépendance au rendu. |
| `PatternLibraryWindow`, `PatternLibraryEntry` | `BacktestApp/Views/PatternLibraryWindow.cs` | Gérer les patterns enregistrés dans une grille recherchable de vignettes dessinant les bougies enregistrées (bleue : direction libre, verte : haussière, rouge : baissière), avec catégories, tri, menu de tuile, aperçu agrandi et confirmation des remplacements et suppressions. Le canevas restaure les documents et gère son historique dans `PriceActionPatternBuilderCanvas.Patterns.cs`. |
| `PatternTermEditor` | `BacktestApp/Views/PatternTermEditor.cs` | Construire les termes numériques imbriqués des deux membres d'une comparaison, des dessins et du Strategy Builder (les presets utilisent `PatternExpressionEditor`). |
| `PatternComparison`, `PatternRule` | `BacktestApp/Controls/PatternRule.cs` | Conserver une comparaison par filtre, son contexte temporel et les groupes logiques immuables du pattern. |
| `PatternRuleWindow` | `BacktestApp/Views/PatternRuleWindow.cs` | Éditer une copie des conditions globales et la retourner uniquement à la validation. |
| `PatternPreviewEvaluator`, `PatternResult<T>` | `BacktestApp/Controls/PatternPreviewEvaluator.cs` | Évaluer les arbres numériques et logiques sur un instantané OHLC sans dépendance au rendu. Distinguer une valeur, une erreur et un historique insuffisant. Limiter les caches aux définitions et bougies de cet instantané. |
| `PatternGeometrySolver`, `GeometryResult`, `GeometryStatus` | `BacktestApp/Controls/PatternGeometrySolver.cs` | Traduire les contraintes de prévisualisation en un problème Z3, optimiser les quatre deltas (position de la base du corps, corps et deux mèches), reconstruire les OHLC et revérifier la solution avec le moteur décimal. Le canevas conserve séparément la séquence configurée. |
| `PriceActionManagerWindow` | `BacktestApp/Views/PriceActionManagerWindow.axaml(.cs)` | Héberger directement Pattern Builder dans la fenêtre redimensionnable Price Action Studio. |
| `PreviousCandleCountWindow` | `BacktestApp/Views/PreviousCandleCountWindow.cs` | Saisir et valider le nombre non négatif de bougies historiques demandé depuis le menu contextuel de N. |
| `CandleTimingRules`, `CandleSearchStatus`, `CandleSearch`, `CandleTimeSearch`, `PatternTimeResolver` | `BacktestApp/Controls/PatternTiming.cs` | Valider, remapper et libeller les contraintes temporelles ; chercher la bougie compatible la plus proche avant ou après un instant (fermeture ou bougie manquante distinguées, jamais de bougie inventée) ; placer les bougies d'un pattern dans la série, N étant la dernière clôturée. Source unique de l'évaluateur, des dessins, des libellés et des éditeurs. |
| `CandlePreviewSettingsWindow` | `BacktestApp/Views/CandlePreviewSettingsWindow.cs` | Valider direction (Price Action Studio seulement) et OHLC, éditer la contrainte temporelle quand l'appelant la propose (Strategy Builder), accéder aux comparaisons et aux conditions du pattern et annuler sans modifier la séquence. |
| `ChartObjectOrigin`, `ManualDrawingKind`, `ManualHitKind`, `ManualObjectCommand` | `BacktestApp/Controls/ManualDrawing.cs` | Distinguer l'origine, le type d'outil et la nature d'un impact (trait/intérieur), sans déduire ces propriétés d'une couleur ou d'un rendu. |
| `ChartPoint` | `BacktestApp/Controls/ManualDrawing.cs` | Coordonnée métier (horodatage ns, prix fixe) indépendante des pixels et d'une bougie, extensible vers des références dynamiques. |
| `ManualStroke`, `ManualFill`, `ManualText`, `StrokePattern` (via `StrokePatternExtensions`) | `BacktestApp/Controls/ManualDrawing.cs` | Styles visuels immuables partagés par Ligne et Rectangle (contour, fond, texte), séparés de la géométrie ; `StrokePattern` est aussi utilisé par les rectangles de patterns. |
| `IManualStroked`, `IManualFilled`, `IManualLabeled`, `IManualDrag` | `BacktestApp/Controls/ManualDrawing.cs` | Capacités déclaratives (contour, fond, texte) et protocole de glissement d'un point de contrôle, pour éviter les tests de type dans contrôleur, menu et rendu. |
| `ManualObject` | `BacktestApp/Controls/ManualDrawing.cs` | Base des objets manuels : identifiant stable, origine, contexte, verrouillage, points de contrôle, remodelage, validité géométrique et hit-test. |
| `ManualLine` | `BacktestApp/Controls/ManualDrawing.cs` | Segment manuel avec deux points métier, pente et niveau à un instant pour le futur backtest. |
| `ManualRectangle` | `BacktestApp/Controls/ManualDrawing.cs` | Rectangle manuel à limites normalisées, quatre coins déplaçables (opposé fixe), contour, fond, texte et mesures métier (High, Low, hauteur, milieu, durée). |
| `ManualObjectFactory`, `ManualGeometryHit` | `BacktestApp/Controls/ManualDrawing.cs` | Créer un objet d'un type d'outil (nombre de clics requis, prérequis du RR) et valider ses points de création ; test de bord/intérieur rectangulaire partagé par Rectangle et RR. |
| `RiskRewardDirection`, `RiskRewardDefaults`, `ManualCreationSettings`, `ManualRiskReward` | `BacktestApp/Controls/ManualRiskReward.cs` | Position potentielle Risk/Reward : modèle métier (niveaux, direction, quantité, verrouillage du ratio), manipulation des cinq points de contrôle et valeurs par défaut centralisées ; réglages d'instrument et de largeur fournis par le graphique. `FromLevels` construit le même objet à partir de niveaux calculés (déclencheur RR du scénario de stratégie). |
| `FibonacciExtension`, `FibonacciLabelHorizontal`, `FibonacciLabelVertical`, `FibonacciLevel`, `FibonacciStyle` | `BacktestApp/Controls/ManualFibonacci.cs` | Paramètres immuables du Fibonacci : niveaux (ratio libre, visibilité, trait, opacité, libellés) et réglages globaux ; niveaux par défaut et saisie validée d'un ratio. |
| `ManualFibonacci` | `BacktestApp/Controls/ManualFibonacci.cs` | Fibonacci Retracement : deux ancrages, prix des niveaux dérivés (haussier, baissier, inversé), caches de l'ordre des niveaux et des libellés, hit-test des niveaux prolongés, de la ligne de tendance et du fond, verrouillage. |
| `ManualFibonacciSerialization` | `BacktestApp/Controls/ManualFibonacciSerialization.cs` | Contrat JSON versionné d'un Fibonacci et de son style (aller-retour exact, ratios et versions invalides refusés), en attente d'un stockage des dessins. |
| `RiskRewardFormatter`, `RiskRewardLayout` | `BacktestApp/Controls/RiskRewardPresentation.cs` | Libellé financier dérivé du modèle et disposition en pixels du libellé et du cadenas, partagés par le rendu et le hit-testing. |
| `FuturesInstrument` | `BacktestApp/Controls/FuturesInstrument.cs` | Taille et valeur du tick, devise, alignement sur la grille, conversion en ticks, valorisation et formatage monétaire, partagés par les ordres simulés et le RR. |
| `ManualObjectRenderer` | `BacktestApp/Controls/ManualObjectRenderer.cs` | Dessiner objets (dont bandes, niveaux prolongés jusqu'au bord du tracé et libellés du Fibonacci), sélection, points de contrôle, aperçu, texte et indicateur d'accroche avec caches de stylos, pinceaux et textes indexés par valeur ; ne modifie jamais l'état. |
| `ManualObjectMenu` | `BacktestApp/Controls/ManualObjectMenu.cs` | Construire le menu contextuel selon les capacités de l'objet (contour, fond, opacité, texte, verrouillage, suppression), composants communs à tous les outils, réglages propres au RR et au Fibonacci. |
| `ManualDrawingState`, `ManualDrawingHit`, `ManualDrawingController`, `ChartInteractionMetrics` | `BacktestApp/Controls/ManualDrawingController.cs` | Cycle de vie générique des objets manuels : outil actif unique, création en deux points, aperçu dynamique, sélection, glissement des points de contrôle (refusé pour un objet verrouillé), verrouillage, suppression, hit-testing et distances d'interaction centralisées. |
| `ChartModifierTracker` | `BacktestApp/Controls/ManualDrawingController.cs` | Suivre CTRL gauche/droite, se recaler sur les modificateurs réels et se réinitialiser à la perte de focus. |
| `CandleSnapKind`, `ICandleSnapSource`, `CandleSnapHit`, `CandleSnapResolver` | `BacktestApp/Controls/CandleSnapResolver.cs` | Résoudre le point d'accroche OHLC pertinent autour de la souris sur les seules bougies affichées, sans dépendance au rendu. |

### Strategy Builder — expressions, temps, modes d'évaluation, objets, références, interface, moteur séquentiel, exécution, Replay, journal, persistance et backtest rapide (phases 2 à 15)

Espace `BacktestApp.Strategy`, sans aucune dépendance Avalonia. Price Action Studio
n'est pas modifié : les prix (OHLC, presets, N − x) sont des feuilles qui encapsulent
un `PatternTerm` évalué par `PatternPreviewEvaluator`, et les résultats réutilisent
`PatternResult<T>` (valeur, erreur, donnée indisponible). Règles :

- l'horloge est le temps simulé en UTC (ns) ; l'heure de l'ordinateur n'est jamais lue ;
- un instant et une durée sont absolus. Seules les lectures calendaires (heure,
  minute, seconde, jour, jour de la semaine, date, heure de la journée) et les
  constantes d'heure ou de date portent un fuseau, **toujours explicite** (`[UTC]`,
  `[America/New_York]`…). La conversion passe par `TimeZoneInfo` (heure d'été, dates
  de changement européennes et américaines). Deux fuseaux différents ne se combinent pas ;
- `CloseTime(N)` est la dernière nanoseconde de la bougie (même convention que
  les confirmations de patterns et la limite du Replay) ;
- `StrategyMarketContext.MoveTo` refuse une bougie N non encore clôturée à l'instant simulé ;
- modes d'évaluation (phase 3) : à la clôture (N clôturée), à l'ouverture (seuls
  `Open(N)` et `OpenTime(N)` existent, refus à la validation et indisponibilité à
  l'exécution pour toute autre lecture de N) ou à chaque avance du temps simulé.
  Pas d'évaluation intrabougie sans données de ticks. Les patterns de Price Action
  Studio restent des événements confirmés à la clôture ; les conditions temporelles
  personnalisées sont des blocs du Strategy Builder ;
- un événement se consomme une fois et jamais avant l'activation de l'étape (même
  instant permis pour la cascade) ; un état se réarme quand il redevient faux ;
- rectangles (phase 4) : haut, bas (effectifs, tels que dessinés), haut et bas
  initiaux, milieu, hauteur en prix et en ticks, début, fin, durée, milieu temporel
  (les quatre coins sont les couples début/fin × haut/bas), instant de N et de
  disponibilité. Les bornes sont les ouvertures des bougies d'ancrage. Une borne
  ouverte ou encore en attente est indisponible. L'état **capturé** est celui de la
  détection ; l'état **actuel** inclut les prolongements et invalidations ultérieurs.
  Les conditions intérieur/extérieur, au-dessus/en dessous, avant/pendant/après se
  construisent avec les opérateurs génériques ;
- lignes (phase 5) : les lignes de patterns sont horizontales (lignes inclinées
  reportées). Points, extrêmes, variation, pente (prix par minute), durée et
  `PriceAt(instant)`. Hors de ses extrémités, une ligne n'est lue que si le
  prolongement (arrière, avant, les deux) est choisi ; un côté ouvert du dessin est
  illimité ; un côté encore en attente couvre au moins l'instant courant. Les
  franchissements se construisent avec Open/Close et `PriceAt(OpenTime/CloseTime)`,
  entre deux clôtures successives au plus : sans données intrabougie, aucun instant
  exact de franchissement n'est déduit ;
- références stables (phase 6) : une étape validée laisse un `StrategyStepBinding`
  (instant de validation, occurrence retenue avec ses dessins capturés). Une étape
  suivante lit **cette** occurrence (`Step`) même quand une occurrence plus récente
  existe (`Latest`) ; `AtOccurrence` évalue une expression de prix avec N = la bougie
  de l'occurrence (N − x lui reste attaché) ; `StepValidatedAt` donne l'instant de
  validation. Une étape non validée ou validée après l'instant courant est
  indisponible. Un `StrategyReferenceScope` signale explicitement, avant exécution,
  un pattern supprimé, un dessin absent, un champ de ligne appliqué à un rectangle
  et une référence à une étape supprimée, placée après ou qui ne retient pas ce
  pattern ; rien n'est remplacé silencieusement ;
- interface (phase 7, refonte minimaliste) : `StrategyBuilderView` est affichée dans
  une fenêtre indépendante non modale, `StrategyBuilderWindow`, ouverte par le bouton
  « Strategy Builder » de la barre du graphique principal (avant les timeframes) ; la
  vue appartient à `MainWindow` et survit à la fermeture de la fenêtre
  (modifications non enregistrées, historique et exécution en cours conservés ;
  sinon chaque ouverture démarre sur une nouvelle construction, `StartFresh`). Elle
  présente une seule barre (sélecteur, Graphique / Manuel, commandes), le graphique
  scénario ou les cartes d'étapes, des éditeurs dans un panneau latéral temporaire
  et un journal rétractable (l'ancien éditeur OHLCV et son résultat Debug sont
  supprimés, l'onglet « Résumé » est conservé). Une stratégie est une suite ordonnée d'étapes ;
  une étape à pattern déclencheur est un événement confirmé à la clôture. Les
  constructions sont stockées dans `StrategyBuilder/Strategies/constructions.json`
  et les presets de stratégies (lus par les indicateurs du graphique principal)
  dans `strategies.json` (dossier de données local), séparément de la bibliothèque
  de patterns ;
- moteur séquentiel (phases 8 et 9) : `StrategyRunner` reçoit les bougies clôturées
  dans l'ordre ; chaque bougie donne deux instants simulés, son ouverture puis sa
  clôture, et une étape n'est évaluée qu'aux instants de son mode. L'étape 1 crée la
  tentative (l'attente n'est pas enregistrée) ; plusieurs étapes peuvent être
  validées au même instant, jamais à partir d'un événement antérieur à leur
  activation ; un événement de condition est un front faux → vrai. À chaque instant :
  délai, puis invalidation et validation (conflit réglé par l'étape, invalidation par
  défaut). Une étape persistante devenue fausse invalide la tentative ; une donnée
  indisponible ou une erreur ne l'invalide jamais (erreurs historisées). Après la fin
  d'une tentative, une étape 1 d'état doit redevenir fausse (`StrategyStateLatch`) et
  une occurrence n'est utilisée qu'une fois (`StrategyEventLedger`). L'état est
  conservé après chaque bougie : le recul du Replay revient à l'état antérieur sans
  recalcul. Une seule tentative active (V1) ;
- positions (phases 10 et 11) : `StrategyPositionPlan` (direction, entrée au marché à
  l'ouverture suivante ou limite, SL, TP en expression ou en multiple du risque,
  quantité, RR minimum, expiration de la limite) est évalué à la validation de la
  dernière étape, aligné sur le tick puis validé (côtés, RR). L'exécution réutilise le
  moteur de trading existant : un `SimulatedOrderOverlay` dédié, reconstruit à chaque
  bougie depuis la position immuable (recul exact du Replay), applique ses règles de
  déclenchement limite, SL/TP et SL+TP dans la même bougie (= résultat ambigu). PnL
  via `FuturesInstrument.CalculatePnl`. Aucun ordre n'agit avant la bougie suivante ;
  une seule position par tentative, et aucune nouvelle tentative tant qu'elle est ouverte ;
- backtest visuel (phase 12) : « Exécuter sur le Replay » crée un `StrategyRunner` dont
  l'évaluation commence après la dernière bougie clôturée sous le curseur (les 500
  bougies précédentes servent d'historique). `MainWindow` appelle
  `StrategyBuilderView.SyncReplay` après chaque pas, tick de lecture ou navigation ;
  `StrategyReplaySession` ajoute les bougies nouvellement clôturées ou recule le moteur.
  Le graphique n'est lu que pour savoir quelles bougies sont clôturées
  (`CaptureClosedHistory`) ; le dessin passe par le crochet `CandleChartControl.StrategyLayer`
  (`StrategyChartLayer` : étapes numérotées, croix d'invalidation, zones RR de la position) ;
- stratégie comme indicateur : `MainWindow.StrategyIndicators` (clé `strategy:<instance>`
  dans le menu Indicateurs, la liste active et la fenêtre Paramètres) confie chaque
  instance à `StrategyChartIndicators`, qui démarre par `StrategyReplaySession.Scan`
  (les 5 000 dernières bougies de base clôturées, chacune évaluée sans les suivantes)
  puis suit le Replay comme le backtest visuel. Le même crochet `StrategyLayer` dessine
  l'exécution du Strategy Builder puis les instances visibles ; il est nul sans rien à dessiner ;
- journal (phase 13) : `StrategyStatistics` calcule depuis les seules tentatives les
  quatre résultats principaux, l'entonnoir par étape (atteinte, validée, invalidée,
  expirée), les motifs d'échec et les résultats financiers des positions clôturées
  (ordre de sortie, drawdown, profit factor, espérance, RR moyen ; une bougie ambiguë
  n'a pas de PnL). Le journal filtre par résultat (mêmes filtres que le graphique),
  détaille les transitions avec heure UTC et heure `America/New_York` explicites, et
  centre le graphique sur une tentative sans déplacer le curseur du Replay ;
- persistance (phase 14) : la stratégie enregistre étapes, références, plan de position
  et filtres d'affichage (modifier un filtre ne la marque pas modifiée). L'arrêt d'une
  exécution enregistre ses résultats dans `Strategies/Results/<id>.json`
  (`StrategyResultStore`, écriture atomique) : tentatives et références aux occurrences
  (clé, rang, sans géométrie), plage de données, empreinte SHA-256 de la stratégie et
  date de mise à jour de chaque pattern utilisé. Des résultats devenus obsolètes
  (stratégie ou pattern modifié ou supprimé) restent consultables avec un avertissement ;
- backtest rapide (phase 15) : `StrategyFastBacktest` fournit toutes les bougies
  clôturées d'une série au même `StrategyRunner` que le backtest visuel, sur un thread
  de travail, sans rendu ni notification entre les bougies. La source est le fichier
  du contrat chargé lu par `CandleChartControl.CaptureClosedFileHistory` (et non le
  tampon d'affichage), jusqu'à la dernière bougie clôturée sous le curseur du Replay ;
  l'évaluation commence à sa première bougie. À bougies et instant de départ égaux,
  les tentatives sont identiques à celles du backtest visuel (testé). Les résultats
  sont enregistrés comme ceux d'une exécution visuelle et leurs marqueurs dessinés
  par le même calque ;
- les groupes AND/OR/NOT suivent une logique à trois valeurs : un faux décide un AND,
  un vrai décide un OR, sinon une erreur ou une donnée indisponible se propage
  (l'erreur l'emporte). Le résultat de chaque nœud reste consultable.

| Type | Fichier | Responsabilité et justification |
|---|---|---|
| `StrategyValueKind`, `StrategyType`, `StrategyValue` | `BacktestApp/Strategy/StrategyValue.cs` | Typer les valeurs d'une stratégie (nombre, instant, durée, heure de la journée, date, jour de la semaine) et leur fuseau éventuel, pour interdire les mélanges sans signification. |
| `StrategyTime` | `BacktestApp/Strategy/StrategyValue.cs` | Convertir un instant UTC simulé dans un fuseau nommé (réutilise `CvdTimeZones`), lister les fuseaux pris en charge et formater instants, heures et durées. |
| `StrategyTermKind`, `StrategyTerm` | `BacktestApp/Strategy/StrategyTerm.cs` | Arbre d'expression immuable de la stratégie : constantes typées, temps simulé, temps des bougies, instrument, lectures calendaires et opérations. Les prix encapsulent un `PatternTerm` sans recopier ses calculs. |
| `StrategyComparison`, `StrategyCondition` | `BacktestApp/Strategy/StrategyTerm.cs` | Comparaison typée et groupes AND/OR/NOT identifiés, de même forme que `PatternRule`, pour les étapes de stratégie. `And` ajoute une condition en ET sans changer le sens d'une feuille, d'un OU ou d'un NON existant. |
| `StrategyMarketContext` | `BacktestApp/Strategy/StrategyMarketContext.cs` | Exposer à un instant simulé l'horloge, les bougies d'un timeframe, l'instrument et l'évaluateur de prix existant. Deux instants : clôture (N clôturée) et ouverture (N vient de s'ouvrir, seule son ouverture existe). Refuser toute bougie non clôturée ; donner le contexte d'un autre timeframe de la même exécution. |
| `StrategyExpressionEvaluator` | `BacktestApp/Strategy/StrategyExpressionEvaluator.cs` | Vérifier les types, les fuseaux et la disponibilité selon le mode avant exécution, puis évaluer expressions et conditions en distinguant valeur, erreur et indisponibilité. |
| `StrategyEvaluationMode` | `BacktestApp/Strategy/StrategyEvaluation.cs` | Distinguer l'évaluation à la clôture, à l'ouverture et à chaque avance du temps simulé. |
| `StrategyPriceReads` | `BacktestApp/Strategy/StrategyEvaluation.cs` | Déterminer les champs de N lus par une expression de prix (presets, ancrages, moyennes) pour refuser à l'ouverture toute lecture autre que Open(N). |
| `StrategySignalKind`, `StrategyStateLatch` | `BacktestApp/Strategy/StrategyEvaluation.cs` | Distinguer événement et état ; réarmer un état sur front (retour à faux), sans réarmement par une donnée indisponible. |
| `StrategyEventKey`, `StrategyEvent`, `StrategyEventLedger` | `BacktestApp/Strategy/StrategyEvaluation.cs` | Identifier une détection de façon déterministe, interdire sa réutilisation et toute validation rétroactive, oublier les consommations postérieures lors d'un recul du Replay. |
| `StrategyConditionBlock` | `BacktestApp/Strategy/StrategyEvaluation.cs` | Bloc de conditions nommé et réutilisable créé par l'utilisateur (par exemple une fenêtre horaire), avec son mode d'évaluation. |
| `StrategyObjectShape`, `StrategyObjectField`, `StrategyOccurrenceSelector`, `StrategyOccurrenceReference` | `BacktestApp/Strategy/StrategyObjects.cs` | Désigner une caractéristique d'occurrence ou de dessin (prix, temps, durée, hauteur en ticks…) et l'occurrence visée par identifiant stable, jamais par indice graphique. |
| `StrategyObjectSnapshot`, `StrategyOccurrence`, `IStrategyOccurrenceSource` | `BacktestApp/Strategy/StrategyObjects.cs` | Conserver une détection (clé, rang dans la série de la stratégie, disponibilité) et l'état copié de chacun de ses dessins ; fournir l'occurrence la plus récente disponible et l'état actuel d'un dessin. |
| `StrategyLineExtension`, `StrategyLineGeometry` | `BacktestApp/Strategy/StrategyObjects.cs` | Prix d'une ligne à un instant `P1 + (P2 − P1) × (t − T1) / (T2 − T1)` en coordonnées métier, pente, extrêmes ; prolongement uniquement s'il est explicite ; aucune valeur pour une ligne verticale. Géométrie générale prête pour les lignes inclinées futures. |
| `StrategyStepBinding`, `StrategyStepInfo`, `StrategyReferenceScope` | `BacktestApp/Strategy/StrategyObjects.cs` | Conserver ce qu'une étape validée laisse aux suivantes (instant, occurrence capturée) et décrire les patterns et étapes antérieures qu'une condition peut référencer, pour diagnostiquer toute référence manquante ou hors ordre. |
| `StrategyTimeoutKind`, `StrategyTimeout`, `StrategyConflictPolicy`, `StrategyMarkerFilter` | `BacktestApp/Strategy/StrategyDocument.cs` | Durée maximale d'attente d'une étape en temps simulé (bougies, durée, date limite UTC, illimitée) et priorité explicite entre validation et invalidation simultanées (invalidation par défaut). |
| `StrategyElementKind`, `StrategyElementRef`, `StrategyElementCapabilities`, `StrategyElementDescriptor`, `StrategyElements` | `BacktestApp/Strategy/StrategyConstruction.cs` | Références de sélection et capacités par type. `Candle` identifie une bougie et son propriétaire graphique, `Candles` la séquence complète. Le graphique associe les composants à leurs limites dans `ComponentBounds`. La vue propose les propriétaires nécessaires avant la création et le modèle vérifie les découpes avec `StrategyPatternJoin.Split`. |
| `StrategyGroupKind`, `StrategyGroupPart`, `StrategyConstructionGroup`, `StrategyWorkspace` | `BacktestApp/Strategy/StrategyConstruction.cs` | Partie libre d'une construction (`StrategyDocument.Workspace`, non écrite si vide, hors empreinte et jamais lue par le moteur) : objets de bougies libres (patterns locaux sans étape) et groupes (pattern local avec ses parties d'origine, stratégie locale) ; conteneurs d'un élément, diagnostic des membres inconnus, doublons et références circulaires sans réparation. |
| `StrategySelection` | `BacktestApp/Strategy/StrategyConstruction.cs` | Sélection immuable générique : clic, Ctrl, rectangle, effacement, groupe entier ou composants après être entré dans le groupe, nettoyage des éléments disparus. |
| `StrategyDependency`, `StrategyConstructionResult`, `StrategyCreationOptions`, `StrategyConstructionEditor` | `BacktestApp/Strategy/StrategyConstruction.cs` | Commandes pures de la construction libre : ajout de bougies, dépendances manquantes et inclusion explicite, création d'un pattern, d'une étape ou d'une stratégie depuis une sélection (regrouper et/ou enregistrer comme preset indépendant), enregistrement ultérieur d'un groupe local comme preset (`PublishGroup`), extraction exécutable d'une stratégie locale, dissociation, duplication et suppression ; refus motivé plutôt que toute réécriture silencieuse d'une règle. |
| `StrategyPatternJoin` | `BacktestApp/Strategy/StrategyConstruction.cs` | Réunir des objets de bougies en un pattern contigu (identités des bougies conservées, références comptées depuis N décalées) et le séparer en ses objets d'origine avec leurs arbres ET/OU/NON ; refuse conflits de presets, dessins déplacés et conditions à cheval. |
| `StrategyComparisonEditing` | `BacktestApp/Strategy/StrategyConstruction.cs` | Règles communes aux éditions graphique et manuelle d'une comparaison : inversion des opérandes avec opérateur miroir. |
| `StrategyConstructionKind`, `StrategyLocalPattern`, `StrategyPatternOrigin` | `BacktestApp/Strategy/StrategyDocument.cs` | Type métier d'une construction (brouillon, pattern, stratégie ; absent = stratégie) et pattern propre à une stratégie : `PatternDocument` complet enregistré dans la stratégie au format de la bibliothèque, résolu par son identifiant comme un pattern enregistré (détection, références, scénario). `StrategyPatternOrigin` le relie au pattern de la bibliothèque ouvert (identifiant, version, empreinte du contenu) pour que « Enregistrer » le mette à jour ; sans lien, il n'est jamais publié sans demande. |
| `StrategyStep`, `StrategyDocument`, `StrategyDiagnostic` | `BacktestApp/Strategy/StrategyDocument.cs` | Stratégie nommée composée d'étapes ordonnées à identifiants stables (pattern déclencheur, signal, mode, validation, invalidation, délai, persistance, timeframe de l'étape et du pattern) ; édition immuable, duplication avec nouveaux identifiants et diagnostic de toutes les références invalides et des timeframes indisponibles sans réparation silencieuse. |
| `StrategyDefinitionStore` | `BacktestApp/Strategy/StrategyDefinitionStore.cs` | Enregistrer les presets de stratégies (`strategies.json`) et, via `Constructions()`, les constructions du Strategy Builder (`constructions.json`, migrées une fois depuis les presets) dans des fichiers JSON versionnés, écrits atomiquement, sans copier ni modifier les patterns référencés. |
| `StrategyEditorScope`, `StrategyTermEditor` | `BacktestApp/Views/StrategyTermEditor.cs` | Éditer récursivement une expression de stratégie ; les prix sont édités à la fois en formule (`PatternExpressionSyntax`) et par `PatternTermEditor` inchangé, l'éditeur ajoute temps à fuseau explicite, instrument, occurrences, dessins et étapes. `ActiveFormula`/`Insert` reçoivent les caractéristiques cliquées sur le scénario. |
| `StrategyBuilderView` | `BacktestApp/Views/StrategyBuilderView.cs`, `.axaml`, `StrategyBuilderView.Layout.cs`, `StrategyBuilderView.Journal.cs`, `StrategyBuilderView.FastBacktest.cs`, `StrategyBuilderView.Scenario.cs`, `StrategyBuilderView.Construction.cs`, `StrategyBuilderView.Workspace.cs`, `StrategyBuilderView.MenuInputs.cs`, `StrategyBuilderView.LevelTicket.cs`, `StrategyBuilderView.Rectangles.cs`, `StrategyBuilderView.MarketTest.cs`, `StrategyBuilderView.Library.cs`, styles `StrategyBuilderStyles.axaml` | Contenu de la fenêtre Strategy Builder. La partie `Layout` porte la coque : barre unique (sélecteur avec recherche et propriétés, Graphique / Manuel, Annuler, Rétablir, menu d'exécution, Enregistrer, indicateur d'anomalies, menu « ⋯ »), panneau latéral des éditeurs, journal rétractable, barre d'état ; les deux modes montrent le même document, la même sélection et le même historique. Fonctions : créer, nommer, dupliquer, supprimer, enregistrer, charger, ajouter, modifier, supprimer et réordonner des étapes, arbres AND/OR/NOT, diagnostics visibles. Remplace l'ancien éditeur OHLCV (supprimé). La partie `Scenario` relie le graphique commun X/Y au métier : barre d'outils verticale (sélection, construction, rectangle, ligne horizontale, patterns avec « Patterns… » et « Presets mathématiques » de Price Action Studio, comparaison, position, cadrage, affichage), commandes contextuelles désactivées avec leur motif, menus du clic droit (vide, étape, bougie, comparaison, zone RR), comparaisons par deux clics, menus d'étape et de bougie, Annuler/Rétablir, disposition enregistrée à part, simulation sur le moteur réel. La partie `Workspace` porte la construction libre : « Ajouter des bougies libres », sélection générique (clic, Ctrl+clic, rectangle, groupes), barre contextuelle (créer un pattern, une étape, une stratégie ; dupliquer, dissocier, supprimer, activés selon les capacités) et popup compacte de création (nom, « Regrouper dans la construction » et « Enregistrer dans les presets » indépendants, validation désactivée sans choix, dépendances), menus des objets libres et des groupes (entrée par double clic, enregistrement dans les presets), et leurs cartes dans le mode Manuel (même document, mêmes commandes) ; les commandes passent par `StrategyConstructionEditor` et `Change` (annulables). La partie `MenuInputs` fournit les contrôles compacts des menus contextuels (sélecteur segmenté aux classes `sb-segments`/`sb-segment`, champ numérique, liste) : direction et bougies précédentes, opérateur et rôle d'une comparaison, ordre d'exécution d'une étape. La partie `Rectangles` héberge le formulaire de dessin commun aux rectangles et aux lignes horizontales de Price Action Studio et projette le brouillon avec `StrategyScenario.ProjectDrawing` avant validation dans le pattern local. La partie `MarketTest` teste le pattern visé sur le graphique principal (analyse hors du thread UI, relancée à chaque modification, pas de Replay ou changement d'unité de temps) et porte sa barre flottante. La partie `LevelTicket` réutilise le ticket d'ordre du graphique principal pour définir SL, TP et entrée limite depuis une caractéristique : la référence dynamique est conservée (décalages en ticks, direction et type d'entrée du ticket), une seule modification annulable vérifiée par le diagnostic de position. |
| `StrategyAttemptOutcome`, `StrategyTransitionKind`, `StrategyTransition`, `StrategyAttempt` | `BacktestApp/Strategy/StrategyRunner.cs` | Tentative identifiée avec ses références (étapes validées, occurrences retenues), son historique daté des transitions et sa classification (invalide, expirée, complète, TP, SL, ambiguë, refusée). |
| `StrategyRunnerState`, `StrategyRunner` | `BacktestApp/Strategy/StrategyRunner.cs` | Moteur séquentiel multi-timeframe piloté par l'horloge commune sur la série de base : chaque étape évaluée dans son timeframe, activation, validation successive et en cascade, événements et états, invalidations, persistance, délais en bougies du timeframe de l'étape, réinitialisation et réarmement ; état conservé par bougie de base pour le recul du Replay. |
| `StrategyDirection`, `StrategyEntryKind`, `StrategyPositionPlan` | `BacktestApp/Strategy/StrategyDocument.cs` | Paramètres de construction de la position d'une stratégie, enregistrés avec elle et diagnostiqués comme les étapes. |
| `StrategyPositionStatus`, `StrategyPosition`, `StrategyExecution` | `BacktestApp/Strategy/StrategyExecution.cs` | Construire, valider, exécuter et clôturer la position d'une tentative avec le moteur `SimulatedOrderOverlay` existant, en gardant le lien tentative → position. |
| `StrategyReplayInput`, `StrategyReplaySession`, `StrategyRunnerFactory` | `BacktestApp/Strategy/StrategyReplaySession.cs` | Aligner un moteur de stratégie sur le Replay (avance et recul) à partir des seules bougies de base clôturées et du timeframe du graphique figé au lancement, avec une période de préchauffage sans tentative couvrant le plus grand timeframe (backtest visuel) ou un parcours de l'historique récent (indicateur). |
| `StrategyIndicatorInstance`, `StrategyChartIndicators`, `StrategyDependencies` | `BacktestApp/Strategy/StrategyChartIndicators.cs` | Stratégies enregistrées ajoutées comme indicateurs du graphique principal : instances persistées (`Strategies/strategy-indicators.json`, visibilité, limite d'occurrences), une `StrategyReplaySession` par instance qui parcourt l'historique récent puis suit le Replay, diagnostic d'une stratégie inutilisable sans la modifier, chargement commun des patterns et presets dépendants. |
| `PatternMarketTest`, `PatternMarketOutcome` | `BacktestApp/Views/PatternMarketTest.cs` | Résultat immuable du pattern en construction testé sur les bougies clôturées du graphique principal : résultat affiché, bougie parcourue, dessin des marqueurs et du cadre. L'évaluation reste celle de `PatternPreviewEvaluator.EvaluateHistory`. |
| `StrategyMarkerFilter`, `StrategyChartLayer` | `BacktestApp/Views/StrategyChartLayer.cs` | Dessiner sur le graphique les étapes validées, les invalidations, les refus et les positions (zones TP/SL, entrée) d'une exécution, filtrés par résultat. |
| `StrategyStepStatistics`, `StrategyFinancialStatistics`, `StrategyStatistics` | `BacktestApp/Strategy/StrategyStatistics.cs` | Statistiques d'une exécution : résultats, entonnoir de validation, motifs d'échec et statistiques financières. |
| `StrategyFastBacktest`, `StrategyFastBacktestResult` | `BacktestApp/Strategy/StrategyFastBacktest.cs` | Backtest automatique rapide : exécuter le même moteur que le backtest visuel sur une série complète, sans rendu, annulable, avec durée mesurée. |
| `StrategyRunResult`, `StrategyResultStore` | `BacktestApp/Strategy/StrategyResultStore.cs` | Conserver les résultats d'une exécution avec les empreintes de leurs dépendances et signaler leur obsolescence. |
| `StrategyPatternFeed` | `BacktestApp/Strategy/StrategyPatternFeed.cs` | Détecter les patterns de la stratégie sur sa propre série clôturée avec une `PatternRectangleSession` dédiée (API existante), indépendante du tampon, du rendu et de la limite d'affichage du graphique ; conserver toutes les occurrences et revenir en arrière. |
| `StrategyPatternDetector` | `BacktestApp/Strategy/StrategyPatternDetector.cs` | Évaluer un pattern enregistré de Price Action Studio à la clôture, sans dessin ni tampon de graphique, avec le même évaluateur que le graphique, et produire des événements identifiés. |
| `StrategyCandleEdit`, `StrategyStepAdjustment`, `StrategyStepLayout`, `StrategyTimeAxisMode`, `StrategyComparisonFilter`, `StrategyScenarioView`, `StrategyScenarioLayout`, `StrategyScenarioLayoutStore` | `BacktestApp/Strategy/StrategyScenarioLayout.cs` | Disposition graphique d'une stratégie, séparée du métier : position illustrative et translation de chaque étape, préférences d'affichage (filtre des comparaisons, alignement automatique, grille) ; fichier `strategy-layouts.json` distinct, jamais lu par le moteur ni inclus dans l'empreinte des résultats. `StrategyCandleEdit` et `StrategyStepAdjustment` décrivent seulement les ajustements recalculés par l'alignement automatique, jamais enregistrés ; les retouches, verrous et bougies illustratives de l'ancien aperçu sont ignorés à la lecture (refonte §21). Voir [STRATEGY_SCENARIO.md](STRATEGY_SCENARIO.md). |
| `StrategyScenarioStepKind`, `StrategyScenarioCandle`, `StrategyScenarioStep`, `StrategyScenarioObject`, `StrategyScenarioPoint`, `StrategyScenarioLink`, `StrategyScenarioTrade`, `StrategyScenarioSeries`, `StrategyScenario` | `BacktestApp/Strategy/StrategyScenario.cs` | Construire le scénario commun X/Y à partir de la stratégie et de sa disposition : bougies des patterns (solveur Delta) ou de Price Action Studio, rectangles et lignes des patterns (`RectangleGeometry`), temps en ns et prix illustratifs communs, fenêtres horaires, caractéristiques des comparaisons et leur résultat illustratif, position illustrée par le plan de position, série de base synthétique pour exécuter le moteur réel ; alignement automatique (translation minimale puis un Delta ciblé, exposé par `StrategyScenarioStep.Adjustment`) pour illustrer les comparaisons obligatoires, sans toucher aux bougies résolues d'un pattern. Aucune écriture dans la stratégie. |
| `StrategyScenarioMark`, `StrategyScenarioGroupOutline`, `StrategyScenarioChart` | `BacktestApp/Controls/StrategyScenarioChart.cs` | Graphique commun X/Y du Strategy Builder (objets de bougies libres compris) : sélection multiple (Ctrl+clic, rectangle par Ctrl+glisser), contours discrets et nommés des groupes de la construction, axe temps proportionnel ou compressé, axe prix, zoom et déplacement, en-têtes d'étapes déplaçables, bougies dessinées par `PatternAnnotationRenderer`, comparaisons en points bleus et tirets, RR via `ManualRiskReward` avec niveaux déplaçables, badges de comparaison cliquables, en-têtes sur deux rangées, marqueurs de simulation, clic droit sur le vide ou sur la zone RR. Ne modifie rien : il émet des événements traités par la vue. |
| `CandleTimingChoice`, `CandleTimingEditor` | `BacktestApp/Views/CandleTimingEditor.cs` | Saisie de la contrainte temporelle d'une bougie (seuls les champs du mode choisi sont visibles) et bougies de référence proposées, sans cycle possible. `StrategyBuilderView.Timing.cs` fournit les références et le choix sur le graphique. |
| `ToolFamilyItem`, `ToolFamily` | `BacktestApp/Controls/ToolFamily.cs` | Un seul bouton de barre d'outils pour une famille d'outils, fondé sur `MenuButton` : icône de l'outil actif, fermeture après le choix. Ajouter un outil est une entrée de plus dans la liste de la vue (`GraphicTools`), sans changer la barre. |
| `StrategyBuilderWindow` | `BacktestApp/Views/StrategyBuilderWindow.axaml(.cs)` | Fenêtre indépendante, unique (clé `WindowManager`), redimensionnable, réductible et maximisable du Strategy Builder. Elle héberge la vue possédée par `MainWindow`, place sa barre dans la barre de titre et la lui rend à la fermeture : un cycle de vie de fenêtre distinct de celui de la stratégie éditée. |
| `MenuButton` | `BacktestApp/Controls/MenuButton.cs` | Commande compacte qui ouvre un panneau à fermeture légère (groupe d'outils, sélecteur, exécution, anomalies, « ⋯ »). Le panneau reste dans l'arbre logique, fermé compris, pour l'accès clavier, l'automatisation et les tests ; une entrée `menu-item` le referme sauf si elle porte `keep-open`, Échap aussi. Réutilisable hors du Strategy Builder. |

### Multi-timeframe — séries, horloge, instances et stratégies

Espace `BacktestApp.Timeframes`, sans dépendance Avalonia. Règles et phases :
[MULTI_TIMEFRAME.md](MULTI_TIMEFRAME.md). Un timeframe reste un
`CandleIntervalSpec` (définition unique) ; les séries sont construites par
agrégation de la série de base du dataset, alignée sur l'UTC comme le
convertisseur et le Replay.

| Type | Fichier | Responsabilité et justification |
|---|---|---|
| `TimeframeAvailability`, `TimeframeChoice`, `TimeframeCatalog` | `BacktestApp/Timeframes/TimeframeCatalog.cs` | Liste standard S1 … D1 (W1 et MN1 signalés indisponibles), libellés courts `M15`, disponibilité motivée par rapport à la série de base. Seul point de définition des choix offerts par les sélecteurs. |
| `TimeframeSeriesKey` | `BacktestApp/Timeframes/TimeframeSeries.cs` | Identité complète d'une série (source, base, intervalle, origine, alignement) : deux séries incompatibles ne sont jamais partagées. |
| `CandleAggregator` | `BacktestApp/Timeframes/TimeframeSeries.cs` | Agrégation incrémentale OHLCV de bougies de base clôturées, seau en formation distinct, aucune bougie inventée. |
| `TimeframeSeries` | `BacktestApp/Timeframes/TimeframeSeries.cs` | Bougies clôturées d'un timeframe, nombre de bougies clôturées à un instant (aucune bougie future), troncature pour le recul. |
| `ITimeframeBaseSource`, `TimeframeSeriesCache` | `BacktestApp/Timeframes/TimeframeSeriesCache.cs` | Lire la série de base ; partager une série par clé entre tous ses consommateurs, l'étendre incrémentalement, la couper au recul, l'invalider par source ou par timeframe inutilisé. |
| `CandleChartControl` (partie `Timeframes`) | `BacktestApp/Controls/CandleChartControl.Timeframes.cs` | Source de base, cache de séries et une `PatternRectangleSession` par timeframe fixe, synchronisés sur le fichier chargé et le curseur du Replay ; alimentation des indicateurs standards en timeframe fixe ; résultats conservés lors d'un changement du timeframe affiché. |
| `ActiveIndicatorItem` | `BacktestApp/Controls/ActiveIndicatorListControl.axaml.cs` | Ligne de la liste des indicateurs actifs et menu contextuel (Paramètres, Dupliquer l'instance, Supprimer). |
| `IndicatorSettingsRequest`, `IndicatorSettingsWindow` | `BacktestApp/Views/IndicatorSettingsWindow.cs` | Fenêtre commune de paramètres d'un indicateur : timeframe (graphique actuel ou fixe, indisponibles grisés avec motif), sections conditionnelles (limite d'occurrences, visibilité), validation et annulation sans recalcul préalable. |
| `TimeframeEventKind`, `TimeframeEvent`, `TimeframeClock` | `BacktestApp/Timeframes/TimeframeClock.cs` | Horloge commune : avance sur la série de base uniquement, produit à chaque instant les clôtures puis les ouvertures de chaque timeframe dans un ordre déterministe, expose la bougie en formation limitée à ce qui est observé, constate une clôture tardive au premier instant suivant et revient en arrière sans dupliquer d'événement. |
| `ReplayTimelineBaseSource` | `BacktestApp/Controls/ReplayTimelineBaseSource.cs` | Adapter le lecteur existant `ReplayTimeline` (série la plus fine du dataset) au cache, indépendamment du timeframe affiché. |
| `StrategyTimeframes`, `StrategyTimeframePlan` | `BacktestApp/Strategy/StrategyTimeframes.cs` | Résoudre au lancement d'une exécution le timeframe « graphique actuel » (figé), le timeframe de chaque étape, de son pattern déclencheur et de la position, et lister les patterns à détecter par timeframe pour l'horloge commune. |
| `TimeframeSelector` | `BacktestApp/Views/TimeframeSelector.cs` | Sélecteur de timeframe du Strategy Builder (étape, pattern, source, référence) : entrée héritée, choix du catalogue, indisponibles grisés avec motif, valeur enregistrée conservée telle quelle. |

Côté stratégie (phases 7 à 12) : `StrategyStep.Timeframe` (null = graphique
actuel, figé au lancement) et `PatternTimeframe` (null = celui de l'étape),
`StrategyTerm.Timeframe` pour les sources Prix, OpenTime et CloseTime,
`StrategyOccurrenceReference.Timeframe` pour l'occurrence la plus récente ;
`StrategyEventKey.TimeframeSeconds` distingue une même définition détectée dans deux
timeframes. Ces propriétés ne sont pas écrites lorsqu'elles sont absentes : fichiers
et empreintes des stratégies existantes restent inchangés. `StrategyRunner` reçoit
la série de base et la fait avancer par une `TimeframeClock` ; il tient un
`StrategyMarketContext` et un `StrategyPatternFeed` par timeframe, tous déplacés au
même instant (`StrategyMarketContext.ForTimeframe` donne le contexte d'une source).
`CandleChartControl.CaptureClosedBaseHistory` fournit la série de base sous le
curseur du Replay au backtest visuel et au backtest rapide.

### Système de fenêtres

| Type | Fichier | Responsabilité et justification |
|---|---|---|
| `WindowManager` | `BacktestApp/Windowing/WindowManager.cs` | Point d'entrée unique d'ouverture : résout le parent depuis l'appelant, affiche sans modalité, tient l'arbre parent-enfant et les clés d'unicité, ferme en cascade et oublie les fenêtres fermées. Remplace les ouvertures dispersées. |
| `PopupWindow`, `PopupWindow<TResult>` | `BacktestApp/Windowing/PopupWindow.cs` | Base commune des fenêtres secondaires : charte `popup`, barre de titre et ses commandes (`TitleBarContent`, éventuellement étirées par `StretchTitleBarContent`, bouton « Réduire » facultatif `ShowMinimizeButton`), jeton de durée de vie, ressources suivies, file de travail en arrière-plan, résultat typé (`CloseWith`). |
| `PopupHandle`, `PopupHandle<TResult>` | `BacktestApp/Windowing/PopupHandle.cs` | Référence sûre retournée immédiatement : état ouvert, fermeture et activation depuis tout thread, tâches `Closed` et `Result`. |
| `PopupScope` | `BacktestApp/Windowing/PopupScope.cs` | Regrouper les fenêtres dépendant d'un même état d'un contrôle pour les fermer ensemble lorsque cet état est remplacé. |

### Indicator Preset — moteur de séries temporelles, bibliothèque, trades et éditeur

Espace `BacktestApp.IndicatorPresets` (moteur, sans dépendance Avalonia) et
interface dans `BacktestApp/Views` et `BacktestApp/Controls`. Règles, langage et
limites : [INDICATOR_PRESET.md](INDICATOR_PRESET.md). Le Math Preset
(`PatternTerm`, décimal, par bougie) reste inchangé : la base commune est le
champ de formule, les types de jetons et la grille de tuiles ; ses définitions
par défaut sont exposées en lecture seule par `MathPresetBridge`.

| Type | Fichier | Responsabilité et justification |
|---|---|---|
| `TradeSide`, `TradePrint` | `MarketData.Core/Trades/TradePrint.cs` | Transaction normalisée (horodatage, prix en point fixe, taille, côté agresseur réel, symbole). Le côté inconnu (`N`) reste inconnu : jamais déduit du prix. |
| `TradeTape` (et `TradeTape.Builder`) | `DatasetTool/TradeTapeCache.cs` | Colonnes de trades triées par temps : recherche binaire, volumes par symbole, contrat le plus échangé, sélection d'un symbole et d'un intervalle, concaténation de plusieurs jours. |
| `TradeTapeCache` | `DatasetTool/TradeTapeCache.cs` | Source TRADE : lit les magasins natifs `*.trades.bin` (tous les enregistrements conservés) et extrait les actions `T` des magasins MBO et MBP-10 (dédoublonnage du processeur CVD), puis les met en cache binaire versionné `trades/<fichier>.trades.bin` invalidé par taille et date de la source. |
| `IndicatorAst` et dérivés, `IndicatorStatement`, `IndicatorScriptParse`, `IndicatorExpressionParse`, `IndicatorNameKind`, `IndicatorSyntax` | `BacktestApp/IndicatorPresets/IndicatorSyntax.cs` | Langage multiligne des indicateurs (une affectation par ligne, commentaires, membres `RSI(...).K`) : lecture, diagnostics positionnés, jetons pour la coloration, complétion, références et renommage. Implémente `IExpressionLanguage`. |
| `IndicatorParameterType`, `IndicatorParameter`, `IndicatorPlotKind`, `IndicatorLineStyle`, `IndicatorOutput`, `IndicatorPresetDefinition` | `BacktestApp/IndicatorPresets/IndicatorPresetModel.cs` | Définition déclarative et versionnée d'un preset : métadonnées, paramètres typés, formule, sorties et leur représentation. Même format pour les presets fournis et personnalisés. |
| `IndicatorResetPeriod`, `IndicatorSessionCalendar` | `BacktestApp/IndicatorPresets/IndicatorSessionCalendar.cs` | Clés de période (session Globex, RTH, jour, semaine, mois, trimestre, année) dans le fuseau de la bourse, heure d'été comprise. |
| `IndicatorValueKind`, `IndicatorFrequency`, `IndicatorField`, `IndicatorContext`, `IndicatorNode` et les nœuds (`ConstantNode`, `FieldNode`, `SlotNode`, `UnaryNode`, `BinaryNode`, `TernaryNode`, `PreviousNode`, `WindowNode`, `CumulativeNode`, `PeriodStartNode`, `AggregateNode`, `OhlcAggregateNode`, `OhlcComponentNode` et leurs énumérations d'opérations) | `BacktestApp/IndicatorPresets/IndicatorNodes.cs` | Graphe de calcul incrémental O(1) par événement (fenêtres glissantes en O(1) amorti sauf `WMA`/`MEDIAN`), état validé distinct de l'état provisoire, valeurs invalides `NaN`, fréquence Tick ou Bar sans mélange implicite. |
| `IndicatorCatalogKind`, `IndicatorCatalogParameter`, `IndicatorCatalogEntry`, `IndicatorCatalog` | `BacktestApp/IndicatorPresets/IndicatorCatalog.cs` | Primitives du moteur (données, fonctions, constantes) avec signature, paramètres, retour et exemple ; entrées de catalogue générées pour les presets. Aucun indicateur n'y est codé. |
| `IndicatorCompileException`, `IndicatorProgramOutput`, `IndicatorProgram`, `IndicatorCompiler` | `BacktestApp/IndicatorPresets/IndicatorCompiler.cs` | Compiler une définition en graphe : portées, paramètres, presets imbriqués mémoïsés, récursion par `PREV`, cycles, contrôle des fréquences, mutualisation des sous-expressions, repliement des constantes, ordre topologique. |
| `IndicatorCandle`, `IndicatorSeries`, `IndicatorResult`, `IndicatorRuntime` | `BacktestApp/IndicatorPresets/IndicatorRuntime.cs` | Évaluation par événements (`OpenBar`, `AddTrade`, `UpdateBar`, `EvaluateForming`, `CloseBar`) : l'historique et le temps réel suivent le même chemin ; avertissements de qualité des données. |
| `IndicatorPresetDocument`, `IndicatorPresetLibrary`, `IndicatorPresetStore`, `MathPresetBridge` | `BacktestApp/IndicatorPresets/IndicatorPresetLibrary.cs` | Bibliothèque (presets fournis en ressource JSON, personnalisés, suppression refusée s'ils sont utilisés, restauration, renommage propagé, dépendances), stockage JSON atomique, pont en lecture seule vers les Math Presets. |
| `IExpressionLanguage` | `BacktestApp/Controls/PatternExpressionSyntax.cs` | Contrat commun des langages de formule (jetons, complétion) servant le champ partagé ; implémenté par `PatternExpressionSyntax` et `IndicatorSyntax`. |
| `ExpressionTextEditor` | `BacktestApp/Views/ExpressionTextEditor.cs` | Champ de formule partagé (extrait de `PatternExpressionEditor`, qui l'utilise désormais) : texte simple ou multiligne, coloration, diagnostic, complétion, insertion au curseur annulable. |
| `IndicatorCatalogGallery` | `BacktestApp/Views/IndicatorCatalogGallery.cs` | Grille du catalogue avec les tuiles du Math Preset (`GalleryTile`, même largeur) : recherche, filtre de catégorie, détails au survol, miniatures calculées par le moteur, insertion, commandes de bibliothèque, tuiles indisponibles (cycle). |
| `IndicatorPreviewChart` | `BacktestApp/Controls/IndicatorPreviewChart.cs` | Aperçu : bougies et sorties superposées, un panneau par nom de panneau, axe horizontal commun (synchronisation), axe vertical propre automatique ou fixe, réticule, tous les types de tracé. |
| `IndicatorSeriesRenderer` | `BacktestApp/Controls/IndicatorSeriesRenderer.cs` | Dessin d'une sortie (tous les types de tracé, couleur conditionnelle, style, opacité) commun à l'aperçu, au graphique principal et à son panneau ; l'appelant fournit l'abscisse d'une barre et l'ordonnée d'une valeur. |
| `IndicatorPresetChartIndicator` | `BacktestApp/Controls/IndicatorPresetChartIndicator.cs` | Instance d'un preset sur le graphique principal via le contrat `IGraphIndicator` : bougies du graphique passées au même `IndicatorRuntime` (programme recompilé à chaque remise à zéro, l'état étant porté par les nœuds), trades par jours couverts, demande des jours manquants, sorties superposées dessinées sur les bougies. |
| `IndicatorPresetPanelControl` | `BacktestApp/Controls/IndicatorPresetPanelControl.cs` | Onglet « Indicator Presets » du panneau INDICATORS : un volet par nom de panneau des instances actives, axe horizontal partagé avec le graphique (`ChartTimeViewport`, même disposition que le CVD), axe vertical propre, déplacement et zoom. |
| `MainWindow` (partie `IndicatorPresets`) | `BacktestApp/Views/MainWindow.IndicatorPresets.cs` | Ajout et retrait d'instances (menu des indicateurs, bouton de l'éditeur), suivi des changements de la bibliothèque, chargement partagé des trades du dataset sélectionné pour les derniers jours affichés. |
| `IndicatorPreviewSource`, `IndicatorPresetWindow` | `BacktestApp/Views/IndicatorPresetWindow.cs` | Fenêtre Indicator Preset : gestion de la bibliothèque, aperçu alimenté par le graphique principal et les trades du dataset, formule, paramètres générés, sorties ; recalcul en arrière-plan, dernier résultat valide conservé. |

### Types existants enregistrés

| Type | Projet et fichier | Responsabilité | Justification |
|---|---|---|---|
| `MarketDataFormat` | `MarketData.Core/MarketDataFormat.cs` | Centraliser les unités, l'échelle fixed-point et les tailles des formats binaires partagés. | Supprime les littéraux dupliqués entre conversion, stockage et affichage. |
| `DatasetImportUtilities`, `ImportedCandle` | `DatasetTool/DatasetImportUtilities.cs` | Mutualiser la sélection des transactions, l'agrégation OHLCV, l'écriture des bougies et les conventions d'identification des imports. | Garantit un comportement identique aux importeurs MBO, MBP-10 et trades sans recopier leur pipeline commun. |
| `DatabentoSourceFormat`, `DatabentoManifestExpectation`, `DatabentoSourcePlan`, `DatabentoJsonSource` | `DatasetTool/DatabentoJsonSource.cs` | Planifier un téléchargement Databento en JSON lignes (fichiers complets, en cours ou absents selon `manifest.json`, schéma et `NQ.FUT` de `metadata.json`, jours non disponibles de `condition.json`), vérifier taille et SHA-256, lire et analyser les lignes par lots parallèles, analyser horodatages et prix (décimaux ou nanounités brutes). | Extrait de l'importeur MBP-10 pour que MBP-10 et trades partagent exactement les mêmes contrôles d'intégrité. |
| `TradesEvent`, `TradesBinaryFormat`, `TradesBinaryWriter`, `TradesBinaryReader` | `DatasetTool/TradesBinaryStore.cs` | Stocker sans perte chaque enregistrement du schéma `trades` (`*.trades.bin`, en-tête versionné `TRS1`, enregistrements fixes de 49 octets, table de symboles) et le relire par index en validant en-tête, nombre d'enregistrements et symboles. | Les champs et décalages reprennent les 49 premiers octets d'un enregistrement MBP-10 : l'extraction des trades lit les deux magasins de la même façon. |
| `TradesSourceAnalysis`, `TradesDatasetImporter` | `DatasetTool/TradesDatasetImporter.cs` | Importer un dossier `*.trades.json` en dataset local : magasins `*.trades.bin`, bougies 1 seconde du contrat retenu (front NQ ou premier symbole), index, manifeste `SourceSchema = "trades"`, import atomique et annulable avec progression. | Ajoute la source TRADE native au même parcours que MBO et MBP-10 (catalogue, timeframes, indicateurs, CVD). |
| `ChartPalette` | `BacktestApp/Controls/ChartPalette.cs` | Exposer au rendu C# les couleurs globales du thème et les couleurs spécialisées des indicateurs. | Évite les couleurs codées en dur dispersées tout en conservant `App.axaml` comme source du thème. |
| `ChartIndicatorPlacement` | `BacktestApp/Controls/ChartIndicatorCatalog.cs` | Distinguer un indicateur superposé au graphique d'un indicateur rendu dans un panneau. | Évite de déduire l'emplacement depuis un nom ou un type graphique. |
| `ChartIndicatorDefinition` | `BacktestApp/Controls/ChartIndicatorCatalog.cs` | Décrire la clé, le nom, l'emplacement et la fabrique optionnelle d'un indicateur. | Le catalogue expose des métadonnées immuables et ne conserve aucune instance active. |
| `ChartIndicatorCatalog` | `BacktestApp/Controls/ChartIndicatorCatalog.cs` | Répertorier les indicateurs disponibles et centraliser leurs fabriques. | Permet au menu et au graphique de partager une seule liste sans branches dupliquées. |
| `FootprintIndicator` | `BacktestApp/Controls/FootprintIndicator.cs` et `.Drawing.cs` | Charger les bougies visibles en arrière-plan et dessiner leurs volumes sur les axes du graphique. | Le cache vérifie la borne du replay avant chaque affichage. |
| `FootprintSource` | `BacktestApp/Controls/FootprintSource.cs` | Lire les exécutions du contrat importé dans les bandes de transactions. | Réutilise le filtrage des doublons de TradeTapeCache et le calendrier NQ de l'import. |
| `FootprintBar` | `BacktestApp/Controls/FootprintBar.cs` | Agréger les transactions par pas de prix et calculer le POC et les imbalances. | Une extension du replay travaille sur une copie de la bougie publiée. |
| `FootprintLevel` | `BacktestApp/Controls/FootprintBar.cs` | Conserver les volumes, le nombre de transactions et les ratios par niveau. | Le volume inconnu reste distinct des deux côtés. |
| `FootprintOptions` | `BacktestApp/Controls/FootprintBar.cs` | Regrouper les réglages de calcul et de rendu. | La fenêtre édite une copie. |
| `FootprintMode` | `BacktestApp/Controls/FootprintBar.cs` | Identifier les sept représentations. | La source détermine les modes accessibles. |
| `FootprintDetection` | `BacktestApp/Controls/FootprintSignals.cs` | Paramétrer les détecteurs. | La fenêtre édite une copie indépendante. |
| `FlowSignal`, `FlowState` | `BacktestApp/Controls/FootprintSignals.cs` | Décrire un signal horodaté et son état. | Les transitions restent consultables après un recul du replay. |
| `AbsorptionDetector` et son type privé `Episode` | `BacktestApp/Controls/FootprintSignals.cs` | Suivre les agressions au prix exact, la dominance et le déplacement ultérieur. | Le regroupement visuel ne modifie pas les seuils en ticks. |
| `FootprintBook`, son type privé `Order` et `Refill` | `BacktestApp/Controls/FootprintBook.cs` | Suivre les ordres MBO et les variations de quantité MBP-10. | Les fills apportent des indices sans ajouter de volume aux trades. |
| `IcebergDetector` et `Chain` | `BacktestApp/Controls/FootprintBook.cs` | Évaluer les recharges à identifiant constant ou successif. | Sépare les deux hypothèses et leurs seuils. |
| `FootprintTimeline` | `BacktestApp/Controls/FootprintTimeline.cs` | Fusionner chronologiquement les indices du carnet et les transactions du contrat. | Un lecteur en arrière-plan conserve les événements utiles et filtre les bornes du replay. |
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
| `SimulatedOrderAxisKind` | `BacktestApp/Controls/SimulatedOrderOverlay.cs` | Distinguer les axes enfants Stop Loss jaune et Take Profit vert. | Fournit une identité stable pour valider, déplacer ou supprimer chaque limite sans duplication. |
| `SimulatedOrderAxis` | `BacktestApp/Controls/SimulatedOrderOverlay.cs` | Conserver immuablement l'ordre parent, le rôle SL/TP et le prix fixed-point d'un axe auxiliaire. | Rend explicite la propriété des limites et permet leur suppression en cascade avec l'ordre bleu. |
| `SimulatedOrderOverlay` | `BacktestApp/Controls/SimulatedOrderOverlay.cs` | Gérer, évaluer, rendre, déplacer et fermer les ordres et leurs limites à partir des prix OHLC déjà chargés. | Isole le cycle de vie des ordres sans recalculer les données de marché ni conserver des zones de clic obsolètes. |

| `OrderTicketType` | `BacktestApp/Controls/OrderTicketControl.cs` | Identifier les modes Market, Limit et Stop sélectionnables dans le ticket d'ordre. | Remplace des libellés interprétés par un état compact et explicite. |
| `OrderTicketControl` | `BacktestApp/Controls/OrderTicketControl.cs` | Porter l'état, les zones interactives, le déplacement et le rendu dessiné du ticket d'ordre Buy/Sell ; réutilisé par le Strategy Builder en mode « référence dynamique » (`OpenForReference` : prix affichés comme une référence non éditable, décalages SL/TP en ticks à partir de 0). | Une seule instance réutilisable conserve la charte du graphique sans dupliquer une fenêtre ou disperser son état dans `MainWindow`; elle délègue l'exécution au moteur d'ordres existant. |
| `DockableBottomPanelController` | `BacktestApp/Controls/DockableBottomPanelController.cs` | Déplacer, réduire ou masquer une même instance de panneau, puis restaurer sa hauteur et son séparateur. | Encapsule le cycle détacher/rattacher/réduire sans dupliquer le contenu ni charger cette responsabilité dans `MainWindow`. |
| `DockableWorkspacePanel` | `BacktestApp/Controls/DockableWorkspacePanel.axaml.cs` | Fournir l'en-tête, les icônes Lucide, la réduction et la surface communes des panneaux ancrables. | Le panneau inférieur et le panneau d'indicateurs partagent la même coque et les mêmes évolutions de charte. |
| `CvdChartControl` | `BacktestApp/Controls/CvdChartControl.cs` | Dessiner les bougies CVD, ses axes et son état de chargement, avec un Y autonome et le viewport X partagé. | Remplace le placeholder par un graphique performant qui ne parcourt que les bougies temporellement visibles. |
| `CvdDatasetLoader` | `BacktestApp/Controls/CvdDatasetLoader.cs` | Lire séquentiellement les binaires trades, MBO ou MBP-10 et produire la série CVD d'un unique instrument. | Raccorde le moteur CVD existant à l'interface sans JSON, sans mélange de schémas ni d'échéances. |
| `CvdCandleAggregator` | `BacktestApp/Controls/CvdCandleAggregator.cs` | Agréger la série CVD de base à 1 seconde vers la timeframe d'affichage sans recalculer le cumul. | Évite toute relecture des volumineux binaires MBO/MBP-10 lors d'un changement de timeframe et permet d'annuler une projection obsolète. |
| `CvdSourceSchema` | `DatasetTool/CvdModels.cs` | Distinguer une source MBO, MBP-10 ou trades. | Interdit de cumuler deux schémas couvrant les mêmes transactions. |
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
| `CvdEventNormalizer` | `DatasetTool/CvdEventNormalizer.cs` | Normaliser MBO, MBP-10, trades et JSON en `CvdMarketEvent`. | Préserve les nanosecondes et unifie historique et temps réel. |
| `CumulativeVolumeDeltaProcessor` | `DatasetTool/CumulativeVolumeDeltaProcessor.cs` | Orchestrer cumul, resets, agrégation, gaps, déduplication (sources MBO et MBP-10 seulement : des enregistrements trades identiques sont des fills distincts) et qualité. | Maintient un état borné sans charger les transactions et plafonne à 4 096 les descriptions d'anomalies conservées, tout en comptant leur total. |
| `CvdTradeFilter` | `DatasetTool/CumulativeVolumeDeltaProcessor.cs` | Accepter exclusivement `action=T`. | Écarte explicitement Add, Cancel, Modify, Reset et Fill. |
| `CvdDeltaCalculator` | `DatasetTool/CumulativeVolumeDeltaProcessor.cs` | Transformer B/A/N en delta positif, négatif ou nul. | N'infère jamais l'agresseur depuis le prix. |
| `CvdSourceReader` | `DatasetTool/CvdSourceReader.cs` | Lire séquentiellement JSON, MBO, MBP-10 ou trades binaire et publier sa progression. | Offre un chemin incrémental commun au backtest et au live; le chemin CVD MBP-10 ignore sans allocation les dix niveaux de profondeur. |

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
| `IGraphIndicator` | Contrat commun d'alimentation, de remise à zéro et de rendu des indicateurs. |
| `SessionHighLowIndicator` | Calcul et rendu des zones haut/bas de session. |
| `SilverBulletIfvgTargetIndicator` | Calcul et rendu du scénario Silver Bullet, des IFVG, cibles et stops. |
| `FvgIndicator` | Calcul et rendu des fair value gaps. |
| `LiquidityLevelsIndicator` | Calcul et rendu des niveaux de liquidité. |
