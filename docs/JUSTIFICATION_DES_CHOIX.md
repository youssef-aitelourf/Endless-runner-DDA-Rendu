# Justification des choix de conception par la littérature

Cette note confronte chaque choix de conception du projet à des sources trouvées sur le web, indique ce qui est soutenu, ce qui ne
l'est pas, et ce qui a été modifié en conséquence. Niveau de vérification des sources : **texte intégral lu** (Xue et al. 2017,
Pelánek 2016, GEQ 2013, Cutting et al. 2023, Woods et al. 2015, Thorson), **page de l'éditeur lue** (Denisova & Cairns 2019), **résumé
vu dans un moteur de recherche seulement** (les autres : voir la colonne « Lu »). Aucune source n'a été citée sans avoir été retrouvée.

## Décisions

| # | Choix | Ce que disent les sources | Décision |
|---|---|---|---|
| 1 | Risque cible : 12 % d'échecs par obstacle | Wilson et al. 2019 : ~15,87 % d'erreur est optimal pour **la vitesse d'apprentissage** d'algorithmes de type descente de gradient (extension aux humains non testée). Pelánek 2016 : un système d'apprentissage adaptatif cité vise p. ex. 75 % de réussite. Xue et al. 2017 : une cible heuristique n'a pas d'objectif quantitatif ; ils optimisent l'engagement global (jusqu'à +9 % sur des jeux mobiles d'EA). Cutting et al. 2023 (n = 311) : l'équilibre difficulté/compétence n'a modifié ni le plaisir ni l'engagement. | **Gardé à 12 %** (une mort coûte un redémarrage, ce qui rend les jeux de ce type moins tolérants à l'échec qu'un apprentissage), mais **rendu configurable** et traité comme une hypothèse. Sensibilité 8 / 12 / 16 % ci-dessous. À optimiser directement sur l'engagement avec des humains (piste Xue). |
| 2 | Modèle compétence/défi appris en ligne (type Elo / IRT) | Pelánek 2016 : le système Elo est simple, robuste et efficace pour des systèmes adaptatifs. | **Gardé.** |
| 3 | Adaptation **invisible** (non annoncée) | Denisova & Cairns 2015 : une adaptation cachée augmente l'immersion. Denisova & Cairns 2019 : annoncer qu'un jeu s'adapte augmente l'immersion **même sans adaptation** (effet d'attente). Robertson et al. 2020 : les joueurs remarquent des changements de mécaniques incohérents. Smeddinck et al. 2016 : la plupart préfèrent choisir leur difficulté ; l'autonomie perçue change, les autres mesures d'expérience peu. | **Protocole en aveugle conservé**, sans annonce de l'adaptation. Ajout de deux questions : *« j'ai remarqué que la difficulté changeait »* (contrôle de l'aveuglement) et *« j'avais le sentiment de maîtriser le déroulement »*. |
| 4 | Questionnaire d'expérience | GEQ (IJsselsteijn, de Kort & Poels 2013) : version « in-game » de 14 items, échelle 0 à 4, 7 composantes (compétence, immersion, flow, tension, défi, affect négatif, affect positif). | **Remplacé** : 12 items du GEQ (sans les 2 items d'histoire, le jeu n'en a pas) + 4 items maison. Mesures primaires : tension (frustration), flow, défi adapté, envie de continuer. La traduction française est informelle, à valider. |
| 5 | Nombre de participants | Calcul (test apparié, α = 0,05, puissance 0,80) : dz = 0,65 → 21 participants (22 avec Wilcoxon) ; dz = 0,5 → 34 (36). Avec 20 participants la puissance est de 0,79 pour dz = 0,65 mais 0,56 pour dz = 0,5. Cutting et al. : effets très petits (ηp² = 0,008), ce qui exigerait environ 1 200 participants en plan inter-sujets à 3 groupes. | **Viser au moins 36 participants** ; avec 20, seuls les effets importants sont détectables. Préenregistrer les mesures primaires. Un résultat nul est informatif. |
| 6 | Items (+)/(−) facultatifs (mode B) | Smeddinck et al. 2016 : le choix du joueur change l'autonomie perçue. Denisova & Cook 2019 : collecter des power-ups augmente l'immersion et l'autonomie, **même des items placebo sans effet**. | **Gardé**, avec ajout d'items **placebo** (`RUNNER_ITEM_PLACEBO=1`) comme condition de contrôle, d'un bonus de score (+50/+100/+200 pts) sur les items `(+)` pour créer un vrai compromis risque/récompense, et d'un protocole **4 conditions en carré latin de Williams** (`Fixed`, `FlowBased`, `ItemsOnline`, `ItemsPlacebo`) analysé par Friedman + post-hoc Wilcoxon-Holm. |
| 7 | Fréquence et position des items (10 s, 5 s, 40 % du dégagement, hauteur 1,9) | Aucune source empirique trouvée (seulement des essais de game design). | **Conservés comme hypothèses de conception**, à calibrer avec les taux d'acceptation de vrais joueurs. |
| 8 | Délai de perception des bots (0,18 à 0,45 s) | Woods et al. 2015 (n = 1 469) : temps de réaction simple visuel des 18-24 ans ≈ 218 ms (200 ms corrigé du matériel). | Le délai de l'expert (0,18 s) est légèrement **sous** le temps de réaction humain. **Analyse de sensibilité** avec +0,07 s : conclusions inchangées (ci-dessous). |
| 9 | Tolérances de saut (coyote 0,08 s, tampon 0,10 s) | Thorson (Celeste) : des fenêtres élargies « en faveur du joueur » rendent un jeu difficile équitable ; pas de durée donnée. Guides secondaires : coyote ~0,06 à 0,12 s. | **Conservées.** |
| 10 | Rétention mesurée par le jeu libre | Cutting et al. : le « rejouer » est confondu avec le contexte rémunéré. Notre test simulé : le nombre de rejeux croît avec les morts. | **Conservé** (jeu libre volontaire), nombre de rejeux relégué en secondaire. |
| 11 | Hypothèse « l'adaptation améliore l'engagement » | Pour : Xue 2017 (+9 %), Denisova & Cairns 2015 (immersion). Contre ou nuance : Cutting 2023 (aucun effet) ; Abuhamdeh & Csikszentmihalyi 2012 (le **défi perçu** prédit mieux le plaisir que la compétence perçue). | **Présentée comme hypothèse non acquise** ; l'expérience peut ne rien montrer. |
| 12 | Vitesse de changement du niveau (≤ 0,05 par seconde) | Pas de source directe. | **Conservée** ; l'item « remarqué » mesure si les changements sont perçus. |

## Analyses de sensibilité (joueurs simulés, 60 minutes de jeu par profil, mêmes graines)

**Délais de perception proches de ceux d'un humain (+0,07 s sur chaque profil).**

| Régulateur | Écart de taux d'échec entre profils | Écart moyen à la cible (12 %) | Idem, baseline |
|---|---|---|---|
| Flow | 2,1 points | 0,008 | 2,3 pts / 0,008 |
| Règles (escalier) | 4,2 | 0,014 | 6,4 / 0,026 |
| ML hors-ligne | 8,2 | 0,030 | 8,3 / 0,032 |
| Agent PPO | 7,7 | 0,034 | 7,7 / 0,036 |
| Niveau fixe | 28,9 | 0,122 | 25,1 / 0,115 |

L'ordre des régulateurs ne change pas (Flow, règles, ML, PPO, fixe) : la conclusion est robuste à ce choix. L'escalier à règles se
rapproche de Flow.

**Risque cible du régulateur Flow : 8 %, 12 % (référence), 16 %.**

| Cible | Novice : échecs / niveau | Intermédiaire | Expert | Durée moyenne d'une partie |
|---|---|---|---|---|
| 8 % | 13,7 % / 0,07 | 8,3 % / 0,13 | 7,9 % / 0,32 | 40 à 49 s |
| 12 % | 14,1 % / 0,08 | 11,8 % / 0,32 | 11,8 % / 0,57 | 26 à 40 s |
| 16 % | 16,4 % / 0,16 | 16,3 % / 0,41 | 13,6 % / 0,86 | 18 à 31 s |

Deux enseignements : (1) une cible plus haute raccourcit nettement les parties (l'expert passe de 45 s à 18 s), ce qui rend le choix
de la cible important pour la rétention ; (2) la **plage de difficulté limite le contrôle** : le novice simulé ne descend pas sous
13,7 % d'échecs même au niveau minimal, et l'expert n'atteint pas 16 % même près du niveau maximal (0,86). Pour de vrais joueurs,
il faudra probablement élargir la plage (vitesse d'écran minimale plus basse, espacements plus grands, difficulté maximale plus haute)
après les premiers essais.

**Comparaison des politiques d'items en mode B (40 minutes de jeu par profil, mêmes graines).**

| Politique Mode B | Écart de taux d'échec entre profils | Écart moyen à la cible (12 %) | Taux d'acceptation moyen |
|---|---|---|---|
| Online (Flow + perso post-item) | 6,5 points | 0,022 | 62,7 % |
| Agent PPO (ML-Agents LSTM) | 5,1 points | 0,025 | 47,8 % |
| Règles (B-) | 7,1 points | 0,031 | 62,4 % |
| Aléatoire (`explore`) | 7,6 points | 0,034 | 48,8 % |
| ML hors-ligne seul | 19,3 points | 0,077 | 50,7 % |

La politique **Online** est retenue par défaut pour les testeurs humains : elle combine suivi de cible (0,022), fort taux d'acceptation (62,7 %) et adaptation en ligne robuste sans biais de simulation (*sim-to-real*), tandis que l'**agent PPO LSTM** sert de référence RL en simulation.

## Références vérifiées

- Wilson, R. C., Shenhav, A., Straccia, M., Cohen, J. D. (2019). The Eighty Five Percent Rule for optimal learning. *Nature Communications*, 10, 4646. https://pmc.ncbi.nlm.nih.gov/articles/PMC6831579
- Pelánek, R. (2016). Applications of the Elo rating system in adaptive educational systems. *Computers & Education*, 98, 169-179. https://doi.org/10.1016/j.compedu.2016.03.017
- Xue, S., Wu, M., Kolen, J., Aghdaie, N., Zaman, K. A. (2017). Dynamic Difficulty Adjustment for Maximized Engagement in Digital Games. WWW 2017 Companion, 465-471. https://doi.org/10.1145/3041021.3054170
- Cutting, J., Deterding, S., Demediuk, S., Sephton, N. (2023). Difficulty-skill balance does not affect engagement and enjoyment: a pre-registered study using artificial intelligence-controlled difficulty. *Royal Society Open Science*, 10(2), 220274. https://pmc.ncbi.nlm.nih.gov/articles/PMC9890114
- Denisova, A., Cairns, P. (2015). Adaptation in Digital Games: The Effect of Challenge Adjustment on Player Performance and Experience. CHI PLAY 2015, 97-101. https://doi.org/10.1145/2793107.2793141
- Denisova, A., Cairns, P. (2019). Player Experience and Deceptive Expectations of Difficulty Adaptation in Digital Games. *Entertainment Computing*, 56-68. https://doi.org/10.1016/j.entcom.2018.12.001
- Denisova, A., Cook, E. (2019). Power-Ups in Digital Games: The Rewarding Effect of Phantom Game Elements on Player Experience. CHI PLAY 2019, 161-168. https://doi.org/10.1145/3311350.3347173
- Smeddinck, J. D. et al. (2016). How to Present Game Difficulty Choices: Exploring the Impact on Player Experience. CHI 2016, 5595-5607.
- Robertson, Cardona-Rivera, Young (2020). Invisible Dynamic Mechanic Adjustment in Virtual Reality Games. https://qed.games.utah.edu/wp-content/uploads/sites/71/2025/07/robertson2020invisible.pdf
- IJsselsteijn, W. A., de Kort, Y. A. W., Poels, K. (2013). The Game Experience Questionnaire. Technische Universiteit Eindhoven. https://pure.tue.nl/ws/portalfiles/portal/21666907/Game_Experience_Questionnaire_English.pdf
- Woods, D. L., Wyma, J. M., Yund, E. W., Herron, T. J., Reed, B. (2015). Factors influencing the latency of simple reaction time. *Frontiers in Human Neuroscience*, 9, 131. https://www.frontiersin.org/journals/human-neuroscience/articles/10.3389/fnhum.2015.00131/full
- Abuhamdeh, S., Csikszentmihalyi, M. (2012). The importance of challenge for the enjoyment of intrinsically motivated, goal-directed activities. *Personality and Social Psychology Bulletin*, 38(3), 317-330. https://doi.org/10.1177/0146167211427147
- Zohaib, M. (2018). Dynamic Difficulty Adjustment (DDA) in Computer Games: A Review. *Advances in Human-Computer Interaction*, 2018, 5681652. https://doi.org/10.1155/2018/5681652
- Thorson, M. Celeste & Forgiveness. https://maddymakesgames.com/articles/celeste_and_forgiveness/

Références citées mais dont le texte intégral n'a pas été lu : Hunicke, R. (2005), The case for dynamic difficulty adjustment in games, ACE 2005,
429-433 ; Hunicke, R., Chapman, V. (2004), AI for dynamic difficulty adjustment in games (atelier AAAI).
