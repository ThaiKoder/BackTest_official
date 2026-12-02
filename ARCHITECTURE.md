# Architecture et registre des types

## Règle de tenue du registre

Toute création d'une classe, interface, structure ou record de production doit
mettre à jour ce document dans le même changement. Avant d'ajouter un type :

1. rechercher un type existant portant déjà la responsabilité ;
2. privilégier son adaptation, la composition ou une sous-classe lorsque la
   relation métier le justifie ;
3. créer un nouveau type uniquement s'il possède une responsabilité, un contrat,
   un état ou un cycle de vie identifiable ;
4. inscrire son nom, son emplacement, sa responsabilité et sa justification dans
   le registre ci-dessous.

Les petits types privés imbriqués peuvent être regroupés avec leur classe
propriétaire lorsqu'ils ne constituent pas un contrat réutilisable. Les types de
tests ne sont pas répertoriés ici, sauf s'ils forment une infrastructure commune.
Renommer, déplacer ou supprimer un type impose également la mise à jour du
registre.

## Architecture des éléments graphiques

- Une fonctionnalité graphique qui possède un état, un comportement ou un cycle
  de vie propre doit être portée par un objet dédié plutôt que par une suite de
  méthodes ajoutées à la fenêtre principale.
- Les contrôles interactifs réutilisables dérivent d'un contrôle Avalonia ou
  composent des contrôles existants. Leur état reste encapsulé dans l'instance.
- Les indicateurs du graphique implémentent `IGraphIndicator`. Un nouvel
  indicateur doit être une classe distincte et ne doit pas ajouter de branche
  spécifique dans le moteur de rendu principal.
- Les outils graphiques tels qu'un curseur, une sélection, une annotation ou un
  outil de dessin doivent devenir des objets distincts dès qu'ils possèdent leur
  propre état ou plusieurs comportements. Les objets de rendu reçoivent leurs
  dépendances et ne lisent pas de variable globale mutable.
- La structure visuelle et les styles déclaratifs restent dans XAML. Les couleurs
  partagées proviennent des ressources `Palette.*`; `ChartPalette` fait le pont
  avec le rendu C#.
- `MainWindow` orchestre les interactions de haut niveau. Elle ne doit pas porter
  les calculs métier, les formats de données ou les algorithmes de rendu.

## Registre des types ajoutés depuis l'adoption de cette règle

| Type | Projet et fichier | Responsabilité | Justification |
|---|---|---|---|
| `MarketDataFormat` | `MarketData.Core/MarketDataFormat.cs` | Centraliser les unités, l'échelle fixed-point et les tailles des formats binaires partagés. | Supprime les littéraux dupliqués entre conversion, stockage et affichage. |
| `ChartPalette` | `BacktestApp/Controls/ChartPalette.cs` | Exposer au rendu C# les couleurs globales du thème et les couleurs spécialisées des indicateurs. | Évite les couleurs codées en dur dispersées tout en conservant `App.axaml` comme source du thème. |
| `ChartCrosshair` | `BacktestApp/Controls/ChartCrosshair.cs` | Encapsuler le mode, la position, la visibilité, la bougie survolée et le rendu du guide de pointeur. | Le crosshair et Rewind partagent un état conservé mais possèdent des comportements de rendu distincts. |
| `ChartCrosshairMode` | `BacktestApp/Controls/ChartCrosshair.cs` | Définir explicitement les modes `Standard` et `Rewind`. | Remplace un booléen de rendu dispersé par un état métier explicite et extensible. |
| `ChartCrosshairStyle` | `BacktestApp/Controls/ChartCrosshair.cs` | Décrire de façon immuable les axes, le trait, la palette du libellé et le voile latéral rendus pour un mode. | Fournit un contrat observable et testable sans exposer les objets de dessin internes. |
| `ChartReplayState` | `BacktestApp/Controls/ChartReplayState.cs` | Encapsuler la limite temporelle visible du replay sans tronquer le buffer chargé. | Empêche toute donnée future d'atteindre le rendu, le survol, l'auto-échelle ou les indicateurs après un saut Rewind. |
| `ReplayTimeline` | `BacktestApp/Controls/ReplayTimeline.cs` | Lire la timeline OHLCV source la plus fine et agréger la portion réellement écoulée d'une bougie en formation. | Sépare les accès binaires et le calcul OHLCV partiel de l'orchestration graphique de `CandleChartControl`. |

## Objets graphiques structurants existants

| Type | Responsabilité graphique |
|---|---|
| `CandleChartControl` | Contrôle Avalonia du graphique, découpé en fichiers partiels par responsabilité technique. |
| `ChartCrosshair` | Objet avec état chargé du crosshair standard, du mode Rewind, du voile temporel et du libellé de l'axe X. |
| `ChartReplayState` | Filtre temporel avec état séparant les données préchargées des bougies autorisées à l'affichage. |
| `ReplayTimeline` | Source locale du replay permettant de reconstruire une bougie partielle sans exposer ses données futures. |
| `IGraphIndicator` | Contrat commun d'alimentation, de remise à zéro et de rendu des indicateurs. |
| `SessionHighLowIndicator` | Calcul et rendu des zones haut/bas de session. |
| `SilverBulletIfvgTargetIndicator` | Calcul et rendu du scénario Silver Bullet, des IFVG, cibles et stops. |
| `FvgIndicator` | Calcul et rendu des fair value gaps. |
| `LiquidityLevelsIndicator` | Calcul et rendu des niveaux de liquidité. |
