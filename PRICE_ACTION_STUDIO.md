# Price Action Studio — compositions personnalisées

## Familles du catalogue

- **Market Data & Candles** : bougie courante, OHLCV et métriques atomiques.
- **Candle Selection & History** : bougie située N barres avant, à une date UTC,
  extrême d'une fenêtre ou dernière bougie respectant une condition connectée.
- **Math & Transforms** : constantes, valeur précédente, opérations binaires et
  unaires, comparaisons, logique et fenêtres glissantes.
- **Drawing & Geometry** : conversion nombre → point, niveaux, lignes, segments,
  rectangles, régressions et courbes.
- **Market Structure / Interactions** pour la structure de marché et les réactions aux niveaux.

Les connexions sont typées : `Number` ne se connecte qu'à `Number`, `Point` à
`Point`, etc. Un nœud peut calculer sans être visible en décochant `Visible`.
Visual Graph conserve les composants génériques et les presets de structure,
de mouvement et de réaction. Le moteur générique et l’alias de retest sont masqués.
Les configurations de chandeliers et de figures se construisent dans Pattern Builder.
Un ancien graphe qui référence un composant retiré reste enregistré, mais ne
peut plus être activé. Au démarrage, les autres graphes compatibles restent actifs.

## Éditeur visuel

L'onglet **Visual graph** représente chaque configuration par une carte. Un
glisser-déposer ou un double-clic sur un composant du catalogue l'ajoute au canvas. Pour
connecter deux cartes, cliquer d'abord sur un port de sortie à droite, puis sur
un port d'entrée à gauche. Les noms techniques sont traduits : `left` devient
**Value A**, `right` devient **Value B** et `condition` devient **Draw if**.

Le bandeau permet de zoomer, dupliquer ou supprimer une sélection et annuler ou
rétablir les actions du canvas. `Ctrl` + clic sélectionne plusieurs cartes. La
carte Candle expose directement Open, High, Low, Close et leurs points ; les
cartes Rectangle et Line montrent leur géométrie et leurs extrémités connectables.
Les entrées encore obligatoires sont signalées en rouge. Une comparaison affiche
sa phrase complète, par exemple `Low of Current > High of Candle -2`. Le nom d'une
carte est directement éditable dans son en-tête ; `Ctrl` + molette règle le zoom
et les raccourcis `Ctrl+Z`, `Ctrl+Y` et `Suppr` pilotent le canvas.

La sortie indiquée dans le pied de chaque carte utilise le même adaptateur que
la liste des indicateurs : toute modification du canvas reconstruit donc le
runtime existant et met à jour le graphique sans moteur de calcul parallèle.

Sur une carte Candle, les quatre points violets sont placés directement aux
niveaux H, C, O et L de la mèche ou du corps. Un seul clic sur un niveau suffit :
le Studio choisit automatiquement sa sortie numérique pour un calcul, ou sa
sortie Point pour un dessin. La courbe part ensuite de la hauteur OHLC concernée.

Le comparateur est présenté comme une ligne compacte : ses deux extrémités
reçoivent les valeurs et le symbole placé au-dessus (`>`, `≥`, `<`, `≤`, `=`,
`≠` ou `≈`) est modifiable directement. Sa sortie booléenne reste connectable à
une condition logique ou à **Draw if**. L'onglet **Properties** et le panneau
**Typed Connections** restent disponibles pour toutes les opérations manuelles,
les sorties avancées et la suppression explicite d'une connexion.

## Pattern Builder — première bougie

L'onglet **PATTERN BUILDER** possède sa propre surface graphique, sans axe ni
quadrillage. Elle dispose de son propre déplacement et de son propre niveau de
zoom ; ces valeurs ne modifient pas la navigation de **VISUAL GRAPH**.

À sa création, cet espace affiche uniquement la bougie courante `N`, avec
`X = 0`. Il réutilise le rendu OHLC de prévisualisation et son domaine initial
0–100 : le corps et les deux mèches proviennent donc bien des quatre valeurs
Open, High, Low et Close. La bougie est initialisée en mode **Both**, avec la
couleur bleue du thème.

Un clic droit sur `N` propose **Nombre de bougies précédentes…**. La valeur
entière `X >= 0` ajoute `N - X` à gauche jusqu'à `N - 1`, ou retire les bougies
historiques excédentaires. Les bougies conservées gardent leur identifiant et
leur `BarsAgo` ; `N` reste obligatoire et à droite. Cette action n'est pas
proposée sur les bougies historiques.

La direction se règle dans **Paramètres**. Le mode **Both** conserve la
couleur bleue et n'impose aucune direction réelle. **Bullish** impose
`Close > Open` et utilise la couleur positive du graphique ; **Bearish** impose
`Close < Open` et utilise sa couleur négative. En l'absence de géométrie
explicitement configurée, chaque changement recalcule les positions depuis
l'ancre historique la plus ancienne avec un pas constant, sans accumuler les
décalages au fil des modifications. Une bougie suivante en mode Both s'aligne
sur la précédente.

Une bougie dont la direction diffère de Both affiche sa référence `N - X` :
au-dessous en Bullish et au-dessus en Bearish. Le retour à Both restaure
l'alignement par défaut et retire cette annotation.

Au survol, un cercle repère le High ou le Low et les bords du corps
s'épaississent sur toute leur largeur. Un clic gauche affiche la référence et
la valeur de prévisualisation dans la barre de zoom. De haut en bas, les bords
désignent BodyHigh et BodyLow en Both, Close et Open en Bullish, Open et Close
en Bearish. Le clic transmet l'identifiant de la séquence et la sélection
structurée, y compris les caractéristiques superposées, sans créer de lien.

Dans le Pattern Builder, un clic droit sur N ou une bougie précédente ouvre
le menu de cette bougie. « Paramètres » permet de modifier la direction et les
quatre prix de prévisualisation. « Appliquer » vérifie les valeurs avant de
mettre à jour la séquence. « Annuler » conserve la séquence initiale.
Seule N permet de modifier
le nombre de bougies précédentes. Un clic droit dans le vide reste sans effet.

### Évaluation ponctuelle sur le graphique principal (§56)

Dans **Pattern Builder**, cliquez sur **Évaluer sur le graphique** pour tester
la configuration en cours, même sans l’enregistrer. N désigne la dernière bougie
disponible dans le tampon du graphique principal, limitée par le curseur du
replay. Le survol et le déplacement de la vue ne sélectionnent pas N.
Le résultat indique l’heure d’ouverture UTC et les prix OHLC du marché.
Relancez le test après un changement de période ou une avancée du replay.
Une modification du pattern efface le précédent résultat.

Les directions, comparaisons, groupes et presets utilisent les prix du graphique
à leur échelle réelle. La prévisualisation reste indépendante. Les moyennes
peuvent lire au-delà de X dans l’historique chargé. Une bougie en formation
utilise uniquement les intervalles sources terminés. Si la coupure traverse
un intervalle source ou si des données manquent, le test indique **Indisponible**.
**Invalide** signale une erreur de calcul ou des OHLC incohérents.
**Faux** signifie que les conditions évaluées ne sont pas satisfaites.

### Détection historique (§57)

Dans **Pattern Builder**, cliquez sur **Historique…** pour analyser le pattern
courant, même sans l’enregistrer. La fenêtre indique la période UTC et le nombre
de bougies clôturées chargées dans le graphique principal, préchargement inclus.
En replay, la bougie en formation et les bougies futures sont exclues.
La recherche se limite au tampon chargé. Elle ne parcourt pas les autres fichiers
du jeu de données.

Chaque bougie devient N à son tour. Le numéro commence à 1 pour la plus
ancienne bougie chargée. Les bougies de même horodatage conservent leur ordre
dans le graphique et sont évaluées séparément. Les premières lignes peuvent indiquer
**Indisponible** si le pattern ou ses moyennes exigent davantage de recul.
Le menu affiche les détections les plus récentes en premier, ou toutes les
bougies si aucune ne correspond. Filtrez les résultats pour examiner les
conditions fausses, les données manquantes ou les erreurs avec leurs prix OHLC.
Fermer la fenêtre interrompt l’analyse en cours. Rouvrez-la pour actualiser
les résultats après une modification du pattern ou du graphique.

### Indicateurs personnalisés (§58) — phases 2 à 4 (§24)

**Premiers rectangles.** Dans Pattern Builder, ouvrir **Rectangles et lignes** puis
**+ Nouveau rectangle**. Choisir le côté ou la diagonale puis **Choisir les
deux points** et cliquer dans l'ordre indiqué. A et B sont les coins haut
gauche et haut droit, C et D les coins bas gauche et bas droit. Pour un côté
vertical, compléter la position du côté opposé. Pour un côté horizontal,
le premier clic fixe le niveau commun et le second fixe la position droite.
Régler séparément le niveau opposé.

Les positions sont signées en bougies depuis N. Pour encadrer la hauteur de
N sur les deux intervalles précédents, saisir `-2` et `0` puis choisir High et
Low de N. Les points jaunes indiquent les coins initiaux finis. Cliquer sur **Ajouter** ou
**Appliquer**, puis **Enregistrer** pour conserver le pattern. Changer de
sélection ou fermer le panneau abandonne le brouillon. Les rectangles
appliqués participent à Annuler et Rétablir. Le format v5 accepte les patterns
v1 sans dessin, les rectangles v2 exprimés en bougies, les dates v3 et les
options des rectangles v4.

**Étape 7/15 — ancrages temporels (§6.1 et §10).** Pour chaque côté, choisir
un nombre signé de bougies depuis N, un décalage entier en minutes depuis N
ou une date UTC au format `AAAA-MM-JJ HH:mm`. Les niveaux de prix restent
indépendants de ces choix. Un clic sur une bougie pendant la sélection
graphique redéfinit la borne X correspondante en bougies.

Dans **Axe simulé du pattern**, régler la date UTC de N et le pas en minutes.
Par défaut, N vaut `2000-01-01 12:00` et le pas vaut 15 minutes. L’axe est
commun aux rectangles et validé avec **Ajouter** ou **Appliquer**. Pour le
cas 6, choisir les minutes des deux côtés et saisir `-30` et `60` avec
High de N − 2 et Low de N − 1. Le rectangle couvre six intervalles simulés
au pas de 15 minutes et trois au pas de 30 minutes. Une borne en bougies
conserve sa position quand le pas change. Aucun prix futur n’est lu.
L’axe sert uniquement à l’aperçu, sans conversion des rangs en dates de marché.

#### Étapes 8 à 15 — configuration graphique (§8.3, §§10, 12–15, 19–20)

**Largeur et hauteur.** Dans **Largeur initiale**, garder les deux bornes
indépendantes ou partir d’un côté et choisir un nombre entier positif de
bougies ou de minutes. La flèche indique le sens de construction. Dans
**Hauteur initiale**, choisir deux niveaux ou une distance en prix, ticks
entiers ou expression, vers le haut depuis le bas ou inversement. L’aperçu
utilise le tick NQ de l’application (0,25). Les niveaux finis peuvent
eux-mêmes utiliser une expression.

**Conditions.** Choisir **Hauteur · Expression…**, définir la valeur par
défaut puis ajouter des cas. Le premier groupe vrai, de haut en bas,
sélectionne sa formule. Pour le cas 7, partir du Low de N, choisir une
hauteur vers le haut, utiliser Range × 50 % par défaut et Body × 2 si
Close > Open. L’éditeur utilise les presets du pattern. La condition
géométrique ne modifie ni les bougies ni la détection. Les erreurs de
calcul et les bornes inversées bloquent l’application du brouillon.

**Infini et apparence.** Les côtés ouverts sont explicites, sans niveau
numérique ni trait au bord du cadre. La projection les découpe au rendu.
Dans **Apparence**, régler séparément visibilité, couleur `#RRGGBB` et
opacité de 0 à 100 % du fond et du contour, puis épaisseur et style du
trait. Le cache de l’aperçu par identifiant réutilise la géométrie lors
d’un changement de style ou de zoom. Une nouvelle séquence résolue vide
ce cache.

**Prolongements.** Régler séparément gauche, droite, haut et bas. Les
durées partent de la borne initiale, les dates relatives partent de N.
Pour le cas 10, choisir 20 bougies à droite et 10 ticks en haut. Les points
d’ancrage restent à leur place. Un prolongement conditionnel vertical
demande aussi une expression de distance. L’aperçu montre le prolongement
actif avant son arrêt.

**Invalidation.** Ajouter une ou plusieurs conditions. N représente la
détection et M une clôture ultérieure. Les termes InitialTop, InitialBottom
et InitialHeight décrivent les niveaux initiaux. RectangleTop,
RectangleBottom et RectangleHeight décrivent les limites effectives.
Une limite ouverte ne peut pas servir de prix. Choisir la suppression seule
ou combiner les arrêts par axe avec une nouvelle apparence. Le panneau
configure ces actions sans simuler les futures bougies M.

**Persistance.** L’enregistrement conserve les définitions et exclut le
cache. La duplication remappe les bougies et les règles. Retirer les
références d’un rectangle avant de supprimer ses presets ou ses bougies.
La confirmation à la clôture, le suivi chronologique, le graphique principal
et les mesures de charge relèvent de la phase 3. Visual Graph reste indépendant.

#### Plan de la phase 2 — édition et prévisualisation (§§5–10, 12–15, 19–20)

1. **Modèle et interface (étapes 1–2).** Ajouter au document une collection
   de représentations identifiées, initialement vide. Dans
   `PriceActionPatternBuilderCanvas`, proposer une liste avec ajout, édition,
   suppression et annulation. Chaque rectangle conserve sa propre géométrie,
   son style et ses règles de suivi. Une édition graphique laisse intacts
   `Sequence`, les presets et la racine des conditions de détection.
2. **Ancrages et aperçu (3–6).** En mode sélection, exploiter `ZoneClicked`
   de `PriceActionCandleSequenceControl` pour identifier la bougie et sa
   caractéristique, y compris les points superposés. Prévoir aussi une saisie
   indépendante de X et Y. Convertir côté gauche ou droit, côté horizontal
   et coins opposés en limites nommées. Afficher les repères dans l'éditeur.
   Utiliser la séquence résolue par `UpdatePreview` et la même transformation
   que les bougies. Un changement de couleur ne relance pas
   `PatternGeometrySolver`. Le résolveur de limites commun à l'aperçu et au
   marché recevra ses données du contexte correspondant, sans pixels stockés.
3. **Temps et dimensions (7–11).** Distinguer rang de bougie, instant absolu
   et durée relative. L'aperçu fournit un axe temporel de simulation explicite
   pour les dates, car `PatternPreviewEvaluator.Preview` utilise le temps zéro.
   Une échéance en bougies futures reste en attente jusqu'au rang demandé.
   Le nœud existant `RectangleFromPointsIndicator` convertit les barres en
   durée fixe et trie les coins. Ce calcul ne convient ni aux interruptions de
   séance ni à la validation de limites nommées. Réutiliser `PatternTermEditor`,
   `PatternRuleWindow`, `PatternPresetLibrary` et `PatternPreviewEvaluator`
   pour les hauteurs et choix conditionnels ordonnés. Une condition sélectionne
   une formule. Une borne ouverte ne fournit aucune valeur numérique.
4. **Style et suivi (12–14).** Séparer fond et contour, prolongements par axe,
   limites initiales et limites effectives. Étendre le contexte des expressions
   pour distinguer N fixe, M mobile et niveaux du rectangle. Conserver les
   groupes logiques existants. Vérifier la compatibilité des actions de
   suppression, d'arrêt et de changement de style. Signaler une configuration
   incomplète, invalide ou temporairement incalculable sans inverser les bornes.
5. **Persistance (15).** `PatternDocument` vérifie strictement la version et
   les champs JSON. Lire les documents v1 sans dessin avec une liste vide,
   versionner le nouveau format et conserver `PatternStorage`. Intégrer les
   définitions à `CapturePattern`, à la restauration et à l'annulation.
   À la duplication, recréer les identifiants et remapper les références aux
   bougies. Contrôler aussi les suppressions de bougies et presets référencés.
   Exclure les occurrences et caches de la sauvegarde.

#### Phase 3 — rectangles sur le graphique principal (§4, §§16–18, 23)

Dans **Pattern Builder → Rectangles et lignes**, valider chaque dessin avec **Ajouter**
ou **Appliquer**, nommer le pattern et cliquer sur **Enregistrer**.
Dans la barre du graphique, ouvrir **Indicateurs** à gauche de Price Action Studio
et cliquer sur le nom dans **Pattern Builder**. Dans l’éditeur, **Graphique principal… → Afficher / actualiser**
reste disponible. Les deux commandes pilotent la même instance. Enregistrer
actualise les graphiques qui utilisent déjà cette définition.

Le graphique lit des fichiers historiques finalisés. En replay, la limite
de lecture exclut les bougies encore en formation, même si leurs OHLC finaux
sont déjà présents dans le fichier. L’instant de confirmation est la dernière
nanoseconde du compartiment clôturé. Les coordonnées d’un dessin peuvent
précéder cet instant. La date de départ ne déclenche jamais sa création.
Le chemin de calcul accepte uniquement des entrées clôturées. Aucun flux
temps réel externe n’est raccordé par cette fonctionnalité.

La session partage l’historique chargé entre les patterns. L’identité d’une
occurrence associe la série courante, le pattern, la représentation et le rang
de N dans cette série. Les horodatages égaux restent distincts. La lecture
commence au début du tampon à l’activation. Les fenêtres contiguës enrichissent
la série. Un saut hors du contexte disponible ou un changement d’unité
réinitialise les calculs sur le contexte rechargé. Il n’y a pas de recherche
de détections avant le premier enregistrement chargé.

Le moteur `PatternPreviewEvaluator` évalue chaque clôture une fois par
pattern. Les niveaux de prix et hauteurs utilisent le même résolveur que
l’aperçu avec une lecture de marché bornée à N. Les durées s’ajoutent aux
dates réelles. Un décalage en bougies attend le rang voulu dans la série.
Une borne gauche en attente masque le dessin. Une borne droite en attente
limite le tracé à la dernière clôture disponible. Les bornes ouvertes restent
distinctes de ces deux cas.

Les règles de suivi ne commencent qu’à M > N. Chaque condition d’invalidation
agit au plus une fois par occurrence. Un arrêt vers la droite conserve
l’étendue initiale et coupe le prolongement à la date de M si elle précède
sa fin. Un arrêt vers la gauche ramène ce côté à sa limite initiale. Un arrêt
vertical conserve le dernier niveau fini, y compris le niveau initial si le
prolongement était ouvert. Les styles modifiés sont propres à l’occurrence.
Le retour arrière restaure les états antérieurs et reconstruit les index de
suivi. Lors d’une correction, la reprise part de la première différence
observée, car une condition peut dépendre de toute la suite temporelle.

La couche Avalonia de `CandleChartControl` dessine entre grille et bougies.
Elle partage le découpage et les projections du graphique. Les intervalles
sont regroupés par blocs de 64 occurrences. Les blocs modifiés sont remis
à jour avant la sélection visible. Les brosses et traits sont mutualisés par
style. Les occurrences retirées restent dans l’historique logique pour le
retour arrière, sans objet visuel individuel. La mémoire dépend donc de
l’historique contigu, des occurrences et des changements d’état conservés.

| Événement | Traitement |
|---|---|
| Tick sans clôture ou notification répétée | Aucune nouvelle occurrence ni évaluation de suivi |
| Zoom, déplacement, redimensionnement | Visibilité, projection et découpage |
| Style seul | Ressources du style concerné et rafraîchissement |
| Ancrage ou formule graphique | Recalcul des géométries dépendantes et de leur suivi |
| Règle de détection ou preset partagé | Recalcul des seuls consommateurs concernés |
| Nouvelle clôture | Détection de N, échéances atteintes et suivis actifs |

#### Phase 4 — lignes horizontales (§§11, 12.2, 13.1, 14 et 15)

Ouvrir **Rectangles et lignes** puis **+ Nouvelle ligne horizontale**.
Cliquer directement sur un point doré de la bougie (High, Low ou bord du
corps). Le panneau affiche la bougie et permet de départager les caractéristiques
superposées. **Ancrer A** ou **Ancrer B** fixe la borne correspondante et le
prix commun. Seules les bornes libres sont proposées selon la largeur.
**Prix seul** conserve les deux coordonnées temporelles.

Avec la largeur **Deux bornes**, on peut aussi utiliser **Choisir les deux points**.
Cliquer sur une caractéristique de la bougie A pour fixer le prix et la
position gauche, puis sur la bougie B pour déterminer la droite. Le second
clic conserve le prix de A. Les boutons **X de A**, **X de B** et
**Prix** permettent ensuite de modifier ces trois valeurs indépendamment.
Le prix peut aussi provenir d’une expression conditionnelle.

Les huit modes de largeur et les prolongements horizontaux sont communs aux
deux types de dessin. Une largeur calculée depuis un côté détermine l’autre
extrémité. Une borne ouverte se prolonge au bord du cadre. Dans **Apparence**,
régler la visibilité, la couleur, l’opacité, l’épaisseur et le style du trait.
Une ligne ne propose ni remplissage, ni hauteur, ni prolongement vertical.

Pour le cas 11, sélectionner le High de N − 3 comme A, puis N comme B.
Choisir un prolongement droit infini. Ajouter une invalidation qui compare
Close(M) à LinePrice avec l’opérateur supérieur. Désactiver la suppression,
cocher l’arrêt horizontal et choisir une nouvelle couleur. À la première
clôture M satisfaisant la règle, seule la ligne concernée change de style
et s’arrête. L’arrêt est aussi disponible avec la largeur infinie à droite.
Comme pour un rectangle, valider le dessin puis actualiser le graphique
principal. Les lignes et les rectangles peuvent coexister dans un pattern.

#### Recette et mesures (§§21–22, 25)

En phase 2, vérifier les cas 1–10, 12 et 14 pour leur partie graphique,
les erreurs du §19, les anciens documents et les interactions Avalonia.
En phase 3, comparer historique et replay pas à pas sur les mêmes données,
inclure les cas 13 et 15–19, les doublons, trous de séance et corrections.
Comparer avec et sans dessins à 100, 1 000 et 10 000 occurrences. Compter
évaluations, calculs d'ancrages, expressions, géométries, créations, mises
à jour, suppressions et suivis. Mesurer séparément ticks, arrivée de bougie,
clôture, rendu et mémoire sur plusieurs patterns, avec prolongements ouverts,
objets invalidés et hors champ. En phase 4, vérifier la ligne prolongée du
cas 11 et les configurations mixtes du cas 12.

### Gestion des patterns (§42 à §44)

Saisissez un nom puis cliquez sur **Enregistrer**. Modifier le nom puis
enregistrer renomme le même pattern. **Patterns…** ouvre la bibliothèque.
**Nouveau** démarre avec une seule bougie N et reprend les définitions de
presets de la surface actuelle. **Charger** remplace la configuration de la
même surface après confirmation si des modifications restent à enregistrer.
**Dupliquer** enregistre une copie indépendante du pattern sélectionné.
**Supprimer** demande confirmation. Si le pattern affiché est supprimé, son
contenu reste disponible en mémoire jusqu'au remplacement ou à la fermeture.

Dans **Patterns…**, le premier menu filtre la bibliothèque. Cochez **Trier par
nombre de bougies** pour regrouper les séquences de même longueur, puis les
ordonner par nom. Saisissez un nom et choisissez **Créer une catégorie**.
Pour renommer une catégorie, sélectionnez-la dans le filtre, saisissez son
nouveau nom et choisissez **Renommer la catégorie filtrée**. Pour déplacer un
pattern enregistré, sélectionnez sa ligne, choisissez la destination en bas
et cliquez sur **Classer la sélection**. **Sans catégorie** retire le classement.
Chaque pattern appartient à une seule catégorie. Une copie hérite de celle de
l’original. Le classement est enregistré immédiatement dans le champ facultatif
`patternCategories` de la bibliothèque, indépendamment des conditions.

L'enregistrement est manuel. Le fichier local
`%LOCALAPPDATA%\BacktestApp\PriceActionStudio\Patterns\price-action-workspaces.json`
est distinct de la bibliothèque du graphe. Le document v1 conserve le nom,
les identifiants, les prix configurés, les directions, les conditions,
les définitions de presets, le zoom et la position. La prévisualisation est
recalculée à partir des prix configurés. Un document non reconnu ou une
référence rompue bloque le chargement et laisse la surface actuelle intacte.

**Annuler** et **Rétablir** concernent les modifications de la séquence,
des paramètres, des conditions et de la bibliothèque de presets (une étape par
ouverture modifiée). L'historique reste en mémoire et se vide au changement de
pattern. Il ne couvre ni les opérations sur disque ni la navigation.

### §27 — Indicateurs autonomes, phases 1 à 6

**Parcours actuel.** Un nouveau document est un brouillon. **Ajouter** ou
**Appliquer** intègre le dessin au document de travail. **Enregistrer** conserve
le document sous son identifiant de séquence. Un pattern sans dessin reste
chargeable dans **Patterns…**. Le menu du graphique exige un document enregistré,
valide et doté d’un dessin. Il relit le fichier même si une modification est
en cours. L’évaluation ponctuelle et l’historique restent des outils d’essai.
La suppression d’un pattern actif demande confirmation et retire ses dessins
de tous les graphiques associés. Un retrait seul conserve la définition.

| Frontière | Fonctionnement observé et décisions |
|---|---|
| Ancien système | Les choix de `ChartIndicatorCatalog` et des espaces Visual Graph conservent leurs fabriques, leur panneau ou `SetGraphIndicators`. L’adaptateur `PriceActionGraphIndicatorAdapter` et le registre du graphe sont propres à ce parcours. Les sélections des espaces sont relues au démarrage par `PriceActionWorkspacePersistence`. Décocher retire du graphique, la corbeille supprime la sauvegarde Visual Graph. |
| Composants communs | Dans `MainWindow`, `PopulateIndicatorMenu` réunit les sources dans un menu Avalonia. `ActiveIndicatorListControl` présente les noms et transmet les demandes de retrait. Les clés préfixées par `pattern:` sont dirigées vers `PatternChartIndicators`. Les projections, OHLC, limites du replay et le découpage du tracé restent communs. |
| Définitions | `PatternDocument` reste la source unique des règles, presets et dessins. `PatternDefinitionStore` lit le fichier Patterns existant, conserve les catégories et ignore les anciens champs d’activation. Le nom de fichier et la clé JSON `workspaces` assurent la compatibilité des données. Aucune fabrique ni activation au démarrage dans ce stockage. |
| Exécution existante | `CandleChartControl.Rectangles` alimente `PatternRectangleSession` en clôtures contiguës et exclut la bougie en formation. `PatternRectangleRuntime` réutilise `PatternPreviewEvaluator`, les résultats de détection et les couches par dessin. Une correction de série ou un saut hors tampon peut imposer une reprise. Le rendu projette les occurrences visibles entre grille et bougies. |

**Sélecteur.** Dans **Indicateurs**, la section **Pattern Builder** permet de
filtrer les patterns par nom. Cliquer sur un nom active le pattern et met son
nom en surbrillance. Cliquer à nouveau ou utiliser la croix dans la liste des
indicateurs actifs du graphique retire cette instance. Le menu reste ouvert
pour sélectionner plusieurs noms. L’œil masque ou réaffiche le tracé.
**Créer…** et le crayon ouvrent le canevas Pattern Builder.
Les définitions valides avec rectangle sont proposées, y compris les documents
mixtes. Les lignes seules restent accessibles par le menu de l’éditeur. Une
ligne seule déjà active peut être gérée dans le sélecteur du graphique concerné.
Les entrées invalides sont comptées et exclues. Le catalogue garde en mémoire
la validité par identifiant et date de sauvegarde. La recherche travaille sur la
liste déjà chargée et l’ajout relit le document sauvegardé.

**Instances.** Chaque graphique conserve une instance par définition. La session
partage les OHLC clôturés entre ses indicateurs. Les résultats entre graphiques
restent indépendants car la source, la fenêtre chargée, l’unité et la limite du
replay peuvent différer. **Masquer** suspend le rendu en gardant les calculs à
jour. **Afficher** reprend le tracé. Le retrait libère les couches et caches
propres à l’instance. Les styles encore utilisés sont conservés. Une sauvegarde
actualise les seules instances concernées. Nom et style conservent les détections,
les changements de géométrie ou de suivi reconstruisent les couches concernées,
les conditions modifiées relancent la détection du pattern. Enregistrer sans
aucun dessin retire les instances devenues inutilisables.

**Restauration.** Les fichiers `Patterns/chart-0.json`, `chart-1.json`, etc.
contiennent uniquement les identifiants de définition et d’instance et la
visibilité. La fenêtre principale prend le premier emplacement libre à son
rattachement. Le premier graphique reprend donc le numéro 0 au redémarrage.
Il n’existe pas de nom de disposition persistant pour distinguer des fenêtres
ouvertes dans un autre ordre. Les références absentes sont écartées. Les
notifications sont partagées dans un même processus et une même bibliothèque.

La fenêtre principale et le contrôle de graphique hébergent encore les deux
parcours. Le retrait futur du moteur historique nécessitera de détacher ses
commandes et ses appels de rendu. Le sélecteur, le stockage et la session des
patterns ne passent ni par le registre ni par les fabriques historiques.

### Presets mathématiques du Pattern Builder

Le bouton **Presets mathématiques** ouvre une bibliothèque propre à la surface.
Elle contient 17 définitions OHLC et 6 historiques. Sélectionnez une formule
pour la lire, puis **Modifier** pour changer son nom ou ses termes. Les
opérandes sont indentés sous leur opérateur. **Entrée** désigne la bougie
fournie au preset et **N** la bougie courante du pattern. Le décalage se
compte en bougies vers le passé. Les moyennes utilisent par défaut un
paramètre `period` de 14 bougies, modifiable dans la formule.

**Dupliquer** ouvre une copie indépendante conservant ses références.
**Restaurer** rétablit la formule initiale et conserve le nom et l'identifiant.
Une définition utilisée est protégée contre la suppression. Les modèles
supprimés peuvent être rétablis depuis la barre supérieure. Si une dépendance
manque, rétablissez-la en premier. Enregistrez le pattern pour conserver
les changements. La fiche du preset affiche sa valeur sur N
sans modifier le graphe existant.

### Comparaisons et filtres du Pattern Builder

Sur une bougie, les deux commandes **Ajouter une comparaison…** et **Ajouter
un filtre…** ouvrent le même éditeur, également accessible par **Paramètres**.
Chaque opérande peut viser l'entrée (la bougie choisie) ou N, avec son propre
décalage. **Percent** représente un littéral (30 % vaut 0,30), **Negate**
change le signe et **Group** matérialise des parenthèses. Pour ≈, indiquez
une tolérance absolue positive ou nulle.

Après **Valider la comparaison**, la fenêtre **Conditions** affiche l'ensemble
du pattern. Le groupe initial combine les filtres par AND. Cochez **Inclure**
sur plusieurs lignes du même niveau puis **Grouper** pour les imbriquer.
Chaque groupe accepte AND ou OR et chaque ligne peut être inversée par NOT.
**Appliquer** met à jour le pattern en mémoire. Depuis **Paramètres**,
validez aussi la fenêtre de la bougie. **Annuler** écarte les changements.
Le compteur indique le nombre de comparaisons. Les références directes
empêchent la suppression des bougies et presets utilisés.

### Résultats de prévisualisation

Le bas du graphique indique si les prix de prévisualisation respectent les
directions et les conditions du pattern. Sans filtre, seules les directions
s'appliquent. **Conditions** détaille le résultat de chaque comparaison et
groupe, après NOT éventuel. Le résultat est recalculé après validation des
modifications et à la fermeture de la bibliothèque de presets.

**Faux** signifie que les prix ne satisfont pas la condition. **Invalide**
signale par exemple une division par zéro. **Indisponible** indique un manque
d'historique, y compris dans un preset imbriqué. Une moyenne inclut la bougie
d'entrée puis les précédentes. Ainsi, ATR sur 14 périodes nécessite 15 bougies
pour accéder à la clôture précédente du plus ancien TrueRange. Les erreurs
restent visibles même dans un groupe OR déjà satisfait.

### Adaptation automatique de la géométrie

Après application, le Pattern Builder conserve les prix configurés dans
**Paramètres** et adapte uniquement les OHLC de prévisualisation. Le graphique
utilise une échelle commune. Les comparaisons priment sur l'alignement vertical
initial. La suppression des filtres rétablit les prix configurés, en tenant
compte des directions. Aucune donnée de marché n'est utilisée.

Le solveur Z3 conserve la référence lorsqu'elle convient et reste lisible.
Il repart à chaque application des prix configurés. Les quatre deltas en
unités de prix sont le déplacement de la base du corps et les variations de
longueur du corps et des deux mèches. Le sommet du corps est sa base plus sa
longueur. High ajoute la mèche haute au sommet, Low retire la mèche basse
à la base. Open et Close suivent la direction. Both conserve l'orientation
de référence de préférence et autorise son inversion si nécessaire.

Le solveur minimise d'abord les changements de forme rapportés au range de
référence (avec la marge comme plancher de normalisation). Une translation
pure ne coûte rien à ce niveau. Réduire une dimension coûte cinq fois plus
que l'agrandir à amplitude égale. Ce rapport favorise encore la croissance
si une mèche doit suivre un corps agrandi, sans imposer des mèches énormes
pour un Doji. À coût égal, le solveur préserve les proportions, puis limite
les déplacements en favorisant la bougie éditée et le réancrage de celle
qui grandit. Le moteur décimal vérifie le résultat global avant affichage.

Pour les différences strictes, la cible commune est de 6 pixels logiques
à 100 %, soit quatre épaisseurs de trait de 1,5 pixel. Le calcul utilise
l'amplitude de référence sur 116 pixels et arrondit au prix entier supérieur
(6 unités sur le domaine 0–100). Un facteur multiplicatif inférieur à un
peut réduire la cible dans les unités de la formule. Si une cible est
incompatible, les marges deviennent facultatives. Si la recherche de
visibilité fait plus que doubler le range de référence (au minimum la
marge), le solveur réessaie sans cette préférence. Ces objectifs n'ajoutent
aucune condition de détection. Zoom et déplacement ne relancent aucun calcul.
Pour une différence très fine, survoler le résultat en bas du graphique
pour lire les valeurs et ΔY des huit dernières bougies modifiées ou filtrées.

- **Contradiction** indique une incompatibilité démontrée par le solveur.
- **Non résolu** conserve les prix configurés si la recherche est incomplète
  (500 ms par tentative) ou si l'arrondi décimal empêche la validation.
  Les divisions par une expression variable sont recherchées à dénominateur
  constant, fixé à sa valeur initiale. Un échec dans ce cas reste non résolu.
- **Résolution non prise en charge** indique notamment un produit de deux
  expressions variables. Une formule déjà satisfaite reste utilisable.
  La résolution dépend de la bibliothèque native Microsoft.Z3.

## Séquence de bougies conditionnelles — phase graphique 1

Le composant **Conditional candle sequence** complète les cartes Candle
existantes sans les remplacer. Son paramètre `previousCandleCount` règle le
nombre de bougies historiques ; la carte affiche donc `N - X` à gauche jusqu'à
`N` à droite. Les identifiants et `BarsAgo` des bougies conservées restent
stables lorsqu'on agrandit ou réduit la plage. La phase graphique borne `X` de
0 à 20 et refuse une réduction qui supprimerait une bougie déjà référencée par
un filtre.

Toutes les bougies partagent une transformation prix-vers-Y fondée initialement
sur le domaine 0–100 et étendue lorsque les OHLC de prévisualisation le
dépassent. Le mode **Both** est bleu et n'impose aucune direction ; **Bullish**
et **Bearish** utilisent les couleurs haussière et baissière du graphique. Leur
position verticale est une convention de prévisualisation déterministe, jamais
une comparaison implicite ni une condition de marché.

Le survol des extrémités High/Low affiche un cercle, tandis que le survol d'un
bord du corps épaissit ce bord. Un clic produit une référence structurée telle
que `High(N - 3)` ; il ne crée encore ni connexion ni filtre. Un clic droit sur
la bougie ouvre **Paramètres**, qui permet de modifier la direction et les OHLC.
Les filtres mathématiques, la résolution de contraintes et l'évaluation sur les
données réelles restent explicitement réservés aux phases suivantes.

Le document de workspace est au schéma 3. Il persiste la séquence, ses identités,
ses références temporelles et ses OHLC, tout en relisant les schémas 1 et 2.
Les états de survol et les coordonnées calculées ne sont pas sérialisés.

## Presets mathématiques — fondation de phase 2

Le composant **Named mathematical preset** reçoit une expression numérique déjà
construite dans le graphe et publie sa valeur sous un nom stable. Les nœuds en
aval réutilisent sa sortie `Result`; le Studio ne parse aucun texte et ne crée
pas une seconde hiérarchie d'opérateurs. Renommer le nœud ne casse donc pas ses
connexions, qui restent fondées sur son identifiant.

**Selected candle metrics** accepte en entrée une bougie explicitement
sélectionnée. Une même caractéristique peut ainsi être calculée sur `N`, `N - 1`
ou toute autre bougie fournie par les sélecteurs existants, puis exposée comme
preset nommé. **Candle metrics** reste sans entrée et calcule la bougie courante,
ce qui permet au moteur de mutualiser les nœuds strictement identiques.

L'onglet **MATH PRESETS** liste ces sorties nommées. Il permet de créer,
sélectionner, renommer via **Properties**, dupliquer et supprimer un preset. La
duplication conserve sa connexion d'expression ; une suppression est refusée
tant qu'un autre nœud consomme encore le résultat du preset.

Le sélecteur **Add editable common preset** instancie `Range`, `Body`,
`BodyHigh`, `BodyLow`, les mèches, milieux, pourcentages, ratios, positions et
`Direction`. Chacune de ces 17 définitions est un graphe ordinaire construit depuis
Open, High, Low et Close : tous ses opérateurs et constantes restent visibles et
modifiables dans **Visual Graph**. Une division par zéro produit une valeur
invalide explicite et ne substitue jamais silencieusement zéro.

Six modèles historiques complètent la liste : `AverageBody`, `AverageRange`,
`RelativeBodySize`, `RelativeRangeSize`, `TrueRange` et `ATR`. Les moyennes et
l'ATR utilisent une fenêtre glissante de 14 bougies par défaut ; le paramètre
`lookback` du nœud correspondant reste modifiable dans **Properties**. Le calcul
de True Range utilise exclusivement la clôture précédente, sans donnée future.

L'opérateur numérique unaire prend aussi en charge `Sign` et `Percentage` :
`Percentage(30)` produit le ratio `0,30`, sans le confondre avec un modulo. Le
composant **Logical NOT** nie une condition unique. Une condition invalide reste
une erreur et n'est jamais transformée silencieusement en `true`.

L'onglet **FILTERS** gère les conditions booléennes nommées. Un filtre reçoit
n'importe quel résultat `Boolean` construit avec les comparaisons typées et les
nœuds AND, OR, XOR ou NOT. La topologie du graphe conserve les groupes et leur
priorité ; les comparaisons peuvent relier des expressions de la même bougie ou
de bougies historiques différentes. Un filtre peut être renommé, dupliqué,
réutilisé et supprimé seulement lorsqu'aucun nœud ne dépend de sa sortie.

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

## FVG trois bougies dessiné seulement quand le critère est vrai

Un FVG haussier existe lorsque le plus bas de la bougie courante est strictement
supérieur au plus haut de la bougie située deux barres auparavant. La bougie du
milieu est donc comprise implicitement entre les deux bougies comparées.

### FVG haussier

1. Ajouter **Current candle OHLC** et le nommer `Current`.
2. Ajouter **Select candle from history**, le nommer `Candle -2`, choisir le mode
   `BarsAgo` et saisir `2` dans `barsAgo`.
3. Ajouter **Comparison operator**, le nommer `Bullish FVG condition` et choisir
   l'opération `GreaterThan`.
4. Ajouter **Rectangle when condition is true**, le nommer `Bullish FVG zone` et
   régler `extendBars` sur la longueur voulue, par exemple `50`.
5. Dans **Typed Connections**, créer exactement ces connexions :

   - `Current / candle.low` → `Bullish FVG condition / left` ;
   - `Candle -2 / candle.high` → `Bullish FVG condition / right` ;
   - `Bullish FVG condition / result` → `Bullish FVG zone / condition` ;
   - `Candle -2 / candle.high_point` → `Bullish FVG zone / first` ;
   - `Current / candle.low_point` → `Bullish FVG zone / second`.

6. Sur `Bullish FVG zone`, sélectionner la sortie `rectangle`, le rendu `Zone`,
   puis choisir la couleur, l'opacité et la limite d'historique.
7. Désactiver seulement `Visible` sur les trois nœuds de calcul si leurs sorties
   ne doivent pas apparaître. Laisser `Calculation` activé sur tous les nœuds.

### FVG baissier

Dupliquer la comparaison et le rectangle, choisir `LessThan`, puis connecter :

- `Current / candle.high` → comparaison `/ left` ;
- `Candle -2 / candle.low` → comparaison `/ right` ;
- comparaison `/ result` → rectangle `/ condition` ;
- `Current / candle.high_point` → rectangle `/ first` ;
- `Candle -2 / candle.low_point` → rectangle `/ second`.

Utiliser deux rectangles conditionnels distincts permet de donner une couleur
différente aux FVG haussiers et baissiers. Enregistrer ensuite la composition avec
**Save as new** pour la retrouver dans la liste des indicateurs.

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
