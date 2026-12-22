# Pipeline ML hors-ligne (palier B) et export ONNX (palier B+)

Entraîne, à partir de la télémétrie du jeu (CSV schéma 2), les modèles des deux modes de jeu.

| Mode | Script | Modèle(s) | Cible |
|---|---|---|---|
| A (DDA automatique) | `train_failure_model.py` | régression logistique, gradient boosting, MLP PyTorch | le joueur échoue-t-il le prochain obstacle ? |
| B (items +/−) | `train_item_models.py` | idem | acceptation d'un item (P(accepte)) ; risque de mort dans les 6 obstacles suivants |

`export_onnx.py` exporte les trois MLP en ONNX (standardisation intégrée au graphe : le jeu fournit les variables
brutes), vérifie chaque export contre PyTorch avec onnxruntime et écrit `Assets/Resources/Models/model_meta.json`
(ordre des variables, valeurs de remplacement, risque cible, cas de parité pour le test C#).
`level_effect.py` vérifie le sens de l'effet du niveau ; `evaluate_regulators.py` compare les régulateurs ;
`check_ingame_predictions.py` compare les prédictions faites DANS le jeu aux résultats réels.

## Installation et exécution

```bash
cd ml
python3.12 -m venv .venv && .venv/bin/pip install -r requirements.txt
.venv/bin/python train_failure_model.py        # lit ml/data/** (récursif), parties à niveau aléatoire uniquement
.venv/bin/python train_item_models.py
.venv/bin/python export_onnx.py                # -> ../Assets/Resources/Models/*.onnx
.venv/bin/python check_ingame_predictions.py <dossier_telemetrie_schema3>
```

Sorties dans `artifacts/` : `*_metrics.json` (AUC, PR-AUC, log-loss, Brier, matrices de confusion, courbe
d'apprentissage), figures PNG (ROC, précision-rappel, calibration, courbes d'entraînement, matrices de
confusion, table de décision des items), poids PyTorch `*.pt` et prétraitement `*_meta.json`
(prêts pour l'export ONNX du palier B+).

## Données

Le jeu écrit `hazards.csv` / `items.csv` / `sessions.csv` dans `Application.persistentDataPath/Telemetry`.
Pour passer d'autres dossiers : `python train_failure_model.py <dossier> [<dossier> ...]`.

**Les données actuelles sont synthétiques** : un joueur simulé (`Assets/Scripts/Bot/BotPlayer.cs`) joue le vrai
jeu avec trois profils (novice, intermédiaire, expert : bruit de timing, délai de perception, lapsus d'attention,
usage de la glissade, niveau de confort pour accepter les items). Elles servent à valider le pipeline ; les vrais
testeurs produisent exactement le même schéma, il suffit d'ajouter leurs dossiers.

```bash
# depuis EndlessRunnerDDA/, éditeur Unity fermé, licence activée
Tools/generate_all_bot_data.sh 90 ml/data/bot 1        # 3 profils x 3 configurations (A_dda, A_fixed, B_items)
Tools/generate_item_data.sh 360 ml/data/bot_items 0.5 2 # plus de données mode B, 50 % d'offres aléatoires
Tools/generate_fixed_data.sh 360 ml/data/bot_fixed 11  # plus de parties à niveau aléatoire (modèle d'échec)
Tools/compare_regulators.sh 60 ml/runs/regulators 5    # fixe / règles / ML par profil
```

## Méthode

- Découpage 60/20/20 **par partie** (un run entier reste dans un seul sous-ensemble : pas de fuite).
- Mode A : seules les informations connues *avant* l'obstacle sont utilisées (géométrie, niveau, vitesse,
  historique du joueur sur les obstacles précédents). Le temps de réaction ou la distance de saut de l'obstacle
  lui-même sont exclus, car ce sont des conséquences.
- Mode B : l'état du joueur à la proposition (niveau, série, taux de réussite, réaction, parties courtes,
  dernière partie) + historique d'acceptation des offres précédentes (personnalisation) + action (type, intensité).
- Seuil de décision choisi sur la validation (F1 max), métriques rapportées sur le test.

## Résultats actuels (données synthétiques, jeu de test par parties)

Les données ont été régénérées après le changement de gameplay (écran qui défile, plongeon).

**Mode A : échec du prochain obstacle** — entraîné sur les parties à **niveau tiré au hasard** (18 346 obstacles,
3 340 échecs = 18 %, 3 618 parties).

| Modèle | AUC | PR-AUC | log-loss |
|---|---|---|---|
| fréquence de base | 0,500 | 0,172 | 0,4601 |
| régression logistique | 0,703 | 0,355 | 0,4194 |
| gradient boosting | 0,743 | 0,407 | 0,4021 |
| MLP (32-16) | 0,740 | 0,396 | 0,4035 |

**Biais de confusion (découverte importante).** Entraîné sur toutes les parties, le modèle apprenait que le risque
*baisse* quand le niveau monte (AUC 0,69), alors que le taux d'échec observé *monte* (9,5 % → 32 % en niveau aléatoire).
Raison : quand un régulateur adapte le niveau au joueur, les bons joueurs ont des niveaux élevés et les mauvais des
niveaux bas. Un régulateur piloté par un tel modèle ferait l'inverse de ce qu'il faut. Le modèle utilisé en jeu est donc
entraîné uniquement sur des parties où le niveau est indépendant de la compétence (`--all` pour l'ancien comportement),
et `level_effect.py` vérifie que P(échec) augmente avec le niveau (trou : 9,7 % → 43 %, bloc : 4,5 % → 40 %,
ennemi : 9,5 % → 32 %, de 0,05 à 0,95).

**Mode B** (données non confondues `B_explore` dans `ml/data/bot_items_v2`, 1 812 items décidés, 54,7 % acceptés, `lookAhead = 10` et snapshot des variables `pre_*` à l'apparition à l'écran, délai médian décision−offre = 1,93 s) :

| Modèle | AUC acceptation | AUC risque de mort (6 obstacles suivants) |
|---|---|---|
| fréquence de base | 0,500 | 0,500 |
| régression logistique | 0,544 | 0,659 |
| gradient boosting | 0,718 | 0,648 |
| MLP (16-8) | 0,735 | 0,652 |

La correction du `lookAhead` (40 → 10), la rampe dédiée aux items (0,12/s) et la collecte non confondue (`B_explore`) font passer l'AUC d'acceptation de 0,577 à 0,735 et alignent la table de décision (un profil en difficulté accepte `−` à 87 % et `+` à 29–39 % ; un profil fort accepte `+` à 72 %).

### Comparaison des politiques Mode B en boucle fermée

`Tools/compare_item_policies.sh` + `evaluate_items.py` (40 minutes de jeu par profil, mêmes graines, `ml/runs/items/`, `artifacts/item_policy_comparison.png`) :

| Politique Mode B | Écart de taux d'échec entre profils | Écart moyen à la cible (12 %) | Taux d'acceptation moyen | Niveaux moyens (nov / int / exp) |
|---|---|---|---|---|
| Online (Flow + perso post-item) | 6,5 points | 0,022 | 62,7 % | 0,09 / 0,35 / 0,88 |
| Agent PPO (ML-Agents LSTM) | 5,1 points | 0,025 | 47,8 % | 0,16 / 0,44 / 0,73 |
| Règles (B-) | 7,1 points | 0,031 | 62,4 % | 0,10 / 0,19 / 0,74 |
| Aléatoire (`explore`) | 7,6 points | 0,034 | 48,8 % | 0,17 / 0,37 / 0,66 |
| ML hors-ligne seul | 19,3 points | 0,077 | 50,7 % | 0,35 / 0,49 / 0,64 |

La politique **Online** obtient le meilleur suivi de la cible (0,022) et le meilleur taux d'acceptation (62,7 %, 78,6 % chez les novices) tout en proposant moins d'items superflus. L'**agent PPO Mode B** (avec mémoire LSTM `memory_size=64` et normalisation des observations, `agents/item_ppo.yaml`) obtient l'écart inter-profils le plus serré (5,1 pts) et sépare nettement les trois niveaux de compétence (contrairement à l'agent PPO sans mémoire du mode A).

## Validation de l'intégration ONNX (palier B+)

- Parité : export ONNX contre PyTorch, écart maximal 6e-8 ; dans Unity, écart maximal 6e-8 sur les cas de référence
  (vérifié par `Tools/smoke_test.sh`).
- De bout en bout (`check_ingame_predictions.py`, 7 456 obstacles, 1 185 échecs) : P(échec) prédite en jeu en moyenne
  16,2 % pour 15,9 % observé ; AUC 0,676 (0,740 hors-ligne : les parties comparées mélangent trois régulateurs, donc
  une autre distribution). Par quintile, prédit/observé : 5,0/6,0 %, 9,2/11,4 %, 12,7/13,2 %, 19,3/19,4 %, 35,2/29,6 %.
- Coût : 0,04 ms par inférence en moyenne, 0,8 ms au pire, après un échauffement au chargement (sans lui, le premier
  appel pouvait prendre 15 à 38 ms).

## Régulation en boucle fermée (palier A-)

`Tools/compare_regulators.sh` fait jouer chaque profil (60 minutes de jeu) avec trois régulateurs ;
`evaluate_regulators.py` mesure le taux d'échec par obstacle (cible 12 %), le niveau atteint et la fluidité du niveau
(99e centile de |d niveau / dt|, plafonné à 0,05/s par le `DifficultyManager`).

| Profil | Régulateur | Échecs par obstacle | Niveau moyen | Durée moyenne d'une partie |
|---|---|---|---|---|
| novice | fixe 0,5 | 37,2 % | 0,50 | 11 s |
| novice | règles (escalier) | 15,8 % | 0,11 | 34 s |
| novice | ML | 17,5 % | 0,17 | 30 s |
| intermédiaire | fixe 0,5 | 21,1 % | 0,50 | 17 s |
| intermédiaire | règles | 10,7 % | 0,22 | 38 s |
| intermédiaire | ML | 13,2 % | 0,26 | 33 s |
| expert | fixe 0,5 | 12,1 % | 0,50 | 28 s |
| expert | règles | 9,4 % | 0,67 | 29 s |
| expert | ML | 9,1 % | 0,35 | 39 s |

| Régulateur | Écart de taux d'échec entre profils | Écart moyen à la cible (12 %) |
|---|---|---|
| niveau fixe | 25,1 points | 0,115 |
| règles (escalier) | 6,4 points | 0,026 |
| ML | 8,3 points | 0,032 |

- Les deux régulateurs adaptatifs divisent l'écart entre profils par trois à quatre par rapport au niveau fixe : un
  niveau fixe est trop dur pour le novice (37 % d'échecs) et trop facile pour l'expert. Les transitions restent
  douces (99e centile : 0,05 niveau/s).
- **Le régulateur ML ne bat pas la référence à règles** dans cette simulation. L'escalier (+0,04 tous les 3 obstacles
  réussis, −0,10 par mort, équilibre à ~12 % d'échecs) est une référence classique et forte ; le ML reste moins fin :
  il sous-estime les écarts de compétence (niveau expert 0,35 contre 0,67, d'où 9 % d'échecs au lieu de 12 %).
- Première version de la référence à règles : seuils sur le temps de réaction, hérités de l'ancien gameplay. Elle
  s'effondrait au niveau minimum pour tous les profils ; ici le temps de réaction reflète surtout le moment où
  l'obstacle apparaît, pas la compétence. Elle a été remplacée par l'escalier ci-dessus avant la comparaison finale.
- Pistes (palier A+) : régulateur hybride (modèle en anticipation + correction par le taux d'échec observé), modèle plus
  informatif sur la compétence, données de vrais joueurs.

## ML-Agents (agent PPO) et joueurs simulés

- **Agent de difficulté PPO** (Unity ML-Agents) : voir `Assets/Scripts/Agents/` et `agents/dda_ppo.yaml`. Entraînement :
  `Tools/train_agent.sh` (build d'un exécutable d'entraînement sans affichage, 4 environnements en parallèle, bots de profil tiré au
  hasard à chaque épisode de 10 minutes de jeu, télémétrie désactivée). 150 000 décisions en ~7,5 min ; récompense moyenne de 60
  à ~170 sur un maximum proche de 400 (`agents/training_curve.csv`, `artifacts/agent_training_curve.png`).
  Environnement Python séparé : `uv venv --python 3.10 ml/.venv-agents`, puis `mlagents==1.1.0` (installé avec `--no-deps` et un grpcio récent,
  faute de binaire de l'ancienne version exigée sur Mac Apple Silicon) et torch 2.2.2.
- **Joueurs simulés** : bots scriptés (`Assets/Scripts/Bot/BotPlayer.cs`), pas des agents entraînés. Comportement lisible, reproductible
  (graine) et rapide à ~36x le temps réel ; en contrepartie ils ne découvrent pas de stratégies nouvelles et leur réalisme dépend des
  hypothèses codées (d'où `level_effect.py`).
- Un agent PPO pourrait aussi jouer à la place des bots pour produire des données plus variées (piste).

## Régulateurs Flow et agent PPO (palier A+) : comparaison

`Tools/compare_regulators.sh` + `evaluate_regulators.py` (60 minutes de jeu par profil, mêmes graines ; une répétition par cellule).

| Régulateur | Écart de taux d'échec entre profils | Écart moyen à la cible (12 %) |
|---|---|---|
| Flow (modèle formel en ligne) | 2,3 points | 0,008 |
| règles (escalier) | 6,4 points | 0,026 |
| ML hors-ligne | 8,3 points | 0,032 |
| agent PPO | 7,7 points | 0,036 |
| niveau fixe | 25,1 points | 0,115 |

Flow tient 14,1 / 11,8 / 11,8 % d'échecs (novice / intermédiaire / expert) avec des niveaux de 0,08 / 0,32 / 0,57. L'agent PPO converge vers
un niveau presque constant (0,14 à 0,16) pour tous les profils et n'infère pas la compétence. Voir le rapport de synthèse pour la discussion.

## Expérience humaine

`analyze_experiment.py <dossier_telemetrie>` analyse les fichiers du mode expérience : composantes du GEQ (compétence, flow, tension, défi, affects), mesures primaires
(tension, flow, défi adapté, envie de continuer, avec correction de Holm), contrôle de l'aveuglement (item « remarqué »), puissance atteinte. Retenir : le nombre de rejeux par bloc n'est pas une
mesure de rétention valide (il croît avec les morts) ; la rétention est mesurée par le jeu libre volontaire. Données de
pilote : `runs/experiment_pilot/` (participants simulés `sim_*`, réponses aléatoires, jamais des résultats).

## Analyses de sensibilité (recherche documentaire)

`Tools/sensitivity_runs.sh` : délais de perception +0,07 s sur tous les bots (le temps de réaction simple humain est d'environ 0,20 à 0,23 s) et risque
cible du régulateur Flow à 8 % / 16 %. L'ordre des régulateurs est inchangé ; la plage de difficulté limite le contrôle (le novice simulé ne descend pas
sous ~14 % d'échecs, l'expert n'atteint pas 16 %). Détails et sources : `../docs/JUSTIFICATION_DES_CHOIX.md`.
