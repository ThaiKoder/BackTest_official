# Price Action Studio — périmètre et perspectives

## Fonctionnement disponible

Price Action Studio héberge Pattern Builder. Le [guide fonctionnel](PRICE_ACTION_STUDIO.md)
décrit les expressions, les groupes logiques, la prévisualisation, la détection
historique, les rectangles, les lignes et la sélection depuis le graphique.

```text
Pattern Builder → PatternDocument → bibliothèque de définitions
       ↓                                  ↓
Prévisualisation                     Indicateurs du graphique
       ↓                                  ↓
OHLC configurés                      Instance par graphique
       ↓                                  ↓
Résolution des contraintes           OHLC clôturés → occurrences → tracés
```

Les deux parcours emploient les mêmes règles et évaluateurs. Les prix de
prévisualisation restent indépendants des données de marché. Les identifiants
des définitions, règles, presets et bougies doivent survivre au renommage.
Les instances conservent leurs états de suivi par graphique et par série.

## Exigences à préserver pour les extensions (§27)

Les nouvelles représentations doivent être définies dans Pattern Builder,
sans classe d’indicateur par configuration. Seules les définitions valides
enregistrées doivent être sélectionnables. Le graphique conserve les références
et la visibilité, sans dupliquer les définitions. Les changements d’apparence
doivent préserver les détections. Tester le replay, les corrections de données,
les références manquantes et la libération des ressources à chaque extension.

Le sélecteur propose actuellement les définitions avec rectangle. Les lignes
seules restent activables depuis l’éditeur. Leur généralisation au catalogue
reste soumise à la validation prévue pour les rectangles. Aucun flux externe
temps réel n’est branché. Un tel raccordement devra respecter la clôture de N
et exclure toute lecture future. La mutualisation des résultats entre graphiques
reste à étudier uniquement pour des historiques et dépendances identiques.
