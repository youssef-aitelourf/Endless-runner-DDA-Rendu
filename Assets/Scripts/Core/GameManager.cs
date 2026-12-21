using UnityEngine;

namespace RunnerDDA
{
    public enum GameState { Menu, Playing, GameOver, Survey }

    /// <summary>Game loop (menu / play / game over / restart), score and HUD. Hub of all other systems.</summary>
    public class GameManager : MonoBehaviour
    {
        public static GameManager Instance { get; private set; }

        public PlayerController Player;
        public DifficultyManager Difficulty;
        public LevelGenerator Level;
        public TelemetryLogger Telemetry;
        public RuleBasedRegulator Regulator;
        public ItemDirector Items;
        public MLService ML;
        public MLRegulator MLRegulator;
        public FlowRegulator FlowRegulator;
        public AgentRegulator AgentRegulator;
        public ItemAgentRegulator ItemAgent;
        public ExperimentManager Experiment;
        public CameraFollow Cam;

        public GameState State { get; private set; } = GameState.Menu;
        public GameMode Mode { get; private set; } = GameMode.AutoDDA;
        public float RunTime { get; private set; }
        public float Distance { get; private set; }
        public int Stomps { get; private set; }
        public int Smashes { get; private set; }
        public int Score { get; private set; }
        public int Run { get; private set; }
        public int BestScore { get; private set; }
        public int ItemsTaken { get; private set; }
        public DeathCause LastDeath { get; private set; }

        int itemBonus;
        float deathTime;
        string flash;
        float flashUntil;
        GUIStyle big, mid, small, button;

        void Awake()
        {
            Instance = this;
            Application.targetFrameRate = 60;
            Physics2D.gravity = new Vector2(0f, -9.81f);
        }

        void Start() { EnterMenu(); }

        // ------------------------------------------------------------------ flow

        void EnterMenu()
        {
            State = GameState.Menu;
            Level.ResetWorld();
            Player.ResetPlayer();
            Player.SetFrozen(true);
            Cam.Snap();
        }

        public void SelectMode(GameMode mode)
        {
            Mode = mode;
            Difficulty.SetGameMode(mode);
            Items.ResetSession();
            FlowRegulator.ResetSkill();
            if (mode == GameMode.AutoDDA) Difficulty.SetRegulator(DefaultRegulator());
            BestScore = 0;
            StartRun();
        }

        void StartRun()
        {
            Run++;
            State = GameState.Playing;
            RunTime = 0f;
            Distance = 0f;
            Stomps = 0;
            Smashes = 0;
            itemBonus = 0;
            Score = 0;
            ItemsTaken = 0;
            flash = null;
            Level.ResetWorld();
            Player.ResetPlayer();
            Cam.Snap();
            Telemetry.BeginRun(Run);
            Regulator.OnRunStarted();
            Items.OnRunStarted();
            MLRegulator.OnRunStarted();
            FlowRegulator.OnRunStarted();
        }

        void Update()
        {
            if (State == GameState.Survey) return;   // experiment screens
            if (State == GameState.Menu)
            {
                if (GameInput.Mode1Pressed) SelectMode(GameMode.AutoDDA);
                else if (GameInput.Mode2Pressed) SelectMode(GameMode.Items);
                else if (GameInput.Mode3Pressed) Experiment.Begin();
                return;
            }

            if (GameInput.ToggleModePressed && Mode == GameMode.AutoDDA) CycleRegulator();
            if (GameInput.TogglePolicyPressed && Mode == GameMode.Items) Items.TogglePolicy();

            if (State == GameState.Playing)
            {
                RunTime += Time.deltaTime;
                Distance = Mathf.Max(0f, Cam.DistanceScrolled);   // the screen scrolls by itself
                Score = Mathf.FloorToInt(Distance) * 10 + Stomps * 100 + Smashes * 50 + itemBonus;
            }
            else if (Time.time - deathTime > 0.4f)
            {
                if (GameInput.MenuPressed && !Experiment.Active) EnterMenu();   // (experiment: Esc is handled by ExperimentManager)
                else if (GameInput.RestartPressed) StartRun();
            }
        }

        // ------------------------------------------------------------------ events

        public void PlayerDied(DeathCause cause, Hazard hazard)
        {
            if (State != GameState.Playing) return;
            State = GameState.GameOver;
            LastDeath = cause;
            deathTime = Time.time;
            BestScore = Mathf.Max(BestScore, Score);
            Player.Kill();
            Telemetry.OnPlayerDied(cause, hazard);
            Regulator.OnRunEnded(RunTime);
        }

        public void OnEnemyStomped(Hazard h)
        {
            if (State != GameState.Playing) return;
            Stomps++;
            Telemetry.OnEnemyStomped(h);
        }

        public void OnBlockSmashed(HazardRef block)
        {
            if (State != GameState.Playing || block == null || block.hazard.outcome != HazardOutcome.Pending) return;
            Smashes++;
            Telemetry.OnSmashed(block.hazard);
            Debris.Burst(block.transform.position, SpriteLibrary.Get("box"), 6);
            Destroy(block.gameObject);
            Flash("BLOCK BROKEN! +50");
        }

        public void OnItemCollected(ItemOffer offer)
        {
            if (State != GameState.Playing) return;
            ItemsTaken++;
            int bonus = offer.kind == ItemKind.Plus ? Mathf.RoundToInt(offer.intensity * 1000f) : 0;
            itemBonus += bonus;
            if (!Items.placebo) Difficulty.ApplyItem(offer.Delta, "item_" + offer.Label);
            else Telemetry.LogEvent("item_placebo", offer.Label);
            Telemetry.OnItemCollected(offer);
            Flash("Difficulty " + offer.Label + (bonus > 0 ? " (+" + bonus + " pts)" : ""));
        }

        bool MlRegulatorAvailable => ML != null && ML.FailureReady;

        DifficultyMode DefaultRegulator()
        {
            string env = System.Environment.GetEnvironmentVariable("RUNNER_REGULATOR");
            if (env == "rules") return DifficultyMode.RuleBased;
            if (env == "fixed") return DifficultyMode.Fixed;
            if (env == "ml" && MlRegulatorAvailable) return DifficultyMode.MLBased;
            if (env == "agent" && AgentRegulator.Available) return DifficultyMode.AgentBased;
            // Best regulator in the comparison (ml/README.md): the online Flow model.
            return MlRegulatorAvailable ? DifficultyMode.FlowBased : DifficultyMode.RuleBased;
        }

        /// <summary>F1 in mode A: Flow -> ML -> PPO agent -> rules -> fixed -> Flow.</summary>
        void CycleRegulator()
        {
            switch (Difficulty.mode)
            {
                case DifficultyMode.FlowBased: Difficulty.SetRegulator(DifficultyMode.MLBased); break;
                case DifficultyMode.AgentBased: Difficulty.SetRegulator(DifficultyMode.RuleBased); break;
                case DifficultyMode.MLBased:
                    Difficulty.SetRegulator(AgentRegulator.Available ? DifficultyMode.AgentBased : DifficultyMode.RuleBased); break;
                case DifficultyMode.RuleBased: Difficulty.SetRegulator(DifficultyMode.Fixed); break;
                default: Difficulty.SetRegulator(MlRegulatorAvailable ? DifficultyMode.FlowBased : DifficultyMode.RuleBased); break;
            }
        }

        /// <summary>Experiment: freeze the game behind a full-screen questionnaire / instruction screen.</summary>
        public void EnterSurvey()
        {
            State = GameState.Survey;
            Player.SetFrozen(true);
        }

        public void LeaveExperiment() { EnterMenu(); }

        /// <summary>Experiment: starts a timed block with the given regulator at the given level.</summary>
        public void StartExperimentBlock(DifficultyMode regulator, float startLevel)
        {
            SelectMode(GameMode.AutoDDA);
            Difficulty.SetRegulator(regulator);
            Difficulty.ForceLevel(startLevel);
        }

        /// <summary>Experiment: starts a timed block in mode B (items real or placebo).</summary>
        public void StartExperimentItems(ItemPolicyMode policy, bool placebo, float startLevel)
        {
            SelectMode(GameMode.Items);
            Items.policyMode = policy;
            Items.placebo = placebo;
            Items.exploreRate = 0f;
            Difficulty.ForceLevel(startLevel);
        }

        /// <summary>True if the online Flow regulator can run (the ONNX failure model is loaded).</summary>
        public bool CanUseFlow => MlRegulatorAvailable;

        /// <summary>Training only: a new simulated player and a fresh level for the next episode.</summary>
        public void BeginTrainingEpisode()
        {
            Telemetry.Stats.Reset();
            FlowRegulator.ResetSkill();
            Items.ResetSession();
            Difficulty.ForceLevel(Mode == GameMode.Items ? UnityEngine.Random.Range(0.15f, 0.75f) : 0.2f);
            var bot = FindFirstObjectByType<BotPlayer>();
            if (bot != null) bot.RandomizeProfile();
        }

        void Flash(string text)
        {
            flash = text;
            flashUntil = Time.time + 1.6f;
        }

        // ------------------------------------------------------------------ HUD

        void OnGUI()
        {
            float k = Screen.height / 720f;
            if (big == null)
            {
                big = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                mid = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
                small = new GUIStyle(GUI.skin.label);
                button = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            }
            big.fontSize = Mathf.RoundToInt(56 * k);
            mid.fontSize = Mathf.RoundToInt(28 * k);
            small.fontSize = Mathf.RoundToInt(16 * k);
            button.fontSize = Mathf.RoundToInt(24 * k);

            if (State == GameState.Survey) return;
            if (State == GameState.Menu) { DrawMenu(k); return; }

            DrawShadow(new Rect(20 * k, 10 * k, 500 * k, 40 * k), "SCORE " + Score, mid);
            DrawShadow(new Rect(20 * k, 50 * k, 500 * k, 30 * k), "BEST " + BestScore, small);

            // In the experiment the regulator and difficulty are hidden (blind comparison).
            bool blind = Experiment != null && Experiment.Active;
            if (!blind)
            {
            string info;
            if (Mode == GameMode.AutoDDA)
            {
                string dda = Difficulty.mode == DifficultyMode.AgentBased ? "DDA: ON (PPO agent, ML-Agents)"
                           : Difficulty.mode == DifficultyMode.FlowBased ? "DDA: ON (Flow, skill " +
                                 FlowRegulator.Theta.ToString("+0.0;-0.0") + ")"
                           : Difficulty.mode == DifficultyMode.MLBased ? "DDA: ON (ML, target fail " +
                                 (MLRegulator.targetFailure * 100f).ToString("0") + "%)"
                           : Difficulty.mode == DifficultyMode.RuleBased ? "DDA: ON (rules)" : "DDA: OFF (fixed)";
                info = "Mode A  " + dda + "   level " + Difficulty.Level.ToString("0.00") + "   speed " +
                       Difficulty.Current.runSpeed.ToString("0.0") + " (screen)   [F1] switch regulator";
            }
            else
            {
                info = "Mode B  items   level " + Difficulty.Level.ToString("0.00") + " (target " +
                       Difficulty.TargetLevel.ToString("0.00") + ")   speed " +
                       Difficulty.Current.runSpeed.ToString("0.0") + "   items taken " + ItemsTaken;
            }
            DrawShadow(new Rect(Screen.width - 820 * k, 10 * k, 800 * k, 30 * k), info, small, TextAnchor.UpperRight);

            string slide = Player.PoundCooldownRemaining <= 0f ? "DIVE ready [S / Down in the air]"
                : "dive " + Player.PoundCooldownRemaining.ToString("0.0") + "s";
            DrawShadow(new Rect(Screen.width - 820 * k, 36 * k, 800 * k, 30 * k), slide, small, TextAnchor.UpperRight);

            DrawMlStatus(k);
            }
            DrawItemLabels(k);

            if (flash != null && Time.time < flashUntil)
                DrawShadow(new Rect(0, Screen.height * 0.18f, Screen.width, 50 * k), flash, mid, TextAnchor.UpperCenter);

            if (State == GameState.GameOver)
            {
                DrawShadow(new Rect(0, Screen.height * 0.28f, Screen.width, 80 * k), "GAME OVER", big);
                DrawShadow(new Rect(0, Screen.height * 0.28f + 80 * k, Screen.width, 40 * k),
                    "Score " + Score + "  -  " + RunTime.ToString("0.0") + " s  -  " + LastDeath,
                    mid, TextAnchor.UpperCenter);
                DrawShadow(new Rect(0, Screen.height * 0.28f + 125 * k, Screen.width, 30 * k),
                    blind ? "Espace / clic / R : rejouer" : "Space / click / R: restart     Esc: menu",
                    small, TextAnchor.UpperCenter);
            }
        }

        void DrawMlStatus(float k)
        {
            if (ML == null) return;
            string line;
            if (Mode == GameMode.AutoDDA)
            {
                float p = float.NaN;
                float best = float.MaxValue;
                foreach (var h in Telemetry.Pending)
                {
                    if (h.outcome != HazardOutcome.Pending || float.IsNaN(h.pFailPred) || h.endX < Player.X) continue;
                    if (h.startX < best) { best = h.startX; p = h.pFailPred; }
                }
                line = ML.FailureReady
                    ? "ONNX model: P(fail next obstacle) " + (float.IsNaN(p) ? "--" : (p * 100f).ToString("0") + "%")
                    : "ONNX model: not loaded";
            }
            else
            {
                line = "Item policy: " + Items.ActivePolicyName + (Items.placebo ? " [placebo]" : "") + "   [F2] switch";
            }
            if (ML.TotalCalls > 0)
                line += "   |   inference " + ML.AverageMs.ToString("0.000") + " ms avg, " + ML.MaxMs.ToString("0.00") +
                        " ms max (" + ML.TotalCalls + " calls)";
            DrawShadow(new Rect(Screen.width - 820 * k, 62 * k, 800 * k, 30 * k), line, small, TextAnchor.UpperRight);
        }

        void DrawMenu(float k)
        {
            DrawShadow(new Rect(0, Screen.height * 0.12f, Screen.width, 80 * k), "ENDLESS RUNNER", big);
            DrawShadow(new Rect(0, Screen.height * 0.12f + 75 * k, Screen.width, 30 * k),
                "Choisis un mode de jeu", mid, TextAnchor.UpperCenter);

            float w = 640 * k, h = 76 * k, x = (Screen.width - w) * 0.5f, y = Screen.height * 0.30f;
            if (GUI.Button(new Rect(x, y, w, h), "[1]  Mode A - DDA automatique", button)) SelectMode(GameMode.AutoDDA);
            DrawShadow(new Rect(x, y + h, w, 30 * k), "La difficulte s'adapte toute seule a ton niveau.",
                small, TextAnchor.UpperCenter);

            y += h + 44 * k;
            if (GUI.Button(new Rect(x, y, w, h), "[2]  Mode B - Items (+) / (-)", button)) SelectMode(GameMode.Items);
            DrawShadow(new Rect(x, y + h, w, 30 * k), "Tu choisis: ramasse un item (+) pour plus de difficulte, (-) pour moins.",
                small, TextAnchor.UpperCenter);

            y += h + 44 * k;
            if (GUI.Button(new Rect(x, y, w, h), "[3]  Experience (testeurs)", button)) Experiment.Begin();
            DrawShadow(new Rect(x, y + h, w, 30 * k), "Protocole de comparaison avec questionnaires (avec l'experimentateur).",
                small, TextAnchor.UpperCenter);

            DrawShadow(new Rect(0, Screen.height - 70 * k, Screen.width, 30 * k),
                "Avancer: D / Droite (A / Gauche)     Saut: Espace / W / Haut     En l'air: S / Bas = plongeon (casse le bloc en dessous)",
                small, TextAnchor.UpperCenter);
        }

        void DrawItemLabels(float k)
        {
            var cam = Camera.main;
            if (cam == null) return;
            foreach (var item in Item.All)
            {
                if (item == null || item.Offer == null) continue;
                var sp = cam.WorldToScreenPoint(item.transform.position + Vector3.up * 0.9f);
                if (sp.z < 0f || sp.x < -100f || sp.x > Screen.width + 100f) continue;
                string lbl = item.Offer.Label;
                if (item.Offer.kind == ItemKind.Plus)
                    lbl += " (+" + Mathf.RoundToInt(item.Offer.intensity * 1000f) + ")";
                DrawShadow(new Rect(sp.x - 80 * k, Screen.height - sp.y - 14 * k, 160 * k, 28 * k),
                    lbl, small, TextAnchor.UpperCenter);
            }
        }

        static void DrawShadow(Rect r, string text, GUIStyle style, TextAnchor? anchor = null)
        {
            var old = style.alignment;
            if (anchor.HasValue) style.alignment = anchor.Value;
            var c = style.normal.textColor;
            style.normal.textColor = new Color(0, 0, 0, 0.7f);
            GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), text, style);
            style.normal.textColor = Color.white;
            GUI.Label(r, text, style);
            style.normal.textColor = c;
            style.alignment = old;
        }
    }
}
