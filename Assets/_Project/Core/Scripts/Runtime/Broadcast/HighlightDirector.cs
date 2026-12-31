using System;
using System.Collections.Generic;
using UnityEngine;
using PoBox.Mj;
using PoBox.Sim;

namespace PoBox.Broadcast
{
    /// <summary>One drama-scored fight moment tracked for automated highlight reels.</summary>
    [Serializable]
    public struct HighlightMoment
    {
        public float boutTime;
        public float dramaScore;
        public string label;
        public Shot preferredShot;
        public bool isKnockdown;
    }

    /// <summary>
    /// Automated AI Broadcast Highlight Director. Scores every rolling exchange for visual drama
    /// (knockdowns, heavy clean counters, 3+ punch combos, buzzer-beaters), retains the Top 3 moments
    /// of each bout, and choreographs multi-angle camera switches during <see cref="MjReplay"/> playback.
    /// </summary>
    public class HighlightDirector : MonoBehaviour
    {
        public static HighlightDirector Instance { get; private set; }

        [Header("Drama scoring weights")]
        [SerializeField] float knockdownScore = 100f;
        [SerializeField] float cleanHitBase = 10f;
        [SerializeField] float comboWindowSeconds = 2.2f;
        [SerializeField] float comboBonusPerHit = 12f;
        [SerializeField] float buzzerWindowSeconds = 5f;
        [SerializeField] float buzzerBonus = 25f;
        [SerializeField, Range(1, 5)] int maxHighlights = 3;

        [Header("Multi-angle replay cuts")]
        [SerializeField] float angleSwitchInterval = 2.2f;
        [SerializeField] Shot[] replayAngles = { Shot.Impact, Shot.Overhead, Shot.ShoulderRed };

        readonly List<HighlightMoment> _topMoments = new List<HighlightMoment>();
        Fighter _comboAttacker;
        int _comboCount;
        float _lastHitTime = -10f;
        float _replayAngleTimer;
        int _replayAngleIdx;
        float _dangerUntil;
        Shot _dangerShot = Shot.Impact;

        public IReadOnlyList<HighlightMoment> TopMoments => _topMoments;
        public Shot ActiveReplayShot => replayAngles.Length > 0 ? replayAngles[_replayAngleIdx % replayAngles.Length] : Shot.Impact;
        /// <summary>True when the RL critic detected imminent balance collapse / knockdown danger.</summary>
        public bool DangerAlertActive => Time.unscaledTime < _dangerUntil;
        public Shot AnticipatedDangerShot => _dangerShot;

        void Awake() => Instance = this;

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void OnEnable()
        {
            SimBus.Hit += OnHit;
            SimBus.Knockdown += OnKnockdown;
            SimBus.PhaseChanged += OnPhaseChanged;
            WinProbabilityModel.OnDangerAnticipated += OnDangerAnticipated;
        }

        void OnDisable()
        {
            SimBus.Hit -= OnHit;
            SimBus.Knockdown -= OnKnockdown;
            SimBus.PhaseChanged -= OnPhaseChanged;
            WinProbabilityModel.OnDangerAnticipated -= OnDangerAnticipated;
        }

        void OnDangerAnticipated(int cornerInDanger, float criticDrop)
        {
            _dangerShot = cornerInDanger == 0 ? Shot.ShoulderBlue : Shot.ShoulderRed;
            _dangerUntil = Time.unscaledTime + 1.8f;
            if (Bout.Instance != null && Bout.Instance.Phase == BoutPhase.Fight)
            {
                RecordCandidate(new HighlightMoment
                {
                    boutTime = Bout.Clock,
                    dramaScore = cleanHitBase + Mathf.Clamp(criticDrop * 1.4f, 12f, 45f),
                    label = cornerInDanger == 0 ? "RED IN DANGER" : "BLUE IN DANGER",
                    preferredShot = _dangerShot,
                    isKnockdown = false,
                });
            }
        }

        void OnPhaseChanged(BoutPhase from, BoutPhase to)
        {
            if (to == BoutPhase.WalkOn || (to == BoutPhase.Intro && Bout.Clock <= 0f))
                ClearHighlights();
        }

        public void ClearHighlights()
        {
            _topMoments.Clear();
            _comboAttacker = null;
            _comboCount = 0;
            _lastHitTime = -10f;
        }

        void OnHit(HitEvent e)
        {
            if (!e.clean || e.impulse < 6f) return;

            if (e.attacker == _comboAttacker && e.time - _lastHitTime <= comboWindowSeconds)
                _comboCount++;
            else
            {
                _comboAttacker = e.attacker;
                _comboCount = 1;
            }
            _lastHitTime = e.time;

            bool nearBuzzer = Bout.Instance != null && Bout.Instance.RoundTimeLeft <= buzzerWindowSeconds;
            float score = ScoreMoment(e.impulse, e.zone == PartKind.Head, _comboCount, false, nearBuzzer,
                cleanHitBase, comboBonusPerHit, knockdownScore, buzzerBonus);
            string who = e.attacker != null ? e.attacker.displayName : "BOXER";
            string tag = _comboCount >= 3 ? $"{who} {_comboCount}-PUNCH FLURRY" : $"{who} HEAVY {e.punch.ToString().ToUpperInvariant()}";
            Shot shot = e.attacker != null && e.attacker.corner == 0 ? Shot.ShoulderRed : Shot.ShoulderBlue;
            RecordCandidate(new HighlightMoment
            {
                boutTime = e.time,
                dramaScore = score,
                label = tag,
                preferredShot = shot,
                isKnockdown = false,
            });
        }

        void OnKnockdown(Fighter victim, HitEvent cause)
        {
            bool nearBuzzer = Bout.Instance != null && Bout.Instance.RoundTimeLeft <= buzzerWindowSeconds;
            float score = ScoreMoment(cause.impulse, true, Math.Max(1, _comboCount), true, nearBuzzer,
                cleanHitBase, comboBonusPerHit, knockdownScore, buzzerBonus);
            string who = cause.attacker != null ? cause.attacker.displayName : "KNOCKDOWN";
            RecordCandidate(new HighlightMoment
            {
                boutTime = cause.time,
                dramaScore = score,
                label = $"{who} KNOCKDOWN",
                preferredShot = Shot.Impact,
                isKnockdown = true,
            });
        }

        /// <summary>Pure deterministic drama score formula for a boxing moment.</summary>
        public static float ScoreMoment(
            float impulseNs,
            bool isHeadShot,
            int comboCount,
            bool isKnockdown,
            bool nearBuzzer,
            float hitBase = 10f,
            float comboBonus = 12f,
            float kdScore = 100f,
            float buzzer = 25f)
        {
            float s = hitBase + impulseNs * (isHeadShot ? 2.1f : 1.3f);
            if (comboCount > 1) s += (comboCount - 1) * comboBonus;
            if (isKnockdown) s += kdScore;
            if (nearBuzzer) s += buzzer;
            return s;
        }

        /// <summary>Inserts a candidate moment into the Top-N list, merging overlapping windows.</summary>
        public void RecordCandidate(HighlightMoment moment)
        {
            for (int i = 0; i < _topMoments.Count; i++)
            {
                if (Mathf.Abs(_topMoments[i].boutTime - moment.boutTime) < 3.5f)
                {
                    if (moment.dramaScore > _topMoments[i].dramaScore)
                        _topMoments[i] = moment;
                    SortAndTrim();
                    return;
                }
            }
            _topMoments.Add(moment);
            SortAndTrim();
        }

        void SortAndTrim()
        {
            _topMoments.Sort((a, b) => b.dramaScore.CompareTo(a.dramaScore));
            while (_topMoments.Count > maxHighlights)
                _topMoments.RemoveAt(_topMoments.Count - 1);
        }

        void Update()
        {
            if (!MjReplay.Playing || replayAngles.Length == 0)
            {
                _replayAngleTimer = 0f;
                _replayAngleIdx = 0;
                return;
            }

            _replayAngleTimer += Time.unscaledDeltaTime;
            if (_replayAngleTimer >= angleSwitchInterval)
            {
                _replayAngleTimer = 0f;
                _replayAngleIdx = (_replayAngleIdx + 1) % replayAngles.Length;
            }
        }
    }
}
