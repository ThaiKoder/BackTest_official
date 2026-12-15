# Multi-timeframe — audit, architecture et suivi des phases

Ce document décrit la gestion multi-timeframe des indicateurs Pattern Builder, des
patterns et du Strategy Builder : constat initial (phase 1), architecture retenue,
règles de disponibilité temporelle et limites connues. Les types créés sont aussi
inscrits dans [ARCHITECTURE.md](ARCHITECTURE.md).

## 1. Audit de l'existant (phase 1)

| Composant | Constat avant le multi-timeframe |
|---|---|
| Timeframes | `CandleIntervalSpec` (DatasetTool) est l'unique définition (secondes, slug `15m`, libellé). `TimeframeSpec` (minutes) en dérive pour les conversions. |
| Données | Un dataset possède une série de base (`.ohlcv-1m.bin`, ou secondes) et des caches convertis `timeframes/<slug>/` construits par `BinaryTimeframeConverter`. |
| Agrégation | Seaux alignés sur l'époque UTC (`ts − ts % intervalle`) : convertisseur, `ReplayTimeline.ForEachAggregate` et `TryAggregate` (bougie partielle du Replay). Open = premier, High = max, Low = min, Close = dernier, Volume = somme. |
| Graphique | `CandleChartControl` lit un fichier du timeframe affiché (tampon circulaire). `ReplayTimeline` lit la série la plus fine, indépendamment du graphique. |
| Liste des indicateurs actifs | `ActiveIndicatorListControl` : nom et bouton de suppression, **aucun menu contextuel ni fenêtre de paramètres**. |
| Instances de patterns | `PatternInstance` indexé par **définition** : une seule instance par pattern et par graphique ; visibilité et limite d'occurrences par instance. |
| Calcul des patterns | Une `PatternRectangleSession` unique alimentée par les bougies clôturées du graphique : tous les patterns suivent le timeframe affiché. |
| Strategy Builder | `StrategyRunner`, `StrategyMarketContext`, `StrategyPatternFeed` et l'évaluateur travaillent sur **une seule série** : celle du graphique. Les résultats dépendaient donc du timeframe affiché. |
| Disponibilité | Une bougie est lisible à partir de sa clôture (`début + durée − 1 ns`) ; ouverture = seul Open existe ; événements consommés une fois, jamais avant l'activation. |
| Backtest rapide | Même `StrategyRunner`, sur le fichier du graphique. |

Réutilisable : `CandleIntervalSpec`, l'alignement UTC, `ReplayTimeline`
(lecture de la série de base), `PatternRectangleSession` (détection et
dessins), `PatternPreviewEvaluator`, `StrategyMarketContext` (règles
ouverture/clôture), le registre d'événements, l'évaluateur, `PopupWindow`.

Risques de biais d'anticipation identifiés : agrégat supérieur encore ouvert lu
comme clôturé, événement supérieur rejoué à chaque bougie inférieure, occurrence
affichée avant sa confirmation pendant le Replay, prix d'entrée antérieur au
signal. Chacun est traité par une règle ci-dessous et testé.

## 2. Architecture retenue

Espace `BacktestApp.Timeframes` (sans Avalonia) :

- `TimeframeCatalog` — liste standard (S1 … D1) exprimée en `CandleIntervalSpec`,
  libellés courts (`M15`, `H1`) et disponibilité par rapport à la série de base
  du dataset, avec motif. W1 et MN1 sont listés mais indisponibles (règles
  calendaires non prises en charge : l'alignement existant est une durée fixe).
- `TimeframeSeriesKey` — identité d'une série : source (répertoire de base),
  intervalle de base, intervalle cible, alignement (`UTC`), origine de la plage.
  Deux séries ne sont partagées que si toutes ces caractéristiques sont égales.
- `CandleAggregator` — agrégation incrémentale de bougies de base clôturées en
  seaux alignés UTC ; distingue bougie en formation et bougie clôturée.
- `TimeframeSeries` — bougies clôturées d'un timeframe, recherche du nombre de
  bougies clôturées à un instant (aucune bougie future exposée), recul.
- `TimeframeSeriesCache` — cache partagé par clé : dix indicateurs M15 lisent la
  même série ; invalidation par source.
- `TimeframeClock` — horloge commune : à partir de la série de base, produit pour
  chaque instant simulé les événements d'ouverture et de clôture de chaque
  timeframe dans un ordre déterministe.

### Règles temporelles

1. L'horloge avance sur la série de base (la plus fine du dataset), jamais sur
   le timeframe affiché. Chaque bougie de base donne deux instants : ouverture
   puis clôture (`début + durée − 1 ns`).
2. Une bougie d'un timeframe T est clôturée à la fin de son seau. Si la dernière
   bougie de base du seau manque, la clôture est constatée au premier instant
   suivant (ouverture de la bougie de base suivante), jamais avant.
3. Ordre à un même instant : clôtures d'abord (du plus petit au plus grand
   timeframe), puis ouvertures (même ordre). L'ordre ne dépend jamais de l'ordre
   d'affichage ou d'enregistrement des indicateurs.
4. À l'instant d'ouverture d'une bougie de T, N de T est cette bougie : seuls
   `Open(N)` et `OpenTime(N)` existent. Sinon N de T est la dernière bougie
   clôturée de T.
5. Une occurrence est disponible à la clôture de sa bougie N dans son propre
   timeframe ; le graphique ne l'affiche qu'une fois cet instant atteint par le
   Replay.

## 3. Suivi des phases

Chaque phase est livrée par un commit distinct. Les sections suivantes sont
complétées au fil du développement.

### Phase 2 — Gestion commune des séries temporelles

- `TimeframeCatalog` : choix standard et disponibilité motivée. Un timeframe plus
  fin que la base ou non multiple est indisponible, jamais remplacé.
- `CandleAggregator`, `TimeframeSeries`, `TimeframeSeriesCache` : agrégation
  incrémentale alignée UTC, partage par `TimeframeSeriesKey`, extension et recul.
- `ReplayTimelineBaseSource` : lecture de la série de base via `ReplayTimeline`.
- Limites : un seau partiel en début de plage (premier fichier commençant au milieu
  d'un seau) est conservé, comme dans les caches convertis ; D1 suit le jour UTC
  (pas la session CME de 18 h, heure de New York) ; un intervalle sans transaction
  ne produit aucune bougie (pas de bougie plate générée). Les données Order Flow
  (delta, volumes agressifs) ne sont pas agrégées : `CandleAggregator` reste le point
  d'extension.
- Tests : `TimeframeSeriesTests` (10).

### Phase 3 — Synchronisation temporelle

- `TimeframeClock` : horloge unique dérivée de la série de base. Chaque bougie de
  base produit son instant d'ouverture (clôtures tardives, puis ouvertures) et son
  instant de clôture. Les séries de chaque timeframe ne reçoivent une bougie qu'à
  sa clôture ; `Forming` ne montre que les prix observés.
- Ordre déterministe : clôtures avant ouvertures, petits timeframes d'abord.
- Recul : `Rewind(n)` restaure exactement l'état après `n` bougies de base.
- Limite : sans données plus fines que la base, une bougie de base est atomique ;
  aucune trajectoire intrabougie n'est reconstruite.
- Tests : `TimeframeClockTests` (7).

### Phases 4 à 6 — Paramètres, calcul indépendant et projection sur le graphique

Livrées ensemble car l'instance, sa fenêtre et son calcul partagent le même modèle.

- Clic droit sur un indicateur actif : **Paramètres…**, **Dupliquer l'instance**,
  **Supprimer**. `IndicatorSettingsWindow` (fenêtre commune, `PopupWindow`) :
  timeframe, occurrences affichées, visibilité ; Appliquer / Annuler.
- `PatternInstance.TimeframeSeconds` (`null` = graphique actuel, valeur des anciens
  fichiers). Plusieurs instances par définition, chacune indépendante.
- Calcul : une `PatternRectangleSession` par timeframe fixe alimentée par la série
  partagée du cache (une détection par définition et par timeframe, mutualisée
  entre instances). La session du graphique ne calcule que les définitions qui le
  suivent. Les références N − x et les presets s'appliquent aux bougies du
  timeframe de l'instance, puisque la session ne reçoit que celles-ci.
- Projection : rectangles et lignes sont dessinés depuis leurs coordonnées métier
  (UTC, prix), quel que soit le timeframe affiché ; la limite d'occurrences reste
  propre à chaque instance et ne supprime aucune détection.
- Indicateurs standards : même fenêtre ; un timeframe fixe les alimente avec les
  bougies clôturées de leur série. Le CVD suit le graphique (motif affiché).
- Limites : la plage d'une série fixe est celle des dates du fichier chargé ; les
  dessins de patterns n'ont pas de libellé graphique (le timeframe apparaît dans la
  liste) ; les configurations des indicateurs standards ne sont pas enregistrées
  (comportement existant : ils ne le sont pas du tout).
- Tests : `MultiTimeframeIndicatorTests` (7), `IndicatorSettingsWindowTests` (2) ;
  `PriceActionCustomIndicatorTests` adapté aux nouveaux libellés et clés
  d'instance.

### Phases 7 à 12 — Strategy Builder multi-timeframe

Livrées ensemble : les champs du modèle n'ont de sens qu'avec le moteur qui les lit.

**Modèle et persistance (phases 7 à 9, 12).**

| Élément | Propriété | Valeur absente (anciens fichiers) |
|---|---|---|
| Étape | `StrategyStep.Timeframe` | graphique actuel, résolu et **figé** au lancement |
| Pattern déclencheur | `StrategyStep.PatternTimeframe` | timeframe de l'étape |
| Source Prix, OpenTime, CloseTime | `StrategyTerm.Timeframe` | timeframe de l'étape qui l'évalue |
| Occurrence la plus récente | `StrategyOccurrenceReference.Timeframe` | timeframe de l'étape qui l'évalue |
| Occurrence retenue par une étape | — (interdit) | garde le timeframe de détection de l'étape |
| Position | — | timeframe de la dernière étape |

Ces propriétés ne sont écrites que lorsqu'elles ont une valeur : un fichier de
stratégie existant est relu à l'identique et son empreinte (obsolescence des
résultats) ne change pas. `StrategyEventKey.TimeframeSeconds` (0 par défaut, non
écrit) distingue une même définition détectée dans deux timeframes ; une même
définition peut donc servir plusieurs étapes dans des timeframes différents.

**Diagnostics.** Avec `StrategyTimeframes` (base du dataset, timeframe du graphique),
`StrategyDocument.Diagnose` signale tout timeframe d'étape, de pattern, de source ou
de référence plus fin que la base ou non multiple : il reste enregistré et affiché
(« M5 — indisponible ») et la stratégie n'est pas exécutable ; rien n'est remplacé.
Le contrôle statique « à l'ouverture » ne s'applique qu'aux sources dont la bougie
s'ouvre avec celle de l'étape (même timeframe ou diviseur) ; pour un autre timeframe,
la lecture est indisponible à l'exécution aux seuls instants où sa propre bougie
s'ouvre.

**Interface.** Éditeur d'étape : « Timeframe de l'étape » (première entrée
« Graphique actuel (M5) ») et, pour une étape à pattern, « Timeframe du pattern ».
Éditeur d'expression : sélecteur « en … » pour Prix, Ouverture et Clôture de N − x,
et sélecteur de timeframe d'une occurrence récente. La carte d'étape, la carte de
position, l'état d'exécution, le journal (transitions « Étape [M15] ») et les
résultats enregistrés affichent les timeframes.

**Moteur (phase 10).** `StrategyRunner` reçoit la série **de base** ; une
`TimeframeClock` en dérive les bougies de chaque timeframe utilisé
(`StrategyTimeframePlan`). Un contexte et un flux de détection par timeframe, tous
au même instant. Chaque bougie de base donne jusqu'à trois instants : clôtures
tardives (seau interrompu par un trou), ouverture, clôture.

- Une étape « clôture » est évaluée aux clôtures de son timeframe, « ouverture » à
  ses ouvertures, « temps » à chaque ouverture et clôture de base.
- Une étape à pattern retient la première occurrence utilisable détectée, dans le
  timeframe du pattern, depuis la clôture précédente de son propre timeframe (et pas
  avant son activation) ; un pattern plus fin que l'étape n'est donc jamais perdu.
- `OccurrencePrice` lit N − x dans la série du timeframe de l'occurrence.
- Délai en bougies : bougies clôturées du timeframe de l'étape.
- Position : prix calculés dans le timeframe de la dernière étape, prix de
  référence d'un ordre limite = dernier prix de base, exécution et expiration
  (comptée en bougies du timeframe de la position) sur la série de base.

**Replay et backtest rapide (phase 11).** `CandleChartControl.CaptureClosedBaseHistory`
fournit la série de base du fichier chargé jusqu'au curseur (série partagée du cache,
étendue ou coupée au fil du curseur). Le moteur est indépendant du timeframe
affiché, du zoom, de la limite d'affichage et de la vitesse de lecture : seules les
étapes laissées sur « graphique actuel » dépendent du timeframe affiché **au
lancement**. Préchauffage : 500 bougies de base au moins et 100 bougies du plus grand
timeframe utilisé. Les marqueurs sont dessinés au centre de la bougie affichée qui
contient la bougie de base concernée. Sans série de base lisible, les bougies du
graphique servent de base (comportement antérieur).

**Tests.** `StrategyMultiTimeframeTests` (17) : évaluation dans le timeframe de
l'étape, résultats identiques en M1, M5 et M15 affichés, résolution du graphique,
délai en bougies du timeframe, source sans anticipation à l'ouverture, contrôle
statique, pattern dans son timeframe et même définition dans deux timeframes,
`OccurrencePrice`, référence récente, trou de données, recul du Replay, accord
visuel / rapide et préchauffage, position, timeframes indisponibles, typage,
persistance et compatibilité des anciens fichiers et clés.
`StrategyTimeframeEditorTests` (3) : sélecteurs d'étape, de source et de pattern,
valeur indisponible conservée et diagnostiquée. `MultiTimeframeIndicatorTests` :
série de base sous le curseur du Replay. Les 93 tests de stratégie existants passent
sans modification.

**Limites.**

- Une étape « temps » lit, pour un timeframe supérieur, la dernière bougie
  **clôturée** de ce timeframe ; la bougie en formation n'est pas exposée aux
  expressions (aucune lecture intrabar inventée).
- Les marqueurs sont placés sur la bougie affichée qui contient la bougie de base ;
  leur hauteur suit la bougie de base.
- W1 et MN1 restent indisponibles (périodes calendaires non agrégées).
- Les résultats enregistrés avant cette évolution restent lisibles ; leurs indices
  de bougie désignaient la série du graphique de l'époque.

## 4. Bilan final

Toutes les phases 1 à 12 sont livrées. Les indicateurs et patterns du graphique et
le Strategy Builder partagent la même définition des timeframes
(`TimeframeCatalog`), les mêmes séries agrégées depuis la base du dataset et la même
règle de disponibilité (une bougie n'est lisible qu'à sa clôture, seule son
ouverture existe à son ouverture). Aucun timeframe indisponible n'est remplacé
silencieusement ; les configurations antérieures sont relues avec le comportement
« graphique actuel ».
