# Price Action Studio — Pattern Builder

## Pattern Builder — première bougie

Le bouton Price Action Studio, à droite du bouton Indicateurs du graphique,
ouvre directement **Pattern Builder**. Un deuxième clic réactive la fenêtre.
La surface de travail sans axe ni quadrillage possède son propre déplacement
et son propre zoom, indépendants du graphique principal.

À sa création, cet espace affiche uniquement la bougie courante `N`, avec
`X = 0`. Il réutilise le rendu OHLC de prévisualisation et son domaine initial
0–100 : le corps et les deux mèches proviennent donc bien des quatre valeurs
Open, High, Low et Close. La bougie est initialisée en mode **Both**, avec la
couleur bleue des bougies Both (`Palette.CandleBoth`), de même luminance que
le vert et le rouge.

Les bougies sont dessinées comme sur le graphique principal, sur le même fond
`Color.Background` : mèche de 1 px et corps plein d'au moins 2 px. La couleur
suit le mode de direction, et non les prix de prévisualisation.

Un clic droit sur `N` propose **Nombre de bougies précédentes…**. La valeur
entière `X >= 0` ajoute `N - X` à gauche jusqu'à `N - 1`, ou retire les bougies
historiques excédentaires. Les bougies conservées gardent leur identifiant et
leur `BarsAgo` ; `N` reste obligatoire et à droite. Cette action n'est pas
proposée sur les bougies historiques.

La direction se règle dans **Paramètres**. Le mode **Both** n'impose aucune
direction réelle et garde la couleur bleue. **Bullish** impose `Close > Open`
et utilise la couleur positive du graphique (vert) ; **Bearish** impose
`Close < Open` et utilise sa couleur négative (rouge). En l'absence de géométrie
explicitement configurée, chaque changement recalcule les positions depuis
l'ancre historique la plus ancienne avec un pas constant, sans accumuler les
décalages au fil des modifications. Une bougie suivante en mode Both s'aligne
sur la précédente.

Une bougie dont la direction diffère de Both affiche sa référence `N - X` :
au-dessous en Bullish et au-dessus en Bearish. Le retour à Both restaure
l'alignement par défaut et retire cette annotation.

Au survol, le point bleu des annotations (cerclé de sombre, lisible aussi sur
une bougie Both) repère le High ou le Low, et le bord du corps survolé
s'épaissit en bleu sur toute sa largeur, de la même façon pour les trois types. Un clic gauche affiche la référence et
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
Sur le marché, des niveaux inversés à une détection sont échangés (rectangle toujours
tracé, Top le plus haut) et des niveaux égaux donnent un rectangle plat.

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
La confirmation et le suivi des occurrences sont décrits ci-dessous.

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

Le même éditeur s'ouvre aussi depuis le Strategy Builder pour un **pattern
local** d'étape (fenêtre « Pattern local · Étape ») : toutes ses fonctions
restent disponibles, mais **Enregistrer** écrit le pattern dans l'étape et non
dans la bibliothèque, et **Patterns…** est masqué (voir `STRATEGY_SCENARIO.md`,
« Construction commune »).

**Patterns…** présente la bibliothèque comme la grille des presets : une
vignette par pattern, générée depuis ses bougies enregistrées, avec son nom,
son nombre de bougies et sa catégorie. Une bougie bleue accepte les deux
directions, une verte est haussière, une rouge baissière. Au-delà de 12
bougies, la vignette montre les plus récentes et le total. Le pattern ouvert
dans le builder est marqué **En cours d'édition** et sélectionné à
l'ouverture. Le champ **Rechercher un pattern** filtre par nom, catégorie ou
description. Le survol affiche un aperçu agrandi avec la direction de chaque
bougie, le nombre de conditions et de dessins et la date de modification. Un
double-clic ou Entrée charge le pattern sélectionné ; le clic droit sur une
vignette propose **Charger**, **Dupliquer**, **Classer dans** et
**Supprimer**. Une définition illisible reste affichée, estompée, avec sa
raison.

Le premier menu filtre la bibliothèque. Cochez **Trier par
nombre de bougies** pour regrouper les séquences de même longueur, puis les
ordonner par nom. Saisissez un nom et choisissez **Créer une catégorie**.
Pour renommer une catégorie, sélectionnez-la dans le filtre, saisissez son
nouveau nom et choisissez **Renommer la catégorie filtrée**. Pour déplacer un
pattern enregistré, sélectionnez sa vignette, choisissez la destination en bas
et cliquez sur **Classer la sélection**. **Sans catégorie** retire le classement.
Chaque pattern appartient à une seule catégorie. Une copie hérite de celle de
l’original. Le classement est enregistré immédiatement dans le champ facultatif
`patternCategories` de la bibliothèque, indépendamment des conditions.

L'enregistrement est manuel. Le fichier local
`%LOCALAPPDATA%\BacktestApp\PriceActionStudio\Patterns\price-action-workspaces.json`
contient les définitions et les catégories. Le document v1 conserve le nom,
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
chargeable dans **Patterns…** et utilisable comme indicateur (marqueur sous N).
Le menu du graphique exige un document enregistré et valide. Il relit le fichier même si une modification est
en cours. L’évaluation ponctuelle et l’historique restent des outils d’essai.
La suppression d’un pattern actif demande confirmation et retire ses dessins
de tous les graphiques associés. Un retrait seul conserve la définition.

| Frontière | Fonctionnement observé et décisions |
|---|---|
| Graphique principal | `ChartIndicatorCatalog` et les indicateurs standards restent extérieurs au Studio. Les outils de stratégie et le CVD conservent leurs propres mécanismes. |
| Composants communs | Dans `MainWindow`, `PopulateIndicatorMenu` réunit les sources dans un menu Avalonia. `ActiveIndicatorListControl` présente les noms et transmet les demandes de retrait. Les clés préfixées par `pattern:` sont dirigées vers `PatternChartIndicators`. Les projections, OHLC, limites du replay et le découpage du tracé restent communs. |
| Définitions | `PatternDocument` reste la source unique des règles, presets et dessins. `PatternDefinitionStore` lit le fichier Patterns existant, conserve les catégories et ignore les anciens champs d’activation. Le nom de fichier et la clé JSON `workspaces` assurent la compatibilité des données. Aucune fabrique ni activation au démarrage dans ce stockage. |
| Exécution existante | `CandleChartControl.Rectangles` alimente `PatternRectangleSession` en clôtures contiguës et exclut la bougie en formation. `PatternRectangleRuntime` réutilise `PatternPreviewEvaluator`, les résultats de détection et les couches par dessin. Une correction de série ou un saut hors tampon peut imposer une reprise. Le rendu projette les occurrences visibles entre grille et bougies. |

**Sélecteur.** Dans **Indicateurs**, la section **Pattern Builder** permet de
filtrer les patterns par nom. Cliquer sur un nom active le pattern et met son
nom en surbrillance. Cliquer à nouveau ou utiliser la croix dans la liste des
indicateurs actifs du graphique retire cette instance. Le menu reste ouvert
pour sélectionner plusieurs noms. L’œil masque ou réaffiche le tracé.
**Créer…** et le crayon ouvrent le canevas Pattern Builder.
Toutes les définitions valides sont proposées : avec rectangles, lignes ou sans
dessin. Un pattern sans dessin (Doji, Hammer…) signale chaque détection par un
triangle bleu sous la bougie N, soumis à la même limite d’occurrences. Les entrées invalides sont comptées et exclues. Le catalogue garde en mémoire
la validité par identifiant et date de sauvegarde. La recherche travaille sur la
liste déjà chargée et l’ajout relit le document sauvegardé.

**Occurrences affichées.** Sous chaque pattern actif du sélecteur, **Occurrences
affichées** propose **Illimité** (défaut, aussi pour les anciens fichiers) ou
**Limité** avec un entier strictement positif saisi librement. Le réglage est
propre à l’instance du graphique et enregistré dans `chart-N.json`
(`maxOccurrences`). Une occurrence est une détection valide de N ; ses rectangles
et lignes sont affichés ou masqués ensemble. Seules les N dernières détections de
la série clôturée, donc de la position du replay, sont dessinées ; un
rectangle ou une ligne retiré par une règle d’invalidation graphique ne libère pas
sa place. La détection, les couches et les états de suivi restent intégralement
conservés (backtest, statistiques) : augmenter la limite ou repasser en Illimité
restaure aussitôt les anciennes occurrences sans recalcul. Les dessins manuels ne
sont pas concernés.

**Instances.** Le sélecteur gère la première instance de chaque définition ; le
menu contextuel de la liste des indicateurs actifs (**clic droit**) en ajoute
d’autres avec **Dupliquer l’instance**. Chaque instance possède son identifiant,
son timeframe de calcul, sa visibilité et sa limite d’occurrences ; la définition
n’est jamais copiée. **Paramètres…** ouvre la fenêtre commune des indicateurs :
timeframe (**Graphique actuel** ou un timeframe fixe), occurrences affichées et
visibilité, appliqués par **Appliquer** (rien n’est recalculé avant) ou abandonnés
par **Annuler**. Les timeframes que la série de base du dataset ne permet pas de
construire (plus fins ou non multiples, W1, MN1) sont grisés avec leur motif. La
liste affiche le timeframe effectif : `Nom [M15]` pour un timeframe fixe,
`Nom [M1 · graphique]` pour une instance qui suit le graphique. Une instance en
timeframe fixe est calculée sur la série agrégée à partir des données de base du
fichier chargé, partagée par tous les indicateurs du même timeframe, et ne change
pas quand le graphique change de timeframe ; ses rectangles et lignes gardent
leurs dates et prix et ne paraissent dans le Replay qu’après la clôture de leur
bougie N dans leur propre timeframe. La session du graphique partage les OHLC
clôturés entre les instances qui suivent le graphique. **Masquer** suspend le rendu en gardant les calculs à
jour. **Afficher** reprend le tracé. Le retrait libère les couches et caches
propres à l’instance. Les styles encore utilisés sont conservés. Une sauvegarde
actualise les seules instances concernées. Nom et style conservent les détections,
les changements de géométrie ou de suivi reconstruisent les couches concernées,
les conditions modifiées relancent la détection du pattern. Enregistrer sans
aucun dessin conserve les instances, affichées par leur marqueur. Les indicateurs
standards (FVG, liquidité…) utilisent la même fenêtre, sans les sections propres
aux patterns ; le CVD du panneau suit toujours le graphique.

**Restauration.** Les fichiers `Patterns/chart-0.json`, `chart-1.json`, etc.
contiennent uniquement les identifiants de définition et d’instance, la
visibilité, la limite d’occurrences et le timeframe (`timeframeSeconds`, absent =
suit le graphique, valeur des anciens fichiers). Un timeframe enregistré que le
dataset ne peut pas construire est conservé et signalé `indisponible`, sans calcul
ni remplacement. La fenêtre principale prend le premier emplacement libre à son
rattachement. Le premier graphique reprend donc le numéro 0 au redémarrage.
Il n’existe pas de nom de disposition persistant pour distinguer des fenêtres
ouvertes dans un autre ordre. Les références absentes sont écartées. Les
notifications sont partagées dans un même processus et une même bibliothèque.

Le bouton Indicateurs partage la présentation de la liste et les commandes de
retrait. Les patterns utilisent leur propre catalogue, leurs instances et leurs
couches graphiques. Voir [la feuille de route](PRICE_ACTION_ROADMAP.md) pour
les limites de l’intégration actuelle.

### Presets mathématiques du Pattern Builder

Le bouton **Presets mathématiques** ouvre une bibliothèque propre à la surface.
Elle contient 17 définitions OHLC et 6 historiques. L'éditeur combine un nom,
une expression écrite comme une formule de tableur, une barre d'opérateurs, un
graphique de bougies illustratives et la grille des presets. Le premier preset
est ouvert ; **clic droit › Modifier** sur une vignette en ouvre un autre.

Syntaxe de l'expression :

| Écriture | Sens |
|---|---|
| `N.High`, `N-2.Body` | Caractéristique de N ou de N − 2 (bougie courante du pattern) |
| `Low`, `E-1.Close` | Bougie **E** (entrée) fournie au preset, ou E − 1 |
| `Body`, `[Mon preset]` | Preset de la bibliothèque, entre crochets si son nom n'est pas un identifiant simple |
| `+ - * /`, `( )`, `-x` | Opérations et parenthèses, avec les priorités habituelles |
| `30%` | Littéral pourcentage (vaut 0,30) |
| `abs(x)`, `sign(x)`, `min(a, b)`, `max(a, b)` | Fonctions du moteur |
| `avg(x, 14)`, `avg(x, param(period, 14))` | Moyenne sur une période fixe ou paramétrée |

`N-1.Low` est toujours une référence, jamais une soustraction (`N - 1` sans
point est refusé). Le décalage se compte en bougies vers le passé, sans limite.
La saisie libre, le copier-coller et **Ctrl+Z / Ctrl+Y** restent disponibles.
Les boutons, la grille et le graphique insèrent leur élément à la position du
curseur ou à la place du texte sélectionné ; **×** insère `*` et **÷** `/`.
Après `N-1.` ou un début de nom, des suggestions proposent les prix et les
presets (**↑ ↓**, **Entrée** ou **Tab**, **Échap**, **Ctrl+Espace**). Une copie
colorée signale nombres, références, presets, fonctions et erreurs. Une
expression incomplète reste dans le champ avec un diagnostic, sans modifier le
preset enregistré ; la valeur sur N s'affiche lorsqu'elle est valide.

Le graphique affiche N et ses bougies précédentes (5 par défaut, réglables et
étendues automatiquement aux bougies lues par l'expression). Cliquez une bougie
pour la sélectionner, puis un point (High, Low, bords du corps, Midpoint,
BodyMidpoint) ou une mesure à droite de la bougie (Body, UpperWick, LowerWick,
Range) pour insérer sa référence, par exemple `N-1.Low`. Le survol affiche la
référence sans modifier l'expression. Un bord du corps porte Close et BodyHigh
(ou Open et BodyHigh pour une bougie baissière) : un menu demande lequel
insérer. L'ancre **E** insère `E-1.Low` au lieu de `N-1.Low`. Ces bougies sont
des illustrations déterministes, pas des données de marché.

Chaque vignette de la grille est générée depuis la définition du preset :
points bleus pour les niveaux, lignes bleues à tirets, mesures verticales pour
les distances, toutes les bougies lues (« … 14 bougies » pour une fenêtre plus
longue que le dessin), formule et badge `ƒ(x)` quand l'arithmétique ne se
dessine pas. Le survol affiche formule, paramètres, bougies lues et un aperçu
agrandi. Un clic insère le preset ; avec une bougie sélectionnée, un prix ou un
preset relatif à son entrée est décalé (`N-2.Body`), un preset ancré sur N
reste inséré tel quel. Le preset ouvert est encadré ; ceux qui créeraient une
dépendance circulaire sont grisés avec leur diagnostic. La recherche filtre par
nom. Les moyennes utilisent par défaut un paramètre `period` de 14 bougies.

**Enregistrer** applique le nom et l'expression ; un texte inchangé conserve
l'arbre enregistré. **Dupliquer** ouvre une copie indépendante conservant ses
références. **Restaurer** rétablit la formule initiale et conserve le nom et
l'identifiant. Une définition utilisée est protégée contre la suppression. Les
modèles supprimés peuvent être rétablis depuis la barre supérieure. Si une
dépendance manque, rétablissez-la en premier. Une saisie non enregistrée n'est
jamais abandonnée sans confirmation. Enregistrez le pattern pour conserver
les changements.

### Comparaisons du Pattern Builder

Sur une bougie, la commande **Ajouter une comparaison…** ouvre l'éditeur des
conditions, également accessible par **Paramètres**. L'ancienne commande
« Ajouter un filtre… », strictement identique, a été retirée ; dans l'éditeur,
« + Comparaison · N-x » ajoute une comparaison au groupe ET/OU concerné.
Chaque opérande peut viser l'entrée (la bougie choisie) ou N, avec son propre
décalage. **Percent** représente un littéral (30 % vaut 0,30), **Negate**
change le signe et **Group** matérialise des parenthèses. Pour ≈, indiquez
une tolérance absolue positive ou nulle.

Après **Valider la comparaison**, la fenêtre **Conditions** affiche l'ensemble
du pattern. Le groupe initial combine les comparaisons par AND. Cochez **Inclure**
sur plusieurs lignes du même niveau puis **Grouper** pour les imbriquer.
Chaque groupe accepte AND ou OR et chaque ligne peut être inversée par NOT.
**Appliquer** met à jour le pattern en mémoire. Depuis **Paramètres**,
validez aussi la fenêtre de la bougie. **Annuler** écarte les changements.
Le compteur indique le nombre de comparaisons. Les références directes
empêchent la suppression des bougies et presets utilisés.

### Résultats de prévisualisation

Le bas du graphique indique si les prix de prévisualisation respectent les
directions et les conditions du pattern. Sans comparaison, seules les directions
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
initial. La suppression des comparaisons rétablit les prix configurés, en tenant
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
que l'agrandir à amplitude égale, sur une même bougie ; chaque bougie plus
ancienne multiplie ce coût par six (plafonné à douze barres), si bien que la
bougie la plus récente s'adapte en premier. Ce rapport favorise encore la croissance
si une mèche doit suivre un corps agrandi, sans imposer des mèches énormes
pour un Doji. À coût égal, le solveur préserve les proportions, puis limite
les déplacements en favorisant la bougie la plus récente. Le moteur décimal
vérifie le résultat global avant affichage.

**Continuité globale du scénario (règle chronologique).** Le solveur lit la
séquence de la plus ancienne à la plus récente : une bougie s'adapte aux
précédentes, jamais aux suivantes. Pour satisfaire une condition, c'est la
bougie la plus récente qu'elle lit qui change de préférence : le coût d'une
modification (forme ou position) croît fortement avec l'ancienneté. Ainsi,
dans une inclusion où N-1 est la bougie externe, N rétrécit et N-1 reste
intacte ; si N est la bougie externe, N grandit.

Les bougies non lues par les conditions gardent leur forme et suivent par
translation. Avant la première bougie lue, rien ne bouge. Entre deux bougies
lues, elles accompagnent la montée ou la baisse. Après la dernière, une bougie
bleue sans modification reste au niveau atteint par la précédente, propriété de
base des bougies Both. Ainsi, avec `N-5.High < N-10.Low`, N-10 ne bouge pas,
N-9 à N-6 descendent progressivement et N-4 à N restent au niveau de N-5.
Ajouter `N.Low > N-5.High` produit une descente puis une remontée. Un simple
changement de dimension (inclusion, corps, mèches) ne déplace pas les voisines.

Les bougies Both déplacées choisissent ensuite leur orientation interne en
fonction de la seule bougie précédente : le Close de la précédente se
rapproche de leur Open. Elles deviennent baissières dans une descente et
haussières dans une montée. Elles restent bleues et de type Both. Les Bullish
et Bearish ne changent jamais d'orientation. Une bougie qui n'a pas bougé
garde son orientation. Chaque placement et chaque orientation sont revérifiés
par le moteur : ils ne referment ni un gap ni un FVG imposé et n'ajoutent
aucune condition. Le résultat est identique à chaque recalcul.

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
  (budget de 3 s par tentative) ou si l'arrondi décimal empêche la validation.
  Les divisions par une expression variable sont recherchées à dénominateur
  constant, fixé à sa valeur initiale. Un échec dans ce cas reste non résolu.
- **Résolution non prise en charge** indique notamment un produit de deux
  expressions variables. Une formule déjà satisfaite reste utilisable.
  La résolution dépend de la bibliothèque native Microsoft.Z3.
