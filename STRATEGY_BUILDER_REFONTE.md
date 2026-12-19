# Strategy Builder — refonte « construction graphique libre »

Document de suivi de la refonte demandée le 2026-12-18 (32 sections). Il
contient l'inventaire de la phase 1, les décisions d'architecture et l'état
réel de chaque phase. Une phase n'est marquée terminée que si elle est
implémentée **et** couverte par des tests exécutés.

Base auditée : `master` @ `6880f6b`.

## 1. Inventaire de l'existant (phase 1)

### 1.1 Fenêtre et coque

| Élément | Emplacement | État avant refonte |
|---|---|---|
| Fenêtre indépendante non modale, instance unique, maximisable | `StrategyBuilderWindow`, bouton « Strategy Builder » avant les timeframes (`MainWindow`) | ✅ déjà conforme (§4) |
| Barre supérieure : sélecteur (recherche, propriétés, garde des modifications non enregistrées), Graphique / Manuel, Annuler, Rétablir, exécution, Enregistrer, anomalies, menu « ⋯ » | `StrategyBuilderView.Layout.cs` | ✅ conforme ; le sélecteur liste les **stratégies** (constructions et presets confondus) |
| Barre verticale en six groupes (construction, patterns, comparer, position, cadrage, affichage) | `StrategyBuilderView.Scenario.cs` (`ScenarioPanel`) | ✅ ; doublons avec les menus contextuels (cadrage, affichage) |
| Panneau des éditeurs, journal rétractable | `Layout.cs`, `Journal.cs` | ✅ à la demande |

### 1.2 Modèle métier

| Modèle | Fichier | Rôle |
|---|---|---|
| `StrategyDocument` | `Strategy/StrategyDocument.cs` | Source unique lue par le moteur : étapes ordonnées, position, patterns locaux, type de construction (`Draft`/`Pattern`/`Strategy`). |
| `StrategyStep` | idem | Pattern déclencheur, mode, signal, validation/invalidation (AND/OR/NOT), délai, persistance, conflit, timeframes. |
| `StrategyLocalPattern` | idem | `PatternDocument` complet stocké dans la stratégie, jamais publié sans demande. **Toute bougie appartient aujourd'hui au pattern local d'une étape.** |
| `StrategyCondition`, `StrategyComparison`, `StrategyTerm` | `Strategy/StrategyTerm.cs` | Arbres de conditions et expressions typées. |
| `StrategyPositionPlan` | `StrategyDocument.cs` | Direction, entrée marché/limite, SL, TP (expression ou R), quantité, RR minimum, expiration. |
| `StrategyScenarioLayout` | `Strategy/StrategyScenarioLayout.cs` | Disposition graphique (fichier séparé, hors empreinte) : placement d'étape, translation, **retouches d'aperçu**, **verrou**, **bougies illustratives**, préférences d'affichage. |
| `PatternDocument`, `PatternRule`, `PatternComparison`, `PatternTerm` | `Controls/Pattern*.cs` | Patterns de Price Action Studio, presets mathématiques, rectangles et lignes. |

### 1.3 Sauvegardes

| Données | Store | Fichier |
|---|---|---|
| Stratégies et constructions (mêmes documents) — **avant la phase 6** | `StrategyDefinitionStore` | `StrategyBuilder/Strategies/strategies.json` (schéma versionné, écriture atomique, propriétés inconnues ignorées) |
| Constructions — **depuis la phase 6** | `StrategyDefinitionStore.Constructions()` | `constructions.json` à côté, migré une fois depuis `strategies.json` qui ne garde que les presets |
| Dispositions graphiques | `StrategyScenarioLayoutStore` | `strategy-layouts.json` à côté |
| Patterns (presets de patterns) | `PatternDefinitionStore` | bibliothèque Price Action Studio |
| Résultats | `StrategyResultStore` | empreintes des dépendances |
| Instances d'indicateurs de stratégie | `StrategyChartIndicators` | `strategy-indicators.json` |

### 1.4 Menus contextuels (avant refonte)

| Menu | Actions |
|---|---|
| Vide | Ajouter une étape ici, Ajouter une étape bougies, Tout afficher, Centrer la sélection, Centrer le RR, Réinitialiser l'aperçu, Temps compressé, Détaillé, Alignement auto, Grille, Paramètres d'affichage |
| Étape | Modifier, Centrer, Dupliquer, Monter, Descendre, Placer automatiquement, Ajouter/Retirer une bougie précédente (illustratives), Réinitialiser l'aperçu, Verrouiller/Déverrouiller l'aperçu, Placer après…, Créer une variante, Pattern de l'étape (Modifier, Enregistrer, Rendre local), Supprimer… |
| Bougie | Inverser l'orientation, Réinitialiser cette bougie, Ajouter une bougie précédente, Retouches numériques…, Comparer à partir d'ici ; puis (pattern local) Nombre de bougies précédentes…, Paramètres, Ajouter une comparaison…, Conditions du pattern, Direction ▸, Ajouter / Retirer une bougie historique, Ouvrir dans Price Action Studio |
| Caractéristique | Comparer à partir d'ici, Stop Loss ▸ (±ticks), Take Profit ▸, Entrée limite ▸, Centrer ; menu de choix si caractéristiques superposées ; insertion dans la formule active |
| Comparaison | Opérateur ▸, Inverser les opérandes, Déplacer en (in)validation, Modifier dans l'éditeur, Centrer, Supprimer |
| Zone RR | Configurer la position, Centrer la position, Retirer la position |

### 1.5 Ancien système d'aperçu visuel (à supprimer, §21)

`StrategyCandleEdit` persistant (DeltaY, DeltaBody, DeltaUpperWick,
DeltaLowerWick, `Inverted`), `StrategyStepLayout.Candles`, `Locked`,
`PreviousCandles`, `ResetPreview`, poignées de mèches/corps et glisser de
bougie du graphique (`CandleEdited`, `StrategyCandleHandle`), éditeur
« Retouches numériques… », items « Réinitialiser l'aperçu », « Verrouiller
l'aperçu », « Inverser l'orientation », « Ajouter/Retirer une bougie
précédente ».

À conserver : l'alignement automatique (il calcule ses propres ajustements
non persistés), la translation d'une étape glissée (`StartNanoseconds`,
`ShiftY` : placement graphique), le cadrage, les bougies historiques métier
du pattern local.

### 1.6 Dépendances

- Price Action Studio : éditeur de pattern local (`PriceActionManagerWindow`),
  fenêtre de presets, bibliothèque, fenêtre des conditions (`PatternRuleWindow`),
  paramètres de bougie (`CandlePreviewSettingsWindow`).
- Moteurs : `StrategyRunner`, `StrategyFastBacktest`, `StrategyReplaySession`,
  `StrategyChartIndicators` lisent uniquement `StrategyDocument` (jamais la
  disposition ni l'espace de travail).
- Popup SL/TP du graphique principal : `OrderTicketControl` /
  `SimulatedOrderOverlay` (ordres réels simulés en prix fixes) — voir §5.

## 2. Décisions d'architecture

- **D1 — Source unique.** `StrategyDocument` reste le modèle lu par le moteur et
  par les deux modes. L'espace de travail libre est un champ optionnel
  `Workspace` du document, non écrit lorsqu'il est vide : les documents
  existants gardent leur contenu et l'empreinte de leurs résultats.
- **D2 — Objet indépendant.** Un groupe de bougies libre est un
  `StrategyLocalPattern` qu'aucune étape n'utilise, déclaré dans
  `Workspace.Objects`. Il réutilise sans duplication le rendu, le solveur Delta,
  les menus de bougie, les éditeurs et la sérialisation de Price Action Studio.
  Le moteur ne le lit jamais.
- **D3 — Références génériques et capacités.** Tout élément sélectionnable est
  désigné par un `StrategyElementRef` (type + identifiant + parent). Ses
  capacités (sélection, déplacement, regroupement, duplication, suppression,
  compatibilité pattern/étape/stratégie) sont déclarées par un descripteur
  enregistré par type : sélection, barre contextuelle et menus en dépendent,
  pas des classes concrètes.
- **D4 — Pas d'invention métier.** Créer une étape ou une stratégie à partir
  d'une sélection ne crée aucune condition, aucun déclencheur ni aucune
  position implicite ; les dépendances manquantes sont listées et la création
  refusée tant qu'elles ne sont pas incluses explicitement.
- **D5 — Presets indépendants.** Publier un pattern ou une stratégie écrit une
  copie à identifiants neufs dans la bibliothèque existante ; la construction
  garde sa propre copie.

## 3. Plan et état des phases

| Phase | Contenu | État |
|---|---|---|
| 1 | Inventaire et dépendances | ✅ ce document |
| 2 | Modèle de construction libre, objets indépendants | ✅ modèle (`StrategyDocument.Workspace`, objets de bougies libres, persistance, empreinte inchangée) ; interface : voir phase 7 |
| 3 | Sélection générique | Modèle `StrategySelection` et outil Sélectionner en tête de barre verticale. Clic, Ctrl+clic, rectangle par glisser dans cet outil ou Ctrl+glisser, contours de sélection et de groupes, Échap. |
| 4 | Regroupements et dépendances | ✅ modèle (groupes pattern/stratégie, imbrication, dissociation, duplication, suppression, dépendances, cycles) |
| 5 | Création pattern / étape / stratégie depuis une sélection | ✅ modèle et interface : barre contextuelle (créer, dupliquer, dissocier, supprimer selon les capacités), popup compacte (nom, Regrouper / Enregistrer indépendants, validation désactivée sans choix, dépendances, « une étape par objet ») ; presets publiés seulement sur demande |
| 6 | Séparation construction / presets | ✅ `constructions.json` distinct (migration unique, presets intacts), sélecteur réservé aux constructions, « Enregistrer » sans publication, « Enregistrer comme preset de stratégie » explicite (republier = mise à jour), « Ajouter aux indicateurs » sur le preset publié |
| 7 | Fenêtre et outils graphiques | « Nouvelle construction » démarre avec un objet de bougies libre. La sélection reste vide au démarrage et après ajout de bougies libres. Le menu de bougie et les comparaisons permettent de modifier le pattern. Le mode Manuel (§22) présente les objets libres et groupes du même document dans la section « Construction libre ». |
| 8 | Menus contextuels et inputs | ✅ voir §4 : menus réduits aux actions essentielles, valeurs en contrôles compacts, doublons de cadrage et d'affichage retirés, menus d'objet libre et de groupe, entrée dans un groupe par double clic, extrémités d'une comparaison déplacées graphiquement |
| 9 | Popups et éditeurs mutualisés | ✅ ticket d'ordre du graphique principal réutilisé (mode référence dynamique) pour SL, TP et entrée limite ; `SetTradeLevel` passe par la même commande ; aucun prix figé ; éditeurs de pattern, de conditions et de paramètres de Price Action Studio déjà réutilisés |
| 10 | Suppression de l'ancien aperçu | ✅ retouches, poignées, verrou, bougies illustratives, inversion et réinitialisation retirés ; anciennes dispositions relues sans perte du placement (test de migration) |
| 11 | Migrations, tests, régressions | ✅ voir §5 |

## 4. Menus contextuels après la phase 8

| Menu | Avant (§1.4) | Après |
|---|---|---|
| Vide | Ajouter une étape ici, étape bougies, cadrage (3), affichage (5) | Ajouter des bougies libres, Ajouter une étape ici ; cadrage et affichage restent dans la barre d'outils (emplacement de référence, raccourci F) |
| Étape | Modifier, Centrer, Dupliquer, Monter, Descendre, Placer automatiquement, Placer après… ▸, variante, Pattern de l'étape ▸, Supprimer | Modifier, Dupliquer, **Ordre d'exécution** (liste déroulante), Dissocier, Placer automatiquement, commandes du pattern à plat, variante, Supprimer |
| Bougie (pattern local) | Comparer, Nombre de bougies précédentes…, Paramètres, Ajouter une comparaison…, Conditions, Direction ▸, Ajouter / Retirer une bougie historique, Ouvrir dans Price Action Studio | Comparer, Paramètres, Ajouter une comparaison… (direction et bougies précédentes : barre du haut ; conditions : menu du vide) |
| Comparaison | Opérateur ▸, Inverser, Déplacer en (in)validation, Modifier, Centrer, Supprimer | **Opérateur** (sélecteur), **Rôle** Validation / Invalidation (sélecteur), Inverser, Remplacer l'opérande gauche / droit…, Modifier dans l'éditeur…, Supprimer |
| Création d'une comparaison | une commande par opérateur + Invalidation ▸ | sélecteur d'opérateur (relation observée présélectionnée), sélecteur de rôle, Créer la comparaison |
| Zone RR | Configurer, Centrer, Retirer | Configurer, Retirer |
| Caractéristique | Comparer, SL ▸, TP ▸, Entrée limite ▸, Centrer | Comparer, Définir le SL… / le TP… / une entrée limite… (ticket d'ordre du graphique principal, phase 9) |
| Objet libre | — | Paramètres…, Placer automatiquement, Dupliquer, Supprimer. Les créations depuis le graphique sont réunies dans la barre de sélection. |
| Groupe sélectionné | — | Modifier (entrer, aussi double clic), Dupliquer, Dissocier, Enregistrer dans les presets, Supprimer |

Doublons retirés : « Nouvelle stratégie », « Définir comme pattern / stratégie »
(phase 6), « Centrer » des menus, options d'affichage du menu vide, « Ajouter une
étape bougies » du menu vide (reste dans la barre d'outils).

## 5. Rapport final (§31, §32)

### Réalisé

- Modèle : construction libre (`StrategyDocument.Workspace`), sélection
  générique, groupes pattern / stratégie imbriqués, dépendances et cycles,
  commandes de `StrategyConstructionEditor` (créer, dissocier, dupliquer,
  supprimer, extraire, publier un groupe), édition des comparaisons
  (`StrategyComparisonEditing` : opérateur miroir, inversion, extrémités).
- Sauvegardes : constructions (`Strategies/constructions.json`, migration unique
  depuis la bibliothèque existante) séparées des presets de pattern et de
  stratégie ; publication uniquement sur demande explicite.
- Interface : barre contextuelle de sélection, popup de création à deux options
  indépendantes, menus contextuels réduits à des actions et des contrôles
  compacts (§4), ticket d'ordre du graphique principal réutilisé en mode
  référence dynamique pour SL / TP / entrée limite, mode Manuel lisant le même
  document que le graphique, ancien aperçu supprimé.
- Annuler / Rétablir : toutes les commandes passent par une seule modification
  du document, donc par l'historique existant.

### Ajouts complémentaires

- Famille « Objets graphiques » dans la barre d'outils, contraintes et relations
  temporelles des bougies avec leur indication sur le graphique (règles dans
  [STRATEGY_SCENARIO.md](STRATEGY_SCENARIO.md), §4.0 et §4.2).
- **Pas de doublon d'interaction** : une propriété réglée par une interaction directe
  sur le graphique n'a pas de second sélecteur dans une fenêtre. Plusieurs accès
  (menu, indication, mode Manuel) peuvent ouvrir le même éditeur. La direction d'une
  bougie est ainsi retirée de ses paramètres ; cette règle vaut pour les objets à venir.

### Validation

- Commande complète :
  `dotnet test TestUnit_DatasetTool/DatasetToolTest.csproj -c Release`.
- Tests ciblés : `--filter "FullyQualifiedName~Strategy|FullyQualifiedName~PriceAction"`.
- Couverture mesurée avec
  `--collect:"XPlat Code Coverage"` (Cobertura) : environ 88 % des lignes et
  76 % des branches pour la solution ; fichiers de la refonte entre 82 % et
  100 % des lignes (`StrategyConstruction` 93,6 %, `StrategyDefinitionStore`
  98,3 %, `StrategyBuilderView.Workspace` 90,1 %, `MenuInputs` 100 %,
  `LevelTicket` 91,1 %, `OrderTicketControl` 93,3 %).
- Échec préexistant hors périmètre :
  `MainWindowNavigationTests.Debug_Navigation_Buttons_Drive_The_Real_Chart_Control`
  (Release seulement, voir TESTING.md).

### Limites restantes

- Aucune vérification visuelle dans l'application lancée : les parcours sont
  prouvés par des tests Avalonia Headless.
- Les extrémités d'une comparaison se remplacent par sélection (clic sur la
  nouvelle cible), pas par glisser-déposer.
- Le ticket d'ordre ne porte ni décalage d'entrée ni quantité : le décalage
  reste disponible au niveau du modèle (`SetTradeLevel`).
- L'entrée dans un groupe par double clic est testée via la commande
  (`EnterGroupAt`), pas par un double clic simulé.
