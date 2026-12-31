using System;
using UnityEngine;
using PoBox.League;
using PoBox.Sim;

namespace PoBox.Broadcast
{
    /// <summary>
    /// Live ESPN-style real-time Win Probability & Upset Alert engine. Blends the pre-fight Elo prior
    /// (<see cref="Elo.Expected"/>) with live bout state (health delta, stamina reserve, knockdown
    /// lead, landed clean-hit momentum, and bout progress). Requires zero agent retraining and exposes
    /// events for HUD win-probability meters, commentary upset callouts, and prediction tracking.
    /// </summary>
    public class WinProbabilityModel : MonoBehaviour
    {
        public static WinProbabilityModel Instance { get; private set; }

        public struct StateSnapshot
        {
            public float redElo;
            public float blueElo;
            public float redHealth01;
            public float blueHealth01;
            public float redStamina01;
            public float blueStamina01;
            public int redKnockdowns;
            public int blueKnockdowns;
            public int redCleanHits;
            public int blueCleanHits;
            public int redThrown;
            public int blueThrown;
            public float boutProgress01; // 0 = opening bell, 1 = final bell
            public float redCriticValue;  // RL critic V(s) from MjBoxer.Value (0 if unavailable)
            public float blueCriticValue; // RL critic V(s) from MjBoxer.Value (0 if unavailable)
        }

        [Header("Sampling & alerts")]
        [SerializeField] float sampleInterval = 0.25f;
        [SerializeField] float upsetThreshold = 0.65f;
        [SerializeField] float swingAlertDelta = 0.22f;
        [SerializeField] float criticDropThreshold = 16f;

        public static event Action<float, float> OnWinProbabilityUpdated; // redProb, blueProb
        public static event Action<string> OnUpsetAlert;
        /// <summary>Fires with corner (0 = red in danger, 1 = blue in danger) when the RL critic anticipates sudden balance collapse.</summary>
        public static event Action<int, float> OnDangerAnticipated;

        public float RedWinProb { get; private set; } = 0.5f;
        public float BlueWinProb => 1f - RedWinProb;
        public float OpeningRedProb { get; private set; } = 0.5f;
        public bool UpsetTriggered { get; private set; }

        float _timer;
        float _prevSampleProb = 0.5f;
        float _prevRedVal;
        float _prevBlueVal;
        bool _hasPrevCritic;

        void Awake() => Instance = this;

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetEvents()
        {
            OnWinProbabilityUpdated = null;
            OnUpsetAlert = null;
            OnDangerAnticipated = null;
        }

        void OnEnable() => SimBus.PhaseChanged += OnPhaseChanged;
        void OnDisable() => SimBus.PhaseChanged -= OnPhaseChanged;

        void OnPhaseChanged(BoutPhase from, BoutPhase to)
        {
            if (to == BoutPhase.WalkOn || (to == BoutPhase.Intro && Bout.Clock <= 0f))
                ResetForBout();
        }

        public void ResetForBout()
        {
            UpsetTriggered = false;
            _hasPrevCritic = false;
            _prevRedVal = 0f;
            _prevBlueVal = 0f;
            Bout b = Bout.Instance;
            float redElo = LookupElo(b != null ? b.red : null, b != null ? b.league : null);
            float blueElo = LookupElo(b != null ? b.blue : null, b != null ? b.league : null);
            OpeningRedProb = (float)Elo.Expected(redElo, blueElo);
            RedWinProb = OpeningRedProb;
            _prevSampleProb = OpeningRedProb;
            OnWinProbabilityUpdated?.Invoke(RedWinProb, BlueWinProb);
        }

        void Update()
        {
            Bout b = Bout.Instance;
            if (b == null || b.red == null || b.blue == null) return;
            if (b.Phase != BoutPhase.Fight && b.Phase != BoutPhase.Count) return;

            _timer += Time.unscaledDeltaTime;
            if (_timer < sampleInterval) return;
            _timer = 0f;

            float totalSeconds = Mathf.Max(1f, b.rounds * b.roundSeconds);
            float elapsed = (b.Round - 1) * b.roundSeconds + (b.roundSeconds - b.RoundTimeLeft);
            float redCritic = b.red.boxer != null && float.IsFinite(b.red.boxer.Value) ? b.red.boxer.Value : 0f;
            float blueCritic = b.blue.boxer != null && float.IsFinite(b.blue.boxer.Value) ? b.blue.boxer.Value : 0f;

            var snap = new StateSnapshot
            {
                redElo = LookupElo(b.red, b.league),
                blueElo = LookupElo(b.blue, b.league),
                redHealth01 = Mathf.Clamp01(b.red.Health / 100f),
                blueHealth01 = Mathf.Clamp01(b.blue.Health / 100f),
                redStamina01 = Mathf.Clamp01(b.red.Stamina),
                blueStamina01 = Mathf.Clamp01(b.blue.Stamina),
                redKnockdowns = b.red.stats.knockdowns,
                blueKnockdowns = b.blue.stats.knockdowns,
                redCleanHits = b.red.stats.clean,
                blueCleanHits = b.blue.stats.clean,
                redThrown = b.red.stats.thrown,
                blueThrown = b.blue.stats.thrown,
                boutProgress01 = Mathf.Clamp01(elapsed / totalSeconds),
                redCriticValue = redCritic,
                blueCriticValue = blueCritic,
            };

            // Predictive knockdown/balance-collapse signal from sharp RL critic value drops.
            if (_hasPrevCritic && criticDropThreshold > 1f)
            {
                float redDrop = _prevRedVal - redCritic;
                float blueDrop = _prevBlueVal - blueCritic;
                if (redDrop >= criticDropThreshold && redDrop > blueDrop)
                    OnDangerAnticipated?.Invoke(0, redDrop);
                else if (blueDrop >= criticDropThreshold && blueDrop > redDrop)
                    OnDangerAnticipated?.Invoke(1, blueDrop);
            }
            _prevRedVal = redCritic;
            _prevBlueVal = blueCritic;
            _hasPrevCritic = true;

            float next = EvaluateRedWinProbability(snap);
            RedWinProb = next;
            OnWinProbabilityUpdated?.Invoke(RedWinProb, BlueWinProb);

            // Detect underdog upset takeover or massive single-window momentum swing.
            if (!UpsetTriggered)
            {
                bool redWasUnderdog = OpeningRedProb < 0.40f && next >= upsetThreshold;
                bool blueWasUnderdog = OpeningRedProb > 0.60f && (1f - next) >= upsetThreshold;
                if (redWasUnderdog || blueWasUnderdog)
                {
                    UpsetTriggered = true;
                    string underdog = redWasUnderdog ? b.red.displayName : b.blue.displayName;
                    float pct = Mathf.Round((redWasUnderdog ? next : 1f - next) * 100f);
                    string msg = $"UPSET WATCH: {underdog} surges to {pct:0}% win probability!";
                    OnUpsetAlert?.Invoke(msg);
                    SimBus.Say(msg, 2);
                }
            }

            if (Mathf.Abs(next - _prevSampleProb) >= swingAlertDelta)
            {
                string mover = next > _prevSampleProb ? b.red.displayName : b.blue.displayName;
                OnUpsetAlert?.Invoke($"MOMENTUM SWING: {mover} (+{Mathf.Abs(next - _prevSampleProb) * 100f:0}%)");
            }
            _prevSampleProb = next;
        }

        /// <summary>Pure logistic win-probability estimator in [0.01, 0.99] (deterministic and testable).</summary>
        public static float EvaluateRedWinProbability(in StateSnapshot s)
        {
            double prior = Math.Clamp(Elo.Expected(s.redElo, s.blueElo), 0.02, 0.98);
            float priorLogit = Mathf.Log((float)(prior / (1.0 - prior)));

            // Prior weight decays as real bout evidence accumulates.
            float priorWeight = Mathf.Lerp(1.0f, 0.25f, Mathf.Clamp01(s.boutProgress01));
            float healthDelta = s.redHealth01 - s.blueHealth01;
            float staminaDelta = s.redStamina01 - s.blueStamina01;
            float kdDelta = s.redKnockdowns - s.blueKnockdowns;
            float hitDelta = Mathf.Clamp((s.redCleanHits - s.blueCleanHits) / 10f, -1.8f, 1.8f);
            // Penalize passive 0/0 stalling so preserving stamina by never throwing cannot win on points.
            float redAct = s.redThrown > 0 ? Mathf.Clamp01(s.redCleanHits / 4f + 0.35f) : 0f;
            float blueAct = s.blueThrown > 0 ? Mathf.Clamp01(s.blueCleanHits / 4f + 0.35f) : 0f;
            float activityDelta = redAct - blueAct;
            float criticDelta = Mathf.Clamp((s.redCriticValue - s.blueCriticValue) / 28f, -1.4f, 1.4f);

            float liveLogit = healthDelta * 3.8f + staminaDelta * 0.35f + kdDelta * 1.15f + hitDelta * 1.10f + activityDelta * 0.55f + criticDelta * 0.42f;
            float combined = priorLogit * priorWeight + liveLogit * (0.45f + 0.55f * Mathf.Clamp01(s.boutProgress01));
            float prob = 1f / (1f + Mathf.Exp(-combined));
            return Mathf.Clamp(prob, 0.01f, 0.99f);
        }

        static float LookupElo(Fighter f, LeagueTable league)
        {
            _ = league;
            if (f == null) return LeagueTable.Start;
            string name = f.profile != null ? f.profile.displayName : f.displayName;
            return LeagueTable.SavedElo(name, LeagueTable.Start);
        }
    }
}
