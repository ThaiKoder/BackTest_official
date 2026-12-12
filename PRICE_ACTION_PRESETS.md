# Presets composites Price Action

Ce document décrit les critères des presets enregistrés par
`DefaultCompositePresets`. Les identifiants se terminent par `v1` et leur
`Version` vaut `1.0`. Les seuils indiqués sont des valeurs par défaut : ils sont
validés, bornés et surchargeables par l'utilisateur.

Les suites séparées par `→` sont ordonnées et exécutées par
`PriceSequenceEngine`. Les variantes haussières et baissières d'une même ligne
partagent une `SymmetryFamily`, la même structure d'étapes et les mêmes types de
paramètres ; seuls le sens et les événements symétriques changent.

## Structure de marché

| Preset(s) | Critère |
|---|---|
| `structure.hh/hl/lh/ll.standard.v1` | Événement de relation entre pivots confirmés `pivot.hh`, `pivot.hl`, `pivot.lh` ou `pivot.ll`. |
| `structure.trend.bullish/bearish.v1` | `HH → HL` ou `LL → LH`. |
| `structure.range.standard.v1` | `pivot.equal_high → pivot.equal_low`, sans cassure confirmée dans la définition. |
| `structure.break.bullish/bearish.v1` | Frontière structurelle haute/basse, puis `interaction.cross_above/below`. |
| `structure.reversal.bullish/bearish.v1` | Structure contraire (`LL`/`HH`), puis franchissement de la frontière opposée. |
| `structure.major/minor.standard.v1` | Événement issu du filtre configurable de force de pivot majeur/mineur. |

Dans Price Action Studio, ajouter par exemple `structure.hh.standard.v1`, choisir
un affichage `Label` avec le texte `HH`, puis conserver `Confirmed`. Le runtime
mutualise un détecteur de pivots local lorsqu'aucun nœud pivot explicite n'est
connecté. Le label est placé au prix et au timestamp du second sommet, seulement
après réception des barres droites qui le confirment.

## Affichage des sessions et des gaps

Pour une kill zone personnalisée, ajouter `session.metrics`, renseigner `start`,
`end`, `activeDays`, `timeZoneId` et conserver la sortie `session.zone` avec le
rendu `Zone`. Le rectangle suit le plus haut et le plus bas de la session, puis
est finalisé à son heure de fin. `History limit` contrôle le nombre de sessions
conservées et `Length (bars)` peut raccourcir volontairement la largeur.

Pour les gaps, `gap.detect_and_track` sélectionne par défaut `gap.zone`. Le
rectangle conserve l'identité du gap et s'allonge sans duplication pendant son
suivi. Choisir une autre sortie permet par exemple de tracer `gap.fill_ratio`,
`gap.remaining_size` ou `gap.age` sous forme de série numérique.

## Mouvements et régimes

| Preset | Critère et paramètres par défaut |
|---|---|
| `movement.impulse.standard.v1` | Magnitude ≥ `minimum_magnitude` (1) et efficacité ≥ `minimum_efficiency` (0,65). |
| `movement.correction.standard.v1` | Retracement entre `minimum_retracement` (0,2) et `maximum_retracement` (0,8). |
| `movement.pullback.standard.v1` | `movement.impulse → movement.correction`. |
| `movement.continuation.standard.v1` | Impulsion → correction → reprise dans le sens initial. |
| `movement.reversal.standard.v1` | Impulsion → cassure de sa frontière dans le sens opposé. |
| `regime.compression.standard.v1` | Range relatif ≤ 0,75. |
| `regime.expansion.standard.v1` | Range relatif ≥ 1,25. |
| `regime.consolidation.standard.v1` | Efficacité ≤ 0,35 et range relatif ≤ 0,9. |
| `movement.exhaustion.standard.v1` | Accélération ≤ 0 après extension ≥ 1. |
| `movement.overextension.standard.v1` | Extension ≥ 1,5 fois la référence. |
| `movement.acceleration/deceleration.standard.v1` | Accélération ≥ 0 ou ≤ 0. |

## Chandeliers

| Preset(s) | Critère |
|---|---|
| `candle.doji.standard.v1` | Ratio de corps ≤ 0,10. |
| `candle.doji.long_legged.v1` | Corps ≤ 0,10 ; mèches haute et basse ≥ 0,35. |
| `candle.hammer`, `hanging_man`, `inverted_hammer`, `shooting_star` | Mèche de rejet ≥ 0,60 et corps ≤ 0,35 ; le biais distingue les variantes qui partagent une géométrie. Les anciens identifiants `pin_bar.*.standard.v1`, fonctionnellement équivalents, restent lisibles mais ne sont plus proposés dans le catalogue. |
| `candle.marubozu.standard.v1` | Corps ≥ 0,90 ; chaque mèche ≤ 0,05. |
| `candle.spinning_top.standard.v1` | Corps ≤ 0,30 ; chaque mèche ≥ 0,20. |
| `candle.inside_bar/outside_bar.standard.v1` | Événement produit par les relations génériques d'intervalles. |
| `candle.engulfing.*`, `harami.*`, `harami_cross.*`, `tweezer.*` | Relations de corps/amplitudes et direction configurées, avec variantes haussière et baissière. |
| `candle.morning_evening_star.*`, `three_soldiers_crows.*`, `piercing_dark_cloud.*` | Séquence multi-bougies directionnelle correspondante. |
| `candle.three_inside.*`, `three_outside.*`, `three_methods.*` | Suite ordonnée des relations d'englobement, de correction et de confirmation. |
| `candle.abandoned_baby.*`, `kicker.*`, `fakey.*`, `railway_tracks.*` | Relations de gap, direction, intervalle et confirmation propres au preset. |

Les concepts exposés portent des noms directionnels explicites : `Morning Star`
et `Evening Star`, `Tweezer Bottom` et `Tweezer Top`, `Three White Soldiers` et
`Three Black Crows`, `Piercing Line` et `Dark Cloud Cover`, ainsi que les
variantes Up/Down, Rising/Falling et Bullish/Bearish demandées.

## Figures chartistes

| Preset(s) | Critère |
|---|---|
| `pattern.double.*`, `triple.*` | Formation par pivots similaires → franchissement de confirmation. |
| `pattern.head_and_shoulders.*` | Trois sommets/creux avec tête dominante et épaules similaires → cassure de ligne de cou. |
| `pattern.triangle.*`, `channel.*`, `wedge.*` | Frontières issues des pivots et relations géométriques directionnelles → confirmation. |
| `pattern.rectangle.standard.v1` | Bornes approximativement parallèles et stables → confirmation. |
| `pattern.flag.*`, `pennant.*` | Impulsion → canal/triangle correctif → reprise. |
| `pattern.diamond.standard.v1`, `broadening_formation.standard.v1` | Élargissement/contraction des frontières → confirmation. |
| `pattern.rounding.*` | Courbure quadratique, sommet/creux dans le domaine et erreur acceptable → confirmation. |
| `pattern.cup_and_handle.*` | Courbe arrondie → correction d'anse → franchissement. |
| `pattern.v_reversal.*`, `adam_and_eve.*` | Mouvements opposés et géométrie/similarité des creux ou sommets → confirmation. |

Les variantes comprennent notamment `Double Top/Bottom`, `Triple Top/Bottom`,
`Head and Shoulders` et son inverse, `Rounding Top/Bottom`, `Cup and Handle` et
son inverse, `V Top/Bottom`, `Adam and Eve Top/Bottom`, triangles ascendant,
descendant et symétrique, canaux, biseaux, drapeaux et fanions directionnels.

## Réactions aux niveaux

| Preset(s) | Critère ordonné |
|---|---|
| `reaction.breakout.standard.v1` | `cross_above → persistence`. |
| `reaction.breakout.conservative.v1` | `cross_above → return → move_away`. |
| `reaction.breakdown.standard.v1` | `cross_below → persistence`. |
| `reaction.fakeout.*` | Franchissement → `reentry`. |
| `reaction.retest.standard.v1` | `close_cross → return → rejection`. |
| `reaction.sfp.*` | `wick_cross → rejection`. |
| `reaction.bull_trap.standard.v1` | `cross_above → reentry`. |
| `reaction.bear_trap.standard.v1` | `cross_below → reentry`. |
| `reaction.rejection.standard.v1` | `touch → rejection`. |
| `reaction.acceptance.standard.v1` | `close_cross → persistence`. |
| `reaction.sr_flip.standard.v1` | Ancien alias de `reaction.retest.standard.v1`, encore lisible mais masqué du catalogue. |
| `reaction.opening_range_break.*` | Fin de l'Opening Range → franchissement de sa borne haute/basse. |

## Extension et personnalisation

`CompositePresetRegistry.Register` accepte d'autres définitions versionnées.
Un même `Concept` peut donc posséder plusieurs presets, comme `Doji` standard et
long-legged ou `Breakout` standard et conservateur. Un preset est un enregistrement
immuable modifiable avec `with`; son évaluation reçoit séparément les valeurs de
paramètres utilisateur, sans modifier le catalogue partagé.
