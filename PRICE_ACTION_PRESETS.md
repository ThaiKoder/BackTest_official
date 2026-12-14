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
Un même `Concept` peut donc posséder plusieurs presets, comme les variantes
standard et conservatrice de `Breakout`. Un preset est un enregistrement
immuable modifiable avec `with`; son évaluation reçoit séparément les valeurs de
paramètres utilisateur, sans modifier le catalogue partagé.
