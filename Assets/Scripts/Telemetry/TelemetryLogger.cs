using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// Structured telemetry. Writes four CSV files (append mode) in
    /// <c>Application.persistentDataPath/Telemetry</c>:
    ///
    ///  sessions.csv  one row per run (summary)
    ///  hazards.csv   one row per resolved obstacle (outcome, reaction time, jump lead, difficulty)
    ///  items.csv     one row per (+)/(-) item of game mode B: state when proposed, decision
    ///                (accepted / ignored) and performance on the next hazards
    ///  events.csv    low-level events (run start/end, jump, slide, stomp, smash, death, items,
    ///                difficulty changes)
    ///
    /// hazards.csv and items.csv are the training sets of the ML pipeline: keep
    /// <see cref="SchemaVersion"/> in sync with any change.
    /// </summary>
    public class TelemetryLogger : MonoBehaviour
    {
        public const int SchemaVersion = 3;
        public const int PostWindow = 6;   // hazards observed after an item decision

        const string SessionsHeader =
            "schema,participant,app_run,run,game_mode,mode,start_level,end_level,duration_s,distance,score,stomps," +
            "smashes,items_accepted,items_ignored,hazards_cleared,hazards_failed,success_rate,avg_reaction_s,death_cause,ml_calls,ml_avg_ms,ml_max_ms";
        const string HazardsHeader =
            "schema,participant,app_run,run,game_mode,hazard_id,type,mode,level,run_speed,size_w,size_h,enemy_speed," +
            "visible_t,reaction_s,jump_lead,outcome,resolve_t,resolve_x,player_speed,p_fail_pred";
        const string ItemsHeader =
            "schema,participant,app_run,run,game_mode,item_id,kind,intensity,policy,offer_t,offer_x,level_at_offer," +
            "pre_streak,pre_success_rate,pre_avg_reaction,pre_short_runs_last3,pre_last_run_s," +
            "decision,decision_t,level_target_after,post_hazards,post_success_rate,post_avg_reaction,post_died,post_complete,p_accept_pred,p_risk_pred";
        const string EventsHeader = "schema,participant,app_run,run,game_mode,t,event,x,y,speed,level,detail";

        public string participantId = "dev";

        public string Folder { get; private set; }
        public PlayerStats Stats { get; } = new PlayerStats();

        /// <summary>Hazards generated and not yet resolved (read-only view, used by the bot).</summary>
        public IReadOnlyList<Hazard> Pending => pending;
        public event Action<Hazard> HazardResolved;

        readonly List<Hazard> pending = new List<Hazard>();
        readonly List<ItemOffer> items = new List<ItemOffer>();
        readonly StringBuilder sessionsBuf = new StringBuilder();
        readonly StringBuilder hazardsBuf = new StringBuilder();
        readonly StringBuilder itemsBuf = new StringBuilder();
        readonly StringBuilder eventsBuf = new StringBuilder();
        readonly CultureInfo inv = CultureInfo.InvariantCulture;

        string appRun;
        int run;
        float startLevel;
        int cleared, failed, itemsAccepted, itemsIgnored;
        float reactionSum;
        int reactionCount;
        GameManager gm;
        Camera cam;

        void Awake()
        {
            appRun = DateTime.Now.ToString("yyyyMMdd_HHmmss", inv);
            Folder = Path.Combine(Application.persistentDataPath, "Telemetry");
            participantId = PlayerPrefs.GetString("participant_id", participantId);

            // Overrides used by the simulated players (batch data generation).
            string envDir = Environment.GetEnvironmentVariable("RUNNER_TELEMETRY_DIR");
            if (!string.IsNullOrEmpty(envDir)) Folder = envDir;
            string envParticipant = Environment.GetEnvironmentVariable("RUNNER_PARTICIPANT");
            if (!string.IsNullOrEmpty(envParticipant)) participantId = envParticipant;
            Directory.CreateDirectory(Folder);
            Debug.Log("[Telemetry] writing to " + Folder);
        }

        // Lazy init: GameManager may call BeginRun before this component's own Start.
        void EnsureInit()
        {
            if (gm != null) return;
            gm = GameManager.Instance;
            cam = Camera.main;
            gm.Player.Jumped += OnJumped;
            gm.Player.Pounded += OnPounded;
            gm.Difficulty.TargetChanged += (a, b, reason) =>
                LogEvent("difficulty", a.ToString("0.###", inv) + ">" + b.ToString("0.###", inv) + ":" + reason);
        }

        // ---------------------------------------------------------------- run lifecycle

        public void BeginRun(int runNumber)
        {
            EnsureInit();
            run = runNumber;
            pending.Clear();
            items.Clear();
            cleared = failed = reactionCount = itemsAccepted = itemsIgnored = 0;
            reactionSum = 0f;
            startLevel = gm.Difficulty.Level;
            LogEvent("run_start", "mode=" + gm.Difficulty.mode);
        }

        public void RegisterHazard(Hazard h) { pending.Add(h); }

        public void RegisterItem(ItemOffer o)
        {
            items.Add(o);
            LogEvent("item_offered", o.Label + ":" + o.policy);
        }

        public void OnPlayerDied(DeathCause cause, Hazard hazard)
        {
            var p = gm.Player;
            if (hazard == null || hazard.outcome != HazardOutcome.Pending)
                hazard = FindNear(p.X, cause == DeathCause.Hole ? HazardType.Hole
                    : cause == DeathCause.Block || cause == DeathCause.Screen ? HazardType.Block : HazardType.Enemy);
            if (hazard != null) Resolve(hazard, HazardOutcome.Failed);

            // Items whose post window was still open: the player died during it.
            foreach (var o in items.ToArray())
            {
                if (o.decision == ItemDecision.Pending || o.finalized) continue;
                o.postDied = true;
                FinalizeItem(o, false);
            }

            var ctx = new StringBuilder();
            foreach (var h in pending)
                if (h.endX > p.X - 3f && h.startX < p.X + 6f)
                    ctx.Append(h.id).Append(':').Append(h.type).Append('@').Append(F(h.startX)).Append('-')
                       .Append(F(h.endX)).Append(':').Append(h.outcome).Append(' ');
            LogEvent("death_context", ctx.ToString().TrimEnd());
            LogEvent("death", cause.ToString());
            float dur = gm.RunTime;
            Stats.OnRunEnded(dur);
            float avgReaction = reactionCount > 0 ? reactionSum / reactionCount : float.NaN;
            int total = cleared + failed;
            sessionsBuf.Append(SchemaVersion).Append(',').Append(participantId).Append(',').Append(appRun).Append(',')
                .Append(run).Append(',').Append(gm.Mode).Append(',').Append(gm.Difficulty.mode).Append(',')
                .Append(F(startLevel)).Append(',').Append(F(gm.Difficulty.Level)).Append(',').Append(F(dur)).Append(',')
                .Append(F(gm.Distance)).Append(',').Append(gm.Score).Append(',').Append(gm.Stomps).Append(',')
                .Append(gm.Smashes).Append(',').Append(itemsAccepted).Append(',').Append(itemsIgnored).Append(',')
                .Append(cleared).Append(',').Append(failed).Append(',')
                .Append(total > 0 ? F((float)cleared / total) : "").Append(',').Append(F(avgReaction))
                .Append(',').Append(cause).Append(',').Append(gm.ML != null ? gm.ML.TotalCalls : 0).Append(',')
                .Append(gm.ML != null ? F((float)gm.ML.AverageMs) : "").Append(',')
                .Append(gm.ML != null ? F((float)gm.ML.MaxMs) : "").Append('\n');
            Flush();
        }

        /// <summary>Closest unresolved hazard of a given type to x (within 3 units), or null.</summary>
        Hazard FindNear(float x, HazardType type)
        {
            Hazard best = null;
            float bestDist = float.MaxValue;
            foreach (var h in pending)
            {
                if (h.type != type || h.outcome != HazardOutcome.Pending) continue;
                float d = x < h.startX ? h.startX - x : (x > h.endX ? x - h.endX : 0f);
                if (d < bestDist) { bestDist = d; best = h; }
            }
            return bestDist < 3f ? best : null;
        }

        // ---------------------------------------------------------------- per-frame tracking

        void Update()
        {
            if (gm == null || gm.State != GameState.Playing) return;
            if (cam == null) cam = Camera.main;
            float px = gm.Player.X;
            float screenRight = gm.Cam.RightEdge;

            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var h = pending[i];
                if (h.outcome != HazardOutcome.Pending) { pending.RemoveAt(i); continue; }

                if (h.visibleTime < 0f && h.startX <= screenRight)
                {
                    h.visibleTime = gm.RunTime;
                    if (gm.ML != null) h.pFailPred = gm.ML.PredictFailure(h, Stats);   // ONNX inference
                }

                float passX = h.type == HazardType.Hole ? h.endX + 0.3f : h.endX + 0.5f;
                if (px > passX) Resolve(h, HazardOutcome.Cleared);
            }

            // Refresh pre-offer state when the item enters the screen; mark as ignored once passed.
            foreach (var o in items.ToArray())
            {
                if (o.decision == ItemDecision.Pending && o.visibleTime < 0f && o.x <= screenRight)
                {
                    o.visibleTime = gm.RunTime;
                    o.offerTime = gm.RunTime;
                    o.levelAtOffer = gm.Difficulty.TargetLevel;
                    o.preStreak = Stats.StreakCleared;
                    o.preSuccessRate = Stats.SuccessRate(8);
                    o.preAvgReaction = Stats.AvgReaction(6);
                    o.preShortRuns = Stats.ShortRunsInLast(3);
                    o.preLastRun = Stats.LastRunDuration;
                }
                if (o.decision == ItemDecision.Pending && px > o.x + 1.5f) DecideItem(o, ItemDecision.Ignored);
            }
        }

        void OnJumped(float runTime, float x) { AttributeInput(runTime, x, "jump"); }
        // A dive follows a jump already attributed to the hazard: only logged.
        void OnPounded(float runTime, float x) { LogEvent("pound"); }

        /// <summary>Attributes a jump/slide to the closest not-yet-handled visible hazard ahead.</summary>
        void AttributeInput(float runTime, float x, string evt)
        {
            Hazard target = null;
            foreach (var h in pending)
            {
                if (h.outcome != HazardOutcome.Pending || h.visibleTime < 0f || h.jumpTime >= 0f) continue;
                if (h.endX < x) continue;
                if (target == null || h.startX < target.startX) target = h;
            }
            if (target != null)
            {
                target.jumpTime = runTime;
                target.reactionTime = Mathf.Max(0f, runTime - target.visibleTime);
                target.jumpLead = Mathf.Max(0f, target.startX - x);
            }
            LogEvent(evt, target != null ? "hazard=" + target.id : "");
        }

        public void OnEnemyStomped(Hazard h)
        {
            if (h == null) return;
            LogEvent("stomp", "hazard=" + h.id);
            Resolve(h, HazardOutcome.Stomped);
        }

        public void OnSmashed(Hazard h)
        {
            if (h == null) return;
            LogEvent("smash", "hazard=" + h.id + ":" + h.type);
            Resolve(h, HazardOutcome.Smashed);
        }

        // ---------------------------------------------------------------- items

        public void OnItemCollected(ItemOffer o) { DecideItem(o, ItemDecision.Accepted); }

        void DecideItem(ItemOffer o, ItemDecision d)
        {
            if (o.decision != ItemDecision.Pending) return;
            o.decision = d;
            o.decisionTime = gm.RunTime;
            o.levelTargetAfter = gm.Difficulty.TargetLevel;
            if (d == ItemDecision.Accepted) itemsAccepted++; else itemsIgnored++;
            LogEvent("item_" + d.ToString().ToLowerInvariant(), o.Label + ":" + o.policy);
            gm.Items.OnItemDecided(o);
        }

        void FinalizeItem(ItemOffer o, bool complete)
        {
            if (o.finalized) return;
            o.finalized = true;
            items.Remove(o);
            gm.Items.OnItemFinalized(o);
            float successRate = o.postCount > 0 ? (float)o.postSuccess / o.postCount : float.NaN;
            float avgReaction = o.postReactionCount > 0 ? o.postReactionSum / o.postReactionCount : float.NaN;

            itemsBuf.Append(SchemaVersion).Append(',').Append(participantId).Append(',').Append(appRun).Append(',')
                .Append(run).Append(',').Append(gm.Mode).Append(',').Append(o.id).Append(',').Append(o.kind).Append(',')
                .Append(F(o.intensity)).Append(',').Append(o.policy).Append(',').Append(F(o.offerTime)).Append(',')
                .Append(F(o.x)).Append(',').Append(F(o.levelAtOffer)).Append(',').Append(o.preStreak).Append(',')
                .Append(F(o.preSuccessRate)).Append(',').Append(F(o.preAvgReaction)).Append(',').Append(o.preShortRuns)
                .Append(',').Append(F(o.preLastRun)).Append(',').Append(o.decision).Append(',').Append(F(o.decisionTime))
                .Append(',').Append(F(o.levelTargetAfter)).Append(',').Append(o.postCount).Append(',')
                .Append(F(successRate)).Append(',').Append(F(avgReaction)).Append(',').Append(o.postDied ? 1 : 0)
                .Append(',').Append(complete ? 1 : 0).Append(',').Append(F(o.pAcceptPred)).Append(',')
                .Append(F(o.pRiskPred)).Append('\n');
        }

        // ---------------------------------------------------------------- resolution & output

        void Resolve(Hazard h, HazardOutcome outcome)
        {
            if (h.outcome != HazardOutcome.Pending) return;
            h.outcome = outcome;
            h.resolveTime = gm.RunTime;
            h.resolveX = gm.Player.X;
            h.playerSpeedAtResolve = gm.Player.Speed;

            if (outcome == HazardOutcome.Failed) failed++; else cleared++;
            if (!float.IsNaN(h.reactionTime)) { reactionSum += h.reactionTime; reactionCount++; }
            Stats.OnHazardResolved(h);

            // Feed the post-decision window of every item that has been decided.
            foreach (var o in items.ToArray())
            {
                if (o.decision == ItemDecision.Pending || o.finalized) continue;
                o.postCount++;
                if (outcome != HazardOutcome.Failed) o.postSuccess++;
                else o.postDied = true;
                if (!float.IsNaN(h.reactionTime)) { o.postReactionSum += h.reactionTime; o.postReactionCount++; }
                if (o.postCount >= PostWindow || o.postDied) FinalizeItem(o, o.postCount >= PostWindow);
            }

            hazardsBuf.Append(SchemaVersion).Append(',').Append(participantId).Append(',').Append(appRun).Append(',')
                .Append(run).Append(',').Append(gm.Mode).Append(',').Append(h.id).Append(',').Append(h.type).Append(',')
                .Append(gm.Difficulty.mode).Append(',').Append(F(h.spawnLevel)).Append(',').Append(F(h.spawnRunSpeed))
                .Append(',').Append(F(h.sizeW)).Append(',').Append(F(h.sizeH)).Append(',').Append(F(h.enemySpeed))
                .Append(',').Append(F(h.visibleTime)).Append(',').Append(F(h.reactionTime)).Append(',')
                .Append(F(h.jumpLead)).Append(',').Append(h.outcome).Append(',').Append(F(h.resolveTime)).Append(',')
                .Append(F(h.resolveX)).Append(',').Append(F(h.playerSpeedAtResolve)).Append(',')
                .Append(F(h.pFailPred)).Append('\n');

            HazardResolved?.Invoke(h);
        }

        public void LogEvent(string evt, string detail = "")
        {
            if (gm == null) return;
            var pos = gm.Player != null ? gm.Player.transform.position : Vector3.zero;
            eventsBuf.Append(SchemaVersion).Append(',').Append(participantId).Append(',').Append(appRun).Append(',')
                .Append(run).Append(',').Append(gm.Mode).Append(',').Append(F(gm.RunTime)).Append(',').Append(evt)
                .Append(',').Append(F(pos.x)).Append(',').Append(F(pos.y)).Append(',')
                .Append(F(gm.Player != null ? gm.Player.Speed : 0f)).Append(',').Append(F(gm.Difficulty.Level))
                .Append(',').Append(Escape(detail)).Append('\n');
        }

        string F(float v) => float.IsNaN(v) ? "" : v.ToString("0.###", inv);

        static string Escape(string s) => s != null && s.IndexOf(',') >= 0 ? "\"" + s + "\"" : s;

        public void Flush()
        {
            // Training sessions (RUNNER_TELEMETRY_OFF=1) simulate days of play: do not write it all to disk.
            if (Environment.GetEnvironmentVariable("RUNNER_TELEMETRY_OFF") == "1")
            {
                sessionsBuf.Clear(); hazardsBuf.Clear(); itemsBuf.Clear(); eventsBuf.Clear();
                return;
            }
            try
            {
                Append("sessions.csv", SessionsHeader, sessionsBuf);
                Append("hazards.csv", HazardsHeader, hazardsBuf);
                Append("items.csv", ItemsHeader, itemsBuf);
                Append("events.csv", EventsHeader, eventsBuf);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Telemetry] flush failed: " + e.Message);
            }
        }

        void Append(string file, string header, StringBuilder buf)
        {
            if (buf.Length == 0) return;
            string path = Path.Combine(Folder, file);
            if (File.Exists(path))
            {
                // A file written with another schema is archived, never mixed with the new rows.
                string first;
                using (var reader = new StreamReader(path)) first = reader.ReadLine();
                if (first != header)
                    File.Move(path, path + ".old-" + DateTime.Now.ToString("yyyyMMdd_HHmmss", inv));
            }
            if (!File.Exists(path)) File.WriteAllText(path, header + "\n");
            File.AppendAllText(path, buf.ToString());
            buf.Clear();
        }

        void OnApplicationPause(bool paused) { if (paused) Flush(); }
        void OnApplicationQuit() { Flush(); }
    }
}
