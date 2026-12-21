using UnityEngine;

namespace RunnerDDA
{
    public enum ItemPolicyMode { Online, ML, Agent, Rules }

    /// <summary>
    /// Proposal policy of game mode B: decides WHEN to offer a (+) or (-) item, which one and at
    /// which intensity.
    ///  - Online: Bayesian skill/challenge model (Flow) + online personalisation from both acceptance
    ///            history AND post-item performance (escalates (+) after successful (+), reduces
    ///            intensity or offers (-) after post-item degradation).
    ///  - ML    : offline ONNX models (acceptance, risk) scoring the six candidate items.
    ///  - Agent : PPO agent trained with Unity ML-Agents (item_agent.onnx).
    ///  - Rules : hand-written threshold rules (B-).
    /// A share of offers can be random ("explore") so logged data stays unbiased for offline training.
    /// </summary>
    public class ItemDirector : MonoBehaviour
    {
        public float firstOfferTime = 5f;     // s into the run before any offer
        public float minInterval = 10f;       // s between two offers
        [Range(0f, 1f)] public float exploreRate = 0.2f;
        public float maxLevel = 0.95f;        // no (+) offered above, no (-) below minLevel
        public float minLevel = 0.06f;
        public ItemPolicyMode policyMode = ItemPolicyMode.Online;
        [Tooltip("Placebo items: offered and collected like real ones but with NO effect on the difficulty.")]
        public bool placebo;
        [Tooltip("Smallest expected gain for the ML policy to make an offer.")]
        public float minUtility = 0.002f;
        [Tooltip("Smallest expected Flow utility for the Online policy to make an offer.")]
        public float minOnlineUtility = 0.006f;
        [Tooltip("Target failure probability per hazard for the Online policy.")]
        public float targetFailure = 0.12f;

        static readonly float[] Intensities = { 0.05f, 0.10f, 0.20f };
        static readonly float[] CandSign = { 1f, 1f, 1f, -1f, -1f, -1f };
        static readonly float[] CandIntensity = { 0.05f, 0.10f, 0.20f, 0.05f, 0.10f, 0.20f };
        static readonly float[] Levels = MakeLevels();

        int idCounter;
        float lastOfferTime = -100f;
        bool offeredThisRun;

        // Online personalisation: acceptance history + post-item performance history.
        int histN, histAcc, plusN, plusAcc, minusN, minusAcc;
        int postPlusN, postPlusOk, postMinusN, postMinusOk;
        int consecutivePlusOk, consecutivePlusFail;

        // Online Bayesian skill estimate (same IRT/Flow formulation as FlowRegulator, for mode B).
        float[] baseLogit;
        float theta;
        float variance = 1f;
        bool subscribed;

        public float Theta => theta;
        public float HistAcceptPlus => Smooth(plusAcc, plusN);
        public float HistAcceptMinus => Smooth(minusAcc, minusN);
        public float PostPlusOkRate => Smooth(postPlusOk, postPlusN, 0.6f);
        public float PostMinusOkRate => Smooth(postMinusOk, postMinusN, 0.6f);

        public bool UsingML => policyMode == ItemPolicyMode.ML && GameManager.Instance != null &&
                               GameManager.Instance.ML != null && GameManager.Instance.ML.ItemsReady;

        public bool UsingOnline => policyMode == ItemPolicyMode.Online && GameManager.Instance != null &&
                                   GameManager.Instance.ML != null && GameManager.Instance.ML.FailureReady;

        public bool UsingAgent => policyMode == ItemPolicyMode.Agent && GameManager.Instance != null &&
                                  GameManager.Instance.ItemAgent != null && GameManager.Instance.ItemAgent.Available;

        public string ActivePolicyName => UsingOnline ? "Online (Flow + perso)"
            : UsingML ? "ML (ONNX)"
            : UsingAgent ? "PPO agent (ML-Agents)"
            : "rules";

        static float[] MakeLevels()
        {
            var l = new float[19];
            for (int i = 0; i < l.Length; i++) l[i] = 0.05f * (i + 1);
            return l;
        }

        void Awake()
        {
            string env = System.Environment.GetEnvironmentVariable("RUNNER_ITEM_EXPLORE");
            if (!string.IsNullOrEmpty(env) && float.TryParse(env, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out float rate))
                exploreRate = Mathf.Clamp01(rate);
            placebo = System.Environment.GetEnvironmentVariable("RUNNER_ITEM_PLACEBO") == "1";
            string pol = System.Environment.GetEnvironmentVariable("RUNNER_ITEM_POLICY");
            if (pol == "rules") policyMode = ItemPolicyMode.Rules;
            else if (pol == "ml") policyMode = ItemPolicyMode.ML;
            else if (pol == "online") policyMode = ItemPolicyMode.Online;
            else if (pol == "agent") policyMode = ItemPolicyMode.Agent;
        }

        void Update()
        {
            var gm = GameManager.Instance;
            if (gm == null || subscribed || gm.Telemetry == null) return;
            gm.Telemetry.HazardResolved += OnHazard;
            subscribed = true;
        }

        public void TogglePolicy()
        {
            switch (policyMode)
            {
                case ItemPolicyMode.Online: policyMode = ItemPolicyMode.ML; break;
                case ItemPolicyMode.ML:
                    policyMode = GameManager.Instance != null && GameManager.Instance.ItemAgent != null &&
                                 GameManager.Instance.ItemAgent.Available
                        ? ItemPolicyMode.Agent : ItemPolicyMode.Rules;
                    break;
                case ItemPolicyMode.Agent: policyMode = ItemPolicyMode.Rules; break;
                default: policyMode = ItemPolicyMode.Online; break;
            }
        }

        public void OnRunStarted()
        {
            lastOfferTime = -100f;
            offeredThisRun = false;
        }

        /// <summary>New game session (mode chosen from the menu): forget the player's reaction history.</summary>
        public void ResetSession()
        {
            histN = histAcc = plusN = plusAcc = minusN = minusAcc = 0;
            postPlusN = postPlusOk = postMinusN = postMinusOk = 0;
            consecutivePlusOk = consecutivePlusFail = 0;
            theta = 0f;
            variance = 1f;
        }

        /// <summary>Called by telemetry when the player took or ignored an item.</summary>
        public void OnItemDecided(ItemOffer o)
        {
            bool acc = o.decision == ItemDecision.Accepted;
            histN++; if (acc) histAcc++;
            if (o.kind == ItemKind.Plus) { plusN++; if (acc) plusAcc++; }
            else { minusN++; if (acc) minusAcc++; }
            GameManager.Instance?.ItemAgent?.NotifyDecision(o);
        }

        /// <summary>Called by telemetry when the post-item observation window completes (or the player dies).</summary>
        public void OnItemFinalized(ItemOffer o)
        {
            if (o.decision != ItemDecision.Accepted || o.postCount == 0) return;
            float postSuccess = (float)o.postSuccess / o.postCount;
            bool ok = !o.postDied && postSuccess >= 0.8f;
            if (o.kind == ItemKind.Plus)
            {
                postPlusN++;
                if (ok) { postPlusOk++; consecutivePlusOk++; consecutivePlusFail = 0; }
                else { consecutivePlusFail++; consecutivePlusOk = 0; }
            }
            else
            {
                postMinusN++;
                if (ok) postMinusOk++;
            }
            GameManager.Instance?.ItemAgent?.NotifyOutcome(o, ok);
        }

        void OnHazard(Hazard h)
        {
            var gm = GameManager.Instance;
            if (gm == null || gm.Mode != GameMode.Items) return;
            if (gm.ML == null || !gm.ML.FailureReady) return;
            EnsureCurve(gm);
            if (baseLogit == null) return;

            float p = Sigmoid(CurveAt(h.spawnLevel) + theta);
            float y = h.outcome == HazardOutcome.Failed ? 1f : 0f;
            variance += 0.01f;
            float info = Mathf.Max(p * (1f - p), 1e-4f);
            variance = 1f / (1f / variance + info);
            theta += variance * (y - p);
        }

        void EnsureCurve(GameManager gm)
        {
            if (baseLogit != null) return;
            var risk = gm.ML.PredictFailureAtLevels(gm.Difficulty, Levels, new PlayerStats(), 20f);
            baseLogit = new float[Levels.Length];
            float prev = 0.01f;
            for (int i = 0; i < Levels.Length; i++)
            {
                prev = Mathf.Clamp(Mathf.Max(risk[i], prev), 0.01f, 0.99f);
                baseLogit[i] = Logit(prev);
            }
        }

        static float Smooth(int accepted, int n, float prior = 0.4f) => (accepted + prior * 2f) / (n + 2f);

        /// <summary>Called by the level generator for each segment; returns an offer or null.</summary>
        public ItemOffer TryCreateOffer(float x)
        {
            var gm = GameManager.Instance;
            if (gm == null || gm.Mode != GameMode.Items || gm.State != GameState.Playing) return null;

            float t = gm.RunTime;
            if (t < firstOfferTime || t - lastOfferTime < minInterval) return null;

            var stats = gm.Telemetry.Stats;
            float level = gm.Difficulty.TargetLevel;
            ItemKind kind;
            float intensity;
            string policy;

            if (Random.value < exploreRate)
            {
                kind = Random.value < 0.5f ? ItemKind.Plus : ItemKind.Minus;
                intensity = Intensities[Random.Range(0, Intensities.Length)];
                policy = "explore";
            }
            else if (UsingAgent)
            {
                if (!gm.ItemAgent.TryGetAction(out kind, out intensity)) return null;
                policy = "agent";
            }
            else if (UsingOnline)
            {
                if (!DecideOnline(gm, stats, level, out kind, out intensity)) return null;
                policy = "online";
            }
            else if (UsingML)
            {
                if (!DecideML(gm.ML, stats, level, out kind, out intensity)) return null;
                policy = "ml";
            }
            else if (Decide(stats, out kind, out intensity))
            {
                policy = "rules";
            }
            else return null;

            if (kind == ItemKind.Plus && level >= maxLevel) return null;
            if (kind == ItemKind.Minus && level <= minLevel) return null;

            var offer = new ItemOffer
            {
                id = ++idCounter,
                kind = kind,
                intensity = intensity,
                policy = policy,
                x = x,
                offerTime = t,
                levelAtOffer = level,
                preStreak = stats.StreakCleared,
                preSuccessRate = stats.SuccessRate(8),
                preAvgReaction = stats.AvgReaction(6),
                preShortRuns = stats.ShortRunsInLast(3),
                preLastRun = stats.LastRunDuration
            };

            if (gm.ML != null && gm.ML.ItemsReady)
            {
                var st = MakeState(gm.ML, stats, level);
                gm.ML.ScoreItems(st, new[] { kind == ItemKind.Plus ? 1f : -1f }, new[] { intensity },
                                 out var pa, out var rt, out _);
                offer.pAcceptPred = pa[0];
                offer.pRiskPred = rt[0];
            }

            lastOfferTime = t;
            offeredThisRun = true;
            gm.Telemetry.RegisterItem(offer);
            return offer;
        }

        ItemState MakeState(MLService ml, PlayerStats stats, float level)
        {
            return ml.MakeItemState(stats, level, histN, Smooth(histAcc, histN), Smooth(plusAcc, plusN),
                                    Smooth(minusAcc, minusN));
        }

        /// <summary>
        /// Online personalised policy: scores the six candidate items using the player's online
        /// skill curve sigmoid(g(level) + theta), their acceptance history and their post-item
        /// outcomes (escalates (+) after strong post-(+) performance, dampens after failures).
        /// </summary>
        bool DecideOnline(GameManager gm, PlayerStats stats, float level, out ItemKind kind, out float intensity)
        {
            kind = ItemKind.Plus;
            intensity = 0.05f;
            EnsureCurve(gm);
            if (baseLogit == null) return false;

            float curRisk = Sigmoid(CurveAt(level) + theta);
            float curErr = Mathf.Abs(curRisk - targetFailure);

            float[] mlAccept = null;
            if (gm.ML != null && gm.ML.ItemsReady)
                gm.ML.ScoreItems(MakeState(gm.ML, stats, level), CandSign, CandIntensity, out mlAccept, out _, out _);

            float bestUtility = minOnlineUtility;
            int best = -1;
            for (int i = 0; i < CandSign.Length; i++)
            {
                bool isPlus = CandSign[i] > 0f;
                float inten = CandIntensity[i];
                if (isPlus && level >= maxLevel) continue;
                if (!isPlus && level <= minLevel) continue;

                float afterLevel = Mathf.Clamp(level + CandSign[i] * inten, minLevel, maxLevel);
                float afterRisk = Sigmoid(CurveAt(afterLevel) + theta);
                float flowGain = curErr - Mathf.Abs(afterRisk - targetFailure);
                if (flowGain <= 0f) continue;

                // Blend online acceptance rate with the offline model (as the player sees more items, online dominates).
                float onlineAcc = isPlus ? HistAcceptPlus : HistAcceptMinus;
                float pAcc = mlAccept != null ? Mathf.Lerp(mlAccept[i], onlineAcc, Mathf.Clamp01(histN / 8f)) : onlineAcc;

                // Post-item outcome modulation: escalate (+) intensity after consecutive successes,
                // dampen large (+) after post-item failures.
                float postWeight = 1f;
                if (isPlus)
                {
                    if (consecutivePlusFail > 0 && inten > 0.05f) postWeight *= 0.35f;
                    else if (consecutivePlusOk >= 2 && inten >= 0.10f) postWeight *= 1.25f;
                    else if (consecutivePlusOk == 0 && postPlusN == 0 && inten >= 0.20f) postWeight *= 0.85f;
                }
                else if (consecutivePlusFail > 0)
                {
                    postWeight *= 1.25f;
                }

                float utility = pAcc * flowGain * postWeight;
                if (utility > bestUtility) { bestUtility = utility; best = i; }
            }

            if (best < 0) return false;
            kind = CandSign[best] > 0f ? ItemKind.Plus : ItemKind.Minus;
            intensity = CandIntensity[best];
            return true;
        }

        bool DecideML(MLService ml, PlayerStats stats, float level, out ItemKind kind, out float intensity)
        {
            kind = ItemKind.Plus;
            intensity = 0.05f;
            ml.ScoreItems(MakeState(ml, stats, level), CandSign, CandIntensity,
                          out var pAccept, out var riskTaken, out var riskIgnored);

            float target = ml.TargetRisk, bestGain = minUtility;
            int best = -1;
            for (int i = 0; i < CandSign.Length; i++)
            {
                if (CandSign[i] > 0f && level >= maxLevel) continue;
                if (CandSign[i] < 0f && level <= minLevel) continue;
                float gain = pAccept[i] * (Mathf.Abs(riskIgnored[i] - target) - Mathf.Abs(riskTaken[i] - target));
                if (gain > bestGain) { bestGain = gain; best = i; }
            }
            if (best < 0) return false;
            kind = CandSign[best] > 0f ? ItemKind.Plus : ItemKind.Minus;
            intensity = CandIntensity[best];
            return true;
        }

        bool Decide(PlayerStats s, out ItemKind kind, out float intensity)
        {
            kind = ItemKind.Plus;
            intensity = 0.05f;

            if (!offeredThisRun && s.LastRunDuration >= 0f && s.LastRunDuration < PlayerStats.ShortRunSeconds)
            {
                kind = ItemKind.Minus;
                intensity = s.LastRunDuration < 10f ? 0.20f : 0.10f;
                return true;
            }

            float reaction = s.AvgReaction(6);
            if (s.StreakCleared >= 6 && !float.IsNaN(reaction) && reaction < 1.1f)
            {
                kind = ItemKind.Plus;
                intensity = s.StreakCleared >= 12 ? 0.20f : 0.10f;
                return true;
            }
            if (s.StreakCleared >= 4)
            {
                kind = ItemKind.Plus;
                intensity = 0.05f;
                return true;
            }

            float rate = s.SuccessRate(8);
            if ((!float.IsNaN(rate) && rate < 0.8f) || (!float.IsNaN(reaction) && reaction > 1.8f))
            {
                kind = ItemKind.Minus;
                intensity = 0.05f;
                return true;
            }
            return false;
        }

        float CurveAt(float level)
        {
            float t = Mathf.Clamp((level - Levels[0]) / (Levels[Levels.Length - 1] - Levels[0]), 0f, 1f) * (Levels.Length - 1);
            int i = Mathf.Min(Levels.Length - 2, (int)t);
            return Mathf.Lerp(baseLogit[i], baseLogit[i + 1], t - i);
        }

        static float Logit(float p) => Mathf.Log(p / (1f - p));
        static float Sigmoid(float x) => 1f / (1f + Mathf.Exp(-x));
    }
}
