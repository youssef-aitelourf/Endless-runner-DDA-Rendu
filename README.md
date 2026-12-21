# Endless Runner DDA

Endless runner 2D (style plateforme) sous Unity 6.3 LTS (`6000.3.28f1`) avec deux modes de jeu
d'adaptation de la difficulté. Projet 8INF-975, UQAR. État actuel : paliers C à A- (mode A), avec le mode expérience et les régulateurs du palier A+
(modèle Flow en ligne, agent PPO ML-Agents) ; l'expérience avec testeurs humains n'a pas encore été menée.

## Lancer le jeu

Exécutable macOS prêt à jouer (Apple Silicon et Intel) : télécharger `Endless-Runner-DDA-macOS.zip` dans la page
[Releases](https://github.com/youssef-aitelourf/Endless-runner-DDA-Rendu/releases/latest), le décompresser puis
double-cliquer sur `Endless Runner DDA.app`. L'application n'est pas signée : si macOS refuse de l'ouvrir, faire
clic droit > Ouvrir, ou lancer `xattr -cr "Endless Runner DDA.app"` dans le Terminal puis réessayer.

Rapport final : [`rapport/Rapport final - Endless Runner DDA.docx`](rapport/).
Présentation de soutenance : [`presentation/Soutenance - Endless Runner DDA.pptx`](presentation/) (vidéos de démonstration intégrées).
Vidéos de démonstration : [`docs/demos/`](docs/demos/).

Depuis Unity :

1. Unity Hub > *Add > Add project from disk* sur ce dossier, puis ouvrir `Assets/Scenes/Main.unity` et Play.
2. Au démarrage, un menu propose les deux modes (touches `1` / `2` ou clic).

Contrôles : `D` / `→` = avancer (`A` / `←` = reculer) ; `Espace` / `W` / `↑` = sauter (maintenir = saut plus haut) ;
`S` / `↓` **en l'air** = plongeon (casse le bloc sur lequel on atterrit) ; `R` / `Entrée` / saut = recommencer ;
`Échap` = retour au menu (écran Game Over) ; `F1` = changer de régulateur (mode A : Flow → ML → agent PPO → règles → fixe) ;
`F2` = politique d'items (mode B : Online Flow+perso → ML → agent PPO → règles).

Le jeu se construit entièrement par code au démarrage (`GameBootstrap`) : la scène ne contient qu'une caméra.

## Captures d'écran

| Menu | Mode A (HUD : régulateur, niveau, prédiction ONNX) |
|---|---|
| ![menu](docs/screenshots/01_menu.png) | ![mode A](docs/screenshots/02_mode_a_jeu.png) |

| Fin de partie | Mode B (item flottant) |
|---|---|
| ![game over](docs/screenshots/03_game_over.png) | ![mode B](docs/screenshots/04_mode_b_items.png) |

| Expérience : inscription | Expérience : questionnaire |
|---|---|
| ![inscription](docs/screenshots/05_experience_inscription.png) | ![questionnaire](docs/screenshots/06_experience_questionnaire.png) |

(Régénérables avec `Tools/take_screenshots.sh`.)

### Vidéos de démonstration

`docs/demos/` contient cinq vidéos (≈ 1 min chacune, jouées par les joueurs simulés). Cliquer sur un aperçu ou un nom pour ouvrir la vidéo complète ; elles sont aussi téléchargeables depuis la page [Releases](https://github.com/youssef-aitelourf/Endless-runner-DDA-Rendu/releases/latest).

| Aperçu | Vidéo | Contenu |
|---|---|---|
| [![01_modeA_flow_novice](docs/demos/apercus/01_modeA_flow_novice.gif)](docs/demos/01_modeA_flow_novice.mp4) | [`01_modeA_flow_novice.mp4`](docs/demos/01_modeA_flow_novice.mp4) | Mode A, régulateur Flow, profil novice : le niveau reste bas |
| [![02_modeA_flow_expert](docs/demos/apercus/02_modeA_flow_expert.gif)](docs/demos/02_modeA_flow_expert.mp4) | [`02_modeA_flow_expert.mp4`](docs/demos/02_modeA_flow_expert.mp4) | Mode A, régulateur Flow, profil expert : le niveau monte de 0,25 à 0,45 |
| [![03_modeA_fixe_novice](docs/demos/apercus/03_modeA_fixe_novice.gif)](docs/demos/03_modeA_fixe_novice.mp4) | [`03_modeA_fixe_novice.mp4`](docs/demos/03_modeA_fixe_novice.mp4) | Mode A, difficulté fixe (0,5), profil novice |
| [![04_modeB_items](docs/demos/apercus/04_modeB_items.gif)](docs/demos/04_modeB_items.mp4) | [`04_modeB_items.mp4`](docs/demos/04_modeB_items.mp4) | Mode B, politique Online, items (+)/(−) |
| [![05_experience](docs/demos/apercus/05_experience.gif)](docs/demos/05_experience.mp4) | [`05_experience.mp4`](docs/demos/05_experience.mp4) | Écrans du mode expérience (inscription, consignes, questionnaire, préférence) |

(Régénérables avec `Tools/record_demos.sh [secondes]`, qui nécessite ffmpeg.)

## Gameplay

- **L'écran défile tout seul** (vitesse = paramètre de difficulté, de 3 à 7,5 unités/s) et le joueur, qui court
  jusqu'à 9 unités/s, **doit avancer** : si le bord gauche de l'écran le rattrape, il meurt. Se faire bloquer par un
  bloc (donc écraser par l'écran) compte comme un échec sur ce bloc.
- Trous, blocs (empilables, on peut atterrir dessus) et ennemis (on peut les écraser par le dessus).
- Mort : chute dans un trou, contact latéral avec un ennemi, ou rattrapé par l'écran.
- **Plongeon** : sauter par-dessus un bloc puis appuyer sur `S` / `↓` en l'air pour plonger dessus le **casse**
  (+50 points) ; pas de glissade avant le bloc.
- Générateur procédural : chaque trou/bloc est limité à ce qui est franchissable à pleine vitesse du joueur
  (`JumpPhysics`) ; il faut donc sprinter avant un grand trou, d'où l'intérêt de gérer sa position à l'écran.

## Les deux modes

| | Mode A — DDA automatique | Mode B — Items (+)/(−) |
|---|---|---|
| Qui change la difficulté | `FlowRegulator` (modèle formel en ligne, défaut), `MLRegulator`, agent PPO (`Agents/`), `RuleBasedRegulator` ou niveau fixe | Le joueur, en ramassant des items |
| `F1` | change de régulateur (dont niveau fixe = condition témoin) | sans effet |

**Mode B** : `ItemDirector` propose des items flottants (rouge `+`, bleu `-`) avec une intensité de 5, 10 ou 20 %
(un item ramassé déplace le niveau de difficulté de ± cette fraction de la plage, avec une rampe dédiée de 0,12/s et un bonus de score de +50/+100/+200 pts sur les items `+` affiché sur l'étiquette). Quatre politiques commutables via `F2` : `Online` (défaut : modèle bayésien Flow + historique d'acceptation + mémoire des performances post-item), `ML` (modèles ONNX hors-ligne), `Agent` (agent PPO LSTM Unity ML-Agents, `item_agent.onnx`) et `Rules` (règles déterministes) ; 20 % des offres peuvent rester aléatoires (« explore ») pour diversifier les données.

## Difficulté (C+)

`DifficultyParameters` (`Assets/Scripts/Difficulty/DifficultyManager.cs`) expose : vitesse de défilement de l'écran (3,0 à 7,5),
largeur des trous, espacement des obstacles, proportion d'ennemis, vitesse des ennemis, taille des blocs.
Un niveau continu `Level ∈ [0,1]` (départ 0,2) est converti en paramètres ; il suit sa cible à vitesse bornée.

## Télémétrie (C+ / B-)

CSV (schéma 3) dans `Application.persistentDataPath/Telemetry` (menu *Runner > Open Telemetry Folder*). Un
fichier d'un ancien schéma est renommé `*.old-<date>` au lieu d'être mélangé.

| Fichier | Contenu |
|---|---|
| `sessions.csv` | un résumé par partie (mode, durée, distance, score, items, taux de réussite, cause de mort) |
| `hazards.csv` | une ligne par obstacle résolu : type, taille, niveau/vitesse, temps de réaction, distance de saut, issue (Cleared/Stomped/Smashed/Failed) |
| `items.csv` | une ligne par item (mode B) : état du joueur à la proposition, décision (Accepted/Ignored), performance sur les 6 obstacles suivants |
| `events.csv` | événements bas niveau : début/fin de partie, sauts, plongeons, écrasements, items, morts, changements de difficulté |

`hazards.csv` et `items.csv` serviront de jeux d'entraînement ; `TelemetryLogger.SchemaVersion` doit suivre
toute modification de colonnes.

## Pipeline ML (palier B) et intégration ONNX (palier B+)

Voir `ml/README.md` : entraînement hors-ligne (PyTorch / scikit-learn) d'un modèle d'échec (mode A) et de
modèles d'acceptation / risque des items (mode B), sur des données de joueurs simulés (`BotPlayer`).

Les trois modèles sont exportés en ONNX (`Assets/Resources/Models/`) et exécutés dans le jeu par Unity Inference
Engine (`com.unity.ai.inference`, CPU, `Assets/Scripts/ML/`) :

- **Mode A** : à chaque obstacle visible, le modèle d'échec donne P(échec), affichée dans le HUD et écrite dans
  `hazards.csv` (`p_fail_pred`). Il n'agit pas encore sur la difficulté (palier A-).
- **Mode B** : la politique ML (`ItemDirector`) note les 6 items candidats (type x intensité) avec les modèles
  d'acceptation et de risque, et propose celui qui rapproche le plus le risque de mort du risque cible ; `F2` bascule
  vers la politique à règles. 20 % des offres restent aléatoires pour garder des données non biaisées.
- Si les fichiers modèle manquent, le jeu fonctionne sans prédiction.
- Latence mesurée : environ 0,05 ms par inférence (0,5 ms au pire), affichée dans le HUD.

## Régulation ML en boucle fermée (palier A-, mode A)

`MLRegulator` (`Assets/Scripts/ML/`) : toutes les 1,5 s, le modèle d'échec ONNX prédit, pour l'état actuel du joueur
(échecs récents, série, ...), la probabilité d'échouer un obstacle typique à chaque niveau de difficulté candidat
(19 niveaux, une seule inférence par lot). Le niveau dont le risque est le plus proche du risque cible (12 %) devient la
nouvelle cible, avec un pas maximal de 0,04 par évaluation ; le `DifficultyManager` suit ensuite cette cible à vitesse
bornée (0,05/s), donc sans transition abrupte. Aucun seuil écrit à la main : après des échecs le niveau baisse, pendant
une série il monte, et chaque compétence converge vers son propre niveau. La comparaison fixe / règles / ML par profil est
décrite dans `ml/README.md` : le ML divise par trois l'écart de taux d'échec entre novices et experts par rapport à un niveau
fixe, mais ne bat pas encore un régulateur à règles bien réglé (escalier).

## Régulateurs avancés (palier A+)

- **Flow** (`ML/FlowRegulator.cs`, défaut en mode A) : P(échec) = σ(g(niveau) + θ), où g est la courbe de défi tirée du modèle
  ONNX et θ le décalage propre au joueur, mis à jour après chaque obstacle (approximation de Laplace / filtre de Kalman étendu
  avec dérive). Le niveau est choisi pour viser 12 % d'échecs. C'est le meilleur régulateur de la comparaison.
- **Agent PPO** (`Agents/`, Unity ML-Agents 4.0.1) : observe 7 grandeurs, choisit baisser / garder / monter le niveau toutes les
  1,5 s ; entraîné contre les bots (`Tools/train_agent.sh`, 150 000 décisions, ~8 min), exporté en ONNX
  (`Assets/Resources/Models/difficulty_agent.onnx`) et exécuté dans le jeu. Il bat le niveau fixe mais pas les règles : il
  converge vers un niveau presque constant. Le Python de l'entraînement est un environnement 3.10 séparé (`ml/.venv-agents`).

## Mode expérience (palier A)

Menu, touche `3` : protocole pour testeurs humains, comparaison intra-sujet en aveugle et contrebalancée entre 4 protocoles sélectionnables à l'inscription (ou via `RUNNER_EXP_PROTOCOL=fixed_vs_flow|flow_vs_items|items_vs_placebo|four_conditions`) : **4 conditions en carré latin de Williams** (défaut : `Fixed`, `FlowBased`, `ItemsOnline`/`ItemsAgent`, `ItemsPlacebo`, 4 blocs de 3 min 30), ou comparaisons 2-à-2 (**Fixe vs Flow**, **Flow vs Items**, **Items vs Placebo**). La politique d'items de l'expérience est configurable via `RUNNER_EXP_ITEMS_POLICY=online|agent|ml|rules`. Parcours : inscription (identifiant, expérience déclarée, protocole), entraînement d'1 min, blocs chronométrés avec
questionnaire (12 items du Game Experience Questionnaire in-game, échelle 0 à 4, + défi adapté, envie de continuer, adaptation
remarquée, sentiment de contrôle), préférence, jeu libre (rétention). Les participants ne sont pas informés de l'adaptation. Fichiers `experiment_blocks.csv`, `questionnaire.csv`, `preference.csv`, `free_play.csv` dans le dossier de
télémétrie ; analyse : `ml/analyze_experiment.py` (Wilcoxon apparié + bootstrap pour 2 conditions ; test de Friedman + post-hoc Wilcoxon-Holm pour 4 conditions). Script pilote automatisé : `Tools/pilot_4conditions.sh`. Les participants `sim_*`
(bots, réponses aléatoires) ne servent qu'à tester la chaîne.

## Justification des choix

`docs/JUSTIFICATION_DES_CHOIX.md` confronte chaque choix de conception (risque cible, adaptation invisible, questionnaire, taille d'échantillon, items,
délais des bots, tolérances de saut) à des sources vérifiées, indique les décisions prises et présente les analyses de sensibilité.
Quelques réglages utiles : `RUNNER_TARGET_FAILURE` (risque cible du régulateur Flow), `RUNNER_ITEM_PLACEBO=1` (items sans effet, condition de
contrôle), `RUNNER_BOT_DELAY_ADD` (délai de perception supplémentaire des bots) ; voir `Tools/sensitivity_runs.sh`.

## ML-Agents

Utilisé pour l'agent PPO ci-dessus (régulateur de difficulté). Les joueurs simulés, eux, restent des bots scriptés (pas des
agents entraînés) ; voir `ml/README.md`.

## Outils

- `python3 Tools/generate_sprites.py` : régénère les sprites pixel-art (aucune dépendance).
- `Tools/check_compile.sh` : compile tous les scripts avec le Roslyn d'Unity, sans ouvrir l'éditeur.
- `Tools/sync_batch_project.sh` : copie du projet pour les exécutions batch pendant que l'éditeur est ouvert (`BATCH_PROJECT=<dossier>`).
- `Tools/compare_regulators.sh` : compare fixe / règles / ML / Flow / agent PPO par profil de compétence (mode A).
- `Tools/compare_item_policies.sh` : compare random / règles / ML / Online (Flow+perso) / agent PPO par profil (mode B).
- `Tools/take_screenshots.sh` : construit un exécutable et fait jouer un bot pour produire les captures de `docs/screenshots/`.
- `Tools/record_demos.sh` : construit un exécutable, enregistre les démos image par image (30 images/s) et les encode en mp4 dans `docs/demos/`.
- `Tools/train_agent.sh`, `Tools/train_item_agent.sh` : entraînent les agents PPO (ML-Agents) mode A et mode B et copient les modèles ONNX dans le jeu.
- `Tools/generate_all_bot_data.sh`, `Tools/generate_item_data.sh` : génèrent de la télémétrie avec des joueurs simulés (batchmode, ~36x temps réel).
- `Tools/smoke_test.sh` : joue les deux modes en batchmode (éditeur fermé), vérifie l'intégration ONNX (modèles
  chargés, parité C#/Python, latence) et échoue sur toute erreur loguée ; ta télémétrie réelle est sauvegardée
  puis restaurée.
