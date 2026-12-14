# Bibliothèque Price Action Studio

[Configurations du Pattern Builder](price-action-workspaces.json) · Schéma de bibliothèque 1 · Documents de pattern 1

La bibliothèque contient **118 patterns éditables**, 304 bougies configurées et 410 comparaisons. Elle comprend les 97 définitions des §§7–95 et 97–104, six variantes, cinq exercices du §106 et dix approximations locales du §105. Le §96 fixe les conventions ICT et SMC.

Dans **Pattern Builder → Patterns…**, sélectionnez une catégorie ou triez par nombre de bougies. Choisissez une ligne puis **Charger**. Pour expérimenter, **Dupliquer** crée une copie indépendante. Les seuils restent modifiables dans **Conditions**.

Le fichier du dépôt contient uniquement les configurations de cette livraison. Le stockage utilisateur se trouve dans `%LOCALAPPDATA%\BacktestApp\PriceActionStudio\Patterns\price-action-workspaces.json`. Sur une installation vierge, le fichier du dépôt peut être copié à cet emplacement lorsque l’application est fermée. Sur une installation existante, préservez les entrées, identifiants, catégories et fichiers chart-*.json propres aux graphiques. Un remplacement intégral effacerait les configurations personnelles.

## Résultats de validation · §§108–112

| Contrôle | Résultat |
|---|---|
| Création, sauvegarde puis relecture | 118/118 documents, identifiants de bougies et de filtres reliés |
| Prévisualisation | 118/118 résultats vrais avec les OHLC produits par le solveur générique |
| Contrôle indépendant | 410 comparaisons réévaluées et combinées selon leur arbre logique, 304 directions et géométries contrôlées |
| Rendu | 118 captures Avalonia avec Skia à 100 %, échelle commune vérifiée sur chaque séquence |
| Modification | 118 duplications, renommages, sauvegardes et relectures en stockage isolé. Les OHLC résolus restent identiques après duplication et renommage. |
| Recalcul | Sur chaque copie, inversion de la première feuille par NOT, sauvegarde et nouvelle résolution. 107 solutions et 11 contradictions signalées après modification. Aucun de ces essais ne modifie les originaux. |

Chaque document utilise les 23 presets disponibles et les références initiales standard, avec le repositionnement normal associé aux directions. Les prix résolus ne servent pas à initialiser la configuration. Les pourcentages utilisent le terme **Percent** avec sa valeur entière. Les tolérances utilisent 5 % du plus grand range. La seule division explicite des exercices utilise le diviseur constant 3. Les références aux bougies sont relatives à N ou à la bougie d’entrée selon la comparaison.

Les 118 entrées ont également été ouvertes une à une avec **Patterns… → Charger** en session Avalonia automatisée. Les vérifications de modification et de renommage ont utilisé les opérations de document du constructeur dans une copie isolée. Elles ne couvrent pas la saisie manuelle de chaque formule.

Les conditions du tableau sont données dans l’ordre du cahier des charges. Pour les deux variantes classiques des §§59–60, le corps central est séparé des deux autres corps. Les §§61–62 reprennent les versions continues. Les variantes non consécutives des §§97–98 comparent N à N−2. Les lignes du §105 portent la mention « approximation locale » dans le nom et la description.

### Lecture des résultats

**CONFORME** qualifie la formule demandée et sa prévisualisation. **PARTIELLEMENT REPRÉSENTABLE** qualifie la portée du concept contextuel, même lorsque sa variante locale satisfait toutes ses conditions. Le test porte sur la construction et la prévisualisation, sans mesure de fréquence ou de performance historique.

Les directions sont données de la bougie la plus ancienne à N. `B` indique Both, `↑` Bullish et `↓` Bearish. Les groupes AND sont implicites entre lignes de conditions. Les prix affichés dans les relevés Delta sont arrondis à quatre décimales. Les contrôles utilisent les valeurs non arrondies.

## Tableau de validation

| § | Pattern | Catégorie | Bougies | Directions | Conditions | Créé | Chargé | Mathématiques | Graphique | Statut | Limites et observations |
|---|---|---|---:|---|---|---|---|---|---|---|---|
| 7 | Doji | 1 bougie | 1 | B | `Range(N) > 0 AND Body(N) <= Range(N) * 5 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 8 | Perfect Doji | 1 bougie | 1 | B | `Range(N) > 0 AND Body(N) == 0` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 9 | Long-Legged Doji | 1 bougie | 1 | B | `Range(N) > 0 AND Body(N) <= Range(N) * 5 % AND UpperWick(N) >= Range(N) * 35 % AND LowerWick(N) >= Range(N) * 35 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 10 | Dragonfly Doji | 1 bougie | 1 | B | `Range(N) > 0 AND Body(N) <= Range(N) * 5 % AND UpperWick(N) <= Range(N) * 5 % AND LowerWick(N) >= Range(N) * 85 %` | Oui | Oui | Vrai | Oui, détail < 1 px | CONFORME | Corps et mèche supérieure ≈ 0,97 px à 100 %. |
| 11 | Gravestone Doji | 1 bougie | 1 | B | `Range(N) > 0 AND Body(N) <= Range(N) * 5 % AND LowerWick(N) <= Range(N) * 5 % AND UpperWick(N) >= Range(N) * 85 %` | Oui | Oui | Vrai | Oui, détail < 1 px | CONFORME | Corps et mèche inférieure ≈ 0,97 px à 100 %. |
| 12 | Four Price Doji | 1 bougie | 1 | B | `Open(N) == Close(N) AND High(N) == Low(N) AND Open(N) == High(N)` | Oui | Oui | Vrai | Oui | CONFORME | Range nul attendu. Les quatre prix coïncident. |
| 13 | Hammer / Lower Pin Bar | 1 bougie | 1 | B | `Body(N) > 0 AND Body(N) <= Range(N) * 30 % AND LowerWick(N) >= Body(N) * 2 AND UpperWick(N) <= Range(N) * 10 % AND LowerWick(N) >= Range(N) * 60 %` | Oui | Oui | Vrai | Oui | CONFORME | Morphologie seule, sans tendance préalable. |
| 14 | Inverted Hammer / Upper Pin Bar | 1 bougie | 1 | B | `Body(N) > 0 AND Body(N) <= Range(N) * 30 % AND UpperWick(N) >= Body(N) * 2 AND LowerWick(N) <= Range(N) * 10 % AND UpperWick(N) >= Range(N) * 60 %` | Oui | Oui | Vrai | Oui | CONFORME | Morphologie seule, sans tendance préalable. |
| 15 | Bullish Hammer | 1 bougie | 1 | ↑ | `Body(N) > 0 AND Body(N) <= Range(N) * 30 % AND LowerWick(N) >= Body(N) * 2 AND UpperWick(N) <= Range(N) * 10 % AND LowerWick(N) >= Range(N) * 60 %` | Oui | Oui | Vrai | Oui | CONFORME | Morphologie seule, sans tendance préalable. |
| 16 | Bearish Hammer | 1 bougie | 1 | ↓ | `Body(N) > 0 AND Body(N) <= Range(N) * 30 % AND LowerWick(N) >= Body(N) * 2 AND UpperWick(N) <= Range(N) * 10 % AND LowerWick(N) >= Range(N) * 60 %` | Oui | Oui | Vrai | Oui | CONFORME | Morphologie seule, sans tendance préalable. |
| 17 | Bullish Upper Pin Bar | 1 bougie | 1 | ↑ | `Body(N) > 0 AND Body(N) <= Range(N) * 30 % AND UpperWick(N) >= Body(N) * 2 AND LowerWick(N) <= Range(N) * 10 % AND UpperWick(N) >= Range(N) * 60 %` | Oui | Oui | Vrai | Oui | CONFORME | Morphologie seule, sans tendance préalable. |
| 18 | Bearish Upper Pin Bar | 1 bougie | 1 | ↓ | `Body(N) > 0 AND Body(N) <= Range(N) * 30 % AND UpperWick(N) >= Body(N) * 2 AND LowerWick(N) <= Range(N) * 10 % AND UpperWick(N) >= Range(N) * 60 %` | Oui | Oui | Vrai | Oui | CONFORME | Morphologie seule, sans tendance préalable. |
| 19 | Spinning Top | 1 bougie | 1 | B | `Body(N) > Range(N) * 5 % AND Body(N) <= Range(N) * 30 % AND UpperWick(N) >= Body(N) AND LowerWick(N) >= Body(N)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 20 | Bullish Marubozu | 1 bougie | 1 | ↑ | `Body(N) >= Range(N) * 90 % AND UpperWick(N) <= Range(N) * 5 % AND LowerWick(N) <= Range(N) * 5 %` | Oui | Oui | Vrai | Oui, détail < 1 px | CONFORME | Mèches ≈ 0,64 px à 100 %, proches du Marubozu parfait. |
| 21 | Bearish Marubozu | 1 bougie | 1 | ↓ | `Body(N) >= Range(N) * 90 % AND UpperWick(N) <= Range(N) * 5 % AND LowerWick(N) <= Range(N) * 5 %` | Oui | Oui | Vrai | Oui, détail < 1 px | CONFORME | Mèches ≈ 0,64 px à 100 %, proches du Marubozu parfait. |
| 22 | Perfect Bullish Marubozu | 1 bougie | 1 | ↑ | `UpperWick(N) == 0 AND LowerWick(N) == 0` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 23 | Perfect Bearish Marubozu | 1 bougie | 1 | ↓ | `UpperWick(N) == 0 AND LowerWick(N) == 0` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 24 | Bullish Opening Marubozu | 1 bougie | 1 | ↑ | `LowerWick(N) == 0 AND UpperWick(N) > 0 AND Body(N) >= Range(N) * 70 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 25 | Bearish Opening Marubozu | 1 bougie | 1 | ↓ | `UpperWick(N) == 0 AND LowerWick(N) > 0 AND Body(N) >= Range(N) * 70 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 26 | Bullish Closing Marubozu | 1 bougie | 1 | ↑ | `UpperWick(N) == 0 AND LowerWick(N) > 0 AND Body(N) >= Range(N) * 70 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 27 | Bearish Closing Marubozu | 1 bougie | 1 | ↓ | `LowerWick(N) == 0 AND UpperWick(N) > 0 AND Body(N) >= Range(N) * 70 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 28 | Bullish Momentum Candle | 1 bougie | 1 | ↑ | `Body(N) >= Range(N) * 70 % AND Close(N) >= Low(N) + Range(N) * 85 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 29 | Bearish Momentum Candle | 1 bougie | 1 | ↓ | `Body(N) >= Range(N) * 70 % AND Close(N) <= Low(N) + Range(N) * 15 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 30 | Indecision Candle | 1 bougie | 1 | B | `Range(N) > 0 AND Body(N) <= Range(N) * 25 % AND TotalWicks(N) >= Range(N) * 75 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 31 | Long Upper Wick | 1 bougie | 1 | B | `Range(N) > 0 AND UpperWick(N) >= Range(N) * 60 % AND UpperWick(N) >= LowerWick(N) * 2` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 32 | Long Lower Wick | 1 bougie | 1 | B | `Range(N) > 0 AND LowerWick(N) >= Range(N) * 60 % AND LowerWick(N) >= UpperWick(N) * 2` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 33 | Bullish Engulfing | 2 bougies | 2 | ↓ ↑ | `BodyLow(N) <= BodyLow(N-1) AND BodyHigh(N) >= BodyHigh(N-1) AND Body(N) > Body(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | Corps englobant de 16 contre 10. Bord inférieur commun autorisé. |
| 34 | Bearish Engulfing | 2 bougies | 2 | ↑ ↓ | `BodyLow(N) <= BodyLow(N-1) AND BodyHigh(N) >= BodyHigh(N-1) AND Body(N) > Body(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | Corps englobant de 16 contre 10. Bord supérieur commun autorisé. |
| 35 | Inside Bar | 2 bougies | 2 | B B | `High(N) < High(N-1) AND Low(N) > Low(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | Range extérieur de 52 contre 40. Intérieur inchangé. |
| 36 | Outside Bar | 2 bougies | 2 | B B | `High(N) > High(N-1) AND Low(N) < Low(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | Agrandissement proportionnel de N de 30 %. |
| 37 | Bullish Outside Bar | 2 bougies | 2 | B ↑ | `High(N) > High(N-1) AND Low(N) < Low(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 38 | Bearish Outside Bar | 2 bougies | 2 | B ↓ | `High(N) > High(N-1) AND Low(N) < Low(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 39 | Bullish Harami | 2 bougies | 2 | ↓ ↑ | `BodyHigh(N) < BodyHigh(N-1) AND BodyLow(N) > BodyLow(N-1) AND Body(N) <= Body(N-1) * 50 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 40 | Bearish Harami | 2 bougies | 2 | ↑ ↓ | `BodyHigh(N) < BodyHigh(N-1) AND BodyLow(N) > BodyLow(N-1) AND Body(N) <= Body(N-1) * 50 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 41 | Bullish Harami Cross | 2 bougies | 2 | ↓ B | `BodyHigh(N) < BodyHigh(N-1) AND BodyLow(N) > BodyLow(N-1) AND Body(N) <= Range(N) * 5 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 42 | Bearish Harami Cross | 2 bougies | 2 | ↑ B | `BodyHigh(N) < BodyHigh(N-1) AND BodyLow(N) > BodyLow(N-1) AND Body(N) <= Range(N) * 5 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 43 | Tweezer Bottom | 2 bougies | 2 | ↓ ↑ | `Abs(Low(N) - Low(N-1)) <= Max(Range(N), Range(N-1)) * 5 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 44 | Tweezer Top | 2 bougies | 2 | ↑ ↓ | `Abs(High(N) - High(N-1)) <= Max(Range(N), Range(N-1)) * 5 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 45 | Piercing Line | 2 bougies | 2 | ↓ ↑ | `Open(N) < Low(N-1) AND Close(N) > BodyMidpoint(N-1) AND Close(N) < Open(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 45 | Piercing Line — marché continu | 2 bougies | 2 | ↓ ↑ | `Open(N) <= Close(N-1) AND Close(N) > BodyMidpoint(N-1) AND Close(N) < Open(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 46 | Dark Cloud Cover | 2 bougies | 2 | ↑ ↓ | `Open(N) > High(N-1) AND Close(N) < BodyMidpoint(N-1) AND Close(N) > Open(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 46 | Dark Cloud Cover — marché continu | 2 bougies | 2 | ↑ ↓ | `Open(N) >= Close(N-1) AND Close(N) < BodyMidpoint(N-1) AND Close(N) > Open(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 47 | Bullish Counterattack | 2 bougies | 2 | ↓ ↑ | `Open(N) < Close(N-1) AND Body(N) >= Range(N) * 60 % AND Body(N-1) >= Range(N-1) * 60 % AND Abs(Close(N) - Close(N-1)) <= Max(Range(N), Range(N-1)) * 5 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 48 | Bearish Counterattack | 2 bougies | 2 | ↑ ↓ | `Open(N) > Close(N-1) AND Body(N) >= Range(N) * 60 % AND Body(N-1) >= Range(N-1) * 60 % AND Abs(Close(N) - Close(N-1)) <= Max(Range(N), Range(N-1)) * 5 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 49 | Bullish Kicker | 2 bougies | 2 | ↓ ↑ | `BodyLow(N) > BodyHigh(N-1) AND Body(N) >= Range(N) * 70 % AND Body(N-1) >= Range(N-1) * 70 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 50 | Bearish Kicker | 2 bougies | 2 | ↑ ↓ | `BodyHigh(N) < BodyLow(N-1) AND Body(N) >= Range(N) * 70 % AND Body(N-1) >= Range(N-1) * 70 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 51 | Bullish Gap | 2 bougies | 2 | B B | `Low(N) > High(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 52 | Bearish Gap | 2 bougies | 2 | B B | `High(N) < Low(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 53 | Bullish Liquidity Sweep | 2 bougies | 2 | B B | `Low(N) < Low(N-1) AND Close(N) > Low(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | Franchissement local, sans preuve de liquidité. |
| 54 | Bearish Liquidity Sweep | 2 bougies | 2 | B B | `High(N) > High(N-1) AND Close(N) < High(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | Franchissement local, sans preuve de liquidité. |
| 55 | Bullish Breakout | 2 bougies | 2 | B B | `Close(N) > High(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 56 | Bearish Breakout | 2 bougies | 2 | B B | `Close(N) < Low(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 57 | Higher High / Higher Low | 2 bougies | 2 | B B | `High(N) > High(N-1) AND Low(N) > Low(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 58 | Lower High / Lower Low | 2 bougies | 2 | B B | `High(N) < High(N-1) AND Low(N) < Low(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 59 | Morning Star | 3 bougies | 3 | ↓ B ↑ | `Body(N-2) >= Range(N-2) * 60 % AND Body(N-1) <= Body(N-2) * 30 % AND Body(N) >= Range(N) * 60 % AND BodyHigh(N-1) < BodyMidpoint(N-2) AND Close(N) > BodyMidpoint(N-2)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 59 | Morning Star — classique | 3 bougies | 3 | ↓ B ↑ | `Body(N-2) >= Range(N-2) * 60 % AND Body(N-1) <= Body(N-2) * 30 % AND Body(N) >= Range(N) * 60 % AND BodyHigh(N-1) < BodyMidpoint(N-2) AND Close(N) > BodyMidpoint(N-2) AND BodyHigh(N-1) < BodyLow(N-2) AND BodyHigh(N-1) < BodyLow(N)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 60 | Evening Star | 3 bougies | 3 | ↑ B ↓ | `Body(N-2) >= Range(N-2) * 60 % AND Body(N-1) <= Body(N-2) * 30 % AND Body(N) >= Range(N) * 60 % AND BodyLow(N-1) > BodyMidpoint(N-2) AND Close(N) < BodyMidpoint(N-2)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 60 | Evening Star — classique | 3 bougies | 3 | ↑ B ↓ | `Body(N-2) >= Range(N-2) * 60 % AND Body(N-1) <= Body(N-2) * 30 % AND Body(N) >= Range(N) * 60 % AND BodyLow(N-1) > BodyMidpoint(N-2) AND Close(N) < BodyMidpoint(N-2) AND BodyLow(N-1) > BodyHigh(N-2) AND BodyLow(N-1) > BodyHigh(N)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 61 | Morning Doji Star | 3 bougies | 3 | ↓ B ↑ | `Body(N-2) >= Range(N-2) * 60 % AND Body(N-1) <= Body(N-2) * 30 % AND Body(N) >= Range(N) * 60 % AND BodyHigh(N-1) < BodyMidpoint(N-2) AND Close(N) > BodyMidpoint(N-2) AND Body(N-1) <= Range(N-1) * 5 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 62 | Evening Doji Star | 3 bougies | 3 | ↑ B ↓ | `Body(N-2) >= Range(N-2) * 60 % AND Body(N-1) <= Body(N-2) * 30 % AND Body(N) >= Range(N) * 60 % AND BodyLow(N-1) > BodyMidpoint(N-2) AND Close(N) < BodyMidpoint(N-2) AND Body(N-1) <= Range(N-1) * 5 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 63 | Three White Soldiers | 3 bougies | 3 | ↑ ↑ ↑ | `Close(N-1) > Close(N-2) AND Close(N) > Close(N-1) AND Open(N-1) >= BodyLow(N-2) AND Open(N-1) <= BodyHigh(N-2) AND Open(N) >= BodyLow(N-1) AND Open(N) <= BodyHigh(N-1) AND Body(N-2) >= Range(N-2) * 60 % AND Body(N-1) >= Range(N-1) * 60 % AND Body(N) >= Range(N) * 60 % AND UpperWick(N-2) <= Range(N-2) * 15 % AND UpperWick(N-1) <= Range(N-1) * 15 % AND UpperWick(N) <= Range(N) * 15 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 64 | Three Black Crows | 3 bougies | 3 | ↓ ↓ ↓ | `Close(N-1) < Close(N-2) AND Close(N) < Close(N-1) AND Open(N-1) >= BodyLow(N-2) AND Open(N-1) <= BodyHigh(N-2) AND Open(N) >= BodyLow(N-1) AND Open(N) <= BodyHigh(N-1) AND Body(N-2) >= Range(N-2) * 60 % AND Body(N-1) >= Range(N-1) * 60 % AND Body(N) >= Range(N) * 60 % AND LowerWick(N-2) <= Range(N-2) * 15 % AND LowerWick(N-1) <= Range(N-1) * 15 % AND LowerWick(N) <= Range(N) * 15 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 65 | Three Inside Up | 3 bougies | 3 | ↓ ↑ ↑ | `BodyHigh(N-1) < BodyHigh(N-2) AND BodyLow(N-1) > BodyLow(N-2) AND Close(N) > Open(N-2)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 66 | Three Inside Down | 3 bougies | 3 | ↑ ↓ ↓ | `BodyHigh(N-1) < BodyHigh(N-2) AND BodyLow(N-1) > BodyLow(N-2) AND Close(N) < Open(N-2)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 67 | Three Outside Up | 3 bougies | 3 | ↓ ↑ ↑ | `BodyHigh(N-1) >= BodyHigh(N-2) AND BodyLow(N-1) <= BodyLow(N-2) AND Body(N-1) > Body(N-2) AND Close(N) > Close(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 68 | Three Outside Down | 3 bougies | 3 | ↑ ↓ ↓ | `BodyHigh(N-1) >= BodyHigh(N-2) AND BodyLow(N-1) <= BodyLow(N-2) AND Body(N-1) > Body(N-2) AND Close(N) < Close(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 69 | Bullish Fair Value Gap | 3 bougies | 3 | B B B | `Low(N) > High(N-2)` | Oui | Oui | Vrai | Oui | CONFORME | Écart de 6 en prix par translation de N. |
| 70 | Bearish Fair Value Gap | 3 bougies | 3 | B B B | `High(N) < Low(N-2)` | Oui | Oui | Vrai | Oui | CONFORME | Écart de 6 en prix par translation de N. |
| 71 | Bullish Fair Value Gap avec Displacement | 3 bougies | 3 | B ↑ B | `Low(N) > High(N-2) AND Body(N-1) >= Range(N-1) * 70 % AND Body(N-1) >= Body(N-2) * 150 % AND Body(N-1) >= Body(N) * 150 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 72 | Bearish Fair Value Gap avec Displacement | 3 bougies | 3 | B ↓ B | `High(N) < Low(N-2) AND Body(N-1) >= Range(N-1) * 70 % AND Body(N-1) >= Body(N-2) * 150 % AND Body(N-1) >= Body(N) * 150 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 73 | Swing High — Fractale à trois bougies | 3 bougies | 3 | B B B | `High(N-1) > High(N-2) AND High(N-1) > High(N)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 74 | Swing Low — Fractale à trois bougies | 3 bougies | 3 | B B B | `Low(N-1) < Low(N-2) AND Low(N-1) < Low(N)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 75 | Bullish Abandoned Baby | 3 bougies | 3 | ↓ B ↑ | `Body(N-1) <= Range(N-1) * 5 % AND High(N-1) < Low(N-2) AND Low(N) > High(N-1) AND Close(N) > BodyMidpoint(N-2)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 76 | Bearish Abandoned Baby | 3 bougies | 3 | ↑ B ↓ | `Body(N-1) <= Range(N-1) * 5 % AND Low(N-1) > High(N-2) AND High(N) < Low(N-1) AND Close(N) < BodyMidpoint(N-2)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 77 | Bullish Fakey | 3 bougies | 3 | B B B | `High(N-1) < High(N-2) AND Low(N-1) > Low(N-2) AND Low(N) < Low(N-1) AND Close(N) > Low(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | Fausse cassure simple. |
| 78 | Bearish Fakey | 3 bougies | 3 | B B B | `High(N-1) < High(N-2) AND Low(N-1) > Low(N-2) AND High(N) > High(N-1) AND Close(N) < High(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | Fausse cassure simple. |
| 79 | Double Inside Bar | 3 bougies | 3 | B B B | `High(N-1) < High(N-2) AND Low(N-1) > Low(N-2) AND High(N) < High(N-1) AND Low(N) > Low(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 80 | Bullish Progressive Structure | 3 bougies | 3 | B B B | `High(N-1) > High(N-2) AND High(N) > High(N-1) AND Low(N-1) > Low(N-2) AND Low(N) > Low(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 81 | Bearish Progressive Structure | 3 bougies | 3 | B B B | `High(N-1) < High(N-2) AND High(N) < High(N-1) AND Low(N-1) < Low(N-2) AND Low(N) < Low(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 82 | Bullish Displacement | 3 bougies | 3 | B B ↑ | `Body(N) >= Range(N) * 70 % AND Body(N) >= Body(N-1) * 150 % AND Body(N) >= Body(N-2) * 150 % AND Close(N) > Max(High(N-1), High(N-2))` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 83 | Bearish Displacement | 3 bougies | 3 | B B ↓ | `Body(N) >= Range(N) * 70 % AND Body(N) >= Body(N-1) * 150 % AND Body(N) >= Body(N-2) * 150 % AND Close(N) < Min(Low(N-1), Low(N-2))` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 84 | Rising Three Methods | 5 bougies | 5 | ↑ ↓ ↓ ↓ ↑ | `Body(N-4) >= Range(N-4) * 60 % AND Body(N) >= Range(N) * 60 % AND High(N-3) <= High(N-4) AND High(N-2) <= High(N-4) AND High(N-1) <= High(N-4) AND Low(N-3) >= Low(N-4) AND Low(N-2) >= Low(N-4) AND Low(N-1) >= Low(N-4) AND Body(N-3) <= Body(N-4) * 50 % AND Body(N-2) <= Body(N-4) * 50 % AND Body(N-1) <= Body(N-4) * 50 % AND Close(N-2) < Close(N-3) AND Close(N-1) < Close(N-2) AND Close(N) > Close(N-4)` | Oui | Oui | Vrai | Oui | CONFORME | Ordre des comparaisons ajusté sans changement de logique. |
| 85 | Falling Three Methods | 5 bougies | 5 | ↓ ↑ ↑ ↑ ↓ | `Body(N-4) >= Range(N-4) * 60 % AND Body(N) >= Range(N) * 60 % AND High(N-3) <= High(N-4) AND High(N-2) <= High(N-4) AND High(N-1) <= High(N-4) AND Low(N-3) >= Low(N-4) AND Low(N-2) >= Low(N-4) AND Low(N-1) >= Low(N-4) AND Body(N-3) <= Body(N-4) * 50 % AND Body(N-2) <= Body(N-4) * 50 % AND Body(N-1) <= Body(N-4) * 50 % AND Close(N-2) > Close(N-3) AND Close(N-1) > Close(N-2) AND Close(N) < Close(N-4)` | Oui | Oui | Vrai | Oui | CONFORME | Ordre des comparaisons ajusté sans changement de logique. |
| 86 | Swing High — Fractale à cinq bougies | 5 bougies | 5 | B B B B B | `High(N-2) > High(N-4) AND High(N-2) > High(N-3) AND High(N-2) > High(N-1) AND High(N-2) > High(N)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 87 | Swing Low — Fractale à cinq bougies | 5 bougies | 5 | B B B B B | `Low(N-2) < Low(N-4) AND Low(N-2) < Low(N-3) AND Low(N-2) < Low(N-1) AND Low(N-2) < Low(N)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 88 | NR4 — Narrow Range 4 | 4 bougies | 4 | B B B B | `Range(N) < Range(N-1) AND Range(N) < Range(N-2) AND Range(N) < Range(N-3)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 89 | NR7 — Narrow Range 7 | 7 bougies | 7 | B B B B B B B | `Range(N) < Range(N-1) AND Range(N) < Range(N-2) AND Range(N) < Range(N-3) AND Range(N) < Range(N-4) AND Range(N) < Range(N-5) AND Range(N) < Range(N-6)` | Oui | Oui | Vrai | Oui | CONFORME | Réduction proportionnelle de N de 15 %, six autres ranges inchangés. |
| 90 | WR4 — Wide Range 4 | 4 bougies | 4 | B B B B | `Range(N) > Range(N-1) AND Range(N) > Range(N-2) AND Range(N) > Range(N-3)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 91 | WR7 — Wide Range 7 | 7 bougies | 7 | B B B B B B B | `Range(N) > Range(N-1) AND Range(N) > Range(N-2) AND Range(N) > Range(N-3) AND Range(N) > Range(N-4) AND Range(N) > Range(N-5) AND Range(N) > Range(N-6)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 92 | Range Compression | 4 bougies | 4 | B B B B | `Range(N-2) < Range(N-3) AND Range(N-1) < Range(N-2) AND Range(N) < Range(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 93 | Range Expansion | 4 bougies | 4 | B B B B | `Range(N-2) > Range(N-3) AND Range(N-1) > Range(N-2) AND Range(N) > Range(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 94 | Bullish Consolidation Breakout | 4 bougies | 4 | B B B ↑ | `High(N-2) <= High(N-3) AND Low(N-2) >= Low(N-3) AND High(N-1) <= High(N-3) AND Low(N-1) >= Low(N-3) AND Close(N) > High(N-3)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 95 | Bearish Consolidation Breakout | 4 bougies | 4 | B B B ↓ | `High(N-2) <= High(N-3) AND Low(N-2) >= Low(N-3) AND High(N-1) <= High(N-3) AND Low(N-1) >= Low(N-3) AND Close(N) < Low(N-3)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 97 | Equal Highs | ICT · SMC | 2 | B B | `Abs(High(N) - High(N-1)) <= Max(Range(N), Range(N-1)) * 5 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 97 | Equal Highs — N et N-2 | ICT · SMC | 3 | B B B | `Abs(High(N) - High(N-2)) <= Max(Range(N), Range(N-2)) * 5 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 98 | Equal Lows | ICT · SMC | 2 | B B | `Abs(Low(N) - Low(N-1)) <= Max(Range(N), Range(N-1)) * 5 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 98 | Equal Lows — N et N-2 | ICT · SMC | 3 | B B B | `Abs(Low(N) - Low(N-2)) <= Max(Range(N), Range(N-2)) * 5 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 99 | Bullish Sweep avec confirmation | ICT · SMC | 3 | B B ↑ | `Low(N-1) < Low(N-2) AND Close(N-1) > Low(N-2) AND Close(N) > High(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | Franchissement local, sans preuve de liquidité. |
| 100 | Bearish Sweep avec confirmation | ICT · SMC | 3 | B B ↓ | `High(N-1) > High(N-2) AND Close(N-1) < High(N-2) AND Close(N) < Low(N-1)` | Oui | Oui | Vrai | Oui | CONFORME | Franchissement local, sans preuve de liquidité. |
| 101 | Bullish Swing Break — Structure locale | ICT · SMC | 4 | B B B B | `High(N-2) > High(N-3) AND High(N-2) > High(N-1) AND Close(N) > High(N-2)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 102 | Bearish Swing Break — Structure locale | ICT · SMC | 4 | B B B B | `Low(N-2) < Low(N-3) AND Low(N-2) < Low(N-1) AND Close(N) < Low(N-2)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 103 | Bullish Order Block Candidate | ICT · SMC | 4 | ↓ B ↑ B | `Body(N-1) >= Range(N-1) * 70 % AND Body(N-1) >= Body(N-3) * 150 % AND Close(N-1) > High(N-3) AND Low(N) > High(N-2)` | Oui | Oui | Vrai | Oui | CONFORME | Candidat local sans suivi du bloc. |
| 104 | Bearish Order Block Candidate | ICT · SMC | 4 | ↑ B ↓ B | `Body(N-1) >= Range(N-1) * 70 % AND Body(N-1) >= Body(N-3) * 150 % AND Close(N-1) < Low(N-3) AND High(N) < Low(N-2)` | Oui | Oui | Vrai | Oui | CONFORME | Candidat local sans suivi du bloc. |
| 106 | Corps extrêmes · OR | Validation | 1 | B | `Body(N) <= Range(N) * 5 % OR Body(N) >= Range(N) * 80 %` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 106 | Expansion et mèche longue · AND (OR) | Validation | 2 | B B | `Range(N) > Range(N-1) AND (LowerWick(N) >= Body(N) * 2 OR UpperWick(N) >= Body(N) * 2)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 106 | Exclusion Inside Bar · NOT | Validation | 2 | B B | `NOT (High(N) < High(N-1) AND Low(N) > Low(N-1))` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 106 | Corps supérieur à la moyenne | Validation | 4 | B B B B | `Body(N) > (Body(N-1) + Body(N-2) + Body(N-3)) / 3` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 106 | Comparaisons non consécutives | Validation | 8 | B B B B B B B B | `High(N-2) > High(N-7) AND Body(N-4) > Body(N-6)` | Oui | Oui | Vrai | Oui | CONFORME | — |
| 105 | Inverse FVG haussier — approximation locale | ICT · SMC | 4 | B B B B | `High(N-1) < Low(N-3) AND Close(N) > Low(N-3)` | Oui | Oui | Vrai | Oui | PARTIELLEMENT REPRÉSENTABLE | FVG baissier franchi dès la clôture suivante, sans suivi de zone. |
| 105 | Inverse FVG baissier — approximation locale | ICT · SMC | 4 | B B B B | `Low(N-1) > High(N-3) AND Close(N) < High(N-3)` | Oui | Oui | Vrai | Oui | PARTIELLEMENT REPRÉSENTABLE | FVG haussier franchi dès la clôture suivante, sans suivi de zone. |
| 105 | Balanced Price Range — approximation locale | ICT · SMC | 5 | B B B B B | `Low(N-2) > High(N-4) AND High(N) < Low(N-2) AND Max(High(N-4), High(N)) < Low(N-2)` | Oui | Oui | Vrai | Oui | PARTIELLEMENT REPRÉSENTABLE | Intersection stricte de deux FVG opposés partageant la bougie centrale, sans suivi de zone. |
| 105 | Balanced Price Range inversé — approximation locale | ICT · SMC | 5 | B B B B B | `High(N-2) < Low(N-4) AND Low(N) > High(N-2) AND Min(Low(N-4), Low(N)) > High(N-2)` | Oui | Oui | Vrai | Oui | PARTIELLEMENT REPRÉSENTABLE | Intersection stricte de deux FVG opposés partageant la bougie centrale, sans suivi de zone. |
| 105 | Volume Imbalance haussier — approximation locale | ICT · SMC | 2 | B B | `BodyLow(N) > BodyHigh(N-1) AND Low(N) <= High(N-1)` | Oui | Oui | Vrai | Oui | PARTIELLEMENT REPRÉSENTABLE | Écart entre corps avec contact des ranges, sans mesure du volume. |
| 105 | Volume Imbalance baissier — approximation locale | ICT · SMC | 2 | B B | `BodyHigh(N) < BodyLow(N-1) AND High(N) >= Low(N-1)` | Oui | Oui | Vrai | Oui | PARTIELLEMENT REPRÉSENTABLE | Écart entre corps avec contact des ranges, sans mesure du volume. |
| 105 | Swing Failure Pattern haussier — approximation locale | ICT · SMC | 4 | B B B B | `Low(N-2) < Low(N-3) AND Low(N-2) < Low(N-1) AND Low(N) < Low(N-2) AND Close(N) > Low(N-2)` | Oui | Oui | Vrai | Oui | PARTIELLEMENT REPRÉSENTABLE | Franchissement puis réintégration d’un creux à trois bougies, sans suivi ultérieur. |
| 105 | Swing Failure Pattern baissier — approximation locale | ICT · SMC | 4 | B B B B | `High(N-2) > High(N-3) AND High(N-2) > High(N-1) AND High(N) > High(N-2) AND Close(N) < High(N-2)` | Oui | Oui | Vrai | Oui | PARTIELLEMENT REPRÉSENTABLE | Franchissement puis réintégration d’un sommet à trois bougies, sans suivi ultérieur. |
| 105 | Premium — approximation locale | ICT · SMC | 2 | B B | `Range(N-1) > 0 AND Close(N) > Midpoint(N-1) AND Close(N) <= High(N-1)` | Oui | Oui | Vrai | Oui | PARTIELLEMENT REPRÉSENTABLE | Moitié supérieure du range de N-1 uniquement. |
| 105 | Discount — approximation locale | ICT · SMC | 2 | B B | `Range(N-1) > 0 AND Close(N) < Midpoint(N-1) AND Close(N) >= Low(N-1)` | Oui | Oui | Vrai | Oui | PARTIELLEMENT REPRÉSENTABLE | Moitié inférieure du range de N-1 uniquement. |

## §105 · Portée des concepts contextuels

L’analyse porte sur ce que les formules OHLC du constructeur peuvent exprimer.
Les dix variantes créées ici sont des propositions locales à horizon fixe.
Les autres concepts ne reçoivent aucun détecteur arbitraire. Dans ce tableau,
un renvoi à une section désigne un élément déjà fourni, sans créer de doublon.

| Concept | Statut | Configuration disponible et limite pour le concept complet |
|---|---|---|
| Break of Structure | PARTIELLEMENT REPRÉSENTABLE | §§101–102, cassure d’un pivot à trois bougies. Pas de sélection du dernier pivot structurel actif. |
| Market Structure Shift | PARTIELLEMENT REPRÉSENTABLE | §§82–83 et 101–102, déplacement et cassure séparés. Pas d’état de tendance antérieur ni de pivot protégé. |
| Change of Character | PARTIELLEMENT REPRÉSENTABLE | §§80–81 et 101–102, séquences locales. Pas de changement de régime persistant. |
| Order Block | PARTIELLEMENT REPRÉSENTABLE | §§103–104, candidats uniquement. La zone n’est pas mémorisée jusqu’au retour du prix. |
| Breaker Block | NON REPRÉSENTABLE | Origine, invalidation puis retest du même bloc à des dates variables. |
| Mitigation Block | NON REPRÉSENTABLE | Suivi d’une zone active et de ses visites antérieures. |
| Inverse Fair Value Gap | PARTIELLEMENT REPRÉSENTABLE | Deux variantes créées. Franchissement immédiat uniquement, sans inversion différée ni suivi du retest. |
| Balanced Price Range | PARTIELLEMENT REPRÉSENTABLE | Deux variantes créées. Intersection de deux gaps opposés partageant une bougie. Pas de recherche de zones éloignées encore actives. |
| Liquidity Void | PARTIELLEMENT REPRÉSENTABLE | §§69–72 et 82–83, gaps ou déplacements locaux. Absence de mesure des échanges par niveau de prix. |
| Volume Imbalance | PARTIELLEMENT REPRÉSENTABLE | Deux variantes de géométrie des corps. Aucune mesure de volume ou de flux exécuté. |
| Rejection Block | PARTIELLEMENT REPRÉSENTABLE | §§13–18 et 31–32, mèches uniquement. Pas de suivi d’une zone de rejet. |
| Swing Failure Pattern | PARTIELLEMENT REPRÉSENTABLE | Deux variantes créées sur un pivot confirmé à trois bougies, sans sélection historique dynamique. |
| Turtle Soup | PARTIELLEMENT REPRÉSENTABLE | §§53–54 et 99–100, réintégration à horizon fixe. Période, ancienneté et critères de réentrée non spécifiés. |
| Judas Swing | NON REPRÉSENTABLE | Horaires et bornes de session inaccessibles aux expressions. |
| Premium et Discount | PARTIELLEMENT REPRÉSENTABLE | Deux variantes créées avec N−1 comme range imposé. Pas de sélection des deux bornes structurelles. |
| OTE | PARTIELLEMENT REPRÉSENTABLE | Interpolation possible entre deux niveaux fixes. Ancrages de l’impulsion et bornes du retracement non spécifiés. |
| SMT Divergence | NON REPRÉSENTABLE | Seconde série synchronisée et comparaison entre instruments indisponibles. |
| Power of Three | NON REPRÉSENTABLE | Absence de découpage en phases liées à une session et de mémoire des phases. |
| Accumulation, Manipulation, Distribution | NON REPRÉSENTABLE | Les durées variables et la validation séquentielle des trois phases exigent un état. |

### Limites par priorité

Chaque concept est compté une seule fois selon sa limite principale.

| Priorité | Domaine | Nombre concerné | Limite principale |
|---|---|---:|---|
| 1 | Constructeur | 9 concepts | Pivots, régime et bornes dynamiques pour BOS, MSS, CHoCH, Swing Failure, Turtle Soup, Premium et Discount, OTE et suivi des phases pour Power of Three et AMD. |
| 1 | Constructeur | 6 concepts | Conservation et invalidation des zones pour Order, Breaker, Mitigation et Rejection Blocks, Inverse FVG et Balanced Price Range. |
| 1 | Données | 4 concepts | Flux par prix, volume, session ou second instrument pour Liquidity Void, Volume Imbalance, Judas Swing et SMT. |
| 2 | Résolution | 2 configurations | La première disposition des 14 conditions des §§84–85 réduisait fortement le dernier corps. Réordonner les mêmes feuilles AND a suffi. |
| 2 | Visibilité | 4 configurations | Aux §§10–11 et 20–21, certaines dimensions non nulles sont inférieures à un pixel à 100 %. |
| 3 | Persistance | 118 configurations | Le champ de description appartient à l’entrée de bibliothèque. Le constructeur efface cette description initiale à la réécriture du pattern. Les expressions restent éditables et ce tableau conserve la définition livrée. |

## Contrôle des mouvements Delta · §109

Pour chaque bougie, le quadruplet indique dans l’ordre la variation du bas du corps, de la taille du corps, de la mèche haute et de la mèche basse en unités de prix. Les bougies sont ordonnées de la plus ancienne à N. Le signe « = » indique une géométrie inchangée. Un premier nombre non nul suivi de trois zéros indique une translation pure.

Les écarts sont calculés depuis la référence du constructeur après application des directions. Les variations décrivent la solution trouvée et permettent de contrôler les dimensions préservées. Elles ne démontrent pas que la solution soit l’unique optimum. La dernière colonne concerne exclusivement l’essai sur une copie avec la première condition inversée.

| § | Pattern | ΔY, Δcorps, Δhaute, Δbasse | Recalcul sur copie |
|---|---|---|---|
| 7 | Doji | `(0, -8.4211, 0, 0)` | Vrai |
| 8 | Perfect Doji | `(0, -10, 0, 0)` | Vrai |
| 9 | Long-Legged Doji | `(0, -8.4211, 0, 0)` | Vrai |
| 10 | Dragonfly Doji | `(0.001, -9.167, -14.167, 0)` | Vrai |
| 11 | Gravestone Doji | `(0, -9.1667, 0, -14.1667)` | Vrai |
| 12 | Four Price Doji | `(0, -10, -15, -15)` | Contradiction |
| 13 | Hammer / Lower Pin Bar | `(0, 0, -11.6667, 5)` | Vrai |
| 14 | Inverted Hammer / Upper Pin Bar | `(0, 0, 5, -11.6667)` | Vrai |
| 15 | Bullish Hammer | `(0, 0, -11.6667, 5)` | Contradiction |
| 16 | Bearish Hammer | `(0, 0, -11.6667, 5)` | Contradiction |
| 17 | Bullish Upper Pin Bar | `(0, 0, 5, -11.6667)` | Contradiction |
| 18 | Bearish Upper Pin Bar | `(0, 0, 5, -11.6667)` | Contradiction |
| 19 | Spinning Top | = | Vrai |
| 20 | Bullish Marubozu | `(0, 0, -14.445, -14.445)` | Contradiction |
| 21 | Bearish Marubozu | `(0, 0, -14.445, -14.445)` | Contradiction |
| 22 | Perfect Bullish Marubozu | `(0, 0, -15, -15)` | Vrai |
| 23 | Perfect Bearish Marubozu | `(0, 0, -15, -15)` | Vrai |
| 24 | Bullish Opening Marubozu | `(0, 25, 0, -15)` | Vrai |
| 25 | Bearish Opening Marubozu | `(0, 25, -15, 0)` | Vrai |
| 26 | Bullish Closing Marubozu | `(0, 25, -15, 0)` | Vrai |
| 27 | Bearish Closing Marubozu | `(0, 25, 0, -15)` | Vrai |
| 28 | Bullish Momentum Candle | `(0, 60, 0, 0)` | Vrai |
| 29 | Bearish Momentum Candle | `(0, 60, 0, 0)` | Vrai |
| 30 | Indecision Candle | = | Vrai |
| 31 | Long Upper Wick | `(0, 0, 22.5, 0)` | Vrai |
| 32 | Long Lower Wick | `(0, 0, 0, 22.5)` | Vrai |
| 33 | Bullish Engulfing | = → `(-12, 6, 0, 0)` | Vrai |
| 34 | Bearish Engulfing | = → `(6, 6, 0, 0)` | Vrai |
| 35 | Inside Bar | `(-1.5, 3, 4.5, 4.5)` → = | Vrai |
| 36 | Outside Bar | = → `(-1.5, 3, 4.5, 4.5)` | Vrai |
| 37 | Bullish Outside Bar | = → `(-13.5, 3, 4.5, 4.5)` | Vrai |
| 38 | Bearish Outside Bar | = → `(10.5, 3, 4.5, 4.5)` | Vrai |
| 39 | Bullish Harami | `(0, 10, 0, 0)` → `(-2.125, 0, 0, 0)` | Vrai |
| 40 | Bearish Harami | `(-5, 10, 0, 0)` → `(7.125, 0, 0, 0)` | Vrai |
| 41 | Bullish Harami Cross | `(-1.7895, 3.5789, 0, 0)` → `(4.2105, -8.4211, 0, 0)` | Vrai |
| 42 | Bearish Harami Cross | `(-1.7895, 3.5789, 0, 0)` → `(4.2105, -8.4211, 0, 0)` | Vrai |
| 43 | Tweezer Bottom | = → `(-10, 0, 0, 0)` | Vrai |
| 44 | Tweezer Top | = → `(10, 0, 0, 0)` | Vrai |
| 45 | Piercing Line | `(0, 14, 0, 0)` → `(-33, 29, 0, 0)` | Vrai |
| 45 | Piercing Line — marché continu | `(0, 14, 0, 0)` → `(-12, 8, 0, 0)` | Vrai |
| 46 | Dark Cloud Cover | `(-7, 14, 0, 0)` → `(11, 29, 0, 0)` | Vrai |
| 46 | Dark Cloud Cover — marché continu | `(-7, 14, 0, 0)` → `(11, 8, 0, 0)` | Vrai |
| 47 | Bullish Counterattack | `(0, 35, 0, 0)` → `(-53.25, 35, 0, 0)` | Vrai |
| 48 | Bearish Counterattack | `(-17.5, 35, 0, 0)` → `(35.75, 35, 0, 0)` | Vrai |
| 49 | Bullish Kicker | `(-58.5, 60, 0, 0)` → `(0, 60, 0, 0)` | Vrai |
| 50 | Bearish Kicker | `(28.5, 60, 0, 0)` → `(-30, 60, 0, 0)` | Vrai |
| 51 | Bullish Gap | = → `(46, 0, 0, 0)` | Vrai |
| 52 | Bearish Gap | = → `(-46, 0, 0, 0)` | Vrai |
| 53 | Bullish Liquidity Sweep | = → `(-6, 0, 0, 0)` | Vrai |
| 54 | Bearish Liquidity Sweep | = → `(6, 0, 0, 0)` | Vrai |
| 55 | Bullish Breakout | = → `(21, 0, 0, 0)` | Vrai |
| 56 | Bearish Breakout | = → `(-31, 0, 0, 0)` | Vrai |
| 57 | Higher High / Higher Low | = → `(6, 0, 0, 0)` | Vrai |
| 58 | Lower High / Lower Low | = → `(-6, 0, 0, 0)` | Vrai |
| 59 | Morning Star | `(0, 35, 0, 0)` → = → `(0, 35, 0, 0)` | Vrai |
| 59 | Morning Star — classique | `(0, 35, 0, 0)` → `(-16, 0, 0, 0)` → `(-12, 35, 0, 0)` | Vrai |
| 60 | Evening Star | `(-17.5, 35, 0, 0)` → `(11, 0, 0, 0)` → `(0, 35, 0, 0)` | Vrai |
| 60 | Evening Star — classique | `(-29.5, 35, 0, 0)` → `(21.5, 0, 0, 0)` → `(-17.5, 35, 0, 0)` | Vrai |
| 61 | Morning Doji Star | `(0, 35, 0, 0)` → `(4.2105, -8.4211, 0, 0)` → `(0, 35, 0, 0)` | Vrai |
| 62 | Evening Doji Star | `(-17.5, 35, 0, 0)` → `(11, -8.4211, 0, 0)` → `(0, 35, 0, 0)` | Vrai |
| 63 | Three White Soldiers | `(0, 26, -6, 0)` → `(-6, 26, -6, 0)` → `(0, 26, -6, 0)` | Vrai |
| 64 | Three Black Crows | `(-6, 26, 0, -6)` → `(0, 26, 0, -6)` → `(-10, 26, 0, -6)` | Vrai |
| 65 | Three Inside Up | `(0, 12, 0, 0)` → `(-6, 0, 0, 0)` → = | Vrai |
| 66 | Three Inside Down | `(-6, 12, 0, 0)` → `(12, 0, 0, 0)` → = | Vrai |
| 67 | Three Outside Up | = → `(-12, 6, 0, 0)` → = | Vrai |
| 68 | Three Outside Down | = → `(6, 6, 0, 0)` → = | Vrai |
| 69 | Bullish Fair Value Gap | = → = → `(46, 0, 0, 0)` | Vrai |
| 70 | Bearish Fair Value Gap | = → = → `(-46, 0, 0, 0)` | Vrai |
| 71 | Bullish Fair Value Gap avec Displacement | = → `(0, 60, 0, 0)` → `(28.5, 0, 0, 0)` | Vrai |
| 72 | Bearish Fair Value Gap avec Displacement | = → `(0, 60, 0, 0)` → `(-28.5, 0, 0, 0)` | Vrai |
| 73 | Swing High — Fractale à trois bougies | = → `(6, 0, 0, 0)` → = | Vrai |
| 74 | Swing Low — Fractale à trois bougies | = → `(-6, 0, 0, 0)` → = | Vrai |
| 75 | Bullish Abandoned Baby | = → `(-37.5789, -8.4211, 0, 0)` → = | Vrai |
| 76 | Bearish Abandoned Baby | = → `(46, -8.421, 0.001, 0)` → = | Vrai |
| 77 | Bullish Fakey | `(0, 3, 4.5, 4.5)` → `(1.5, 0, 0, 0)` → `(-4.5, 0, 0, 0)` | Vrai |
| 78 | Bearish Fakey | `(-1.5, 3, 4.5, 4.5)` → = → `(6, 0, 0, 0)` | Vrai |
| 79 | Double Inside Bar | `(-3, 6, 9, 9)` → `(-1.5, 3, 4.5, 4.5)` → = | Vrai |
| 80 | Bullish Progressive Structure | `(-6, 0, 0, 0)` → = → `(6, 0, 0, 0)` | Vrai |
| 81 | Bearish Progressive Structure | `(6, 0, 0, 0)` → = → `(-6, 0, 0, 0)` | Vrai |
| 82 | Bullish Displacement | = → = → `(0, 60, 0, 0)` | Vrai |
| 83 | Bearish Displacement | = → = → `(-30, 60, 0, 0)` | Vrai |
| 84 | Rising Three Methods | `(-30, 35, 0, 0)` → = → = → `(6, 0, 0, 0)` → `(0, 35, 0, 0)` | Vrai |
| 85 | Falling Three Methods | `(1, 35, 0, 0)` → = → = → = → `(-29, 35, 0, 0)` | Vrai |
| 86 | Swing High — Fractale à cinq bougies | = → = → `(6, 0, 0, 0)` → = → = | Vrai |
| 87 | Swing Low — Fractale à cinq bougies | = → = → `(-6, 0, 0, 0)` → = → = | Vrai |
| 88 | NR4 — Narrow Range 4 | `(0, 1.5, 2.25, 2.25)` → `(0, 1.5, 2.25, 2.25)` → `(0, 1.5, 2.25, 2.25)` → = | Vrai |
| 89 | NR7 — Narrow Range 7 | = → = → = → = → = → = → `(3, -1.5, -2.25, -2.25)` | Vrai |
| 90 | WR4 — Wide Range 4 | = → = → = → `(-3, 1.5, 2.25, 2.25)` | Vrai |
| 91 | WR7 — Wide Range 7 | = → = → = → = → = → = → `(-3, 1.5, 2.25, 2.25)` | Vrai |
| 92 | Range Compression | `(0, 4.5, 6.75, 6.75)` → `(0, 3, 4.5, 4.5)` → `(0, 1.5, 2.25, 2.25)` → = | Vrai |
| 93 | Range Expansion | = → `(0, 1.5, 2.25, 2.25)` → `(0, 3, 4.5, 4.5)` → `(0, 4.5, 6.75, 6.75)` | Vrai |
| 94 | Bullish Consolidation Breakout | = → = → = → `(9, 0, 0, 0)` | Vrai |
| 95 | Bearish Consolidation Breakout | = → = → = → `(-9, 0, 0, 0)` | Vrai |
| 97 | Equal Highs | = → = | Vrai |
| 97 | Equal Highs — N et N-2 | = → = → = | Vrai |
| 98 | Equal Lows | = → = | Vrai |
| 98 | Equal Lows — N et N-2 | = → = → = | Vrai |
| 99 | Bullish Sweep avec confirmation | = → `(-9, 0, 0, 0)` → = | Vrai |
| 100 | Bearish Sweep avec confirmation | = → `(9, 0, 0, 0)` → = | Vrai |
| 101 | Bullish Swing Break — Structure locale | = → `(6, 0, 0, 0)` → = → `(27, 0, 0, 0)` | Vrai |
| 102 | Bearish Swing Break — Structure locale | = → `(-6, 0, 0, 0)` → = → `(-37, 0, 0, 0)` | Vrai |
| 103 | Bullish Order Block Candidate | = → = → `(0, 60, 0, 0)` → `(28.5, 0, 0, 0)` | Vrai |
| 104 | Bearish Order Block Candidate | = → = → `(-3.5, 60, 0, 0)` → `(-28.5, 0, 0, 0)` | Vrai |
| 106 | Corps extrêmes · OR | `(0, -8.4211, 0, 0)` | Vrai |
| 106 | Expansion et mèche longue · AND (OR) | = → `(0, 0, 5, 1)` | Vrai |
| 106 | Exclusion Inside Bar · NOT | = → = | Vrai |
| 106 | Corps supérieur à la moyenne | = → = → = → `(0, 6, 0, 0)` | Vrai |
| 106 | Comparaisons non consécutives | = → = → = → `(0, 6, 0, 0)` → = → `(6, 0, 0, 0)` → = → = | Vrai |
| 105 | Inverse FVG haussier — approximation locale | = → = → `(-40.0625, -2.375, -3.5625, -3.5625)` → = | Vrai |
| 105 | Inverse FVG baissier — approximation locale | = → = → `(42.4375, -2.375, -3.5625, -3.5625)` → = | Vrai |
| 105 | Balanced Price Range — approximation locale | = → = → `(46, 0, 0, 0)` → = → = | Contradiction |
| 105 | Balanced Price Range inversé — approximation locale | = → = → `(-46, 0, 0, 0)` → = → = | Contradiction |
| 105 | Volume Imbalance haussier — approximation locale | = → `(16, 0, 0, 0)` | Vrai |
| 105 | Volume Imbalance baissier — approximation locale | = → `(-16, 0, 0, 0)` | Vrai |
| 105 | Swing Failure Pattern haussier — approximation locale | = → `(-6, 0, 0, 0)` → = → `(-12, 0, 0, 0)` | Vrai |
| 105 | Swing Failure Pattern baissier — approximation locale | = → `(6, 0, 0, 0)` → = → `(12, 0, 0, 0)` | Vrai |
| 105 | Premium — approximation locale | = → `(1, 0, 0, 0)` | Contradiction |
| 105 | Discount — approximation locale | `(11, 0, 0, 0)` → = | Contradiction |
