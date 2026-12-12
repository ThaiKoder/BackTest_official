# Conventions de développement

## Moteur Price Action

Le socle de calcul indépendant de l'interface réside dans
`MarketData.Core/PriceAction`. Un indicateur y expose un `IndicatorDescriptor`,
des ports typés, des paramètres validés et les deux chemins historique et
incrémental de `IPriceActionIndicator`. `IndicatorGraph` est l'unique endroit qui
relie les ports, ordonne les dépendances et mutualise les signatures strictement
identiques. Les nouveaux calculs ne doivent pas dépendre d'Avalonia ; un
adaptateur de rendu sera ajouté lors de la phase d'intégration graphique.

Les distances de prix passent par `MeasurementConverter` avec le tick size de
l'instrument. Une opération mathématique indéfinie, notamment une division par
zéro ou un z-score sans dispersion, retourne une valeur nullable au lieu de
fabriquer zéro. Les événements conservent séparément formation, détection et
confirmation afin de ne jamais antidater un signal exploitable.

Les pivots utilisent `PriceDirection.Up` pour un sommet et
`PriceDirection.Down` pour un creux. `LocalPivotDetector` n'émet un résultat
confirmé qu'à la réception effective des barres droites requises ; son timestamp
de formation reste celui de l'extremum et son timestamp de confirmation celui de
la barre courante. Sur un plateau, `Reject` n'émet rien, `First` choisit la
première occurrence et `Last` la dernière. `ReversalPivotDetector` partage les
règles de seuil entre ZigZag et Directional Change et conserve séparément le
dernier extremum provisoire. La force d'un pivot est soit sa prominence brute,
soit sa prominence par barre : aucune pondération cachée n'est appliquée.

`PriceMovement.FromCloses` construit le chemin uniquement avec les clôtures
successives. `MovementAnalysis` exige que ce chemin commence et finisse sur les
points exacts du segment ; il ne déduit jamais l'ordre High/Low intrabougie. Les
vitesses et accélérations déclarent leur unité temporelle commune. Un
retracement peut exiger une direction opposée à son mouvement de référence et
retourne alors une valeur indéfinie plutôt qu'un ratio trompeur.

`VolatilityCalculator` conserve au maximum le lookback configuré. Par défaut,
la bougie évaluée n'entre pas dans sa propre référence historique. Les ranges
peuvent être exprimés en points, ticks réels de l'instrument ou pourcentage de
la clôture correspondante. Le lissage optionnel porte uniquement sur la série
de référence utilisée par `relative_range`; moyenne, médiane et statistiques
brutes restent observables séparément. Un z-score sans dispersion ou une
variation relative après une range nulle reste explicitement indéfini.

Les agrégations temporelles de `MarketData.Core` utilisent des timestamps UTC
nanoseconde et projettent uniquement leurs frontières dans le fuseau configuré.
`PeriodAggregator` ne publie une période dans `PreviousPeriods` qu'après
l'observation d'une bougie appartenant à la période suivante. `SessionAggregator`
accepte les sessions traversant minuit et conserve la date locale de début comme
date de trading. `IMarketCalendar` décide des fermetures et horaires écourtés ;
aucun jour férié n'est supposé sans calendrier injecté. Aux changements d'heure,
une heure locale inexistante avance jusqu'au premier instant valide et une heure
ambiguë choisit les bornes qui couvrent toute la session répétée.

`TolerancePriceClustering` trie les prix puis accepte un nouveau point seulement
s'il respecte à la fois la tolérance au centre courant et la largeur maximale du
groupe. Cette double contrainte empêche le chaînage de proche en proche de créer
une zone arbitrairement large. Les identifiants de niveaux et zones sont dérivés
de leur source, timestamp et prix afin qu'un replay identique reste
reproductible. Les compteurs de contacts, franchissements et rejets sont dérivés
de la séquence d'événements génériques lorsqu'elle est fournie ; sans historique,
les sorties concernées restent explicitement invalides.

`PriceLine` conserve une origine et une échelle X : sa pente s'applique à
`(x - OriginX) / XScale`. Les lignes temporelles utilisent les secondes depuis
une origine proche, jamais le timestamp nanoseconde absolu dans une régression.
Les coefficients de `PriceCurve` quadratique s'appliquent à un X normalisé entre
`DomainStart` et `DomainEnd`. Une figure arrondie doit combiner signe de courbure,
position du sommet, durée du domaine et erreur d'ajustement. La similarité de
forme normalise prix et temps puis rééchantillonne linéairement ; les abscisses
dupliquées sont rejetées et DTW reste une extension future explicite.

Les interactions utilisent `IPriceInteractionTarget` pour évaluer au timestamp
courant une plage provenant d'un niveau, d'une zone, d'une droite ou d'une
courbe. Un contact et un franchissement sont des transitions : rester dans la
tolérance ou au-delà ne réémet pas l'événement. Les contacts consécutifs ne sont
comptés que sur configuration explicite. Profondeur, distance, direction,
clôtures, durées et confirmation sont des paramètres ; aucun seuil métier n'est
codé en dur. Les événements conservent formation, détection et confirmation, et
la confirmation explicite les laisse provisoires.

Un gap d'ouverture compare exclusivement l'ouverture courante à la clôture
précédente ; un gap d'amplitude compare le plus bas courant au plus haut
précédent, ou l'inverse. Les deux objets restent distincts lorsqu'ils coexistent.
Le suivi conserve leurs bornes initiales et mesure la pénétration maximale
observée par `Low` pour un gap haussier ou `High` pour un gap baissier. Le ratio
est monotone et borné entre 0 et 100 %. Il décrit cette pénétration constatée,
pas une preuve que chaque prix intermédiaire a été négocié. La zone publiée peut
être reliée directement au moteur générique d'interactions.

Une définition de séquence nomme chaque étape et conserve séparément toutes ses
références : une étape ultérieure accède donc à l'événement exact capturé, sans
recherche ambiguë dans un historique global. Facultativité, répétitions,
consécutivité, distance minimale et délai maximal sont portés par l'étape. Les
conditions de confirmation, invalidation et expiration appartiennent à la
définition, avec un ordre terminal contenant chaque issue exactement une fois.
Une transition prend toujours le timestamp de détection qui l'a rendue
observable ; elle n'est jamais antidatée au timestamp théorique ou de formation.
Les événements déjà traités sont dédupliqués par identifiant et `Reset` efface à
la fois instances, historique de déduplication et horloge interne.

Les concepts composites sont des données versionnées (`CompositePreset`) : ils
référencent les sorties atomiques et événements existants, sans recalculer
bougies, pivots, mouvements, géométrie ou interactions. Les seuils sont des
paramètres nommés, bornés et surchargeables. Les suites événementielles passent
par `PriceSequenceEngine`, donc leur ordre et leurs répétitions restent
significatifs. Une famille de symétrie construit les variantes haussière et
baissière avec la même structure ; le sens ne justifie pas une implémentation
dupliquée. Les critères et valeurs par défaut du catalogue sont documentés dans
`PRICE_ACTION_PRESETS.md`.

La phase d'affichage reste strictement séparée du calcul. Le bouton Price Action
ouvre `PriceActionManagerWindow`, dont le catalogue est dérivé des registres
métier. Masquer `IndicatorDisplayConfiguration.IsVisible` ne modifie jamais
`CalculationEnabled`. Les paramètres primitifs utilisent des éditeurs typés ;
les objets et collections restent manipulables sous forme de JSON validé, sans
exécution de code. `PriceActionGraphIndicatorAdapter.OnCandle` ne calcule rien :
il rend uniquement des éléments publiés et supporte lignes, courbes, zones,
points, marqueurs, labels, histogrammes, séries, couleurs, arrière-plans,
segments et figures composées. Les états provisoire, confirmé et invalidé sont
filtrés séparément.

Chaque configuration possède un nom de nœud éditable, distinct de son type de
composant. Ce nom est conservé dans le JSON et sert dans `GRAPH NODES`, les
connexions typées et la liste des indicateurs actifs. Le paramètre `Session name`
reste un paramètre métier de `session.metrics` porté par les résultats calculés.
Le champ d'affichage `Chart label` surcharge seulement le texte dessiné pour les
labels et marqueurs ; vide, il laisse le texte calculé ou le nom du nœud servir
de repli.

La sortie rendue est choisie explicitement parmi les ports du nœud. Les
catégories session et gap présélectionnent respectivement `session.zone` et
`gap.zone`. Une zone porte une identité et une fin facultative : le runtime
remplace sa version précédente pendant qu'elle évolue au lieu d'empiler un
rectangle par bougie. `LengthBars` peut limiter son extension horizontale et
`HistoryLimit` borne le nombre d'objets conservés. Les extensions gauche/droite
s'appliquent aussi aux rectangles.

La lecture d'un `NumericUpDown` doit retourner exactement le type CLR annoncé
par `IndicatorParameterDefinition`. Convertir séparément `Int16`, `Int32`,
`Int64`, `Single`, `Double` et `Decimal` évite que la promotion numérique d'une
expression conditionnelle transforme silencieusement les entiers en `Decimal`.

Le constructeur Price Action représente chaque configuration active comme un
nœud. Les listes de ports proviennent des `IndicatorDescriptor` et une liaison
n'est acceptée que si les types source et cible sont identiques. Une entrée ne
possède qu'une source et `PriceActionWorkspaceValidator` rejette toute dépendance
circulaire. Les groupes imbriqués utilisent les nœuds logiques AND/OR/XOR, les
comparaisons et les séquences existantes : aucun texte utilisateur n'est exécuté.

Le catalogue du Studio est présenté par familles fonctionnelles plutôt que dans
une liste plate : données/bougies, sélection/historique, mathématiques,
dessin/géométrie, patterns, structure et interactions. `CurrentCandleIndicator`
expose OHLCV sous forme numérique ainsi que quatre `PricePoint` dessinables.
`HistoricalCandleSelectorIndicator` sélectionne par nombre de barres, date UTC ou
extrême sur une fenêtre ; `MatchingCandleSelectorIndicator` mémorise les bougies
pour lesquelles une condition booléenne connectée est vraie.
Les entrées strictement équivalentes sont conservées uniquement comme alias de
compatibilité : elles restent résolubles lors du chargement d'un document mais
ne sont pas proposées dans le catalogue visible. Un test compare critères,
paramètres, séquence, version et biais de tous les presets visibles.

Les constantes, lags, opérateurs unaires et fenêtres numériques glissantes
permettent de composer des formules sans code exécuté. Une fenêtre publie à la
fois son agrégat et sa `TimeSeries`, réutilisable par les régressions. Un nombre
peut devenir un point, puis alimenter niveau, ligne, segment, zone ou rectangle.
`ConditionalRectangleFromPointsIndicator` ne publie sa zone que si son entrée
booléenne est vraie ; les rectangles déjà publiés restent dans l'historique selon
la limite d'affichage. Cette porte conditionnelle permet notamment d'assembler un
FVG trois bougies sans dessiner sur les bougies qui ne respectent pas les critères.
Les recettes de composition sont détaillées dans `PRICE_ACTION_STUDIO.md`.

Le document Price Action de schéma 2 conserve également la géométrie des nœuds
du canvas. L'import accepte encore le schéma 1 et lui attribue automatiquement
une disposition initiale, sans modifier les identifiants ni les connexions métier.
Le contrôle `PriceActionNodeCanvas` ne recalcule aucun indicateur : ses actions
mettent à jour `PriceActionConfigurationStore`, qui reste la source unique du
runtime, de la validation, de la sauvegarde et du rendu sur le graphique.
Ses ancres Candle regroupent visuellement les variantes Number et Point d'un
même niveau OHLC, puis choisissent la clé métier compatible au moment du raccord.
Le comparateur compact ne remplace pas le nœud moteur : il en édite simplement
le paramètre d'opération et conserve ainsi la compatibilité JSON et runtime.

`PriceActionWorkspaceRuntime` est placé avant les adaptateurs dans la liste
`IGraphIndicator`. Il transforme les bougies fixed-point en bougies métier,
exécute `IndicatorGraph`, collecte métriques et événements, puis publie les
sorties. Les presets de structure mutualisent un détecteur de pivots local si
aucun nœud pivot explicite n'est présent. Deux sommets ou creux confirmés sont
comparés avec le tick réel et produisent `pivot.hh`, `pivot.hl`, `pivot.lh` ou
`pivot.ll` au timestamp de formation du pivot ; la confirmation reste acquise
uniquement sur la barre courante, sans look-ahead.

Le JSON du studio utilise le schéma `1`. L'import résout chaque `catalogId`
contre les registres connus et désérialise chaque paramètre avec le type annoncé
par le catalogue. Le document conserve identifiant, nom, description, nœuds,
connexions, références, quatre familles de conditions, sorties et affichage. Une
version inconnue, un composant non enregistré ou une référence orpheline est
refusé ; ni `eval`, ni réflexion vers un type fourni par le JSON ne sont utilisés.

Le bouton `Save` du studio enregistre durablement le document dans la
bibliothèque locale `%LocalAppData%/BacktestApp/PriceActionStudio` et le choisit
comme configuration de démarrage. Les documents sauvegardés apparaissent dans le
menu `Indicateurs`, où ils peuvent être activés ou supprimés. `Reset` vide le
studio et retire la sélection de démarrage sans effacer la bibliothèque ; la
suppression explicite dans le menu efface, elle, le document choisi. Les cinq
anciennes entrées de sessions statiques ne sont plus exposées dans le catalogue
historique, les composants Price Action assurant désormais leur configuration.
Le champ `Indicator name` modifie immédiatement le nom affiché dans la liste
active. `Save` met à jour l'entrée courante tandis que `Save as new` attribue un
nouvel identifiant au même graphe : plusieurs combinaisons nommées peuvent donc
coexister dans la bibliothèque sans que l'enregistrement suivant écrase le
précédent.
Le menu `Indicateurs` utilise des lignes sélectionnables sans case visible : un
fond, un texte et une bordure d'accent indiquent l'état actif selon la charte du
terminal. Les indicateurs standards et plusieurs combinaisons Price Action
peuvent être activés ou désactivés sans fermer le menu. Chaque combinaison active
possède son propre `PriceActionWorkspaceGraph`, donc ses nœuds, son runtime et ses
adaptateurs ne remplacent pas ceux des autres. La sélection multiple est persistée
et restaurée
au démarrage. La croix de la liste active désactive seulement l'indicateur ; la
poubelle du menu supprime explicitement la sauvegarde Price Action.
Le `FlyoutPresenter` et sa surface interne utilisent également les ressources du
terminal : fond élevé, bordure sombre, rayon commun, en-tête avec icône, titres
de section, séparateurs, scroll borné et état destructif de la poubelle.

Le chemin critique incrémental indexe les connexions entrantes par nœud et les
configurations par identifiant. Le catalogue UI est construit une seule fois.
`LocalPivotDetector` conserve exactement sa fenêtre gauche/droite, l'historique
d'événements du runtime est plafonné et chaque sortie respecte sa limite
d'affichage. Une correction de données passe par `Reset` puis rejeu du préfixe :
aucun ancien signal ou objet graphique ne survit à cette reconstruction.

## État actuel

Le dépôt possède désormais un `.editorconfig` commun. Le périmètre de navigation
modifié suit les conventions ci-dessous : API en `PascalCase`, gestion explicite
des ressources et hooks de tests limités à des membres `internal`. La solution
compile sans avertissement.

Le code historique n'a pas été reformaté en masse : quelques fichiers combinent
encore namespaces classiques et file-scoped, blocs expérimentaux ou commentaires
anciens. Les nettoyer avec le composant concerné, dans un changement séparé, afin
de conserver des différences révisables.

## Convention cible pour le nouveau code

- Utiliser quatre espaces, les accolades sur une nouvelle ligne et un type
  principal par fichier lorsque cela reste pratique.
- Préférer les namespaces file-scoped dans les nouveaux fichiers ; ne pas
  convertir un fichier existant uniquement pour le style pendant une correction.
- Utiliser `PascalCase` pour types, propriétés, méthodes, événements et constantes,
  `camelCase` pour paramètres et variables, `_camelCase` pour champs privés.
- Suffixer les méthodes asynchrones par `Async` et propager le
  `CancellationToken` quand l'opération effectue des entrées/sorties.
- Conserver `Nullable` activé et traiter les avertissements sans opérateur `!`
  injustifié.
- Employer `using`/`await using` pour toute ressource `IDisposable`, notamment les
  fichiers et vues mémoire mappées.
- Valider les arguments aux frontières publiques et produire des exceptions
  précises (`ArgumentException`, `InvalidDataException`, `FormatException`).
- Séparer les calculs métier purs de l'UI, du système de fichiers et de `Debug`
  pour permettre des tests déterministes.
- Éviter les méthodes publiques uniquement destinées aux tests. Si une observation
  est nécessaire, préférer un résultat métier immuable ou un membre `internal`
  limité par `InternalsVisibleTo`.
- Supprimer le code mort au lieu de le commenter ; l'historique Git conserve les
  anciennes versions.
- Concevoir chaque parcours pour rester performant et rapide : éviter tout
  recalcul, toute allocation et toute lecture répétée lorsqu'un résultat valide
  peut être conservé, mis en cache ou mis à jour de façon incrémentale. Mesurer
  avant d'ajouter une optimisation complexe et ne jamais sacrifier la justesse
  des données à la vitesse.

## Conception orientée objet

- Concevoir les nouvelles fonctionnalités sous forme d'objets aux responsabilités
  métier clairement définies. Éviter de concentrer la logique dans l'interface,
  des méthodes statiques globales ou des classes « fourre-tout ».
- Avant de créer un type, rechercher les classes, interfaces et services déjà
  présents. Réutiliser ou adapter l'abstraction existante lorsqu'elle porte
  réellement la même responsabilité et que cette évolution reste cohérente.
- Étendre un type par une sous-classe seulement lorsqu'il existe une véritable
  relation « est un » et que le contrat de base reste respecté. Préférer la
  composition et la délégation pour une relation « utilise un » ou pour combiner
  des comportements indépendants.
- Appliquer les principes SOLID : responsabilité unique, extension sans
  modification injustifiée, substitution correcte, interfaces ciblées et
  dépendances dirigées vers des abstractions utiles.
- Encapsuler l'état et préserver les invariants : garder les champs privés,
  limiter les setters publics et faire passer les changements d'état par des
  méthodes métier explicites.
- Utiliser le polymorphisme pour les variantes de comportement stables plutôt
  que des chaînes croissantes de conditions sur un type, un format ou un mode.
- Garder les interfaces petites et centrées sur les besoins de leurs
  consommateurs. Ne pas créer une interface, une classe de base ou une couche
  supplémentaire sans au moins une responsabilité ou un point de variation
  concret.
- Injecter les dépendances externes importantes (fichiers, horloge, conversion,
  stockage) afin de séparer les responsabilités et de permettre des tests
  déterministes. Éviter les dépendances cachées et les singletons mutables.
- Privilégier des objets valides dès leur construction, l'immuabilité pour les
  valeurs métier et des méthodes courtes dont le nom exprime l'intention.
- Respecter la loi de Déméter : un objet collabore avec ses dépendances directes
  et ne traverse pas inutilement leurs structures internes.
- Une classe doit apporter une responsabilité, un invariant ou un comportement
  identifiable. « Utiliser les classes au maximum » signifie exploiter les
  abstractions pertinentes, et non découper artificiellement du code simple en
  types sans valeur architecturale.
- Toute adaptation d'une classe existante doit préserver ses usages actuels ou
  être accompagnée des changements et tests nécessaires. Tester chaque contrat
  public, les variantes polymorphes et les cas limites concernés.
- Répertorier toute nouvelle classe, interface, structure ou record de production
  dans [ARCHITECTURE.md](ARCHITECTURE.md), dans le même changement que sa
  création. Documenter sa responsabilité, son emplacement et la raison pour
  laquelle un type existant ne suffisait pas.
- Centraliser les valeurs répétées et porteuses de sens (couleurs, unités,
  tailles de records, seuils et clés) dans une ressource de thème, une constante
  ou une classe dédiée au domaine concerné. Réutiliser cette source unique au
  lieu de recopier des littéraux dans plusieurs composants.
- Ces valeurs partagées doivent être immuables (`const`, `static readonly` ou
  objet de configuration en lecture seule). Ne pas introduire de variable
  globale mutable : lorsqu'une valeur doit varier par exécution, fenêtre ou jeu
  de données, l'encapsuler dans un objet et l'injecter explicitement.

## Convention d'icônes

- Utiliser `LucideAvalonia` pour les icônes de l'interface et choisir l'icône
  Lucide correspondant précisément à l'action (`FileUp`, `Trash2`,
  `Calendar`, `ArrowRight`, `SquareCenterlineDashedHorizontal`, etc.). Dans la
  version Avalonia 11 de la bibliothèque, ce dernier est le nom historique du
  glyphe désormais appelé `square-axis-dashed-vertical` par Lucide.
- Conserver un trait homogène de `1.8`, une couleur issue des ressources du thème
  et un libellé accessible sur le bouton. Ne pas réintroduire de géométries SVG
  ou `StreamGeometry` copiées manuellement pour les actions déjà couvertes.

## Convention visuelle

- Éviter les bordures purement décoratives, y compris les contours colorés et
  les séparateurs ajoutés sans nécessité fonctionnelle. Structurer l'interface
  avec l'espacement, l'alignement, le contraste des surfaces et la typographie.
- Employer des formes légèrement arrondies pour les contrôles interactifs. Les
  rayons réutilisés proviennent d'une ressource globale telle que
  `Radius.Control`, au même titre que les couleurs `Palette.*`, plutôt que de
  répéter des valeurs locales.
- Une bordure reste acceptable uniquement lorsqu'elle communique un état ou une
  limite indispensable à la compréhension ou à l'interaction.
- Cette convention est appliquée globalement aux `Button`, `ComboBox`, `TextBox`
  et `NumericUpDown`. Les panneaux existants du header, du dock, des réglages et
  de la gestion des caches utilisent désormais les surfaces et l'espacement
  sans contour ni séparateur décoratif.

## Conventions de tests

- Nommer les tests `Methode_Scenario_ResultatAttendu`.
- Structurer clairement préparation, action et assertions sans commentaires
  cérémoniels lorsque le code est explicite.
- Vérifier le résultat métier complet utile, pas seulement l'absence d'exception
  ou la non-nullité d'un constructeur.
- Utiliser des données synthétiques, des dates UTC fixes et des fichiers
  temporaires. Ne pas dépendre de `data/bin` ou de l'ordre du système de fichiers.
- Couvrir cas nominal, bornes, erreurs et régression. Pour la navigation, vérifier
  ordre, quantité, unicité et tous les champs OHLCV/symbole.
- Consulter [TESTING.md](TESTING.md) pour la matrice de couverture et les commandes.

## Mise en application

- `.editorconfig` centralise encodage, indentation et conventions de nommage.
- `MarketData.Core/MarketDataFormat.cs` est la source commune pour les unités,
  l'échelle fixed-point et les tailles de records partagées entre lecture,
  conversion et affichage.
- Les couleurs de l'interface sont définies par les ressources `Palette.*` de
  `App.axaml`. `ChartPalette` les expose au rendu C# et regroupe uniquement les
  couleurs spécialisées des indicateurs.
- [ARCHITECTURE.md](ARCHITECTURE.md) décrit les frontières objet, les règles
  propres aux composants graphiques et le registre des nouveaux types.
- Les règles de style restent des suggestions tant que le code historique n'est
  pas nettoyé ; les activer progressivement comme erreurs.
- La CI devra exécuter la compilation et toute la suite de tests, puis vérifier le format
  sans modifier automatiquement le dépôt.

## Caches de timeframes

- La minute reste la source de vérité dans `data/bin`.
- Le bouton `Convert data` permet de générer plusieurs timeframes en une seule
  lecture : 3, 5, 10, 15 et 30 minutes, 1, 2 et 4 heures, ou 1 jour.
- Les caches sont stockés dans `data/bin/timeframes/<timeframe>` avec le même
  format binaire de 45 octets par bougie et un index local.
- Une bougie agrégée utilise le premier open, le plus haut high, le plus bas low,
  le dernier close et la somme des volumes. Les timestamps sont alignés sur UTC.
- Les trous ne sont pas comblés artificiellement et les doublons aux frontières
  de fichiers sont ignorés.
- Les fichiers `.tmp` sont publiés seulement après une conversion complète ; une
  annulation préserve les caches existants.
- Les boutons de timeframe sont affichés en haut à gauche, après le sélecteur de
  dataset. Ils listent uniquement la source et les caches locaux valides et
  pilotent le timeframe réellement affiché.
- Les boutons `Sell` et `Buy`, placés entre le sélecteur de dataset et les
  timeframes, ouvrent la même instance de `OrderTicketControl`. Le bouton utilisé
  présélectionne le sens correspondant. Le ticket est dessiné par le contrôle,
  reprend les surfaces arrondies et la palette globale, et présente les choix
  Market/Limit/Stop, quantité et sorties sans créer une seconde fenêtre native.
  Son en-tête permet de le déplacer dans la zone graphique ; les zones de
  déplacement, d'action et de saisie utilisent respectivement les curseurs
  adaptés. Market réutilise l'ordre simulé existant au dernier prix affiché.
  Limit ajoute un champ de prix et crée à sa sélection un axe brouillon au
  dernier cours, sans ordre actif. La saisie et le déplacement du libellé sur le
  graphique synchronisent ce prix dans les deux sens. La validation transforme
  le brouillon en véritable Limit au prix saisi ; à prix égal au cours il est
  immédiatement actif, sinon il attend le franchissement existant. Les sorties
  cochées créent dès le brouillon un SL et/ou un TP au nombre de ticks saisi,
  avec un tick NQ de `0,25` ; Buy place le SL dessous et le TP dessus, Sell
  applique le sens inverse. Déplacer l'entrée conserve ces distances ; déplacer
  ou fermer un axe SL/TP met à jour le ticket. La confirmation change l'état du
  même ordre et met à jour ses axes par `(ordre parent, type d'axe)` : elle ne
  duplique ni l'ordre, ni SL, ni TP.
  Fermer le ticket ou changer de type annule le brouillon. Stop reste visible
  mais sa validation est désactivée.
- Le graphique et ses axes forment `ChartAndAxesGroup`, qui contient aussi un
  panneau d'indicateurs redimensionnable et détachable. Ce groupe et sa barre de
  replay de 31 px forment une seule région redimensionnable : la barre reste la
  dernière ligne fixe de cette région et ne peut donc pas absorber le
  redimensionnement du panneau inférieur. Les panneaux `INDICATORS` et
  `WORKSPACE` réutilisent la même coque `DockableWorkspacePanel`, donc leur
  en-tête, leurs icônes et leurs futurs changements de charte restent communs. Le
  panneau `WORKSPACE` occupe toute la largeur sous cet ensemble. Son séparateur
  supérieur règle sa hauteur. Le bouton d'en-tête
  déplace la même instance dans une fenêtre flottante ; l'en-tête déplace alors
  cette fenêtre et le même bouton la rattache à sa rangée précédente. Fermer la
  fenêtre flottante rattache également le panneau, sans recréer ni perdre son
  futur contenu. Lorsqu'il est ancré, le panneau se replie temporairement pendant
  l'ouverture du ticket d'ordre afin de ne pas rogner ses actions, puis restaure
  exactement sa hauteur à la fermeture du ticket.
- Le bouton Lucide `ChartNoAxesCombined`, placé après Buy/Sell, ouvre le catalogue
  central `ChartIndicatorCatalog`. Aucun indicateur n'est actif au démarrage :
  les overlays ne sont instanciés qu'au clic et le CVD ne charge aucune donnée
  tant qu'il n'est pas sélectionné. Les indicateurs actifs du graphique sont
  listés sous OHLCV; ceux à panneau sont listés dans leur panneau. Les deux listes
  réutilisent `ActiveIndicatorListControl`, se réduisent, plafonnent leur hauteur
  à 120 px et activent un défilement vertical au-delà.
- Le bouton `X` d'une ligne retire l'instance, reconstruit uniquement les
  indicateurs graphiques encore actifs et libère le chargement CVD lorsqu'il est
  supprimé. Sans indicateur à panneau, la ligne et le séparateur `INDICATORS`
  disparaissent complètement. La coque détachable possède aussi un bouton de
  réduction; détachée, elle utilise une fenêtre système normalement
  redimensionnable.
- Une bascule de timeframe recharge les bougies autour du timestamp central
  courant et conserve le centre temporel et la vue Y. Le zoom X est conservé
  tant que la nouvelle vue reste dans la limite exceptionnelle. Depuis la
  condition normale, une timeframe inférieure peut afficher jusqu'à 6 144
  bougies; depuis une vue déjà exceptionnelle, une timeframe inférieure revient
  à la cible normale de 1 024. Toute demande supérieure à 6 144 est plafonnée
  sans recentrage. Hors de ces adaptations, les largeurs restent proportionnelles
  au temps : à zoom identique, la cellule d'une bougie 5 minutes occupe exactement
  cinq fois celle d'une bougie 1 minute.
- `ChartCandleWindowPolicy` centralise les limites du graphique : 1 024 bougies
  visibles en condition normale, 6 144 au maximum et 512 bougies préchargées de
  chaque côté. Le buffer circulaire réserve donc 7 168 emplacements fixes. Les
  boutons Previous/Next du volet Debug déplacent cette fenêtre préchargée sans
  doublon, sans perte et restaurent le dernier curseur connu de chaque fichier.
- Au premier cadrage, l'axe X réserve 90 % de sa largeur à exactement 1 024
  bougies continues : la dernière bougie chargée est placée à 90 % de la zone
  du graphique et les 10 % restants restent libres à droite. L'échelle Y est
  calculée uniquement sur les bougies effectivement visibles à l'écran; le plus
  haut et le plus bas conservent chacun 15 % de la hauteur totale comme marge.
  Les bougies hors écran mais présentes dans le buffer ne doivent pas influencer
  ce cadrage initial.
  Un clic droit sur le graphique ouvre un menu contextuel cohérent avec le thème ;
  sa première action restaure exactement ce cadrage initial après un pan ou un
  zoom.
  Le menu contextuel mémorise aussi le prix fixed-point exact sous le curseur.
  `Buy market` et `Sell market` créent une ligne horizontale bleue continue au
  dernier prix de la dernière bougie actuellement affichée et restent immobiles.
  `Buy limit` et `Sell limit` utilisent le prix exact du clic droit et peuvent
  être placés au-dessus ou en dessous du dernier prix courant. Buy/Sell détermine
  le sens du résultat et des protections, pas le sens du déclenchement. Un Limit
  placé au-dessus mémorise `Above` et devient actif quand `H` traverse sa ligne
  vers le haut ; placé en dessous, il mémorise `Below` et devient actif quand `L`
  traverse sa ligne vers le bas. Le prix exactement égal au cours courant est
  refusé puisqu'il ne définit aucun côté à traverser. Seul un glisser commencé sur
  le nom
  `BUY LIMIT #N` ou `SELL LIMIT #N` déplace un ordre en attente, sans pouvoir
  rester égal au prix courant ni invalider ses axes SL/TP. Si le glisser traverse
  le cours courant, le sens `Above`/`Below` est inversé. Dès son déclenchement,
  l'ordre devient `Active`, son déplacement est verrouillé et son cycle SL/TP
  commence à l'évaluation suivante afin de ne pas attribuer au trade un mouvement
  antérieur au déclenchement dans la même bougie. La ligne et l'étiquette de
  l'axe ne démarrent jamais ce déplacement. Chaque ordre possède une fermeture
  Lucide `X` visible,
  dont la couleur suit exactement le texte contrasté de l'étiquette. Le groupe
  nom/boutons est aligné à gauche du graphique. Les boutons Lucide `Shield` jaune
  et `Target` vert créent par glisser un axe horizontal au prix fixed-point exact
  du curseur. Chaque axe enfant possède son propre libellé coloré, se déplace par
  glisser de ce libellé et se supprime avec son propre `X`. Il existe au maximum
  un axe de chaque couleur par ordre bleu ; un nouveau glisser depuis le même
  bouton déplace l'axe existant. Fermer le `X` bleu supprime l'ordre et ses axes
  jaune/vert en cascade. `Close all orders` supprime tous les ordres et axes sans
  recalculer les données de marché. Les icônes d'action officielles Lucide sont
  recolorées au niveau de leurs traits. Le `X` de fermeture reprend directement
  la géométrie à deux diagonales du SVG Lucide fourni, avec un trait arrondi de
  3 px dans la même couleur contrastée que le texte, afin de rester visible avec
  tous les moteurs de rendu Avalonia.
  Les libellés SL et TP affichent également leur résultat potentiel signé en USD,
  par exemple `SL -500 USD` et `TP +500 USD`. Le calcul commun aux ordres Market
  et Limit utilise `NqFuturesContract` : tick NQ de `0,25`, valeur de `5 USD` par
  tick et quantité portée par l'ordre. Tout déplacement d'un axe recalcule ce
  montant directement depuis les prix fixed-point, sans parcourir les données.
  Lorsque le prix d'un ordre ou d'un axe sort verticalement de la vue, son groupe
  de commandes est contraint au bord supérieur ou inférieur du graphique : le
  bouton `X` reste donc accessible pendant un pan ou un zoom.
- Une bougie OHLC décrit quatre prix fixed-point : `O` (`Open`) est le prix
  d'ouverture, `H` (`High`) le prix le plus haut atteint et donc l'extrémité de
  la mèche haute, `L` (`Low`) le prix le plus bas et donc l'extrémité de la mèche
  basse, et `C` (`Close`) le prix de clôture. Le corps relie `O` à `C`. Selon le
  déplacement du prix, `H` ou `L` peut être égal à `O` ou à `C` et la mèche
  correspondante est alors absente.
- Après chaque avance positive réussie de `StepReplay`, commune au bouton Next
  et à Play, les ordres sont évalués chronologiquement avec la timeframe la plus
  fine entre le graphique et le pas choisi dans la liste de replay. Ainsi,
  `graphique 5m / pas 1h` utilise les bougies 5m, tandis que
  `graphique 1h / pas 5m` utilise les tranches 5m. Une avance lit la source une
  seule fois et émet ses agrégats successifs sans rescanner le fichier. Les
  ordres ne sont jamais évalués sur la bougie HTF affichée entière en cours de
  formation. Les
  extrêmes HTF antérieurs à la création de l'ordre ne peuvent ainsi provoquer
  un faux résultat `Invalid`. `H` et `L` détectent immédiatement, dans ce même pas, les traversées
  Limit et les contacts avec SL/TP, y compris les deux protections dans une même
  bougie. Cette règle s'applique aussi à une bougie partielle lorsque le pas de
  replay est inférieur au timeframe affiché. `C` fournit le prix courant et la
  plus-value ou moins-value latente. Un Buy est positif au-dessus de son entrée,
  négatif en dessous et neutre à égalité ; un Sell applique exactement le sens
  inverse. Une tentative qui n'avance pas la timeline ne réévalue pas les ordres.
- Le cutoff de replay est un état temporel indépendant de la timeframe affichée.
  Une bascule de timeframe du graphique ou du pas conserve sa valeur exacte,
  ainsi que l'état Play/Pause et la vitesse. Seul un changement de dataset remet
  volontairement le cutoff à zéro et interrompt Play afin de ne pas reporter un
  instant provenant d'une autre source.
- Un Buy actif n'accepte qu'un SL strictement sous son entrée et un TP strictement
  au-dessus. Pour un Sell, le SL doit être au-dessus et le TP en dessous. Une
  position invalide n'ajoute ni ne déplace l'axe concerné. SL et TP restent
  optionnels et l'ordre reste actif tant qu'aucune limite existante n'est
  atteinte ou qu'il n'est pas fermé manuellement. Ces règles sont identiques
  pour un Market actif et un Limit après son déclenchement.
- Les résultats utilisent un stockage signé compact : `-1` signifie que SL et
  TP ont été touchés dans la même bougie (`Invalid`), `0` un déclenchement SL et
  `1` un déclenchement TP. Une clôture manuelle est enregistrée séparément avec
  son prix de sortie et sa plus-value ou moins-value réalisée. Tout résultat
  automatique supprime l'ordre Market parent et ses axes SL/TP en cascade.
- Un Limit encore `Pending` est évalué avec la plage complète `H`/`L` de la
  bougie qui traverse son entrée. Si cette même bougie touche à la fois son SL
  et son TP, il est clôturé directement en `Invalid` sans jamais devenir
  `Active`; cette règle est identique pour Buy et Sell et couvre corps et mèches.
- Le panneau `WORKSPACE`, placé sous les contrôles de replay lorsqu'il est ancré,
  présente ce bilan dans l'onglet `Résumé` et affiche les nombres et pourcentages
  de SL, TP et résultats invalides. Le
  dénominateur est l'ensemble des résultats automatiques résolus; les clôtures
  manuelles en sont exclues. La valeur nette SL/TP additionne uniquement leurs
  résultats réalisés fixed-point. Ces compteurs sont maintenus au fil des fins
  d'ordre et ne reparcourent pas l'historique à chaque bougie.
  Le bouton `Reset` remet uniquement cette fenêtre statistique à zéro :
  l'historique des ordres est préservé et les résultats suivants alimentent un
  nouveau bilan immédiatement publié à l'interface.
- L'onglet `Stratégie` construit un arbre logique. Une comparaison `>`, `>=`,
  `<`, `<=` ou `=` et un `BETWEEN` inclusif peuvent rester seuls ou être ajoutés
  dans un groupe nommé. Un groupe AND ou OR peut contenir des feuilles et
  d'autres groupes sans limite de profondeur; il équivaut à des parenthèses dans
  l'expression. Le groupe racine et chaque imbrication exposent directement leur
  nom et leur opérateur `AND`/`OR`; un groupe sans nom reçoit automatiquement
  `Imbrication 1`, `Imbrication 2`, etc. Les groupes imbriqués doivent contenir
  au moins deux éléments lors de la validation.
- Le sélecteur de groupe parent affiche la hiérarchie avec indentation. L'arbre
  réutilisable `StrategyTreeControl` montre la même structure avec des sections
  repliables, une indentation par niveau et une sélection persistante pour la
  suppression. Les conditions et groupes sont réordonnables par glisser-déposer;
  déposer sur la poignée d'un groupe insère avant celui-ci, tandis que déposer
  sur son contenu crée une imbrication. Les cycles sont refusés. Le bouton
  `Reset` vide l'éditeur, restaure une racine `AND` et recommence la numérotation.
  Les seuils de prix sont convertis une seule fois en fixed-point
  d'échelle `10^9`; le volume reste entier. `StrategyBuilder` reconstruit
  immuablement uniquement la branche modifiée, de sorte qu'une
  `StrategyDefinition` créée ne change plus avec l'éditeur. Son évaluation AND,
  OR, comparaison et BETWEEN est indépendante de l'interface. La stratégie
  validée est évaluée sur la dernière bougie réellement affichée après chaque pas
  Previous, Next ou Play; son résultat `TRUE`/`FALSE` apparaît dans le panneau
  Debug. Un Reset retire également ce résultat actif.
- Les étiquettes portées par les axes utilisent `ChartAxisLabelRenderer`. Les
  variantes standard, accentuée, neutre, jaune et verte prennent exactement la
  couleur de leur axe comme fond. Le texte et les icônes deviennent automatiquement
  noirs ou blancs selon le meilleur contraste. Elles partagent le même rayon
  arrondi, la même typographie et les mêmes règles de mesure.
- `ChartAxisValueFormatter` affiche l'axe X en UTC sous la forme
  `mar. 1 Dec. 2026 15:30`. L'axe Y affiche toujours les centièmes, une virgule
  décimale et des espaces ordinaires entre milliers, par exemple `28 325,12`.
- Les boutons de timeframe placés près du sélecteur de dataset pilotent le
  timeframe affiché. Le sélecteur de timeframe du dock inférieur est réservé au
  pas de lecture et reste indépendant du graphique, tout comme le sélecteur de
  vitesse (`x0.2` à `x100`). Ces contrôles reprennent le même fond, la même
  hauteur, le même rayon et l'absence de bordure du sélecteur de dataset.
- Un glisser horizontal directement sur l'axe X étire ou comprime l'échelle du
  temps. Le timestamp situé sous le point d'ancrage reste fixe, comme avec la
  molette, et la vue Y n'est pas modifiée. Un glisser dans la zone du graphique
  conserve son rôle de déplacement horizontal et vertical.
- `Jump to date` utilise les contrôles Avalonia natifs `Calendar` et `TimePicker`
  (format 24 heures), bornés par la première et la dernière date de l'index
  actif. Après validation, la recherche binaire cible la première bougie UTC à
  partir de la date et de l'heure choisies. Une sélection sans bougie disponible
  ensuite le même jour est refusée sans déplacer le graphique.
- Le dock inférieur place Rewind tout à gauche, puis les emplacements réservés
  `Previous`, `Play` et `Next`, le saut de date, la vitesse et le pas de lecture.
  `Previous` et `Next` déplacent la limite du replay d'un pas choisi dans le
  sélecteur inférieur, indépendamment du timeframe affiché. Play appelle cette
  même action Next en continu : `x0.2` signifie un pas toutes les 5 secondes,
  `x0.5` un pas toutes les 2 secondes, `x1` un pas par seconde et `xN`, N pas
  par seconde. Son icône devient `Pause`, Next est désactivé pendant la lecture,
  puis tous deux retrouvent leur état initial à la pause. La lecture s'arrête
  automatiquement lorsqu'aucun pas supplémentaire n'est possible. Les
  sélecteurs inférieurs n'altèrent jamais le timeframe affiché et aucun texte
  d'aide redondant n'occupe le dock.
- Lorsque le pas de replay égale le timeframe affiché, Next révèle exactement
  une bougie. Lorsqu'il est supérieur, toutes les bougies d'affichage couvertes
  par ce pas sont révélées. Lorsqu'il est inférieur, `ReplayTimeline` reconstruit
  OHLCV depuis le dataset source le plus fin jusqu'à la limite courante : la
  dernière bougie reste en formation et évolue sans lire ses données futures.
  Previous applique exactement le déplacement inverse. Ces actions conservent
  le centre et les zooms du graphique. Les bornes de la timeline source sont
  mises en cache à sa configuration afin que chaque pas Play ne relise pas les
  fichiers de début et de fin.
- Le bouton Lucide `Bug`, placé à droite de Settings dans le header, ouvre un
  panneau de navigation technique. Ses contrôles `DebugPreviousButton` et
  `DebugNextButton` portent seuls l'ancien comportement de chargement des
  fenêtres de fichiers, via `ClickDebugPrevious` et `ClickDebugNext`. Les panneaux
  Debug et Settings sont mutuellement exclusifs afin de ne pas se superposer.
- Le sélecteur voisin affiche l'instrument, le contrat principal connu, le nom
  du dataset et son intervalle source sous la forme
  `NQ / NQZ26 (mbo 1s)`. Pour un ancien manifeste sans symbole principal, le
  contrat se replie sur `NQ`; une sélection change immédiatement la base du
  graphique. Les valeurs `O`, `H`, `L`, `C`, `V` et la variation sont disposées
  verticalement sous ces sélecteurs, alignées sur leur bord gauche et en
  superposition, sans réserver une barre horizontale au-dessus du graphique.
- `Rewind` est une bascule. Quand elle est active, le pointeur conserve
  l'accrochage à la bougie et le libellé UTC sur l'axe X du crosshair existant,
  mais affiche uniquement une ligne verticale continue avec le bleu d'accent
  `#134EC3`. Un second clic restaure le crosshair gris pointillé complet.
- `ChartCrosshair` possède l'état partagé par les modes standard et Rewind :
  position, visibilité, bougie survolée, style et rendu des libellés d'axes. En
  mode standard, sa ligne horizontale pointillée conserve sa couleur et son
  trait, tandis que son prix est affiché sur Y par le même
  `ChartAxisLabelRenderer` que les autres lignes du graphique.
  `CandleChartControl` lui transmet les événements et les coordonnées calculées,
  sans dupliquer cet état dans le contrôle.
- En mode Rewind, le libellé de l'axe X utilise le fond bleu d'accent
  `Palette.Accent` et le texte blanc `Palette.OnAccent`. Les commandes de fenêtre
  utilisent exclusivement les icônes Lucide `Minus`, `Square` et `X`.
- Toujours en mode Rewind, `ChartCrosshair` applique uniquement à droite de la
  ligne un voile noir neutre d'alpha `0xA8` (environ 66 %), limité au rectangle
  du graphique. Il assombrit le rendu déjà composé sans modifier les couleurs
  globales, notamment `Palette.Negative` qui reste `#F23645`.
- Un clic gauche dans le graphique en mode Rewind identifie d'abord la bougie
  sous la ligne, désactive le mode et saute à la fin inclusive de la bougie
  précédente selon la durée du timeframe actif. La recherche traverse la
  frontière du fichier précédent. S'il n'existe aucune bougie antérieure, le
  mode est désactivé sans déplacer la vue. La barre d'outils est synchronisée par
  l'événement `RewindModeChanged`.
- Ce saut active `ChartReplayState` à la fin de la bougie précédente. Les bougies
  postérieures peuvent rester dans le buffer, mais elles sont exclues des corps
  de bougies, du survol, du prix courant, de l'auto-échelle et des indicateurs.
  Une navigation explicite par `Debug Previous`, `Debug Next`, un nouveau Jump
  ou un changement de timeframe quitte cette limite de replay.
- Le centre temporel peut rester compris entre le début de la première bougie et
  la fin de la dernière bougie chargée. Cette borne évite qu'un saut Rewind en
  bord de fichier soit annulé par un recentrage automatique.

## Jeux de données OHLCV JSON locaux

- `Import data` ouvre le sélecteur de dossiers natif. Le dossier peut être situé
  n'importe où sur l'ordinateur et contenir plusieurs journées de données.
- Seuls les fichiers `*.ohlcv-<intervalle>.json` sont convertis. Les fichiers
  annexes tels que `condition.json`, `manifest.json` et `metadata.json` sont
  volontairement ignorés.
- Le format attendu est un objet OHLCV par ligne avec `hd.ts_event`, `open`,
  `high`, `low`, `close` et `volume`; `symbol` est facultatif. Tous les fichiers
  sources restent inchangés.
- L'intervalle est détecté depuis les noms de fichiers puis reste modifiable dans
  l'interface. Il devient la base du dataset et peut être `1s`, `1m`, `5m` ou
  toute autre valeur valide jusqu'à sept jours.
- Le contrat binaire utilise un `Int64` Unix en nanosecondes pour X. Les prix
  OHLC sont conservés comme `Int64` fixed-point pour Y avec une échelle `10^9`;
  aucune conversion en flottant n'intervient pendant l'import ou l'agrégation.
  Le graphique réutilise directement ces timestamps depuis la mémoire mappée et
  ne produit les libellés UTC lisibles (`HH:mm`, date et heure, ou
  `jj/MM/aaaa` au dézoom maximal) qu'au
  moment du rendu. La conversion en pixels reste uniquement une opération UI.
- Pour un dossier dont `metadata.json` déclare `NQ.FUT`, l'import réutilise le
  mode historique de `Program.cs`/`ConvertJson` : le contrat trimestriel actif
  est sélectionné avant le dédoublonnage des timestamps. Les spreads et contrats
  hors trimestre ne peuvent donc pas remplacer une bougie du contrat actif. Le
  mode générique reste utilisé pour les autres instruments.
- Le filtre anti-corruption du graphique accepte les prix fixed-point réalistes
  jusqu'à `1 000 000 × 10^9` et contrôle la cohérence complète de OHLC. L'ancien
  plafond brut `10^13`, trop faible pour NQ, ne doit pas être réintroduit.
- Les imports sont publiés atomiquement sous `data/datasets/<nom>` avec le format
  binaire de 45 octets, un `.bin` par fichier journalier, `_index.bin` et
  `dataset.json`. Un échec ou une annulation
  ne conserve aucun import partiel et un nouvel import n'écrase jamais l'ancien.
- Le sélecteur de dataset du bandeau du graphique permet d'utiliser immédiatement
  l'import comme base du graphique. `Convert data` agrège ensuite cette base vers
  des minutes supérieures uniquement si la cible est divisible par l'intervalle
  source.
- Les timeframes sont saisis dynamiquement et plusieurs cibles peuvent être
  converties ensemble. Les caches sélectionnés peuvent être supprimés depuis la
  même fenêtre; le dataset source et le cache actif sont protégés.
- `Delete local` supprime entièrement le dataset importé sélectionné après une
  double confirmation : fichiers `.bin`, `_index.bin`, manifeste et tous ses
  caches de timeframes. Le graphique revient d'abord sur NQ afin de libérer les
  fichiers mémoire-mappés. Le dataset NQ d'origine et les JSON sources restent
  toujours protégés.

## Jeux de données MBO locaux

- Un dossier contenant des fichiers JSONL `*.mbo.json` est détecté séparément
  du format OHLCV. Le format CSV n'est plus accepté afin de n'avoir qu'un seul
  contrat d'entrée MBO. Les fichiers JSON sources restent inchangés.
- Chaque événement conserve `ts_recv`, `hd.ts_event`, `hd.rtype`, `hd.publisher_id`,
  `instrument_id`, `action`, `side`, `price`, `size`, `channel_id`, `order_id`,
  `flags`, `ts_in_delta`, `sequence` et `symbol` dans un fichier `*.mbo.bin`.
  `MboBinaryReader` fournit un accès indexé à ces enregistrements après import.
- Les symboles sont stockés sans perte dans une table `*.mbo.symbols.json`. Le
  binaire MBO possède un en-tête versionné et des enregistrements fixes de
  57 octets afin de permettre un futur accès mémoire-mappé.
- Les événements `action=T` du premier symbole négocié deviennent en parallèle
  des bougies OHLCV 1 seconde. Les événements `F`, `C`, `A` et autres restent
  disponibles dans le MBO, mais ne sont pas comptés deux fois dans le volume.
- Pour une requête `NQ.FUT`, les bougies utilisent le contrat trimestriel actif;
  les contrats éloignés restent tous conservés dans le binaire MBO. Un fichier
  journalier sans transaction est accepté et conserve ses événements de carnet
  sans fabriquer de fausse bougie.
- Cette vue 1 seconde utilise directement les timestamps Unix nanoseconde et les
  prix fixed-point du JSON. Elle rend immédiatement compatibles graphique,
  navigation, Jump et conversion vers les timeframes en minutes.
- L'import est publié atomiquement. Un champ invalide, un fichier désordonné, un
  chevauchement, une annulation ou une absence de transaction ne laisse aucun
  dataset partiel.
- Si `metadata.json` contient une limite de requête atteinte, l'import conserve
  tous les enregistrements disponibles mais marque explicitement le dataset
  partiel : les événements absents du téléchargement ne peuvent pas être recréés.
  Lorsque `manifest.json` est présent, la taille et le SHA-256 de chaque JSON sont
  aussi comparés aux valeurs annoncées. L'empreinte est calculée pendant la
  conversion, sans seconde lecture du fichier. Les fichiers concernés et la
  cause restent enregistrés dans `dataset.json` et l'interface affiche un
  avertissement après l'import.

## Jeux de données MBP-10 locaux

- Un dossier `*.mbp-10.json` est détecté comme une source distincte de OHLCV et
  MBO. En présence du manifeste Databento, seuls les fichiers dont la taille
  correspond exactement à `manifest.json` sont importables. Les téléchargements
  incomplets, les journées encore absentes et les fichiers étrangers au manifeste
  sont ignorés explicitement et consignés dans le manifeste local.
- Chaque ligne conserve `ts_recv`, l'en-tête `hd`, `action`, `side`, `depth`,
  `price`, `size`, `flags`, `ts_in_delta`, `sequence`, `symbol` et exactement dix
  niveaux bid/ask avec prix, quantités et nombres d'ordres. Les timestamps sont
  des `Int64` Unix nanoseconde et tous les prix sont des `Int64` fixed-point
  d'échelle `10^9`; un prix de niveau JSON `null` reste distinct de zéro.
- Le fichier `*.mbp-10.bin` utilise un en-tête versionné, une table de symboles
  et des enregistrements fixes de 369 octets. `Mbp10BinaryReader` offre un accès
  direct par index sans reparcourir le JSON.
- La conversion lit chaque fichier séquentiellement par lots, puis répartit le
  parsing JSON sur un nombre de workers calculé à partir des processeurs logiques
  et de la mémoire disponible. Un cœur reste réservé à l'interface, le parallélisme
  est plafonné pour éviter la pression mémoire et les écritures utilisent un
  tampon de 4 Mio. L'ordre source et le format fixe restent inchangés : cette
  optimisation n'ajoute aucun coût à la lecture indexée après import.
- Pour NQ, seules les transactions `action=T` du contrat trimestriel actif
  alimentent les bougies OHLCV 1 seconde du graphique. Tous les contrats et
  toutes les autres actions restent néanmoins disponibles dans le binaire de
  profondeur. Cette vue dérivée fonctionne avec navigation, Jump et conversion
  de timeframe comme les datasets existants.
- Le SHA-256 annoncé est calculé pendant la conversion, sans seconde lecture du
  JSON. Une empreinte différente, un fichier qui change de taille pendant
  l'import, une ligne invalide ou un chevauchement annule la publication complète.
  Le dataset local est marqué `IsPartial` tant que le manifeste officiel contient
  des fichiers incomplets ou absents. Le dossier de test officiel actuellement
  présélectionné par l'interface est `D:\main\Documents\Dev\Data\ftp\ftp`.
- La fenêtre d'import affiche une progression globale en octets et la journée en
  cours. L'annulation est contrôlée entre les lots et conserve la publication
  atomique.

## Cumulative Volume Delta Databento

- L'onglet CVD contient un vrai `CvdChartControl` et non un placeholder. Il lit
  en arrière-plan les `.mbo.bin` ou `.mbp-10.bin` du dataset actif via
  `CvdDatasetLoader`, sans revenir au JSON. La série reste limitée à un instrument
  physique; le libellé logique `NQ front contract` sélectionne le premier contrat
  physique disponible sans mélanger automatiquement les échéances.
- Le chargement UI construit une seule série CVD de base à 1 seconde par source
  et instrument. Un changement de timeframe ne rouvre pas les binaires MBO ou
  MBP-10 : `CvdCandleAggregator` projette cette base en mémoire, en arrière-plan,
  et annule une projection devenue obsolète. Le cumul n'est donc jamais recalculé
  depuis les Trades lors d'un passage de 1 seconde à 5 minutes.
- Le chargement initial affiche son pourcentage réel. La lecture CVD des binaires
  MBP-10 ne matérialise pas les dix niveaux du carnet inutiles au Delta. Les
  diagnostics de qualité comptent toutes les anomalies mais ne conservent que
  les 4 096 premières descriptions, afin qu'un flux de plusieurs millions
  d'événements ne puisse pas saturer la mémoire.
- `ChartTimeViewport` porte le centre temporel et les secondes par pixel partagés
  par le graphique OHLCV et le CVD. Un pan ou zoom horizontal du CVD déplace les
  deux timelines, et tout déplacement du graphique principal invalide le CVD.
  Le CVD conserve toutefois une échelle Y autonome, recalculée sur ses seules
  valeurs visibles et sur la hauteur courante de son panneau ancré ou détaché.
- `ChartPlotLayout` garantit aux deux graphiques les mêmes largeurs d'axe Y,
  hauteur d'axe X et marge supérieure, afin que leurs graduations temporelles
  restent alignées lorsqu'ils partagent la même largeur.

- `CvdEventNormalizer` accepte les timestamps Unix nanoseconde numériques ou
  textuels et ISO 8601 jusqu'à neuf chiffres fractionnaires. Le parseur MBO
  d'import partage cette précision. Le calcul utilise `hd.ts_event` sans passage
  par des ticks `DateTime` qui tronqueraient les nanosecondes.
- Le pipeline sépare lecture (`CvdSourceReader`), normalisation, filtrage
  (`CvdTradeFilter`), delta (`CvdDeltaCalculator`) et agrégation
  (`CumulativeVolumeDeltaProcessor`). Les binaires MBO/MBP-10 sont lus par index
  séquentiel et le JSON ligne par ligne. Un callback de sortie évite de conserver
  les bougies produites.
- Seule `action=T` est comptée. B ajoute `size`, A le soustrait et N conserve le
  cumul tout en alimentant `unknown_volume`. A/C/M/R/F sont ignorés : `R` ne
  remet jamais le CVD à zéro et Trade/Fill ne sont jamais additionnés ensemble.
- Chaque transaction modifie le cumul avant l'agrégation. Les intervalles vides
  sont émis à plat. `CvdCandle.Validate` impose les égalités delta, clôture et
  volume ainsi que les bornes OHLC. Le résultat final est indépendant de la
  timeframe et du mode courbe/bougies.
- L'état est séparé par `(publisher_id, instrument_id, symbol)`. Une série
  continue exige une politique explicite : échéances séparées, reset au rollover
  ou conservation du cumul. Une instance refuse de mélanger MBO et MBP-10.
- Les resets `None`, journalier, hebdomadaire, RTH 08:30, ETH 17:00 et heure
  personnalisée s'ancrent dans le fuseau configuré. Les identifiants supportés
  sont `America/Chicago`, `America/New_York`, `Europe/Paris` et `UTC`.
- La déduplication utilise une empreinte composite (timestamp, instrument, côté,
  taille et séquence) : ni `sequence` ni `order_id` n'est unique seul. La fenêtre
  possède une capacité FIFO stricte. Les gaps de séquence, `F_MAYBE_BAD_BOOK`,
  `F_BAD_TS_RECV`, flags publisher et événements tardifs sont signalés; les
  bougies concernées par un gap irrécupérable sont marquées incomplètes.
- Le calcul est strictement incrémental, ne trie pas rétrospectivement le flux et
  ne rouvre jamais une bougie déjà émise, ce qui empêche le look-ahead bias et
  rend identiques les chemins backtest et temps réel.
