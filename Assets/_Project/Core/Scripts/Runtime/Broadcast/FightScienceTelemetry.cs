using System;
using UnityEngine;
using PoBox.Sim;

namespace PoBox.Broadcast
{
    /// <summary>Biomechanical snapshot calculated for a single landed punch.</summary>
    [Serializable]
    public struct FightScienceReading
    {
        public string attackerName;
        public string victimName;
        public PartKind zone;
        public PunchType punch;
        public float gloveSpeedKmh;
        public float peakForceNewtons;
        public float kineticEnergyJoules;
        public float headAccelG;
        public float hic15Proxy;
        public float timeSeconds;

        public string SummaryLine =>
            $"{attackerName} {punch.ToString().ToUpperInvariant()} · {gloveSpeedKmh:0} km/h · {peakForceNewtons:0} N" +
            (zone == PartKind.Head ? $" · {headAccelG:0} G" : $" · {kineticEnergyJoules:0} J");
    }

    /// <summary>
    /// Real-time biomechanical "Fight Science" telemetry analyzer. Converts MuJoCo contact impulses
    /// and glove speeds from <see cref="SimBus.Hit"/> into physical broadcast metrics (punch speed
    /// km/h, estimated peak force N, kinetic energy J, head linear acceleration G, and a HIC-15
    /// concussion-load proxy) without altering physics or requiring policy retraining.
    /// </summary>
    public class FightScienceTelemetry : MonoBehaviour
    {
        public static FightScienceTelemetry Instance { get; private set; }

        [Header("Biomechanical constants")]
        [Tooltip("Effective contact duration of a gloved punch, seconds (used to estimate peak force from impulse).")]
        [SerializeField] float contactDurationSeconds = 0.015f;
        [Tooltip("Effective striking mass (glove + forearm + coupled shoulder share), kg.")]
        [SerializeField] float effectiveArmMassKg = 3.2f;
        [Tooltip("Nominal adult head mass for linear G and HIC-15 estimation, kg.")]
        [SerializeField] float nominalHeadMassKg = 4.6f;
        [Tooltip("Minimum clean impulse (N s) required to trigger a broadcast Fight Science callout.")]
        [SerializeField] float highlightImpulse = 9.5f;

        public static event Action<FightScienceReading> OnHighlightReading;

        public FightScienceReading LastReading { get; private set; }
        public FightScienceReading HardestBoutReading { get; private set; }
        public float CumulativeHeadLoadRed { get; private set; }
        public float CumulativeHeadLoadBlue { get; private set; }

        void Awake() => Instance = this;

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetEvents() => OnHighlightReading = null;

        void OnEnable()
        {
            SimBus.Hit += OnHit;
            SimBus.PhaseChanged += OnPhaseChanged;
        }

        void OnDisable()
        {
            SimBus.Hit -= OnHit;
            SimBus.PhaseChanged -= OnPhaseChanged;
        }

        void OnPhaseChanged(BoutPhase from, BoutPhase to)
        {
            if (to == BoutPhase.WalkOn || (to == BoutPhase.Intro && Bout.Clock <= 0f)) ResetBout();
        }

        public void ResetBout()
        {
            LastReading = default;
            HardestBoutReading = default;
            CumulativeHeadLoadRed = 0f;
            CumulativeHeadLoadBlue = 0f;
        }

        void OnHit(HitEvent e)
        {
            if (!e.clean || e.impulse <= 0.5f) return;
            float headMass = e.victim != null ? Mathf.Clamp(e.victim.totalMass * 0.068f, 3.2f, 6.0f) : nominalHeadMassKg;
            float armMass = e.attacker != null ? Mathf.Clamp(e.attacker.totalMass * 0.045f, 2.0f, 4.8f) : effectiveArmMassKg;
            FightScienceReading reading = Compute(
                e.attacker != null ? e.attacker.displayName : "RED",
                e.victim != null ? e.victim.displayName : "BLUE",
                e.zone,
                e.punch,
                e.impulse,
                e.gloveSpeed,
                e.time,
                contactDurationSeconds,
                armMass,
                headMass);

            LastReading = reading;
            if (reading.peakForceNewtons > HardestBoutReading.peakForceNewtons)
                HardestBoutReading = reading;

            if (e.zone == PartKind.Head && e.victim != null)
            {
                if (e.victim.corner == 0) CumulativeHeadLoadRed += reading.hic15Proxy;
                else CumulativeHeadLoadBlue += reading.hic15Proxy;
            }

            if (e.impulse >= highlightImpulse)
                OnHighlightReading?.Invoke(reading);
        }

        /// <summary>Pure physics formula computing peak force, energy, head G, and HIC-15 proxy.</summary>
        public static FightScienceReading Compute(
            string attacker,
            string victim,
            PartKind zone,
            PunchType punch,
            float impulseNs,
            float gloveSpeedMs,
            float timeSeconds,
            float contactSec = 0.015f,
            float armMassKg = 3.2f,
            float headMassKg = 4.6f)
        {
            float dt = Mathf.Max(0.005f, contactSec);
            // Half-sine pulse peak force is (pi / 2) * (J / dt).
            float peakForce = (Mathf.PI * 0.5f) * (impulseNs / dt);
            float avgForce = impulseNs / dt;
            float energyJ = 0.5f * armMassKg * gloveSpeedMs * gloveSpeedMs;

            float headG = 0f;
            float hic15 = 0f;
            if (zone == PartKind.Head)
            {
                float avgAccelMs2 = avgForce / Mathf.Max(1f, headMassKg);
                float avgG = avgAccelMs2 / 9.81f;
                headG = (peakForce / Mathf.Max(1f, headMassKg)) / 9.81f;
                // Standard HIC-15 formulation over the contact window: dt * (a_avg_G)^2.5.
                hic15 = dt * Mathf.Pow(Mathf.Max(0f, avgG), 2.5f);
            }

            return new FightScienceReading
            {
                attackerName = attacker,
                victimName = victim,
                zone = zone,
                punch = punch,
                gloveSpeedKmh = gloveSpeedMs * 3.6f,
                peakForceNewtons = peakForce,
                kineticEnergyJoules = energyJ,
                headAccelG = headG,
                hic15Proxy = hic15,
                timeSeconds = timeSeconds,
            };
        }
    }
}
