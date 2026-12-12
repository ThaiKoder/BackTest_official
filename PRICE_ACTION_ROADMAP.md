# Roadmap du moteur Price Action

## Audit initial

État observé avant l'implémentation :

- `BacktestApp` lit déjà les bougies OHLCV fixed-point, gère les timeframes, le
  replay sans look-ahead et rend plusieurs indicateurs via `IGraphIndicator` ;
- `IGraphIndicator` réunit alimentation, état de calcul et rendu Avalonia. Il
  reste compatible, mais ne constitue pas le contrat du nouveau moteur car il
  impose une dépendance graphique ;
- `ChartIndicatorCatalog` est le catalogue de l'interface, pas un registre de
  calculs composables ;
- `StrategyBuilder` fournit déjà un arbre logique limité à OHLCV. Il pourra être
  adapté au graphe Price Action lors de la phase 13, sans dupliquer son UI ;
- `DatasetTool` possède l'import, l'agrégation et les données de base. Aucun
  calendrier de marché générique n'a été identifié : les sessions
  actuelles sont configurées dans le catalogue graphique. Aucun changement de
  format ni nouveau flux MBO/MBP-10 n'est nécessaire ;
- `MarketData.Core` est la dépendance directe commune adaptée aux contrats et
  calculs purs, indépendants d'Avalonia et des fichiers.

## Architecture cible et dépendances

```text
OHLCV / replay existants
        |
MarketData.Core.PriceAction (contrats, opérateurs, graphe)
        |
indicateurs atomiques -> séquences/états -> composites
        |                                      |
adaptateur IGraphIndicator                constructeur UI
        \---------------- rendu existant ------/
```

Les phases 2 à 10 dépendent du socle de la phase 1. La phase 11 dépend des
événements produits par ces phases. Les composites (12), le constructeur (13)
et le rendu (14) dépendent respectivement de 11, 12 et des sorties géométriques.
Les travaux de performance (15) et de compatibilité backtest (16) accompagnent
chaque phase et possèdent une validation finale dédiée.

## Fichiers du socle

Créés dans `MarketData.Core/PriceAction` :

- `DomainValues.cs` : contrats de valeurs métier et état de confirmation ;
- `IndicatorContracts.cs` : métadonnées, cycle de vie, affichage facultatif et
  registre de fabriques ;
- `IndicatorParameters.cs` : paramètres universels validés et sérialisables ;
- `MeasurementConverter.cs` : conversions centralisées utilisant le tick réel ;
- `MathematicalOperators.cs`, `ComparisonOperators.cs` et
  `TemporalOperators.cs` : opérateurs purs ;
- `IndicatorGraph.cs` : typage des connexions, détection des cycles,
  ordonnancement et mutualisation.

Les tests associés sont sous
`TestUnit_DatasetTool/MarketData.Core/PriceAction`. `ARCHITECTURE.md`,
`DEVELOPMENT.md` et `TESTING.md` décrivent ces contrats. Aucun composant Avalonia,
format binaire ou indicateur existant n'est modifié.

## Suivi des phases

| Phase | Statut | Tâches et critères de validation | Dépendances |
|---|---|---|---|
| 1 — Socle commun | DONE | Contrats explicites, métadonnées et cycle de vie ; paramètres validés/sérialisables ; conversions d'unités ; opérateurs mathématiques, comparatifs, logiques et temporels ; registre ; graphe typé ; cycles rejetés ; historique/incrémental ; mutualisation stricte ; tests ciblés validés. | Aucune |
| 2 — Bougies atomiques | DONE | Les 16 sorties sont calculées ensemble par `CandleMetricsIndicator` pour éviter toute duplication ; true range incrémental sans futur ; ratios nuls explicitement invalides ; corps/amplitude et relations d'intervalles testés. Les patterns restent des compositions de ces sorties à créer en phase 12. | 1 |
| 3 — Extrema et pivots | DONE | Extrema glissants configurables avec indexes absolus et mémoire bornée ; pivots locaux confirmés après les barres droites ; plateaux Reject/First/Last ; moteur commun ZigZag/Directional Change avec segment provisoire ; seuil ticks/points/% ; caractéristiques et force explicite ; sélections et relations HH/HL/LH/LL/égaux ; composition Double/Triple extrema et invariance par préfixe testées. | 1, 2 |
| 4 — Mouvements | DONE | Les 14 sorties de mouvement sont centralisées et composables ; chemin explicitement construit sur les clôtures ; vitesse/accélération en secondes, minutes ou barres ; efficacité et ratios invalides explicitement ; retracement opposé vérifié ; similarité pondérée configurable ; compositions impulsion/correction testées. | 1, 3 |
| 5 — Volatilité | DONE | Onze sorties incrémentales à mémoire bornée ; range/true range/returns ; référence moyenne ou médiane ; unités points/ticks/% ; lissage SMA/EMA optionnel ; valeur courante exclue par défaut ; percentiles, z-score, dispersion, compression et expansion testés, avec valeurs indéfinies explicites. | 1, 2 |
| 6 — Temps et sessions | DONE | Périodes fixes/jour/semaine/mois et précédentes terminées ; sessions Custom/RTH/ETH, overnight et jours actifs ; calendrier injectable avec jours fériés et horaires écourtés ; fuseaux IANA/Windows et DST 23/25 h ; niveaux évolutifs distingués des périodes terminées ; indicateurs composables testés. | 1 |
| 7 — Niveaux et zones | DONE | Générateurs depuis points/pivots/périodes/mouvements/bougies/valeurs manuelles ; intervalles psychologiques ; zones centre-largeur ; clustering déterministe avec moyenne/médiane/pondérée/mode, ancienneté et largeur maximale ; métriques spatiales et composants du graphe testés ; comptes de contacts/franchissements/rejets, dernier contact et réaction dérivés des événements génériques. | 3, 4, 6, 9 |
| 8 — Géométrie | DONE | Droites à deux points et régression linéaire sur origine/échelle normalisées ; projection, distance, pente, erreur, contacts et violations ; parallélisme, convergence/divergence, intersection et canaux ordonnés ; régression quadratique, courbure, sommet et erreur ; normalisation temps/prix, rééchantillonnage, distance euclidienne et symétries ; composants du graphe testés, sans ML. | 1, 3, 4 |
| 9 — Interactions | DONE | Interface commune pour niveau/zone/droite/courbe ; source, tolérance, direction, profondeur, distance, clôtures, durées et confirmation configurables ; contacts, approche/éloignement, franchissements mèche/clôture, entrée/sortie, retour/réintégration, rejet et persistance ; profondeur, excursion et temps intérieur/extérieur ; événements uniques hors mode de contacts consécutifs explicite ; composants du graphe et synthèses de niveaux testés. | 1, 7, 8 |
| 10 — Gaps | DONE | Gaps d'ouverture et d'amplitude distingués dans les deux directions ; seuil minimal ; zones et identifiants persistants ; taille, âge, pénétration maximale, reste, date/durée de comblement et état actif/comblé ; ratio monotone borné à 0–100 % sans supposer la négociation des prix intermédiaires ; sorties typées composables avec zones/interactions et équivalence historique/incrémentale testée. | 2, 7, 9 |
| 11 — Séquences et états | DONE | Étapes ordonnées nommées, consécutives ou non, facultatives et répétables ; distances et délais ; références conservées ; instances et définitions simultanées isolées ; états searching/forming/pending_confirmation/confirmed/invalidated/expired ; formation, confirmation, invalidation et expiration explicites ; priorité terminale configurable ; déduplication, reset, identifiants déterministes et horodatages jamais antidatés ; indicateur de graphe et scénarios chevauchants testés. | 1, 3, 9, 10 |
| 12 — Composites | DONE | Catalogue déclaratif versionné de plus de cent presets couvrant structure, mouvements/régimes, chandeliers, figures et réactions ; critères documentés ; sorties atomiques et moteur de séquences réutilisés ; variantes directionnelles créées par familles de symétrie ; seuils nommés, bornés et surchargeables ; plusieurs définitions par concept ; registre extensible et indicateur générique testés. | 2–11 |
| 13 — Constructeur | DONE | Studio étendu en constructeur par nœuds/blocs : catalogues atomique, opérateurs sûrs et composites ; recherche, duplication, activation, paramètres typés, connexions de ports, groupes logiques et séquences composables ; validation des types, entrées, doublons et cycles ; preview du runtime ; sauvegarde de session et import/export JSON de schéma 1 avec références/conditions/sorties, sans exécution arbitraire ; runtime incrémental branché avant le rendu et publication testée de HH confirmé. | 1, 11, 12 |
| 14 — Affichage | DONE | Réadaptée après la phase 13 : choix explicite de toute sortie, treize rendus, longueur en barres, limite historique, extensions de zones, conversion des bougies/points/pivots/segments/niveaux/zones/gaps/lignes/courbes/cibles/événements/séquences/patterns ; zones session et gap présélectionnées, identités stables mises à jour sans empilement ; visibilité toujours indépendante du calcul et tests UI/runtime. | 7–13 |
| 15 — Performances | DONE | Graphe incrémental et mutualisé ; connexions entrantes et configurations indexées ; catalogue mis en cache ; fenêtre du pivot local, événements et objets de rendu bornés ; 20 000 mises à jour mesurées sous 10 s avec rétention configurée ; correction gérée par reset/rejeu sans état résiduel. | Toutes |
| 16 — Tests/backtesting | DONE | 512 tests : séries synthétiques, historique/incrémental, invariance par préfixe, replay déterministe, correction de données, sessions avec fuseaux/DST, cycle de vie des gaps, UI constructeur/affichage, JSON sûr et tests de charge bornés ; compilation complète sans avertissement. | Toutes |

## Règles de passage d'une phase

Une tâche passe à `DONE` uniquement si son contrat, son implémentation, ses tests
ciblés et la non-régression des dépendances sont validés. Un blocage doit préciser
la cause, les fichiers et la décision attendue dans cette roadmap. Les indicateurs
Price Action initiaux restent exclusivement fondés sur le prix et le temps ; les
flux volume, Order Flow, ICT et SMC ne seront raccordés qu'après ce périmètre.

## Extension du Studio — séquence de bougies conditionnelles

La phase graphique 1 est intégrée au constructeur existant : preset enregistré,
séquence `N - X` à `N`, OHLC de prévisualisation, échelle commune, modes Both /
Bullish / Bearish, hit testing local, menu de paramètres, persistance de schéma 3
et Undo/Redo. Elle ne contient volontairement ni éditeur mathématique, ni solveur
de contraintes, ni détection historique. Ces capacités restent des phases
ultérieures et devront compiler vers le graphe et les opérateurs déjà présents.

La fondation de la phase 2 ajoute les presets numériques nommés comme simples
sorties du graphe existant et permet aux métriques OHLC de consommer une bougie
explicitement sélectionnée. Les expressions restent structurées par les nœuds
et connexions typés ; aucun parser ou moteur parallèle n'est introduit.
