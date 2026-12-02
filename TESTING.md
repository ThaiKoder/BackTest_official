# Tests automatisés

## Principes

La suite xUnit doit être rapide, déterministe et exécutable depuis un clone sans
dataset privé. Chaque test vérifie un comportement observable ou un invariant
métier précis. Ne pas conserver un test sans assertion utile, un test qui
réimplémente l'algorithme de production, ni plusieurs tests qui répètent
exactement le même parcours.

Pour une nouvelle fonctionnalité, couvrir au minimum le cas nominal, les limites
pertinentes, les entrées invalides et la récupération après erreur. Une
correction de bug doit recevoir un test de non-régression qui échoue sans la
correction. Les fichiers, dates, heures et données de marché utilisés par les
tests doivent être synthétiques et maîtrisés.

## Outils et organisation

- Projet : `TestUnit_DatasetTool/DatasetToolTest.csproj`.
- Framework : xUnit 2.5.3 avec `Microsoft.NET.Test.Sdk` 17.8.0.
- Couverture : `coverlet.collector` 6.0.0, format Cobertura.
- `TestInfrastructure/TemporaryBinaryDataset.cs` crée des fichiers binaires
  isolés dans le répertoire temporaire du système et les supprime après chaque
  test.
- Les membres `internal` de `DatasetTool` et `BacktestApp` sont accessibles au
  projet de tests via `InternalsVisibleTo`.

La suite ne dépend pas de `data/bin`, d'un réseau, d'une base de données, d'une
horloge locale ou d'un ordre d'énumération du système de fichiers.

## Matrice de couverture fonctionnelle

| Périmètre | État | Garantie actuelle | Manque principal |
| --- | --- | --- | --- |
| Lecture binaire et mémoire mappée | Couvert | Formats, champs, bornes, corruption, 50 cycles ouverture/navigation/libération puis suppression des fichiers | Pas de mesure par profileur natif ni d'accès concurrent |
| `CandleIndex` / `FileIndex` `Next` et `Previous` | Couvert | Bornes, deltas, curseurs invalides et parcours multi-fichiers dans les deux sens | — |
| Absence de doublons | Couvert | Unicité globale des timestamps, ordre exact et égalité de tous les champs OHLCV/symbole, jusqu’à 21 000 candles autour d’un `Jump` | — |
| Ring buffer de `CandleChartControl.Sequence` | Couvert | Wrap-around, capacité, ordre logique et conservation de tous les champs | — |
| Continuité entre fichiers pendant la navigation | Couvert | Trois fichiers, passages de toutes les frontières dans les deux sens, y compris après `Jump`, absence de perte et de doublon | — |
| `ContinuityChecker` | Couvert | Rapport métier, continuité inter-fichiers/inter-jours, ruptures, symboles et limites | — |
| Fonctionnalités métier directes | Couvert | Conversion, validation, index, sessions, FVG, liquidité, Silver Bullet et navigation | Les futures fonctionnalités doivent ajouter leurs scénarios |
| Appels publics `LoadNext()` / `LoadPrevious()` | Couvert | Aller-retour et restauration exacte de la fenêtre initiale | — |
| Gestionnaires de navigation | Couvert | Fenêtre Avalonia headless, vrais boutons XAML `Previous`, `Rewind`, `Next`, `Jump to date`, reprise bidirectionnelle sans déplacer le centre temporel ni réinitialiser zoom ou axes | — |
| Parcours UI complet | Partiel | Chargement et clics de navigation, y compris une régression de rendu découverte par le test | Pan/zoom et validation visuelle pixel par pixel |

« Couvert » signifie que les invariants listés sont automatisés ; cela ne remplace
pas un profileur mémoire natif ni une recette visuelle complète.

## Cartographie actuelle

### DatasetTool

- `BinaryTests` : lecture exacte des records de 45 octets, ordre, bornes et
  fichiers manquants/corrompus.
- `JsonToBinaryIndexTests` : extraction et validation des dates des noms,
  classement, publication atomique, annulation, lecture, corruption et recherche
  du meilleur intervalle.
- `JsonValidatorTests` : JSONL mixte, CRLF, lignes vides, dernière ligne sans
  saut, timestamps invalides, limites `UInt32` et annulation.
- `ReadCandleTests` : champs obligatoires, ordre libre, valeurs imbriquées
  inconnues, types invalides et distinction entre valeur zéro et champ absent.
- `ParseLongMaybeStringTests` : nombres texte/natifs, bornes `Int64`, overflow et
  tokens incompatibles.
- `ParseIsoToEpochNsTests` : précision nanoseconde, troncature, fuseaux et formats
  invalides.
- `ConvertJsonTests` : conversion complète, doublons, filtrage du contrat,
  rollover trimestriel, remplacement atomique, diagnostic de ligne et annulation.
- `BinaryTimeframeConverterTests` : agrégation OHLCV, trous temporels,
  multi-conversion, doublons inter-fichiers, overflow et timeframes invalides.

### BacktestApp

- `FileIndexTests` et `CandleIndexTests` : format binaire, lecture, accès hors
  limites, fenêtres avant/arrière, deltas incrémentaux et curseurs invalides.
- `SessionHighLowIndicatorTests` : bornes inclusives/exclusives, session dans la
  journée, traversée de minuit, historique précédent/dernier et reset.
- `FvgIndicatorTests` : FVG haussier/baissier, structures invalides, échelle et
  reset.
- `SilverBulletIfvgTargetIndicatorTests` : sweep, premier IFVG, retour dans la
  zone, target, priorité du stop-loss, sweep ambigu et reset.
- `LiquidityLevelsIndicatorTests` : niveaux journaliers, rotations de swings,
  échelle de prix et reset.
- `CandleChartNavigationTests` : buffer circulaire, continuité multi-fichiers,
  absence de doublon, champs complets, reprise après `Jump`, frontières dans les
  deux sens, conservation du centre/zoom et clic sans effet aux bornes. Le mode
  `Rewind` contrôle aussi la ligne verticale seule, continue, bleue et accrochée
  à la même bougie que le libellé de date X. Un test objet vérifie que le passage
  de `Standard` à `Rewind` conserve position, visibilité et bougie survolée,
  puis applique un fond bleu et un texte blanc au libellé X. Il contrôle aussi
  que le voile noir semi-transparent apparaît uniquement à droite en mode
  Rewind et reste absent en mode standard. Trois scénarios de clic vérifient le
  saut à la fin de la bougie précédente dans le même fichier, à travers une
  frontière de fichiers et l'absence de déplacement à la première bougie. Un
  test de `ChartReplayState` et les tests d'intégration confirment que les
  timestamps futurs restent chargés mais ne sont plus affichables.
- `MainWindowNavigationTests` : clics headless sur les vrais boutons XAML de
  navigation, y compris le saut de date, et bascule 1m/3m depuis les boutons du
  graphique avec mise à jour des bougies et du libellé lisible. Un scénario
  contrôle aussi que le dataset et les timeframes restent visibles lorsque les
  réglages sont fermés, que le dataset expose instrument, contrat, nom et
  intervalle (`NQ / NQZ26 (mbo 1s)`), que leur style reste arrondi sans bordure
  décorative et que le readout OHLCV est vertical et aligné à gauche.
  Un clic sur les boutons de timeframe supérieurs vérifie leur génération
  dynamique, leur position après le dataset, leur style identique au sélecteur
  de dataset et la bascule réelle `1m → 3m`.
  Un test de convention instancie aussi les contrôles Avalonia existants
  (`Button`, `ComboBox`, `TextBox`, `NumericUpDown`) et vérifie le rayon global
  ainsi que l'absence de bordure.
  Le dock inférieur vérifie l'ordre `Rewind/Previous/Play/Next`, les clics
  fonctionnels de Previous et Next, la bascule réversible `Play/Pause`, les sélecteurs
  indépendants reprenant le style du dataset, l'état actif de Rewind et
  l'absence des anciens textes
  `TIMEFRAME` et d'aide Settings. Les glyphes Lucide du rewind, du play et du
  calendrier sont également vérifiés. Le bouton Lucide
  `Bug` et son panneau sont testés séparément : seuls `DebugPreviousButton` et
  `DebugNextButton` chargent les fenêtres de fichiers dans les deux sens, y
  compris après un Jump. Les commandes de fenêtre vérifient aussi les composants
  Lucide `Minus`, `Square` et `X`.
- Quatre tests de replay couvrent les rapports entre le pas inférieur et le
  timeframe affiché : égal (une bougie), supérieur (plusieurs bougies), inférieur
  (OHLCV partiel évolutif sans fuite future) et retour Previous sans recentrage.
  Un test headless sélectionne aussi 3 minutes dans la liste inférieure alors que
  le graphique reste en 1 minute, puis vérifie que Next révèle bien trois minutes.
- Le parcours `Jump to date` ouvre les vrais contrôles Avalonia `Calendar` et
  `TimePicker`, sélectionne une date et une heure UTC, puis contrôle la présence
  de la première bougie à partir de cet instant. Le cas d'une heure entre deux
  bougies cible la suivante. Une date située dans un trou de l'index est refusée
  sans changer la fenêtre courante.
- `TimeframeConversionWindowTests` : choix multiples, clic réel de conversion et
  blocage sans dataset.
- `CandleChartNavigationTests` vérifie aussi le chargement exact d'un cache 3m.
- La bascule `1m → 5m → 1m` vérifie la conservation exacte du centre, du zoom X,
  de la vue Y et le rapport de largeur temporelle `5:1` entre les bougies.
- Un test Avalonia headless glisse réellement l'axe X dans les deux sens et
  vérifie l'étirement/compression, l'ancrage temporel et l'absence d'effet sur Y.
- Un test de cadrage initial vérifie géométriquement 250 bougies visibles sur
  90 % de la largeur, la dernière bougie à 90 % de l'axe X et des marges de
  15 % au-dessus et au-dessous des extrêmes visibles. Un pic volontairement
  placé hors écran garantit que le reste du buffer n'influence pas l'échelle Y.
  Après une modification artificielle du pan et des deux zooms, le même test
  vérifie que `ResetViewport` restaure exactement le cadrage de démarrage.
- Les tests de fenêtre vérifient que le menu contextuel expose ce recentrage en
  première action, que les boutons supérieurs changent le timeframe affiché,
  que les sélecteurs inférieurs de vitesse et de pas restent indépendants et
  que les icônes de lecture utilisent les glyphes Lucide attendus.
- `ContinuityCheckerTests` : rapport de continuité, frontières et limites.
- `JsonDatasetImporterTests` : import d'un dossier multi-fichiers, exclusion des
  JSON annexes, intervalles `1s`/`1m`/personnalisés, Unix nanoseconde, prix
  fixed-point `Int64`, métadonnées et index, dédoublonnage, publication atomique,
  non-écrasement et agrégation d'une base seconde vers la minute.
- `MboJsonDatasetImporterTests` : détection distincte de MBO et OHLCV,
  conservation exacte de chaque champ, table des symboles, contrat NQ actif,
  journée sans transaction, rejet explicite de l'ancien format CSV, corruption
  JSON et fichiers désordonnés. La suite vérifie aussi le marquage partiel quand
  la limite de `metadata.json` est atteinte ou que la taille/le SHA-256 réel ne
  correspond pas à `manifest.json`, ainsi que l'avertissement UI. Le dossier de
  référence `bin/Debug/net8.0/data/mbo` contrôle en plus les tailles et SHA-256
  du manifeste, puis compare après conversion chacun de ses 907 213 événements
  JSON avec chaque enregistrement binaire relu.
- `Mbp10DatasetImporterTests` : conservation exacte des dix niveaux et des prix
  nullable, timestamps Unix à la nanoseconde, prix fixed-point, sélection du
  contrat NQ trimestriel actif et bougies 1 seconde. Les scénarios couvrent aussi
  le filtrage par taille du manifeste, les jours incomplets ou absents, le rejet
  atomique d'un SHA-256 invalide, la progression et l'adaptation du nombre de
  workers aux ressources CPU/mémoire. Lorsque
  `D:\main\Documents\Dev\Data\ftp\ftp` existe, un contrôle léger lit également
  son manifeste et une vraie ligne Databento sans parcourir les gros fichiers.
- La conversion NQ compare octet par octet l'import de dossier avec le pipeline
  historique `Program.cs`/`ConvertJson`, y compris lorsque plusieurs contrats et
  un spread partagent le même timestamp. Le rendu teste aussi une vraie échelle
  de prix NQ proche de `30 000 × 10^9`.
- `MainWindowNavigationTests` vérifie aussi la sélection d'un dataset importé
  comme base réelle du graphique; `TimeframeConversionWindowTests` clique sur le
  vrai bouton d'import pour OHLCV, MBO et MBP-10, puis confirme le stockage des
  événements/de la profondeur et la création d'une base graphique sélectionnable.
- La suppression complète vérifie la double confirmation UI, le retour sur NQ,
  la libération puis la disparition des `.bin`, de l'index et des caches, la
  protection des chemins extérieurs et la conservation du JSON source.

## Commandes

Depuis la racine :

```powershell
dotnet build BackTest_official.sln
dotnet test BackTest_official.sln --no-build --logger "console;verbosity=minimal"
```

Tests ciblés par classe ou fonctionnalité :

```powershell
dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj --filter "FullyQualifiedName~JsonValidatorTests"
dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj --filter "FullyQualifiedName~SilverBullet"
```

Couverture :

```powershell
dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj --collect:"XPlat Code Coverage" --results-directory TestResults
```

`TestResults/` est ignoré par Git. La couverture guide l'analyse mais n'est pas
un objectif numérique : une assertion métier forte vaut mieux que plusieurs
tests superficiels.

## État de référence du 1er décembre 2026

- 203 réussis, 0 échoué, 0 ignoré.
- Durée observée : environ neuf secondes hors compilation.
- Les pourcentages de couverture précédents ne sont plus publiés ici tant qu'un
  nouveau rapport Cobertura n'a pas été généré après l'ajout de l'import JSON et
  de la gestion dynamique des caches.

## Lacunes prioritaires

- Automatiser pan/zoom et les contrôles de fenêtre si ces parcours deviennent
  fonctionnels, puis ajouter au besoin des captures de référence.
- Employer un profileur natif pour mesurer mémoire et handles lors d'un test de
  charge ; la suite actuelle prouve surtout la libération déterministe des fichiers.
- Compléter Silver Bullet lors de l'ajout de nouveaux scénarios métier.
- `DatasetTool/Program.cs` mélange orchestration et expérimentation. Extraire les
  nouvelles règles dans des services testables plutôt que de tester la méthode
  d'entrée console.
- `MarketData.Core` ne contient actuellement qu'un placeholder et n'a aucun
  comportement à tester.

Les anciens tests dépendant du dataset local, les tests composites redondants,
le test de constructeur sans comportement et les backtests exploratoires qui
recopiaient la logique de production ont été retirés. Une validation exhaustive
d'un dataset réel peut être conservée comme outil explicite hors de la suite
unitaire, avec un dataset versionné ou fourni par configuration.
