using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace RunnerDDA
{
    public enum ExpStage { Off, Registration, PracticeIntro, Practice, BlockIntro, Block, Questionnaire, Preference, FreePlayChoice, FreePlay, Outro }
    public enum ExpProtocol { FixedVsFlow, FlowVsItems, ItemsVsPlacebo, FourConditions }

    /// <summary>
    /// Experiment protocol for human testers (palier A): within-subject comparison of the game WITHOUT
    /// adaptation (fixed level) and WITH adaptation (online Flow regulator), in a counterbalanced order and
    /// blind (the two versions are only called "Version 1" and "Version 2", the debug HUD is hidden).
    ///
    /// Protocol: registration (id, self-reported experience) -> 1 min practice -> version 1 (5 min) ->
    /// questionnaire -> version 2 (5 min) -> questionnaire -> preference -> optional FREE PLAY (the participant
    /// picks a version and plays as long as they want, Esc to stop). The free-play time is the behavioural
    /// retention measure; the number of restarts within a block is NOT used for retention because it simply
    /// grows with the number of deaths, hence with the difficulty.
    ///
    /// Files written next to the telemetry: experiment_blocks.csv (one row per block: objective measures),
    /// questionnaire.csv (7-point items) and preference.csv. The regular telemetry carries the participant id.
    /// Automatic mode (RUNNER_EXPERIMENT=auto, used with the simulated players) fills the questionnaires with
    /// RANDOM answers to test the pipeline; those participants are named sim_* and must never be analysed as data.
    /// </summary>
    public class ExperimentManager : MonoBehaviour
    {
        public const int ItemCount = 16;
        const int PageSize = 8;
        public float practiceSeconds = 60f;
        public float blockSeconds = 300f;
        public float fourBlockSeconds = 210f;
        public float practiceLevel = 0.2f;
        public float blockStartLevel = 0.5f;

        // 12 items of the in-game Game Experience Questionnaire (IJsselsteijn, de Kort & Poels, 2013; 0-4 scale),
        // in the order of their components, WITHOUT the two story-related immersion items (the game has no story),
        // then 4 custom items. The French wording is an informal translation, not a validated one.
        //   Competence 2,9 - Flow 5,10 - Tension 6,8 - Challenge 12,13 - Negative affect 3,7 - Positive affect 11,14
        static readonly string[] ItemKeys =
        {
            "competence_successful", "competence_skilful", "flow_forgot", "flow_absorbed",
            "tension_frustrated", "tension_irritable", "challenge_challenged", "challenge_effort",
            "negative_bored", "negative_tiresome", "positive_content", "positive_good",
            "balance", "continue", "noticed", "control"
        };
        static readonly string[] ItemTexts =
        {
            "Je me suis senti(e) reussir.",
            "Je me suis senti(e) habile.",
            "J'ai oublie tout ce qui m'entourait.",
            "Je me suis senti(e) completement absorbe(e).",
            "Je me suis senti(e) frustre(e).",
            "Je me suis senti(e) irritable.",
            "Je me suis senti(e) mis(e) au defi.",
            "J'ai du fournir beaucoup d'efforts.",
            "Je me suis ennuye(e).",
            "J'ai trouve cela fatigant.",
            "Je me suis senti(e) satisfait(e).",
            "Je me suis senti(e) bien.",
            "Le defi etait adapte a mes capacites.",
            "J'aurais aime continuer a jouer a cette version.",
            "J'ai remarque que la difficulte changeait pendant la partie.",
            "J'avais le sentiment de maitriser le deroulement du jeu."
        };
        static readonly string[] ScaleWords = { "pas du tout", "un peu", "moyen", "assez", "extreme" };
        static readonly string[] Groups = { "debutant", "occasionnel", "habitue" };
        static readonly string[] ProtocolNames = { "Fixe vs Flow", "Flow vs Items", "Items vs Placebo", "4 conditions" };
        // Balanced 4x4 Williams Latin square: controls both order and first-order carryover effects.
        static readonly int[,] Latin4 =
        {
            { 0, 1, 2, 3 },
            { 1, 3, 0, 2 },
            { 3, 2, 1, 0 },
            { 2, 0, 3, 1 }
        };

        const string BlocksHeader =
            "exp_schema,participant,group,order,block,version,condition,start_level,end_level,seconds,runs,mean_run_s,best_score,hazards,failures,fail_rate";
        static readonly string QuestHeader = "exp_schema,participant,group,order,block,version,condition," +
                                             string.Join(",", ItemKeys);
        const string PrefHeader = "exp_schema,participant,group,order,preferred_version,preferred_condition";
        const string FreeHeader = "exp_schema,participant,group,order,chosen_version,chosen_condition,seconds,runs";

        public ExpStage Stage { get; private set; } = ExpStage.Off;
        public bool Active => Stage != ExpStage.Off;

        GameManager gm;
        string participant = "";
        int groupIndex = 1;
        int protocolIndex = 3;           // 0: FixedVsFlow, 1: FlowVsItems, 2: ItemsVsPlacebo, 3: FourConditions
        int order;                       // 0..1 (2 conditions) or 0..3 (4 conditions Latin square)
        int blockIndex;                  // 1..BlockCount (0 = practice)
        DifficultyMode adaptiveRegulator = DifficultyMode.FlowBased;
        ItemPolicyMode itemsPolicy = ItemPolicyMode.Online;
        string itemsCondName = "ItemsOnline";

        int BlockCount => (ExpProtocol)protocolIndex == ExpProtocol.FourConditions ? 4 : 2;
        readonly int[] answers = new int[ItemCount];
        string preference = "";

        // current timed stage
        float clock, duration;
        int runBase, hazards, failures, runsDone, bestScore;
        float runSecondsSum, startLevel;
        bool subscribed, wasGameOver;

        // automatic mode
        bool auto;
        int autoCounter;
        System.Random rng = new System.Random(1);
        GUIStyle title, label, btn, small;
        readonly CultureInfo inv = CultureInfo.InvariantCulture;

        void Start()
        {
            gm = GameManager.Instance;
            auto = Environment.GetEnvironmentVariable("RUNNER_EXPERIMENT") == "auto";
            string proto = Environment.GetEnvironmentVariable("RUNNER_EXP_PROTOCOL");
            if (proto == "fixed_vs_flow") protocolIndex = 0;
            else if (proto == "flow_vs_items") protocolIndex = 1;
            else if (proto == "items_vs_placebo") protocolIndex = 2;
            else if (proto == "four_conditions") protocolIndex = 3;
            string ipol = Environment.GetEnvironmentVariable("RUNNER_EXP_ITEMS_POLICY");
            if (ipol == "agent") { itemsPolicy = ItemPolicyMode.Agent; itemsCondName = "ItemsAgent"; }
            else if (ipol == "ml") { itemsPolicy = ItemPolicyMode.ML; itemsCondName = "ItemsML"; }
            else if (ipol == "rules") { itemsPolicy = ItemPolicyMode.Rules; itemsCondName = "ItemsRules"; }
            float.TryParse(Environment.GetEnvironmentVariable("RUNNER_EXP_BLOCK_SECONDS") ?? "", NumberStyles.Float, inv, out float bs);
            if (bs > 0f) { blockSeconds = fourBlockSeconds = bs; practiceSeconds = Mathf.Min(practiceSeconds, bs); }
        }

        /// <summary>Report screenshots only: shows a screen of the protocol with example content.</summary>
        public void PreviewStage(ExpStage stage)
        {
            gm.EnterSurvey();
            participant = "P07";
            groupIndex = 1;
            blockIndex = 1;
            int[] example = { 2, 3, 3, 2, 1, 0, 3, 2, 0, 1, 3, 3, 3, 4, 1, 2 };
            Array.Copy(example, answers, ItemCount);
            Stage = stage;
        }

        // ------------------------------------------------------------------ entry points

        /// <summary>From the menu: starts the protocol with the registration screen.</summary>
        public void Begin()
        {
            participant = "";
            groupIndex = 1;
            Stage = ExpStage.Registration;
            gm.EnterSurvey();
        }

        /// <summary>Simulated participants (automatic mode): registers and starts immediately.</summary>
        public void BeginAuto(string profile)
        {
            auto = true;
            participant = "sim_" + profile + "_" + (++autoCounter);
            groupIndex = profile == "novice" ? 0 : profile == "expert" ? 2 : 1;
            Stage = ExpStage.Registration;
            gm.EnterSurvey();
            Submit();
        }

        void Submit()
        {
            if (!subscribed) { gm.Telemetry.HazardResolved += OnHazard; subscribed = true; }
            gm.Telemetry.participantId = participant;
            int sum = 0;
            foreach (char c in participant) sum += c;
            order = sum % BlockCount;
            adaptiveRegulator = gm.CanUseFlow ? DifficultyMode.FlowBased : DifficultyMode.RuleBased;
            blockIndex = 0;
            Stage = ExpStage.PracticeIntro;
        }

        // ------------------------------------------------------------------ flow

        string ConditionOfBlock(int block)
        {
            var proto = (ExpProtocol)protocolIndex;
            if (proto == ExpProtocol.FourConditions)
            {
                string[] four = { DifficultyMode.Fixed.ToString(), adaptiveRegulator.ToString(), itemsCondName, "ItemsPlacebo" };
                int idx = Latin4[order % 4, Mathf.Clamp(block - 1, 0, 3)];
                return four[idx];
            }
            bool aFirst = order == 0;
            bool isA = block == 1 ? aFirst : !aFirst;
            switch (proto)
            {
                case ExpProtocol.FlowVsItems: return isA ? adaptiveRegulator.ToString() : itemsCondName;
                case ExpProtocol.ItemsVsPlacebo: return isA ? "ItemsPlacebo" : itemsCondName;
                default: return isA ? DifficultyMode.Fixed.ToString() : adaptiveRegulator.ToString();
            }
        }

        void LaunchCondition(string cond, float level)
        {
            if (cond == itemsCondName) gm.StartExperimentItems(itemsPolicy, false, level);
            else if (cond == "ItemsPlacebo") gm.StartExperimentItems(itemsPolicy, true, level);
            else if (cond == DifficultyMode.Fixed.ToString()) gm.StartExperimentBlock(DifficultyMode.Fixed, level);
            else gm.StartExperimentBlock(adaptiveRegulator, level);
        }

        void StartTimed(bool practice)
        {
            string cond = practice ? DifficultyMode.Fixed.ToString() : ConditionOfBlock(blockIndex);
            float level = practice ? practiceLevel : blockStartLevel;
            LaunchCondition(cond, level);
            runBase = gm.Run - 1;
            hazards = failures = 0;
            bestScore = 0;
            runSecondsSum = 0f;
            startLevel = level;
            clock = 0f;
            duration = practice ? practiceSeconds
                : (ExpProtocol)protocolIndex == ExpProtocol.FourConditions ? fourBlockSeconds : blockSeconds;
            wasGameOver = false;
            gm.Telemetry.LogEvent("block_start", (practice ? "practice" : "block" + blockIndex) + ":" + cond);
            Stage = practice ? ExpStage.Practice : ExpStage.Block;
        }

        void EndTimed()
        {
            bool practice = Stage == ExpStage.Practice;
            runsDone = gm.Run - runBase;
            if (!practice) WriteBlockRow();
            gm.Telemetry.LogEvent("block_end", practice ? "practice" : "block" + blockIndex);
            gm.Telemetry.Flush();
            gm.EnterSurvey();
            if (practice) { blockIndex = 1; Stage = ExpStage.BlockIntro; }
            else { ResetAnswers(); Stage = ExpStage.Questionnaire; }
        }

        void AfterQuestionnaire()
        {
            WriteQuestionnaireRow();
            if (blockIndex < BlockCount) { blockIndex++; Stage = ExpStage.BlockIntro; }
            else { preference = ""; Stage = ExpStage.Preference; }
        }

        void AfterPreference()
        {
            string version = preference;
            string cond = "none";
            if (preference.StartsWith("Version ") && int.TryParse(preference.Substring(8), out int v) && v >= 1 && v <= BlockCount)
                cond = ConditionOfBlock(v);
            AppendCsv("preference.csv", PrefHeader, string.Join(",", new[] {
                "1", participant, Groups[groupIndex], order.ToString(), version, cond }));
            Stage = auto ? ExpStage.Outro : ExpStage.FreePlayChoice;
        }

        int freeVersion;

        void StartFree(int version)
        {
            freeVersion = version;
            LaunchCondition(ConditionOfBlock(version), blockStartLevel);
            runBase = gm.Run - 1;
            clock = 0f;
            gm.Telemetry.LogEvent("block_start", "free" + version);
            Stage = ExpStage.FreePlay;
        }

        void EndFree()
        {
            AppendCsv("free_play.csv", FreeHeader, string.Join(",", new[] {
                "1", participant, Groups[groupIndex], order.ToString(), "Version " + freeVersion,
                ConditionOfBlock(freeVersion), F(clock), (gm.Run - runBase).ToString() }));
            gm.Telemetry.LogEvent("block_end", "free" + freeVersion);
            gm.Telemetry.Flush();
            gm.EnterSurvey();
            Stage = ExpStage.Outro;
        }

        void Finish()
        {
            Stage = ExpStage.Off;
            gm.LeaveExperiment();
        }

        void OnHazard(Hazard h)
        {
            if (Stage != ExpStage.Practice && Stage != ExpStage.Block) return;
            hazards++;
            if (h.outcome == HazardOutcome.Failed) failures++;
        }

        void Update()
        {
            if (!Active) return;
            if (Stage == ExpStage.Practice || Stage == ExpStage.Block)
            {
                clock += Time.deltaTime;   // = real time in play (timeScale 1); follows the fixed clock of simulations
                bool over = gm.State == GameState.GameOver;
                if (over && !wasGameOver) { bestScore = Mathf.Max(bestScore, gm.Score); runSecondsSum += gm.RunTime; }
                wasGameOver = over;
                if (clock >= duration) EndTimed();
            }
            if (Stage == ExpStage.FreePlay)
            {
                clock += Time.deltaTime;
                if (GameInput.MenuPressed) EndFree();
            }
            if (auto) AutoStep();
        }

        void AutoStep()
        {
            switch (Stage)
            {
                case ExpStage.PracticeIntro: StartTimed(true); break;
                case ExpStage.BlockIntro: StartTimed(false); break;
                case ExpStage.Questionnaire:
                    for (int i = 0; i < ItemCount; i++) answers[i] = rng.Next(0, 5);   // RANDOM: pipeline test only
                    AfterQuestionnaire();
                    break;
                case ExpStage.Preference: preference = "Version " + (rng.Next(0, BlockCount) + 1); AfterPreference(); break;
                case ExpStage.Outro: Finish(); break;
            }
        }

        // ------------------------------------------------------------------ data

        void WriteBlockRow()
        {
            int completed = Mathf.Max(1, runsDone);
            float failRate = hazards > 0 ? (float)failures / hazards : float.NaN;
            AppendCsv("experiment_blocks.csv", BlocksHeader, string.Join(",", new[] {
                "1", participant, Groups[groupIndex], order.ToString(), blockIndex.ToString(), "Version " + blockIndex,
                ConditionOfBlock(blockIndex), F(startLevel), F(gm.Difficulty.Level), F(clock),
                runsDone.ToString(), F(runSecondsSum / completed), bestScore.ToString(), hazards.ToString(),
                failures.ToString(), F(failRate) }));
        }

        void WriteQuestionnaireRow()
        {
            var cells = new List<string> { "2", participant, Groups[groupIndex], order.ToString(), blockIndex.ToString(),
                "Version " + blockIndex, ConditionOfBlock(blockIndex) };
            foreach (int a in answers) cells.Add(a.ToString());
            AppendCsv("questionnaire.csv", QuestHeader, string.Join(",", cells));
        }

        int questionPage;

        void ResetAnswers()
        {
            for (int i = 0; i < ItemCount; i++) answers[i] = -1;
            questionPage = 0;
        }

        string F(float v) => float.IsNaN(v) ? "" : v.ToString("0.###", inv);

        void AppendCsv(string file, string header, string line)
        {
            try
            {
                string path = Path.Combine(gm.Telemetry.Folder, file);
                if (File.Exists(path))
                {
                    // A file written with another column set is archived, never mixed with the new rows.
                    string first;
                    using (var reader = new StreamReader(path)) first = reader.ReadLine();
                    if (first != header) File.Move(path, path + ".old-" + DateTime.Now.ToString("yyyyMMdd_HHmmss", inv));
                }
                if (!File.Exists(path)) File.WriteAllText(path, header + "\n");
                File.AppendAllText(path, line + "\n");
            }
            catch (Exception e) { Debug.LogWarning("[Experiment] could not write " + file + ": " + e.Message); }
        }

        // ------------------------------------------------------------------ screens

        void OnGUI()
        {
            if (!Active || Stage == ExpStage.Practice || Stage == ExpStage.Block) return;
            if (Stage == ExpStage.FreePlay)
            {
                GUI.Label(new Rect(10, Screen.height - 34, 600, 30), "Jeu libre - Echap pour terminer",
                    new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(16 * Screen.height / 720f) });
                return;
            }
            float k = Screen.height / 720f;
            if (title == null)
            {
                title = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
                label = new GUIStyle(GUI.skin.label) { wordWrap = true };
                small = new GUIStyle(GUI.skin.label) { wordWrap = true };
                btn = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold };
            }
            title.fontSize = Mathf.RoundToInt(38 * k);
            label.fontSize = Mathf.RoundToInt(22 * k);
            small.fontSize = Mathf.RoundToInt(16 * k);
            btn.fontSize = Mathf.RoundToInt(20 * k);
            GUI.color = new Color(0f, 0f, 0f, 0.82f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = Color.white;

            float w = Mathf.Min(Screen.width - 40 * k, 900 * k), x = (Screen.width - w) * 0.5f, y = 50 * k;
            switch (Stage)
            {
                case ExpStage.Registration: DrawRegistration(k, x, y, w); break;
                case ExpStage.PracticeIntro: DrawIntro(k, x, y, w, "Entrainement",
                    "Une minute pour prendre en main le jeu.\n\nL'ecran avance tout seul : avance avec D / Droite pour ne pas etre rattrape. " +
                    "Saute avec Espace. En l'air, S / Bas fait plonger sur un bloc pour le casser.", "Commencer l'entrainement",
                    () => StartTimed(true)); break;
                case ExpStage.BlockIntro: DrawIntro(k, x, y, w, "Version " + blockIndex + " sur " + BlockCount,
                    "Tu vas jouer " + Mathf.RoundToInt(((ExpProtocol)protocolIndex == ExpProtocol.FourConditions ? fourBlockSeconds : blockSeconds) / 60f) +
                    " minutes. Tu peux rejouer autant que tu veux : quand tu perds, relance une partie. Joue comme tu le ferais pour t'amuser.", "Commencer",
                    () => StartTimed(false)); break;
                case ExpStage.Questionnaire: DrawQuestionnaire(k, x, y, w); break;
                case ExpStage.Preference: DrawPreference(k, x, y, w); break;
                case ExpStage.FreePlayChoice: DrawFreePlayChoice(k, x, y, w); break;
                case ExpStage.Outro: DrawIntro(k, x, y, w, "Merci !", "Tes reponses sont enregistrees.", "Terminer", Finish); break;
            }
        }

        void DrawRegistration(float k, float x, float y, float w)
        {
            GUI.Label(new Rect(x, y, w, 60 * k), "Experience de jeu", title);
            GUI.Label(new Rect(x, y + 80 * k, w, 60 * k), "Identifiant du participant (donne par l'experimentateur) :", label);
            participant = GUI.TextField(new Rect(x, y + 130 * k, w * 0.5f, 44 * k), participant, 24, btn).Trim();
            GUI.Label(new Rect(x, y + 200 * k, w, 40 * k), "Ton niveau avec les jeux de plateforme / d'action :", label);
            string[] names = { "Debutant", "Occasionnel", "Habitue" };
            for (int i = 0; i < 3; i++)
            {
                bool sel = groupIndex == i;
                GUI.backgroundColor = sel ? new Color(0.3f, 0.8f, 0.4f) : Color.white;
                if (GUI.Button(new Rect(x + i * (w / 3f), y + 245 * k, w / 3f - 10 * k, 50 * k), names[i], btn)) groupIndex = i;
            }
            GUI.backgroundColor = Color.white;
            GUI.Label(new Rect(x, y + 310 * k, w, 36 * k), "Protocole (experimentateur) :", small);
            float pw = w / ProtocolNames.Length;
            for (int i = 0; i < ProtocolNames.Length; i++)
            {
                bool sel = protocolIndex == i;
                GUI.backgroundColor = sel ? new Color(0.3f, 0.7f, 0.9f) : Color.white;
                if (GUI.Button(new Rect(x + i * pw, y + 344 * k, pw - 8 * k, 42 * k), ProtocolNames[i], btn)) protocolIndex = i;
            }
            GUI.backgroundColor = Color.white;
            GUI.enabled = participant.Length >= 2;
            if (GUI.Button(new Rect(x, y + 408 * k, w * 0.5f, 56 * k), "Continuer", btn)) Submit();
            GUI.enabled = true;
            GUI.Label(new Rect(x, y + 480 * k, w, 60 * k),
                "Tes donnees de jeu et tes reponses sont enregistrees sous cet identifiant (pas de nom).", small);
        }

        void DrawIntro(float k, float x, float y, float w, string head, string body, string button, Action onClick)
        {
            GUI.Label(new Rect(x, y + 60 * k, w, 70 * k), head, title);
            GUI.Label(new Rect(x, y + 160 * k, w, 300 * k), body, label);
            if (GUI.Button(new Rect(x + w * 0.25f, y + 420 * k, w * 0.5f, 60 * k), button, btn)) onClick();
        }

        void DrawQuestionnaire(float k, float x, float y, float w)
        {
            int pages = (ItemCount + PageSize - 1) / PageSize;
            GUI.Label(new Rect(x, y - 30 * k, w, 50 * k), "Version " + blockIndex + " : ton avis (" + (questionPage + 1) + "/" + pages + ")", title);
            GUI.Label(new Rect(x, y + 14 * k, w, 30 * k),
                "Pendant cette version, dans quelle mesure... (0 = pas du tout, 4 = extremement)", small);
            int first = questionPage * PageSize, last = Mathf.Min(ItemCount, first + PageSize);
            bool complete = true;
            for (int i = first; i < last; i++)
            {
                float yy = y + 48 * k + (i - first) * 62 * k;
                GUI.Label(new Rect(x, yy, w, 28 * k), ItemTexts[i], label);
                for (int v = 0; v <= 4; v++)
                {
                    bool sel = answers[i] == v;
                    GUI.backgroundColor = sel ? new Color(0.3f, 0.8f, 0.4f) : Color.white;
                    if (GUI.Button(new Rect(x + v * (w / 5f), yy + 28 * k, w / 5f - 8 * k, 30 * k), v + "  " + ScaleWords[v], btn)) answers[i] = v;
                }
                if (answers[i] < 0) complete = false;
            }
            GUI.backgroundColor = Color.white;
            GUI.enabled = complete;
            float by = y + 48 * k + PageSize * 62 * k + 8 * k;
            if (questionPage + 1 < pages)
            {
                if (GUI.Button(new Rect(x + w * 0.25f, by, w * 0.5f, 46 * k), "Suivant", btn)) questionPage++;
            }
            else if (GUI.Button(new Rect(x + w * 0.25f, by, w * 0.5f, 46 * k), "Valider", btn)) AfterQuestionnaire();
            GUI.enabled = true;
        }

        void DrawFreePlayChoice(float k, float x, float y, float w)
        {
            GUI.Label(new Rect(x, y + 30 * k, w, 60 * k), "Jeu libre", title);
            GUI.Label(new Rect(x, y + 100 * k, w, 90 * k),
                "Si tu veux, tu peux encore jouer autant que tu veux. Choisis la version, puis appuie sur Echap quand tu veux arreter.", label);
            float step = BlockCount > 2 ? 62 * k : 70 * k;
            float bh = BlockCount > 2 ? 48 * k : 56 * k;
            float top = y + 210 * k;
            for (int v = 1; v <= BlockCount; v++)
                if (GUI.Button(new Rect(x + w * 0.2f, top + (v - 1) * step, w * 0.6f, bh), "Rejouer la Version " + v, btn)) StartFree(v);
            if (GUI.Button(new Rect(x + w * 0.2f, top + BlockCount * step, w * 0.6f, bh), "Terminer", btn)) Stage = ExpStage.Outro;
        }

        void DrawPreference(float k, float x, float y, float w)
        {
            GUI.Label(new Rect(x, y + 30 * k, w, 60 * k), "Quelle version as-tu preferee ?", title);
            float step = BlockCount > 2 ? 66 * k : 80 * k;
            float bh = BlockCount > 2 ? 52 * k : 60 * k;
            float top = y + 130 * k;
            for (int v = 1; v <= BlockCount; v++)
                if (GUI.Button(new Rect(x + w * 0.2f, top + (v - 1) * step, w * 0.6f, bh), "Version " + v, btn))
                { preference = "Version " + v; AfterPreference(); }
            if (GUI.Button(new Rect(x + w * 0.2f, top + BlockCount * step, w * 0.6f, bh), "Aucune difference", btn))
            { preference = "none"; AfterPreference(); }
        }
    }
}
