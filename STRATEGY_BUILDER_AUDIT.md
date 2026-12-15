# Strategy Builder V1 — Phase 1 : audit architectural

Audit réalisé sur `master` @ `1b60e96` (arbre propre hormis trois fichiers non
suivis préexistants). Aucun code de production n'a été modifié.

## 0. Base de référence mesurée

| Vérification | Résultat |
|---|---|
| `dotnet build BackTest_official.sln` (Debug) | OK, 0 erreur |
| `dotnet build BackTest_official.sln -c Release` | **ÉCHEC préexistant** : `ManualObjectMenu.cs:183` `ColorView` introuvable |
| `dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj` (Debug) | **693 / 693 réussis** |

Cause de l'échec Release : `ColorView` vient du paquet
`Avalonia.Controls.ColorPicker`, qui n'arrive que transitivement par
`Avalonia.Diagnostics`, lequel est exclu hors Debug (`IncludeAssets=None`).
Le défaut existe depuis `df47d77` (outil Ligne). Toutes les commandes
`-c Release` de `TESTING.md` sont donc inutilisables. Correction proposée,
hors périmètre de cet audit : référencer explicitement
`Avalonia.Controls.ColorPicker` 11.3.11 dans `BacktestApp.csproj`.

## 1. Inventaire réel des composants

Légende : ✅ réutilisable tel quel · 🟡 réutilisable avec extension · 🔴 absent ou inadapté.

| Composant | Implémentation réelle | État pour la V1 |
|---|---|---|
| Moteur mathématique | `PatternTerm` (arbre immuable) + `PatternPreviewEvaluator` (`BacktestApp/Controls`). Calcul `decimal`, cache par preset et par position, détection des cycles. `PatternResult<T>` distingue déjà une valeur, une **erreur** et une donnée **indisponible** (`Missing`). | 🟡 Base solide et conforme au §44. En revanche, **aucun typage** : tout est un `decimal` sans unité. Aucune source temporelle, d'instrument ou de référence externe. |
| Opérateurs | `+ − × ÷`, `Min`, `Max`, `Abs`, `Sign`, `Average(n)`, `%`, négation, parenthèses (`Group`), constantes et paramètres nommés. | ✅ Couvre le §36. |
| Comparaisons | `PatternComparison` : `== != > >= < <= ≈ (tolérance)`, ancrée sur une bougie de la séquence (`CandleId`). | ✅ |
| Groupes logiques | `PatternRule` : AND/OR par `UseOr`, NOT par `Negated`, imbrication libre. Le groupe évalue toutes ses branches. | ✅ |
| Presets | `PatternPresetLibrary` : 23 presets par défaut (Range, Body, BodyHigh/Low, UpperWick, LowerWick, Midpoint, ATR…). Identifiants stables dérivés d'un SHA-256, presets utilisateur, contrôle des dépendances. | ✅ Mêmes définitions utilisables partout (§7). |
| Références N-X | `Offset` est relatif à la bougie de la comparaison ; `FromN` l'ancre sur N. | ✅ Pour le §30, il faudra en plus figer le N d'une occurrence. |
| Éditeur | `PatternTermEditor` / `PatternRuleWindow` : sélecteurs imbriqués, liste des types tirée de l'énumération. | 🟡 À enrichir (sources temporelles, sources d'objets, références d'étape). |
| Détection | `PatternRectangleRuntime` / `PatternRectangleSession` : bougies **clôturées uniquement**, ordre chronologique vérifié, reprise après correction (`Sync`/`Rewind`). | 🟡 Aucune anticipation. Deux limites bloquantes : (1) un runtime n'existe que si le pattern possède au moins un dessin (`"Ajoutez et appliquez une ligne ou un rectangle"`) ; (2) la session appartient à `CandleChartControl` et suit son tampon circulaire. Un saut hors tampon appelle `ResetRectangleSeries`, ce qui change l'historique disponible et renumérote les rangs. |
| Occurrences | `PatternOccurrenceLog` : liste de **rangs `int`** relatifs au début de la session. | 🔴 Pas d'identifiant stable (§27) : le rang change après une réinitialisation de session. |
| Rectangles de patterns | `MarketRectangle(N, Confirmation, State)`. `RectangleTimes` en ns UTC avec moments en attente ou ouverts. `RectanglePrices` distingue l'initial (`Top/Bottom`) de l'effectif (`Upper/Lower`). Pile de modifications pour le retour en arrière. Plusieurs dessins par pattern (`Layers` par `DrawingId`). | 🟡 Coordonnées métier ✅, disponibilité (`Confirmation`) ✅, plusieurs objets ✅. **L'état est muté sur place**, donc la capture à la validation (§32) reste à faire. Les termes `RectangleTop/Bottom/Height/Initial*` existent, mais seulement dans le suivi interne du rectangle lui-même, et sans aucune borne temporelle. |
| Lignes de patterns | `PatternDrawingKind.HorizontalLine` : un seul niveau commun aux deux extrémités. Terme `LinePrice`. | 🔴 **Aucune ligne inclinée ni verticale dans les patterns.** La pente, `PriceAt(t)` et les lignes verticales du §23 n'existent aujourd'hui que pour les lignes manuelles. |
| Système circulaire | `FirstDisplayed(max)` ne fait que choisir la fin de la liste à dessiner. Les couches et les détections restent intactes. | ✅ Le §31 est déjà respecté par construction. |
| Dessins manuels | `ManualLine` (pente, niveau à un instant), `ManualRectangle` (High, Low, Midpoint, durée, coins), `ChartPoint` (ns + prix fixe 1e-9). `ChartObjectOrigin` prévoit déjà `System`. | 🟡 Géométrie réutilisable. Ces dessins ne sont **pas persistés** : une stratégie ne peut pas les référencer de façon fiable. |
| Outil RR | `ManualRiskReward`, `RiskRewardFormatter`, `RiskRewardLayout`. | ✅ Modèle et rendu réutilisables pour les positions automatiques, avec l'origine `System`. |
| Instrument | `FuturesInstrument` : `Quantize`, `Ticks`, `Money(ticks, qty)`, `CalculatePnl`, devise. Seul NQ est défini (tick 0,25, 5 USD). | ✅ Source unique des calculs financiers (§61). |
| Moteur de trading | `SimulatedOrderOverlay` (1 249 lignes). Il mêle cycle de vie, évaluation, rendu, icônes et zones de clic. Un ordre Market s'exécute à la clôture affichée. Les sorties sont évaluées sur des sous-bougies `ReplayTimeline` de durée `min(pas du replay, timeframe)`. SL et TP dans la même sous-bougie donnent l'issue `Invalid` au prix de clôture. | 🟡 La convention SL/TP simultanés est prudente (elle ne favorise jamais le TP) et réutilisable. **Manques** : horodatages d'entrée et de sortie, SL et TP initiaux, commissions, frais, slippage, lien vers un identifiant externe, motifs de refus. `GetPnl` et les statistiques **ignorent la quantité**. Le moteur est inutilisable sans rendu. |
| Statistiques | `SimulatedOrderStatistics` : comptes SL, TP et `Invalid`, valeur nette. | 🔴 Pas de Win Rate, de Profit Factor, de drawdown, d'espérance ni de résultat en R. |
| Replay | `StepReplay(±1)` avance une limite de temps en ns (`ChartReplayState`). `ReplayTimeline` lit la base la plus fine du dataset. `ReplayPlaybackController` gère Play/Pause. La bougie en formation est connue (`IsFormingInReplay`). | 🟡 Temps simulé ✅ ; aucune lecture de l'horloge système dans l'évaluation (vérifié par grep). **Le retour en arrière ne restaure pas les ordres simulés** : un ordre créé « dans le futur » survit au recul. |
| Persistance | `PatternDefinitionStore` : JSON dans `%LocalAppData%/…/Patterns`, `SchemaVersion`, écriture atomique, références par graphique (`chart-{slot}.json`). `PatternDocument` v5. Énumérations stockées **sous forme de chaînes**. | ✅ Infrastructure réutilisable pour un magasin de stratégies. |
| Fuseaux horaires | `CvdTimeZones` (`DatasetTool`) : quatre identifiants IANA avec repli Windows. | 🟡 À généraliser hors CVD (§10). |
| **Strategy Builder hérité** | `StrategyBuilder.cs`, `StrategyTreeControl`, `StrategyBuilderControl`, onglet « Stratégie » du panneau inférieur, `MainWindow.RefreshStrategyResult`. Moteur OHLCV **indépendant** (prix `long`, opérateurs et groupes propres), 323 lignes de tests. | 🔴 Second système d'expressions, contraire aux §3 et §36. À remplacer, pas à étendre. |

## 2. Risques de biais d'anticipation et de non-reproductibilité

1. **Historique dépendant du graphique.** Comme la session de détection suit
   le tampon du graphique, un même instant peut donner des résultats
   différents selon la navigation. Les rangs d'occurrence sont eux aussi
   renumérotés. Un backtest rapide sans graphique ne pourrait pas reproduire
   le backtest visuel (§86).
2. **Résolution intrabougie variable.** La résolution des sorties dépend du
   pas de replay choisi par l'utilisateur. Le même trade peut donc finir en
   TP ou devenir ambigu selon la vitesse de lecture.
3. **État mutable des rectangles.** Lire `State` à l'instant t+k au lieu de
   la valeur capturée à t expose des extensions futures (§32).
4. **Retour en arrière.** Les ordres simulés ne sont pas rembobinés. La
   stratégie ne doit donc pas s'appuyer sur cet état.
5. **Évaluation à l'ouverture.** Seuls `Open(N)` et `OpenTime(N)` de la bougie
   en formation sont disponibles. `High`, `Low` et `Close(N)` doivent rendre
   `Missing` et être refusés dès la validation de la définition.
6. **Exécution.** Un ordre Market à la clôture de la bougie signal reste
   cohérent avec une détection à la clôture : les sorties sont évaluées à
   partir de `cutoff + 1`. Il faut préserver cet ordre.
7. **Dates absolues des rectangles.** Elles restent en attente (`WaitUntil`)
   tant qu'elles sont futures, ce qui est conforme.

## 3. Limites des données

- La trajectoire intrabougie n'est connue qu'à la résolution de la base du
  dataset. Aucun flux de ticks n'alimente les prix, même si les binaires
  MBO/MBP-10 existent pour le CVD. **OnUpdate** est donc limité à cette
  résolution, et l'ambiguïté SL/TP reste possible dans une même sous-bougie.
- Un seul instrument (NQ) est défini. Aucune donnée de commission n'existe :
  les coûts seront saisis dans la configuration et valent 0 par défaut.
- Des bougies peuvent partager le même horodatage. L'ordre d'origine fait
  foi, et les identifiants doivent en tenir compte.
- Les lignes de patterns sont horizontales seulement. Les lignes inclinées
  sont manuelles et non persistées.

## 4. Décisions validées (retour du 2026-12-15)

| # | Décision | Conséquence |
|---|---|---|
| D1 | **Price Action Studio et ses fonctionnalités ne sont pas modifiés** : Pattern Builder, `PatternTerm`, `PatternRule`, l'évaluateur, les presets, `PatternDocument`, les rectangles et lignes de patterns, la détection, le système circulaire et leurs fenêtres. | Le Strategy Builder **consomme** ces composants par leurs API existantes, sans changer leurs fichiers. Les sources propres à la stratégie (temps, objets, étapes, exécution) vivent dans une couche séparée. |
| D2 | **Lignes inclinées reportées.** | V1 : seulement les lignes horizontales des patterns. `PriceAt(t)` vaut alors le niveau, borné par les temps de la ligne. |
| D3 | **Validation en cascade au même instant.** Si l'étape 1 est validée et que l'étape suivante est vraie au même instant, les deux sont validées, et ainsi de suite jusqu'à la première étape fausse. | Pas d'attente obligatoire d'une nouvelle bougie entre deux étapes. Un événement antérieur à l'activation d'une étape ne peut jamais la valider. Une occurrence déjà consommée n'est jamais réutilisée. |
| D4 | **Bouton Précédent du Replay : pas de recalcul.** Tout ce qui est postérieur au nouvel instant est retiré, et ce qui lui est antérieur est conservé. | Chaque modification d'état est journalisée avec son instant. Reculer dépile ce journal, sur le même principe que `RectangleLayer.Rewind`. Avancer de nouveau recalcule seulement la suite, sans doublon. |
| D5 | **Retrait du Strategy Builder hérité** (`StrategyBuilder.cs`, `StrategyTreeControl`, `StrategyBuilderControl`, onglet « Stratégie », `TryGetLastDisplayedStrategyContext`, `DebugStrategyResultText`, tests dédiés). | Vérifié : aucune dépendance avec Price Action Studio ni avec l'onglet « Résumé ». Le retrait aura lieu à la phase 7. |

## 5. Architecture révisée

Principe directeur : **un seul moteur, sans dépendance au rendu**, alimenté par
un flux d'événements de marché déterministe. Il **lit** Price Action Studio
sans le modifier.

```text
 Price Action Studio (inchangé, lecture seule)
   PatternDefinitionStore → PatternDocument → PatternPresetLibrary
   PatternPreviewEvaluator (ForMarket / BeginClosedBar / Number / Evaluate)
   PatternRectangleSession / Runtime / RectangleLayer (instance propre)
                    │
 ReplayTimeline ──► StrategyMarketFeed ──► StrategyRuntime (BacktestApp.Strategy, sans Avalonia)
 (inchangé)         BarOpened/BarClosed/    ├─ PatternFeed : détections, occurrences, ids stables
                    TimeAdvanced/SubBar     ├─ StrategyExpression : temps, objets, étapes + PatternTerm
                                            ├─ StepSequencer : cascade, 1 tentative, journal d'états
                                            ├─ PositionBuilder : entrée, SL, TP, RR, contrôles
                                            └─ TradingEngine (extrait de l'overlay)
                                                     │
                         AttemptJournal + StrategyStatistics
                                                     │
                  Rendu : marqueurs, RR origine System, filtres (lecture seule)
```

### 5.1 Expressions de stratégie (phase 2)

D1 interdit d'ajouter des types à `PatternTerm`. La couche stratégie définit
donc un arbre typé **qui encapsule** `PatternTerm` au lieu de le recopier :

- `StrategyValue(Kind, decimal | long)` peut être `Price/Number`,
  `Timestamp`, `Duration`, `TimeOfDay`, `Date` ou `DayOfWeek`. Une vérification
  de types à la validation refuse par exemple de comparer un prix à une date.
- Feuille `PriceExpression(PatternTerm, PresetLibrary)` : OHLC, presets, N-X,
  constantes et paramètres sont évalués **par `PatternPreviewEvaluator`
  existant**, sans réécrire aucun calcul.
- Feuilles propres à la stratégie : `CurrentTime` (instant simulé),
  `OpenTime/CloseTime(N-x)`, extractions (heure, minute, seconde, jour, jour de
  la semaine, date), `TimeOfDay(t, fuseau)`, constantes de durée et d'heure,
  `TickSize/TickValue/PointValue` (`FuturesInstrument`).
- Les opérateurs typés (`+ − × ÷`, min, max, abs) et les comparaisons
  `AND/OR/NOT` de la couche stratégie sont **le seul doublon imposé par D1**.
  Il reste limité au strict nécessaire.
- Fuseaux horaires (décision du 2026-12-15) : l'horloge et les données
  restent en **UTC**. Le fuseau **America/New_York** est utilisé, mais
  **toujours de façon explicite** : chaque extraction calendaire (heure,
  minute, seconde, jour, jour de la semaine, date, heure de la journée) et
  chaque constante d'heure porte son fuseau dans le modèle, l'éditeur et le
  libellé, par exemple `Heure(CurrentTime) [America/New_York]` ou
  `09:30 [America/New_York]`. Aucun fuseau global ni implicite n'existe. Une
  comparaison entre une heure de New York et une heure UTC est refusée à la
  validation. Les instants et les durées ne dépendent d'aucun fuseau. La
  conversion utilise `TimeZoneInfo` avec identifiants IANA, ce qui gère l'heure
  d'été, sans table propre et sans toucher à `CvdTimeZones`.
- Éditeur : la saisie d'un prix réutilise **`PatternTermEditor` tel quel**. Le
  Strategy Builder ajoute autour seulement les sélecteurs de ses propres
  sources.

### 5.2 Modes d'évaluation (phase 3, côté étape)

`PatternDocument` ne peut pas recevoir de mode d'évaluation. Le mode est donc
porté par **l'étape** :

- `OnClose` (défaut) ;
- `OnOpen` : seuls `Open(N)` et `OpenTime(N)` de la bougie qui s'ouvre sont
  disponibles. Toute autre lecture de N est refusée à la validation ;
- `OnTime` : évaluation à chaque avance du temps simulé.

`OnUpdate` est reporté : sans données de ticks, il serait limité à la
résolution de base du dataset.

Les conditions temporelles personnalisées, comme « New York Trading Window »,
sont construites dans le Strategy Builder sous forme de **blocs de conditions
nommés et réutilisables**, et non comme des patterns.

Chaque étape déclare son déclencheur : **Event** (consomme un identifiant
d'occurrence) ou **State**. Un State doit repasser de faux à vrai pour
réarmer après la fin d'une tentative.

### 5.3 Patterns, occurrences et objets (phases 4 à 6)

- Le `PatternFeed` détient **sa propre** `PatternRectangleSession`, créée par
  l'API existante. Elle ne dépend donc pas du tampon du graphique. Un pattern
  sans dessin est évalué directement par `PatternPreviewEvaluator.ForMarket`.
- `OccurrenceId` est calculé dans la couche stratégie à partir de la
  définition, de l'horodatage de N et d'un ordinal pour les horodatages égaux.
  Il est stable et identique en mode visuel et rapide.
- `PatternOccurrence` contient l'identifiant de définition, N (temps et rang),
  `DetectedAt` (= `MarketRectangle.Confirmation`), la capture OHLC de N..N-X et
  les objets indexés par `DrawingId`.
- `RectangleFields` et `LineFields` sont des vues en lecture seule sur
  `RectangleState`, en mode **Capturé à la validation** ou **Actuel au temps t**.
  Sur une ligne horizontale, `PriceAt(t)` rend le niveau si t est dans ses
  bornes, et `Missing` sinon.

### 5.4 Stratégie et moteur séquentiel (phases 7 à 9)

- `StrategyDocument` contient des `StrategyStep` (identifiant stable, nom,
  validation et invalidation, mode, déclencheur, persistance, délai
  `Bars | Duration | Until | None`, invalidation prioritaire par défaut) et une
  `StrategyExecution`.
- Les références d'étape passent par l'identifiant (`StepId`), jamais par la
  position. Une référence vers l'avant ou orpheline après réorganisation est
  diagnostiquée.
- `StepSequencer` est une machine à états pure avec cascade D3 et une seule
  tentative active. **Journal d'états horodaté** : un pas en avant empile les
  transitions, un pas en arrière (D4) les dépile jusqu'à l'instant visé, et
  la session de patterns est rembobinée par son `Rewind` existant.
- Stockage dans un fichier dédié aux stratégies, sur le même modèle que
  `PatternDefinitionStore` (`SchemaVersion`, écriture atomique). Le fichier
  des patterns n'est pas modifié.

**Évolution multi-timeframe.** Le moteur reçoit désormais la série de base du dataset
et chaque étape, pattern déclencheur, source de prix ou de temps et occurrence
récente peut avoir son propre timeframe (« graphique actuel » figé au lancement par
défaut, comportement des stratégies existantes). Règles, compatibilité et limites :
[MULTI_TIMEFRAME.md](MULTI_TIMEFRAME.md), phases 7 à 12.

### 5.5 Positions et exécution (phases 10 et 11)

- Extraire un `SimulatedTradingEngine` sans rendu de `SimulatedOrderOverlay`
  (trading manuel, hors Price Action Studio), sans changer le comportement du
  trading manuel. Ajouter les horodatages, le SL et le TP initiaux, un PnL qui
  tient compte de la quantité via `FuturesInstrument`, les `ExecutionCosts`,
  une étiquette `AttemptId` et des refus motivés. Le recul du Replay (D4)
  retire aussi les positions et clôtures postérieures.
- Résolution des sorties fixée à la base du dataset. SL et TP simultanés
  suivent la convention existante, avec la classification `AmbiguousSameBar`.

### 5.6 Hôtes, journal et statistiques (phases 12 à 15)

- En mode visuel, `StepReplay` pousse le flux. En mode rapide, une boucle
  directe sur le même flux fait le même travail.
- `AttemptJournal` et `StrategyStatistics` calculent l'entonnoir, les taux
  avec leurs dénominateurs, le Win Rate, le Profit Factor, le drawdown,
  l'espérance et le résultat en R. Chaque résultat garde une capture JSON des
  définitions utilisées.
- L'onglet « Résumé » est conservé tel quel.

## 6. Refactorisations retenues

| # | Refactorisation | Phase | Remarque |
|---|---|---|---|
| R0 | Référence explicite `Avalonia.Controls.ColorPicker` | — | **En attente de décision** (build Release cassé). |
| R4 | Séparer moteur et rendu de `SimulatedOrderOverlay` | 11 | Trading manuel, comportement inchangé. |
| R5 | Retirer le Strategy Builder hérité | 7 | D5. |

Abandonnées à cause de D1 : l'extension de `PatternTerm`, le prédicat
`RectangleTop`, `EvaluationMode` dans `PatternDocument`, la détection sans
dessin dans le runtime de Price Action Studio et le `LineGeometry` partagé.

## 7. Questions ouvertes

1. R0 : corriger le build Release dans un commit séparé ?
