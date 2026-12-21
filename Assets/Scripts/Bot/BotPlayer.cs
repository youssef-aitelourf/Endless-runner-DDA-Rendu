using System;
using System.Collections.Generic;
using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// Simulated player used to generate telemetry at scale (data for the offline ML pipeline).
    /// It plays through the same inputs as a human (GameInput.Bot* flags): it keeps its position on the
    /// scrolling screen, sprints before each hazard, plans jumps with timing noise, perception delay and
    /// attention lapses, and (skilled profiles) dives onto blocks to break them. In mode B it accepts
    /// the (+)/(-) items that bring the level toward its comfort level.
    ///
    /// Enabled with environment variables (see Tools/generate_bot_data.sh):
    ///   RUNNER_BOT=novice|intermediate|expert
    ///   RUNNER_BOT_CONFIG=A_dda|A_fixed|A_fixedmid|A_rules|A_ml|B_items
    ///   RUNNER_BOT_MINUTES=game minutes to play   RUNNER_BOT_SEED=int
    /// This is SYNTHETIC data meant to validate the pipeline; real playtests use the same CSV schema.
    /// The bots are hand-written scripted players, not learned agents.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class BotPlayer : MonoBehaviour
    {
        struct Profile { public float sigmaT, delay, lapse, poundProb, comfort, loadGain; }

        class Plan { public int hazardId; public Hazard hazard; public bool pound, lapse; public float trigger; }

        GameManager gm;
        Profile prof;
        float delayAdd;
        string profileName, config;
        float budgetSeconds, simTime, formMul = 1f, deathAt, holdUntil;
        int runs;
        bool counted;

        Plan plan;
        int pendingActHazard = -1;
        Hazard poundTarget;
        bool itemActing;
        readonly HashSet<int> acted = new HashSet<int>();
        readonly Dictionary<int, float> noticeAt = new Dictionary<int, float>();
        readonly Dictionary<int, bool> itemAccept = new Dictionary<int, bool>();
        readonly HashSet<int> itemDone = new HashSet<int>();

        static Profile GetProfile(string name)
        {
            switch (name)
            {
                case "novice":
                    return new Profile { sigmaT = 0.10f, delay = 0.45f, lapse = 0.06f, poundProb = 0f, comfort = 0.12f, loadGain = 2.5f };
                case "expert":
                    return new Profile { sigmaT = 0.03f, delay = 0.18f, lapse = 0.008f, poundProb = 0.5f, comfort = 0.65f, loadGain = 2.0f };
                default:
                    return new Profile { sigmaT = 0.06f, delay = 0.30f, lapse = 0.025f, poundProb = 0.2f, comfort = 0.35f, loadGain = 2.5f };
            }
        }

        void Awake()
        {
            profileName = Environment.GetEnvironmentVariable("RUNNER_BOT");
            config = Environment.GetEnvironmentVariable("RUNNER_BOT_CONFIG") ?? "A_dda";
            prof = GetProfile(profileName);
            // Sensitivity analysis: extra perception/decision delay (s) added to every profile, to approximate human
            // simple reaction times (~0.20-0.23 s for young adults) plus a decision stage.
            float.TryParse(Environment.GetEnvironmentVariable("RUNNER_BOT_DELAY_ADD") ?? "0",
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out delayAdd);
            float.TryParse(Environment.GetEnvironmentVariable("RUNNER_BOT_MINUTES") ?? "30",
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float minutes);
            budgetSeconds = Mathf.Max(1f, minutes) * 60f;
            int.TryParse(Environment.GetEnvironmentVariable("RUNNER_BOT_SEED") ?? "1", out int seed);
            UnityEngine.Random.InitState(seed);

            GameInput.BotControl = true;
            // Fixed 60 fps game clock, frames produced as fast as the machine allows.
            if (Environment.GetEnvironmentVariable("RUNNER_BOT_FAST") != "0") Time.captureFramerate = 60;
        }

        void Start()
        {
            gm = GameManager.Instance;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            gm.Player.Jumped += (t, x) => OnJump();
            gm.Player.Pounded += (t, x) => poundTarget = null;
            Debug.Log("[Bot] profile=" + profileName + " config=" + config + " minutes=" + budgetSeconds / 60f);
        }

        void OnJump()
        {
            if (pendingActHazard >= 0)
            {
                acted.Add(pendingActHazard);
                // Skilled bots dive onto a block they just jumped over (breaks it).
                if (plan != null && plan.pound && plan.hazard != null && plan.hazard.type == HazardType.Block)
                    poundTarget = plan.hazard;
                pendingActHazard = -1;
                plan = null;
            }
            else if (itemActing)
            {
                itemActing = false;
            }
        }

        void Update()
        {
            GameInput.ClearBot();
            if (gm == null) return;
            simTime += Time.deltaTime;
            if (simTime >= budgetSeconds) { Finish(); return; }

            switch (gm.State)
            {
                case GameState.Menu:
                    StartSession();
                    break;
                case GameState.Survey:
                    break;   // experiment screens: nothing to do
                case GameState.GameOver:
                    if (!counted)
                    {
                        counted = true;
                        runs++;
                        deathAt = Time.time;
                        ResetRunState();
                    }
                    if (Time.time - deathAt > 0.5f)
                    {
                        NewRunSetup();
                        GameInput.BotJump = true;   // also restarts the run
                        counted = false;
                    }
                    break;
                default:
                    Drive();
                    break;
            }
        }

        void StartSession()
        {
            if (config == "SHOT") return;   // the screenshot tool chooses the modes; the bot only plays
            if (config == "EXP")
            {
                // Simulated participants run the whole experiment protocol (questionnaires answered at RANDOM).
                gm.Experiment.BeginAuto(profileName);
                NewRunSetup();
                return;
            }
            if (config.StartsWith("B"))
            {
                gm.SelectMode(GameMode.Items);
                if (config == "B_explore" || config == "B_random")
                {
                    gm.Items.exploreRate = 1f;
                }
                else if (config == "B_online" || config == "B_ml" || config == "B_rules" || config.StartsWith("B_agent"))
                {
                    gm.Items.exploreRate = 0f;
                    gm.Items.policyMode = config == "B_online" ? ItemPolicyMode.Online
                        : config == "B_ml" ? ItemPolicyMode.ML
                        : config.StartsWith("B_agent") ? ItemPolicyMode.Agent : ItemPolicyMode.Rules;
                }
            }
            else
            {
                gm.SelectMode(GameMode.AutoDDA);
                // A_dda: rule-based regulator | A_fixed: no regulator, random constant level per run |
                // A_rules / A_ml / A_fixedmid: regulator comparison (see ml/evaluate_regulators.py)
                gm.Difficulty.SetRegulator(config.StartsWith("A_agent") ? DifficultyMode.AgentBased
                    : config == "A_flow" ? DifficultyMode.FlowBased
                    : config == "A_ml" ? DifficultyMode.MLBased
                    : config == "A_fixed" || config == "A_fixedmid" ? DifficultyMode.Fixed : DifficultyMode.RuleBased);
            }
            bool comparisonA = config.StartsWith("A_agent") || config == "A_ml" || config == "A_flow" || config == "A_rules" || config == "A_fixedmid";
            bool comparisonB = config == "B_online" || config == "B_ml" || config == "B_rules" || config == "B_random" || config == "B_agent";
            gm.Difficulty.ForceLevel(config == "A_fixedmid" ? 0.5f
                : comparisonB ? 0.35f
                : comparisonA ? 0.2f
                : UnityEngine.Random.Range(0.1f, 0.8f));
            NewRunSetup();
        }

        /// <summary>Training: pick a new skill profile at random (called at each episode start).</summary>
        public void RandomizeProfile()
        {
            string[] names = { "novice", "intermediate", "expert" };
            profileName = names[UnityEngine.Random.Range(0, names.Length)];
            prof = GetProfile(profileName);
        }

        void NewRunSetup()
        {
            formMul = Mathf.Exp(Gauss() * 0.25f);   // run-to-run form: tired / focused
            if (config == "A_fixed" || config == "B_explore")
                gm.Difficulty.ForceLevel(UnityEngine.Random.Range(0.05f, 0.95f));
            ResetRunState();
        }

        void ResetRunState()
        {
            plan = null;
            pendingActHazard = -1;
            poundTarget = null;
            itemActing = false;
            holdUntil = 0f;
            acted.Clear();
            noticeAt.Clear();
            itemAccept.Clear();
            itemDone.Clear();
        }

        // ------------------------------------------------------------------ driving

        void Drive()
        {
            var p = gm.Player;
            float px = p.X;
            float move = PlayerController.MoveSpeed;
            float scroll = gm.Difficulty.Current.runSpeed;
            if (Time.time < holdUntil) GameInput.BotJumpHold = true;

            Hazard next = null;
            foreach (var h in gm.Telemetry.Pending)
            {
                if (h.outcome != HazardOutcome.Pending || acted.Contains(h.id) || h.endX < px - 0.3f) continue;
                if (next == null || h.startX < next.startX) next = h;
            }

            bool acting = false, sprint = false;
            if (plan != null && (next == null || plan.hazardId != next.id)) plan = null;   // stale plan
            if (next != null)
            {
                float target = next.type == HazardType.Enemy ? (next.startX + next.endX) * 0.5f : next.startX;
                float dist = target - px;
                if (dist <= 16f)
                {
                    if (!noticeAt.ContainsKey(next.id))
                        noticeAt[next.id] = simTime + (prof.delay * formMul + delayAdd) * UnityEngine.Random.Range(0.8f, 1.3f);
                    if (plan == null && simTime >= noticeAt[next.id])
                    {
                        plan = MakePlan(next, move);
                        gm.Telemetry.LogEvent("bot_plan", "h" + next.id + ":" + next.type + " dist=" + dist.ToString("0.0") +
                            " trig=" + plan.trigger.ToString("0.0") + (plan.lapse ? " LAPSE" : "") + (plan.pound ? " pound" : ""));
                    }
                }
                // Sprint to full speed shortly before the planned take-off (planning assumes full speed).
                float sprintDist = plan != null && !plan.lapse ? plan.trigger + 4.5f : 10f;
                sprint = dist <= sprintDist;

                if (plan != null && plan.hazardId == next.id && !plan.lapse && dist <= plan.trigger)
                {
                    GameInput.BotJump = true;
                    holdUntil = Time.time + 0.75f;
                    pendingActHazard = next.id;
                    acting = true;
                }
            }

            if (!acting && gm.Mode == GameMode.Items) HandleItems(px, move, next, ref sprint);

            // Dive onto the block we are flying over.
            if (poundTarget != null)
            {
                if (poundTarget.outcome != HazardOutcome.Pending || px > poundTarget.endX + 1f) poundTarget = null;
                else if (!p.IsGrounded && px >= poundTarget.startX + 0.2f && px <= poundTarget.endX - 0.1f && p.PoundCooldownRemaining <= 0f)
                    GameInput.BotCrouch = true;
            }

            // Horizontal control: hover around a spot on the screen, sprint before hazards and while airborne.
            float left = gm.Cam.LeftEdge, width = gm.Cam.RightEdge - left;
            float desk = left + 0.42f * width;
            float hover = Mathf.Clamp01((scroll + 2f * (desk - px)) / move);
            GameInput.BotHorizontal = (sprint || !p.IsGrounded) ? 1f : hover;
        }

        Plan MakePlan(Hazard h, float speed)
        {
            var pl = new Plan { hazardId = h.id, hazard = h };

            // Cognitive load: the faster the game, the noisier the timing and the likelier an attention
            // lapse (humans cannot keep up with arbitrary speed).
            float load = 1f + prof.loadGain * gm.Difficulty.Level;
            if (UnityEngine.Random.value < prof.lapse * formMul * load * load) { pl.lapse = true; return pl; }

            float sigma = prof.sigmaT * formMul * speed * load;
            float airDist = speed * JumpPhysics.AirTime;

            switch (h.type)
            {
                case HazardType.Hole:
                    pl.trigger = Mathf.Max(0.3f, (airDist - h.sizeW) * 0.5f) + Gauss() * sigma;
                    break;
                case HazardType.Block:
                    pl.pound = UnityEngine.Random.value < prof.poundProb;
                    pl.trigger = speed * 0.33f + Gauss() * sigma;
                    break;
                default:
                    float rel = speed + h.enemySpeed;
                    pl.trigger = rel * JumpPhysics.AirTime * 0.8f + Gauss() * sigma;
                    break;
            }
            return pl;
        }

        void HandleItems(float px, float speed, Hazard next, ref bool sprint)
        {
            foreach (var item in Item.All)
            {
                if (item == null || item.Offer == null) continue;
                var o = item.Offer;
                if (itemDone.Contains(o.id)) continue;
                float dist = o.x - px;
                if (dist < -1.5f) { itemDone.Add(o.id); continue; }
                if (dist > 14f) continue;

                if (!itemAccept.TryGetValue(o.id, out bool accept))
                {
                    // Accept what moves the level toward the bot's comfort level, modulated by recent performance.
                    float level = gm.Difficulty.TargetLevel;
                    float after = Mathf.Clamp01(level + o.Delta);
                    float gain = Mathf.Abs(level - prof.comfort) - Mathf.Abs(after - prof.comfort);
                    float recentFail = gm.Telemetry.Stats.FailRate(8);
                    if (!float.IsNaN(recentFail))
                    {
                        if (recentFail > 0.22f) gain += o.kind == ItemKind.Minus ? 0.06f : -0.06f;
                        else if (recentFail < 0.08f && gm.Telemetry.Stats.StreakCleared >= 4)
                            gain += o.kind == ItemKind.Plus ? 0.04f : -0.04f;
                    }
                    float pAccept = 0.05f + 0.90f / (1f + Mathf.Exp(-gain / 0.06f));
                    accept = UnityEngine.Random.value < pAccept;
                    itemAccept[o.id] = accept;
                }
                if (!accept) { itemDone.Add(o.id); continue; }

                bool roomBeforeHazard = next == null || next.startX - o.x > 3.2f;
                float trigger = speed * 0.20f + Gauss() * prof.sigmaT * formMul * speed * 0.25f;
                if (roomBeforeHazard && dist <= trigger + 4.5f) sprint = true;
                if (roomBeforeHazard && dist <= trigger && dist > 0f)
                {
                    GameInput.BotJump = true;
                    holdUntil = Time.time + 0.75f;
                    itemActing = true;
                    itemDone.Add(o.id);
                }
                return;
            }
        }

        // ------------------------------------------------------------------ end

        void Finish()
        {
            Debug.Log("[Bot] done: runs=" + runs + " game_seconds=" + simTime.ToString("0"));
            gm.Telemetry.Flush();
            GameInput.BotControl = false;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#else
            Application.Quit();
#endif
            enabled = false;
        }

        static float Gauss()
        {
            float u1 = Mathf.Max(1e-6f, UnityEngine.Random.value), u2 = UnityEngine.Random.value;
            return Mathf.Sqrt(-2f * Mathf.Log(u1)) * Mathf.Cos(2f * Mathf.PI * u2);
        }
    }
}
