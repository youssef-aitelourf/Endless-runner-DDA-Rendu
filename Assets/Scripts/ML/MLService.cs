using System;
using UnityEngine;

namespace RunnerDDA
{
    /// <summary>State of the player when an item is proposed (inputs of the item models).</summary>
    public struct ItemState
    {
        public float level, streak, successRate, avgReaction, shortRuns, lastRun, hasLastRun;
        public float histN, histAccept, histPlus, histMinus;
    }

    /// <summary>
    /// Loads the three ONNX models and turns game state into their feature vectors (same features,
    /// same order and same missing-value fills as the Python training code). Everything is
    /// optional: without the model files the game still runs, only the predictions are absent.
    /// </summary>
    public class MLService : MonoBehaviour
    {
        public ModelMeta Meta { get; private set; }
        public OnnxModel Failure { get; private set; }
        public OnnxModel Acceptance { get; private set; }
        public OnnxModel Risk { get; private set; }

        public bool FailureReady => Failure != null;
        public bool ItemsReady => Acceptance != null && Risk != null;
        public float TargetRisk => Meta != null && Meta.target_risk > 0f ? Meta.target_risk : 0.27f;

        public int TotalCalls => (Failure?.Calls ?? 0) + (Acceptance?.Calls ?? 0) + (Risk?.Calls ?? 0);
        public double TotalMs => (Failure?.TotalMs ?? 0) + (Acceptance?.TotalMs ?? 0) + (Risk?.TotalMs ?? 0);
        public double AverageMs => TotalCalls == 0 ? 0.0 : TotalMs / TotalCalls;
        public double MaxMs => Math.Max(Math.Max(Failure?.MaxMs ?? 0, Acceptance?.MaxMs ?? 0), Risk?.MaxMs ?? 0);

        void Awake()
        {
            try
            {
                var text = Resources.Load<TextAsset>("Models/model_meta");
                if (text == null) { Debug.LogWarning("[ML] Resources/Models/model_meta.json not found: predictions disabled"); return; }
                Meta = JsonUtility.FromJson<ModelMeta>(text.text);
                Failure = OnnxModel.Load(Meta.models.failure);
                Acceptance = OnnxModel.Load(Meta.models.acceptance);
                Risk = OnnxModel.Load(Meta.models.risk);
                Debug.Log("[ML] models loaded: failure=" + FailureReady + " items=" + ItemsReady);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ML] could not load models: " + e.Message);
                Failure = Acceptance = Risk = null;
            }
        }

        void OnDestroy()
        {
            Failure?.Dispose();
            Acceptance?.Dispose();
            Risk?.Dispose();
        }

        // ---------------------------------------------------------------- failure model (mode A)

        /// <summary>P(player fails this hazard), from the hazard and the player's history. NaN if not available.</summary>
        public float PredictFailure(Hazard h, PlayerStats s)
        {
            if (!FailureReady) return float.NaN;
            var info = Meta.models.failure;
            var x = new float[info.features.Length];
            for (int i = 0; i < x.Length; i++) x[i] = FailureFeature(info.features[i], h, s, info.fills);
            return Failure.Predict(x, 1)[0];
        }

        /// <summary>
        /// Expected P(fail) of a typical hazard at each candidate difficulty level, for the current
        /// player state. Typical = the generator's mix of hazards (holes, blocks, enemies) with the
        /// average geometry at that level. One batched inference for all levels.
        /// </summary>
        public float[] PredictFailureAtLevels(DifficultyManager d, float[] levels, PlayerStats s, float runTime)
        {
            var info = Meta.models.failure;
            int nf = info.features.Length, n = levels.Length;
            var rows = new float[n * 3 * nf];
            var weights = new float[n * 3];
            var h = new Hazard();
            for (int i = 0; i < n; i++)
            {
                var p = d.Evaluate(levels[i]);
                for (int t = 0; t < 3; t++)
                {
                    h.type = (HazardType)t;   // Hole, Block, Enemy
                    h.sizeW = t == 0 ? Mathf.Min(p.holeWidth, JumpPhysics.MaxHoleWidth(p.runSpeed))
                            : t == 1 ? (1f + p.blockWidth) * 0.5f : 1f;
                    h.sizeH = t == 0 ? 0f : t == 1 ? (1f + p.blockHeight) * 0.5f : 1f;
                    h.enemySpeed = t == 2 ? p.enemySpeed : 0f;
                    h.spawnRunSpeed = p.runSpeed;
                    h.spawnLevel = levels[i];
                    h.visibleTime = runTime;
                    int row = (i * 3 + t) * nf;
                    for (int c = 0; c < nf; c++) rows[row + c] = FailureFeature(info.features[c], h, s, info.fills);
                    weights[i * 3 + t] = t == 2 ? p.enemyShare : (1f - p.enemyShare) * 0.5f;
                }
            }
            var pred = Failure.Predict(rows, n * 3);
            var result = new float[n];
            for (int i = 0; i < n; i++)
                for (int t = 0; t < 3; t++) result[i] += weights[i * 3 + t] * pred[i * 3 + t];
            return result;
        }

        static float FailureFeature(string name, Hazard h, PlayerStats s, FailureFills fills)
        {
            switch (name)
            {
                case "is_hole": return h.type == HazardType.Hole ? 1f : 0f;
                case "is_block": return h.type == HazardType.Block ? 1f : 0f;
                case "is_enemy": return h.type == HazardType.Enemy ? 1f : 0f;
                case "size_w": return h.sizeW;
                case "size_h": return h.sizeH;
                case "enemy_speed": return h.enemySpeed;
                case "run_speed": return h.spawnRunSpeed;
                case "level": return h.spawnLevel;
                case "visible_t": return Mathf.Max(0f, h.visibleTime);
                case "prev_fail_rate8": return OrZero(s.FailRate(8));
                case "prev_fail_rate30": return OrZero(s.FailRate(30));
                case "prev_smash_rate8": return OrZero(s.SmashRate(8));
                case "prev_reaction6": return OrFill(s.AvgReaction(6), fills.prev_reaction6);
                case "has_reaction": return float.IsNaN(s.AvgReaction(6)) ? 0f : 1f;
                case "prev_streak": return s.StreakCleared;
                case "prev_lead_std10": return OrFill(s.LeadStd(10, 3), fills.prev_lead_std10);
                default:
                    Debug.LogError("[ML] unknown failure feature: " + name);
                    return 0f;
            }
        }

        // ---------------------------------------------------------------- item models (mode B)

        /// <summary>
        /// Scores candidate items for a given player state. For candidate i (sign[i], intensity[i]):
        /// pAccept = P(takes it), riskIfTaken / riskIfIgnored = P(dies within the next 6 hazards).
        /// </summary>
        public void ScoreItems(ItemState st, float[] sign, float[] intensity,
                               out float[] pAccept, out float[] riskIfTaken, out float[] riskIfIgnored)
        {
            int n = sign.Length;
            var acc = Meta.models.acceptance.features;
            var rsk = Meta.models.risk.features;
            var xa = new float[n * acc.Length];
            var xt = new float[n * rsk.Length];
            var xi = new float[n * rsk.Length];
            for (int r = 0; r < n; r++)
            {
                for (int c = 0; c < acc.Length; c++) xa[r * acc.Length + c] = ItemFeature(acc[c], st, sign[r], intensity[r], 1f);
                for (int c = 0; c < rsk.Length; c++)
                {
                    xt[r * rsk.Length + c] = ItemFeature(rsk[c], st, sign[r], intensity[r], 1f);
                    xi[r * rsk.Length + c] = ItemFeature(rsk[c], st, sign[r], intensity[r], 0f);
                }
            }
            pAccept = Acceptance.Predict(xa, n);
            riskIfTaken = Risk.Predict(xt, n);
            riskIfIgnored = Risk.Predict(xi, n);
        }

        static float ItemFeature(string name, ItemState s, float sign, float intensity, float accepted)
        {
            switch (name)
            {
                case "level_at_offer": return s.level;
                case "pre_streak": return s.streak;
                case "pre_success_rate": return s.successRate;
                case "pre_avg_reaction": return s.avgReaction;
                case "pre_short_runs_last3": return s.shortRuns;
                case "pre_last_run_s": return s.lastRun;
                case "has_last_run": return s.hasLastRun;
                case "hist_n": return s.histN;
                case "hist_accept": return s.histAccept;
                case "hist_accept_plus": return s.histPlus;
                case "hist_accept_minus": return s.histMinus;
                case "sign": return sign;
                case "intensity": return intensity;
                case "accepted": return accepted;
                default:
                    Debug.LogError("[ML] unknown item feature: " + name);
                    return 0f;
            }
        }

        /// <summary>Builds an item state with the training-time fills for missing values.</summary>
        public ItemState MakeItemState(PlayerStats s, float level, float histN, float histAccept, float histPlus, float histMinus)
        {
            var f = Meta.item_fills;
            float last = s.LastRunDuration;
            return new ItemState
            {
                level = level,
                streak = s.StreakCleared,
                successRate = OrFill(s.SuccessRate(8), f.pre_success_rate),
                avgReaction = OrFill(s.AvgReaction(6), f.pre_avg_reaction),
                shortRuns = s.ShortRunsInLast(3),
                lastRun = last >= 0f ? last : f.pre_last_run_s,
                hasLastRun = last >= 0f ? 1f : 0f,
                histN = histN, histAccept = histAccept, histPlus = histPlus, histMinus = histMinus
            };
        }

        // ---------------------------------------------------------------- self test

        /// <summary>Largest |C# prediction - Python expected| over the parity cases of all models.</summary>
        public float ParityMaxError()
        {
            float worst = 0f;
            foreach (var pair in new[] { (Failure, Meta?.models.failure), (Acceptance, Meta?.models.acceptance), (Risk, Meta?.models.risk) })
            {
                var model = pair.Item1;
                var info = pair.Item2;
                if (model == null || info?.parity == null) continue;
                foreach (var c in info.parity)
                    worst = Mathf.Max(worst, Mathf.Abs(model.Predict(c.features, 1)[0] - c.expected));
            }
            return worst;
        }

        static float OrZero(float v) => float.IsNaN(v) ? 0f : v;
        static float OrFill(float v, float fill) => float.IsNaN(v) ? fill : v;
    }
}
