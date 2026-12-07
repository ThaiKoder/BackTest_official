# Price Action Studio — compositions personnalisées

## Familles du catalogue

- **Market Data & Candles** : bougie courante, OHLCV et métriques atomiques.
- **Candle Selection & History** : bougie située N barres avant, à une date UTC,
  extrême d'une fenêtre ou dernière bougie respectant une condition connectée.
- **Math & Transforms** : constantes, valeur précédente, opérations binaires et
  unaires, comparaisons, logique et fenêtres glissantes.
- **Drawing & Geometry** : conversion nombre → point, niveaux, lignes, segments,
  rectangles, régressions et courbes.
- **Patterns / Market Structure / Interactions** : détections et presets métier.

Les connexions sont typées : `Number` ne se connecte qu'à `Number`, `Point` à
`Point`, etc. Un nœud peut calculer sans être visible en décochant `Visible`.

## Rectangle basé sur les bougies précédentes

1. Ajouter **Select candle from history**, choisir `BarsAgo` et le décalage.
2. Ajouter **Current candle OHLC**.
3. Ajouter **Rectangle from points**.
4. Relier, par exemple, `candle.low_point` de la bougie historique à `first`.
5. Relier `candle.high_point` de la bougie courante à `second`.
6. Choisir la sortie `rectangle`, le rendu `Zone` et éventuellement
   `extendBars`, la couleur, l'opacité ou la longueur d'affichage.

Pour une date, choisir `AtOrBeforeUtc` et saisir `timestampUtc` au format ISO 8601,
par exemple `2026-12-07T14:30:00Z`.

## Bougie répondant à un critère

1. Relier les sorties OHLC à des opérateurs numériques et comparaisons.
2. Combiner plusieurs comparaisons avec **Logical operator** si nécessaire.
3. Relier le booléen final à `condition` de **Select candle by condition**.
4. Utiliser ses sorties OHLC ou ses points dans les calculs et dessins suivants.

## RSI construit avec les primitives

1. `Current candle OHLC.candle.close` → **Previous numeric value** (`barsAgo = 1`).
2. Soustraire la clôture précédente à la clôture courante avec **Numeric operator**.
3. Envoyer le delta vers deux **Unary numeric operator** : `PositivePart` pour les
   gains et `NegativePart` pour les pertes.
4. Envoyer chacun vers **Rolling numeric window**, opération `Average`, lookback 14.
5. Calculer `RS = moyenne_gains / moyenne_pertes` avec **Numeric operator**.
6. Avec **Number constant** et les opérateurs, calculer
   `RSI = 100 - 100 / (1 + RS)`.
7. Afficher la sortie finale comme `NumericSeries` ou la réutiliser dans une
   comparaison, un label ou un autre calcul.

Une petite constante positive peut être ajoutée au dénominateur pour définir le
comportement lorsque la moyenne des pertes vaut zéro.

## Stochastic RSI

1. Réutiliser la sortie RSI.
2. La connecter à deux **Rolling numeric window** de même lookback : `Minimum` et
   `Maximum`.
3. Composer `(RSI - min) / (max - min) × 100` avec les opérateurs numériques.
4. Ajouter ensuite une fenêtre `Average` pour obtenir une ligne de signal si
   nécessaire.
