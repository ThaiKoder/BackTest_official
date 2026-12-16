# Indicator Preset

Constructeur universel d'indicateurs. Un indicateur est une **définition
déclarative** (paramètres, formule, sorties) évaluée par un moteur générique de
séries temporelles : aucun indicateur n'est codé en dur. Les presets fournis
(MMA, RSI, Stochastic RSI, VWAP, CVD et leurs briques) sont des données de même
format que les presets personnalisés : ils se modifient, se suppriment et se
reconstruisent depuis l'interface.

Registre des types : section « Indicator Preset » de
[ARCHITECTURE.md](ARCHITECTURE.md). Tests : [TESTING.md](TESTING.md).

## Ouverture et disposition

Bouton `Open Indicator Preset` (icône fonction) de la barre principale, après
`Open Price Action Studio`. Une seule fenêtre par fenêtre principale.

- **Haut** : choix du preset, Nouveau, Dupliquer, Enregistrer, Abandonner les
  modifications, Supprimer, Restaurer l'original (preset fourni), Rajouter les
  presets par défaut manquants ; nom (renommer = modifier le nom puis
  enregistrer), catégorie, description.
- **Centre** : aperçu `IndicatorPreviewChart`. Bougies du graphique principal
  (fichier de contrat chargé, timeframe affiché, jusqu'au curseur du Replay),
  sorties superposées et un panneau par nom de panneau. Glisser pour déplacer,
  molette pour zoomer : tous les panneaux partagent l'axe horizontal. Chaque
  panneau a son axe vertical, automatique sur les bougies visibles ou fixé par
  l'échelle min/max d'une sortie. Le réticule lit toutes les sorties.
- **Bas** : onglets « Formule et catalogue » (champ multiligne et grille du
  catalogue), « Paramètres » (contrôles générés et déclarations), « Sorties
  graphiques ».

Chaque modification recompile le brouillon (250 ms après la dernière frappe) et
l'évalue en arrière-plan. Une formule invalide est signalée (position soulignée,
message) et l'aperçu garde le **dernier résultat valide** avec la mention
« Aperçu non à jour ».

## Sur le graphique principal

Deux accès : la section « INDICATOR PRESETS » du menu des indicateurs (un
interrupteur par preset de la bibliothèque) et le bouton « Ajouter au graphique
principal » de l'éditeur (preset enregistré). Chaque ajout crée une instance
avec les paramètres par défaut du preset ; elle apparaît dans la liste des
indicateurs actifs, où elle se retire et se règle (timeframe de calcul fixe ou
celui du graphique) comme les autres indicateurs.

- Les sorties sans panneau sont dessinées sur les bougies, à l'abscisse de
  chaque bougie.
- Les sorties à panneau (RSI, Stochastic RSI, CVD…) s'affichent dans l'onglet
  « Indicator Presets » du panneau INDICATORS : un volet par nom de panneau,
  axe horizontal partagé avec le graphique (déplacer ou zoomer l'un déplace
  l'autre), axe vertical propre.
- Le calcul suit le graphique : à chaque chargement, changement de timeframe ou
  pas de Replay, le graphique remet l'instance à zéro et lui repasse ses bougies
  affichées (le programme est recompilé, aucun état n'est conservé d'un passage
  à l'autre).
- Modifier ou supprimer un preset dans l'éditeur met à jour ses instances (et
  celles des presets qui l'utilisent) ; un preset devenu invalide garde sa
  version précédente sur le graphique.
- Trades : un indicateur qui les lit demande les deux derniers jours UTC
  affichés ; ils sont lus dans le dataset sélectionné (trades/MBO/MBP-10, cache
  partagé avec l'éditeur, contrat le plus échangé de chaque jour), la
  progression s'affiche dans la liste des indicateurs actifs. Les bougies des
  autres jours ont des données transactionnelles invalides (pas d'activité
  nulle inventée). Un changement de dataset abandonne les trades chargés.

## Base commune avec le Math Preset

Le Math Preset (`PatternTerm`, décimal, une valeur par bougie, utilisé par le
solveur de patterns et le Strategy Builder) n'est pas modifié dans sa
sémantique. Sont partagés :

- le champ de formule `ExpressionTextEditor` (extrait de
  `PatternExpressionEditor`, qui l'utilise) via le contrat
  `IExpressionLanguage` : coloration, diagnostic, complétion `Ctrl+Espace`,
  insertion au curseur annulable ;
- les types de jetons, de diagnostics et de suggestions de
  `PatternExpressionSyntax` (jetons `Variable`, `Keyword`, `Comment` ajoutés) ;
- la tuile de grille `GalleryTile` et sa largeur ;
- les définitions par défaut des Math Presets, traduites en lecture seule
  (`MathPresetBridge`, catégorie « Math Preset ») : `N-1.Close` devient
  `PREV(Close, 1)`, `avg` et `param` gardent leur sens.

## Langage

Une affectation par ligne (`nom = expression`), commentaires `//` ou `#`, retour
à la ligne libre à l'intérieur des parenthèses. Opérateurs `+ - * / %`,
comparaisons `== != < <= > >=`, logique `and or not` (ou `&& ||`), pourcentage
`30%` = 0,30. Un nom contenant des espaces s'écrit entre crochets :
`[Stochastic RSI](Close).K`. Les sorties d'un preset se lisent par membre
(`.K`, `.D`) ; sans membre, la première sortie série.

Ordre de résolution d'un nom : variable, paramètre, valeur d'énumération,
constante ou donnée du catalogue, preset. Un appel `NOM(...)` désigne une
fonction ou un preset même si une variable porte le même nom en minuscules.

### Types et fréquences

Nombre, booléen, côté (`Buy`, `Sell`, `Unknown`), période de réinitialisation,
OHLC. Toute valeur peut être **invalide** (`NA`) : division par zéro, historique
insuffisant, donnée absente ; elle se propage et se teste avec `IS_VALID`, se
remplace avec `NZ`. La logique est à trois valeurs (`false and NA` = `false`).

Une série est de fréquence constante, transaction (Tick) ou bougie (Bar).
Combiner Tick et Bar est une **erreur** : on passe d'une série transactionnelle
à la bougie explicitement par `AGG_FIRST/LAST/MAX/MIN/SUM/COUNT/OHLC`.

### Primitives

Le catalogue (grille, survol) donne signature, paramètres, retour et exemple.

- Données : `Open High Low Close Volume`, `BuyVolume SellVolume UnknownVolume
  TradeCount PriceVolume PriceSquaredVolume`, `Timestamp Time DayOfWeek
  BarIndex` ; transactions : `Price Size Side`.
- Arithmétique : `ABS SIGN SQRT POW MIN MAX CLAMP ROUND FLOOR CEIL MOD LOG EXP
  SAFE_DIVIDE`.
- Logique : `IF AND OR NOT IS_VALID NZ`.
- Séries : `PREV SUM HIGHEST LOWEST COUNT WMA VAR MEDIAN`.
- États : `CUMSUM CUMCOUNT NEW_PERIOD` ; réinitialisation par période (`Never
  Session Rth Day Week Month Quarter Year`) ou par condition booléenne.
- Agrégation : `AGG_FIRST AGG_LAST AGG_MAX AGG_MIN AGG_SUM AGG_COUNT AGG_OHLC`.
- Math Preset : `avg`, `param`.

### Récursion

Une variable peut lire sa propre valeur précédente :
`ema = IF(IS_VALID(PREV(ema, 1)), alpha * Source + (1 - alpha) * PREV(ema, 1), SUM(Source, Length) / Length)`.
Tout autre cycle (entre variables ou entre presets) est refusé avec le chemin du
cycle.

### Sessions

Calendrier CME des contrats sur indices (fuseau `America/New_York`, heure
d'été) : session Globex ouverte à 18:00, séance RTH à 09:30. Les clés de période
sont calculées dans ce fuseau.

## Paramètres

Types : entier, réel (min, max, pas), booléen, énumération (choix), série
(expression, ex. `Close`, `HLC3`), timeframe, horodatage, session, période de
réinitialisation. Le contrôle de valeur est généré depuis le type ; modifier un
type ou ses bornes reconstruit la ligne. Les valeurs hors bornes sont refusées à
la compilation.

## Sorties

Nom, expression, type (`Line`, `Histogram`, `Area`, `Scatter`, `Candlestick`,
`HorizontalLine`, `FillBetween`), panneau (vide = graphique des bougies, sinon
nom du panneau partagé), visibilité, couleur, épaisseur, opacité, style (plein,
tirets, pointillés), échelle min/max, borne `Jusqu'à` d'un remplissage, couleur
conditionnelle (`Couleur si` + couleur alternative). Les niveaux et remplissages
ne sont pas des séries : ils ne sont pas renvoyés quand le preset est appelé.

## Presets fournis

Fichier `BacktestApp/IndicatorPresets/DefaultIndicatorPresets.json` (ressource
incorporée). Briques : SMA, EMA, RMA, CHANGE, ROC, STDEV, NORMALIZE,
WEIGHTED_AVG, WEIGHTED_VAR, WEIGHTED_STDEV, Delta, HL2, HLC3, OHLC4. Indicateurs :

- **MMA** : `RMA(Source, Length)` (moyenne de Wilder).
- **RSI** : gains et pertes lissés par RMA, 50 sur une série plate, niveaux
  70/50/30, panneau 0–100.
- **Stochastic RSI** : stochastique du preset RSI, K et D lissés par SMA,
  niveaux 80/50/20.
- **VWAP** : sommes exactes `Σ prix×volume`, `Σ volume`, `Σ prix²×volume`
  réinitialisées par période, trois paires de bandes (écart-type pondéré),
  remplissage optionnel.
- **CVD** : somme cumulée de la taille signée par le **côté agresseur réel**
  (`Buy` +, `Sell` −, `Unknown` 0), réinitialisable ; bougies CVD par
  `AGG_OHLC` (ouverture = valeur avant le premier trade de la bougie) ; volume
  inconnu suivi à part avec avertissement.

Supprimer tous les presets puis « Rajouter les presets par défaut » les restaure
dans l'ordre des dépendances ; ils peuvent aussi être retapés à la main avec le
même texte (test automatisé).

## Données transactionnelles

Les trades sont lus par `TradeTapeCache` dans les magasins du dataset : magasins
natifs `*.trades.bin` d'un dataset importé du schéma Databento `trades` (tous les
enregistrements, y compris les fills identiques d'un même paquet), ou
enregistrements d'action `T` extraits des magasins MBO et MBP-10 (doublons retirés
comme dans le processeur CVD). Côté `B` (acheteur agresseur), `A` (vendeur), `N`
(inconnu, jamais déduit du prix). Le résultat est mis en
cache dans `trades/<fichier>.trades.bin` à côté de la source (format `TRD1`,
version 1), invalidé quand la taille ou la date de la source change.

Dans la fenêtre, « Charger les trades » lit les N derniers jours UTC qui ont des
bougies (2 par défaut ; un magasin trades se lit vite, un fichier MBP-10 de 11 à 13 Go demande une extraction
longue la première fois, avec progression et annulation à la fermeture).
Instrument : par défaut le contrat le plus échangé de chaque jour (hors
spreads), ou un contrat choisi. Quand un indicateur lit les trades, l'aperçu se
limite aux jours chargés. Sans trades, les données transactionnelles sont
invalides et un avertissement l'indique ; un volume de côté inconnu ou des
trades hors des bougies chargées sont signalés.

## Moteur

Formule → arbre syntaxique → graphe de nœuds compilé (sous-expressions et
instances de presets mutualisées, constantes repliées, ordre topologique).
Évaluation par événements : `OpenBar`, `AddTrade` (chaque trade une seule fois),
`UpdateBar`, `EvaluateForming` (valeurs **provisoires** de la bougie en
formation, recalculées depuis l'état validé, sans double accumulation) et
`CloseBar` (valeurs **validées**). L'historique passe par le même chemin que le
temps réel : les résultats sont identiques. Coût O(1) par événement, O(1) amorti
pour `HIGHEST`/`LOWEST` ; `WMA` et `MEDIAN` coûtent O(n).

## Persistance

Bibliothèque : `%LOCALAPPDATA%/BacktestApp/IndicatorPresets/indicator-presets.json`,
écrite atomiquement après chaque changement. Document versionné
(`formatVersion`), un preset porte aussi sa version de format et la liste de ses
dépendances. Un nom est unique, non réservé ; un renommage est propagé aux
presets qui l'utilisent ; un preset utilisé ne peut pas être supprimé. Un
fichier illisible n'est pas écrasé : la session démarre en mémoire sur les
presets fournis.

## Limites connues

- Sur le graphique principal, une instance prend les paramètres par défaut de
  son preset (pas de réglage de paramètres par instance) ; la bougie en
  formation du Replay est traitée comme les autres indicateurs du graphique,
  sans valeurs provisoires distinctes.
- Trades limités aux deux derniers jours affichés sur le graphique principal.
- Les états démarrent au début des bougies chargées (pas de préchauffage hors du
  fichier de contrat chargé).
- Un seul axe vertical par panneau ; pas d'import/export de presets (le Math
  Preset n'en a pas non plus).
- `WMA` et `MEDIAN` sont en O(n) par bougie.
- Les trades proviennent d'un dataset trades natif ou, à défaut, d'MBO/MBP-10.
- Hors périmètre : structure de marché, pièges, actualités, Fibonacci,
  indicateurs dépendant du carnet MBO/MBP.
