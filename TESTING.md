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

### BacktestApp

- `FileIndexTests` et `CandleIndexTests` : format binaire, lecture, accès hors
  limites, fenêtres avant/arrière, deltas incrémentaux et curseurs invalides.
- `SessionHighLowIndicatorTests` : bornes inclusives/exclusives, session dans la
  journée, traversée de minuit, historique précédent/dernier et reset.
- `FvgIndicatorTests` : FVG haussier/baissier, structures invalides, échelle et
  reset.
- `SilverBulletIfvgTargetIndicatorTests` : sweep, premier IFVG, retour dans la
  zone, target, priorité du stop-loss, sweep ambigu et reset.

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

## État de référence du 29 novembre 2026

- 104 réussis, 0 échoué, 0 ignoré.
- Durée observée : moins d'une seconde hors compilation (59 ms avec couverture
  lors de la mesure de référence).
- Couverture globale indicative : 37,4 % des lignes et 35,4 % des branches.
- Couverture des composants ciblés : `Binary` 100 %, index JSON 98,6 %, index
  fichiers 90,6 %, convertisseur JSON 87,1 %, index candles 85,2 %, indicateur
  de session 80,4 %, FVG 76,8 %, validateur JSON 76,2 % et Silver Bullet 55,2 %.

## Lacunes prioritaires

- `ContinuityChecker` ne retourne aucun résultat exploitable et écrit seulement
  dans `Debug`. Extraire son calcul dans un composant pur retournant un rapport
  avant d'ajouter des tests ; ne pas tester ses traces de diagnostic.
- Les chemins supplémentaires de Silver Bullet (sweep bas haussier, remplacement
  de session et séquences incomplètes) méritent des scénarios supplémentaires si
  cette stratégie évolue.
- Les interactions globales du graphique, le rendu Avalonia, le zoom/pan et les
  niveaux de liquidité restent peu ou pas couverts. Séparer progressivement les
  calculs purs de l'UI avant de les tester.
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
