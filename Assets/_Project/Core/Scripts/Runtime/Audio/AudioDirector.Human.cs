using System.Collections.Generic;
using UnityEngine;
using PoBox.Sim;

namespace PoBox.Audio
{
    /// <summary>
    /// The human-realism pass (2026-12-10). The rules are in <see cref="HumanVoice"/>; this applies them:
    ///
    ///  1. Each boxer's voice from its body (<see cref="ProfileOf"/>), its lungs too (<see cref="BreathAndWhooshSynth"/>).
    ///  2. A head shot's cry comes 60-150 ms after the contact, not on it; out on its feet, often none.
    ///  3. Breath locked to punching: each punch's breath out is owed, paid with a big breath in when the combo stops;
    ///     in the corner the breathing slows as the boxer gets it back.
    ///  4. Wear: as a boxer is hurt and the bout goes on, its voice is rendered again, duller, breathier, creakier and
    ///     nasal after face damage, a cell a frame in the background (<see cref="VoiceMatrix.WarmCell5"/>).
    ///  5. Lombard: against a loud hall, louder, higher and a level harder (<see cref="Say"/>, <see cref="Play"/>).
    ///  6. Habits: snorts, guard clicks and lip smacks in the lulls, a cough after a body shot, a spit in the corner,
    ///     each boxer its own rates; how talkative it is scales its taunts.
    ///  7. Impact: a sub thump under body shots and heavy ones, the slap brighter the harder, no variant twice running.
    ///  8. Clinch and feet: a body-on-body thud as they come together, a soft shuffle on small steps.
    ///  9. Mix: every landed punch pumps the crowd down a little; the voices as a ringside or a room microphone hears them.
    /// 10. Crowd: it reacts a beat late (it has to see it), rumbles as a hurt boxer is trapped, favours the home corner,
    ///     boos the visitor's big moments now and then, and chants a boxer's name.
    /// </summary>
    public partial class AudioDirector
    {
        [Header("Human realism (2026-12-10)")]
        [Tooltip("Each boxer's voice moved for its own height (formants) and mass (pitch).")]
        public bool bodyVoices = true;
        [Tooltip("A head shot's cry comes a reaction time after the contact (60-150 ms), not with it.")]
        public bool reactionDelay = true;
        [Tooltip("Breath locked to punching: a combo's breath is paid back with a big breath in when it stops.")]
        public bool airDebt = true;
        [Tooltip("The voice wears as the boxer is hurt and the bout goes on.")]
        public bool voiceWear = true;
        [Tooltip("Louder, higher, harder against a loud hall.")]
        public bool lombard = true;
        [Tooltip("Snorts, guard clicks, lip smacks, coughs and spits.")]
        public bool habits = true;
        [Range(0f, 1f)] public float habitVolume = 0.3f;
        [Tooltip("The sub layer under body shots and heavy head shots.")]
        [Range(0f, 1f)] public float thumpVolume = 0.6f;
        [Tooltip("How far every landed punch pumps the crowd down, dB at its hardest.")]
        public float pumpDb = 3f;
        [Tooltip("The home corner: 0 red, 1 blue, -1 a neutral hall.")]
        [Range(-1, 1)] public int homeCorner = 0;
        [Tooltip("The crowd chants a boxer's name now and then.")]
        public bool chants = true;
        [Range(0f, 1f)] public float chantVolume = 0.5f;
        public float chantCooldown = 25f;
        [Tooltip("How far the bed lifts as a hurt boxer is trapped, as a share between quiet and loud.")]
        [Range(0f, 1f)] public float anticipationLift = 0.25f;

        /// <summary>The director in the scene (the breath synth asks it for voices and tiredness).</summary>
        public static AudioDirector Current { get; private set; }

        readonly Dictionary<Fighter, HumanVoice.AirDebt> _debt = new Dictionary<Fighter, HumanVoice.AirDebt>();
        readonly Dictionary<Fighter, int> _wearTier = new Dictionary<Fighter, int>();
        readonly Dictionary<(Fighter, int), VoiceProfile> _worn = new Dictionary<(Fighter, int), VoiceProfile>();
        readonly Queue<(Fighter f, int tier, Emotion5 e, int level)> _warmQueue = new Queue<(Fighter, int, Emotion5, int)>();
        readonly Dictionary<Fighter, float> _active = new Dictionary<Fighter, float>(), _breakTired = new Dictionary<Fighter, float>();
        readonly Dictionary<string, HumanVoice.Habits> _habits = new Dictionary<string, HumanVoice.Habits>();
        readonly Dictionary<string, AudioClip[][]>[] _habitTakes =
        {
            new Dictionary<string, AudioClip[][]>(), new Dictionary<string, AudioClip[][]>(), new Dictionary<string, AudioClip[][]>(),
            new Dictionary<string, AudioClip[][]>(), new Dictionary<string, AudioClip[][]>(),
        };
        readonly Dictionary<string, AudioClip> _chants = new Dictionary<string, AudioClip>();
        readonly List<(float at, Fighter f, AudioClip clip, float volume, int level)> _laterClips = new List<(float, Fighter, AudioClip, float, int)>();
        readonly List<(float at, AudioClip clip, float volume)> _crowdLater = new List<(float, AudioClip, float)>();
        readonly List<Fighter> _keys = new List<Fighter>();
        float _pump, _anticipation, _lastAnticipate = -99f, _lastChant = -99f, _breakAt, _wearLook, _lastShuffle;
        bool _clinchWas;

        // ------------------------------------------------------------ for the breath synth

        /// <summary>
        /// How spent a boxer's breathing sounds: its <see cref="Tiredness"/>, raised by the air its last combo owes;
        /// in the corner between rounds, what it was at the bell, coming back over the minute.
        /// </summary>
        public static float BreathTiredness(Fighter f) => Current != null ? Current.BreathTiredFor(f) : Tiredness(f);

        float BreathTiredFor(Fighter f)
        {
            Bout b = bout != null ? bout : Bout.Instance;
            if (b != null && b.Phase == BoutPhase.RoundBreak && _breakTired.TryGetValue(f, out float atBell))
                return HumanVoice.Recovered(atBell, Time.time - _breakAt);
            float t = Tiredness(f);
            if (airDebt && _debt.TryGetValue(f, out HumanVoice.AirDebt d)) t = Mathf.Min(1f, t + 0.3f * d.debt);
            return t;
        }

        // ------------------------------------------------------------ voices

        /// <summary>How loud the hall is now, 0..1: the bed between quiet and loud, or the roar if it is over that.</summary>
        float HallLoudness()
        {
            float bed = Mathf.InverseLerp(crowdQuiet, crowdLoud, _bedLevel);
            CrowdExcitement c = CrowdNow;
            return c != null ? Mathf.Max(bed, Mathf.Clamp01(c.Roar)) : bed;
        }

        int WearTierOf(Fighter f) => voiceWear && f != null && _wearTier.TryGetValue(f, out int t) ? t : 0;

        /// <summary>A boxer's voice at a wear tier, fixed when it reached it (its face share then).</summary>
        VoiceProfile WornProfile(Fighter f, int tier)
        {
            if (!_worn.TryGetValue((f, tier), out VoiceProfile v))
                _worn[(f, tier)] = v = HumanVoice.Worn(ProfileOf(f), tier, FaceShare(f));
            return v;
        }

        static float FaceShare(Fighter f)
        {
            float head = f.taken[Fighter.ZoneHead], all = head + f.taken[Fighter.ZoneChest] + f.taken[Fighter.ZoneBelly];
            return all > 1e-3f ? head / all : 0f;
        }

        /// <summary>Every half second: a boxer whose wear has reached a new tier has its 5x5 cells queued to be made again, worn.</summary>
        void Wear()
        {
            if (!voiceWear || Time.unscaledTime < _wearLook) return;
            _wearLook = Time.unscaledTime + 0.5f;
            Bout b = bout != null ? bout : Bout.Instance;
            if (b == null || (b.Phase != BoutPhase.Fight && b.Phase != BoutPhase.Count && b.Phase != BoutPhase.RoundBreak)) return;
            float through = WetnessAt(b.Round, b.rounds, b.RoundTimeLeft, b.roundSeconds, new Vector2(0f, 1f));
            foreach (Fighter f in _all)
            {
                if (f == null || !f.isActiveAndEnabled) continue;
                int tier = HumanVoice.Tier(HumanVoice.Wear(f.Hurt01, through, Tiredness(f)));
                _wearTier.TryGetValue(f, out int now);
                if (tier <= now) continue;          // a voice does not come back mid-bout
                _wearTier[f] = tier;
                WornProfile(f, tier);
                foreach (Emotion5 e in (Emotion5[])System.Enum.GetValues(typeof(Emotion5)))
                    for (int level = 1; level <= VoiceMatrix.Levels; level++) _warmQueue.Enqueue((f, tier, e, level));
            }
        }

        /// <summary>A head shot's cry, a reaction time after the contact; out on its feet, often nothing.</summary>
        void HurtLater(Fighter victim, float k)
        {
            float volume = Mathf.Lerp(0.35f, painVolume, k);
            if (!reactionDelay)
            {
                Play(victim, Emotion5.Hurt, VoiceMatrix.Level(k), volume, 0.25f, true);
                return;
            }
            float daze = victim.Daze01;
            if (Random.value < HumanVoice.SilentShare(daze)) return;
            Later(HumanVoice.ReactionDelay(k, daze, Random.value), victim, Emotion5.Hurt, VoiceMatrix.Level(k), volume);
        }

        /// <summary>A take of a habit's sound in a boxer's voice (two takes, made the first time; WarmHuman makes them before the bell).</summary>
        AudioClip HabitTake(Fighter f, HumanVoice.Habit h)
        {
            AudioClip[][] bank = Takes(_habitTakes[(int)h], f, 1, 2, Emotion.Taunt,
                (v, k, rng) => { float[] d = VoiceSynth.Habit(v, h, rng, out VisemeTrack m); return (d, m); }, 1000 + 37 * (int)h);
            return bank != null ? bank[0][Random.Range(0, bank[0].Length)] : null;
        }

        HumanVoice.Habits HabitsOf(Fighter f)
        {
            string name = Base(f);
            if (!_habits.TryGetValue(name, out HumanVoice.Habits h)) _habits[name] = h = HumanVoice.Habits.For(name);
            return h;
        }

        /// <summary>How talkative a boxer is: its taunts' chance is scaled by it.</summary>
        float Chatty(Fighter f) => habits && f != null ? HabitsOf(f).chatty : 1f;

        void LaterClip(float delay, Fighter f, AudioClip clip, float volume, int level)
        {
            if (clip != null) _laterClips.Add((Time.time + delay, f, clip, volume, level));
        }

        // ------------------------------------------------------------ the crowd

        AudioClip ChantOf(Fighter f)
        {
            string name = Base(f);
            if (_chants.TryGetValue(name, out AudioClip clip)) return clip;
            float[] data = VoiceSynth.Chant(name, 18, VoiceSynth.Seed(name, Emotion5.Celebrate, 9, 9));
            clip = AudioClip.Create($"Chant {name}", data.Length, 1, VoiceSynth.Rate, false);
            clip.SetData(data, 0);
            _chants[name] = clip;
            return clip;
        }

        void CrowdLater(float delay, AudioClip clip, float volume)
        {
            if (clip != null && volume > 0.01f) _crowdLater.Add((Time.unscaledTime + delay, clip, volume));
        }

        /// <summary>The crowd chants <paramref name="f"/>'s name, louder for the home corner.</summary>
        void Chant(Fighter f, float delay)
        {
            if (!chants || f == null || Time.unscaledTime - _lastChant < chantCooldown) return;
            _lastChant = Time.unscaledTime;
            CrowdLater(delay, ChantOf(f), chantVolume * Mathf.Min(1.2f, HumanVoice.HomeBias(f.corner, homeCorner)));
        }

        // ------------------------------------------------------------ events (called from the director's handlers)

        /// <summary>A punch thrown: its breath is owed, and the thrower is busy.</summary>
        void HumanPunch(Fighter f)
        {
            if (f == null) return;
            _active[f] = Time.unscaledTime;
            if (!airDebt) return;
            _debt.TryGetValue(f, out HumanVoice.AirDebt d);
            d.Punch();
            _debt[f] = d;
        }

        /// <summary>A clean hit's human side: the sub thump, the pump, a cough, the crowd's lag and bias, a chant.</summary>
        void HumanHit(HitEvent e, ContactKind kind, float k, float surprise)
        {
            float now = Time.unscaledTime;
            if (e.victim != null) _active[e.victim] = now;
            if (e.attacker != null) _active[e.attacker] = now;
            // 7. Under a body shot (and a heavy head shot), the layer you feel: the chest pushed in.
            bool trunk = ContactZones.IsTrunk(kind);
            float thump = trunk ? k : 0.6f * Mathf.InverseLerp(0.55f, 1f, k);
            if (synth && ImpactSynth.Thump != null && thump > 0.05f)
                PlayAt(ImpactSynth.Pick(ImpactSynth.Thump, k), e.point, thumpVolume * Mathf.Pow(thump, 1.3f), Random.Range(0.95f, 1.05f));
            // 9. Every landed punch pumps the crowd down a little.
            _pump = Mathf.Max(_pump, HumanVoice.Pump(k));
            // 6. A body shot that lands well brings a cough up a second later, if the boxer is one that coughs.
            if (habits && trunk && e.victim != null && k > 0.35f && Random.value < HabitsOf(e.victim).cough)
                LaterClip(Random.Range(0.9f, 1.6f), e.victim, HabitTake(e.victim, HumanVoice.Habit.Cough), habitVolume * 1.5f, 2);
            // 10. A big one from the visitor draws boos as well as the gasp; from the home corner, the name.
            if (e.attacker != null && surprise > 0.6f && homeCorner >= 0 && e.attacker.corner != homeCorner && Random.value < 0.3f && ImpactSynth.CrowdBoo != null)
                CrowdLater(HumanVoice.CrowdLag(Random.value) + 0.7f, ImpactSynth.CrowdBoo, 0.3f);
            if (e.attacker != null && surprise > 0.4f && Random.value < 0.35f * HumanVoice.HomeBias(e.attacker.corner, homeCorner))
                Chant(e.attacker, HumanVoice.CrowdLag(Random.value) + 1.2f);
        }

        void OnGotUp(Fighter f)
        {
            if (f == null) return;
            // Up off the canvas: a groan with the effort, then the air it owes.
            if (Random.value < 0.75f) Later(0.15f, f, Emotion5.Hurt, 3, groanVolume * 0.6f);
            if (airDebt)
            {
                var d = new HumanVoice.AirDebt { debt = 1.1f };
                _debt[f] = d;
            }
            if (homeCorner >= 0 && f.corner == homeCorner) CrowdLater(0.3f, crowdSwell, 0.5f);
        }

        void HumanPhase(BoutPhase from, BoutPhase to)
        {
            float now = Time.time;
            if (to == BoutPhase.RoundBreak)
            {
                // The corner: breathing it back; a spit into the bucket; the crowd may chant the one on top.
                _breakAt = now;
                Fighter leader = null;
                foreach (Fighter f in _all)
                {
                    if (f == null || !f.isActiveAndEnabled) continue;
                    _breakTired[f] = BreathTiredFor(f);
                    _debt.Remove(f);
                    if (habits && Random.value < HabitsOf(f).spit) LaterClip(Random.Range(2.5f, 6f), f, HabitTake(f, HumanVoice.Habit.Spit), habitVolume * 1.3f, 1);
                    if (leader == null || f.stats.landed > leader.stats.landed || (homeCorner >= 0 && f.corner == homeCorner && f.stats.landed >= leader.stats.landed)) leader = f;
                }
                if (Random.value < 0.5f) Chant(leader, 1.5f);
            }
            else if (to == BoutPhase.Fight && from == BoutPhase.Intro)
            {
                // The guard pushed back in for the next round.
                Bout b = bout != null ? bout : Bout.Instance;
                if (habits && b != null && b.Round > 1)
                    foreach (Fighter f in _all)
                        if (f != null && f.isActiveAndEnabled && Random.value < 0.6f)
                            LaterClip(Random.Range(0.2f, 0.9f), f, HabitTake(f, HumanVoice.Habit.GuardClick), habitVolume * 0.8f, 1);
            }
            else if (to == BoutPhase.WalkOn)
            {
                _debt.Clear();
                _wearTier.Clear();
                _worn.Clear();
                _warmQueue.Clear();
                _breakTired.Clear();
                _laterClips.Clear();
                _crowdLater.Clear();
                _active.Clear();
                _anticipation = 0f;
                _pump = 0f;
            }
        }

        /// <summary>8. Chest to chest arriving fast: the two bodies' thud, as they come together, not while they lean.</summary>
        void ClinchEntry(bool close, float rel, Vector3 mid)
        {
            bool came = close && !_clinchWas;
            _clinchWas = close;
            if (!came || rel < 0.7f || !synth) return;
            float k = Mathf.InverseLerp(0.7f, 3f, rel);
            if (ImpactSynth.Thump != null) PlayAt(ImpactSynth.Pick(ImpactSynth.Thump, k * 0.6f), mid, clinchVolume * Mathf.Lerp(0.5f, 1.2f, k), Random.Range(1f, 1.1f));
            if (ImpactSynth.LiveOn && ImpactSynth.Live(ContactKind.Torso, new ContactSynth.Params(Mathf.Lerp(0.1f, 0.4f, k), 0.2f, Mathf.Clamp01(Wetness() * 1.2f), 1.2f), out AudioClip clip, out float vol))
                PlayAt(clip, mid, vol * clinchVolume, 1f);
        }

        /// <summary>8. A small step, too slow for a footstep: the sole brushing the canvas.</summary>
        void Shuffle(Vector3 point, float speed)
        {
            if (!synth || ImpactSynth.Step == null || speed < 0.18f || Time.unscaledTime - _lastShuffle < 0.12f) return;
            _lastShuffle = Time.unscaledTime;
            float k = Mathf.InverseLerp(0.18f, 0.5f, speed);
            PlayAt(ImpactSynth.Pick(ImpactSynth.Step, 0f), point, Mathf.Lerp(0.03f, 0.09f, k), Random.Range(1.25f, 1.45f));
        }

        // ------------------------------------------------------------ per frame

        /// <summary>Once a frame: owed breaths, wear, habits, the queued sounds, the crowd's anticipation.</summary>
        void Human(float dt)
        {
            float now = Time.time, unow = Time.unscaledTime;
            _pump = Mathf.MoveTowards(_pump, 0f, dt * 5f);
            Bout b = bout != null ? bout : Bout.Instance;
            bool fight = b != null && b.Phase == BoutPhase.Fight;

            // 3. A combo stopped: the air it owes, pulled back in one breath.
            if (airDebt && _debt.Count > 0)
            {
                _keys.Clear();
                _keys.AddRange(_debt.Keys);
                foreach (Fighter f in _keys)
                {
                    HumanVoice.AirDebt d = _debt[f];
                    float size = d.Step(dt);
                    _debt[f] = d;
                    if (size <= 0f || f == null || !f.isActiveAndEnabled || f.IsDown) continue;
                    // Where the breath is not rendered (a browser), a panting take for a big one.
                    if (!BreathAndWhooshSynth.Recover(f, size) && size > 0.5f) Voice(f, Emotion.Pant, pantVolume * size * 0.6f, 0.3f);
                }
            }

            // 4. Wear, and one worn cell made a frame.
            Wear();
            if (_warmQueue.Count > 0)
            {
                var c = _warmQueue.Dequeue();
                if (c.f != null) matrix.WarmCell5(Base(c.f), c.e, c.level, WornProfile(c.f, c.tier), c.tier);
            }

            // 6. Habits in the lulls.
            if (habits && fight)
                foreach (Fighter f in _all)
                {
                    if (f == null || !f.isActiveAndEnabled || f.IsDown) continue;
                    if (!_active.TryGetValue(f, out float last)) { _active[f] = unow; continue; }
                    if (unow - last < 1.6f) continue;
                    HumanVoice.Habits h = HabitsOf(f);
                    for (int i = 0; i < 3; i++)
                    {
                        var kind = (HumanVoice.Habit)i;
                        if (Random.value >= h.PerMinute(kind) / 60f * dt) continue;
                        Say(f, HabitTake(f, kind), 1, habitVolume * (kind == HumanVoice.Habit.GuardClick ? 0.7f : 1f), 0.3f, false);
                        _active[f] = unow - 0.8f;
                        break;
                    }
                }

            for (int i = _laterClips.Count - 1; i >= 0; i--)
            {
                if (now < _laterClips[i].at) continue;
                var v = _laterClips[i];
                _laterClips.RemoveAt(i);
                if (v.f != null && v.f.isActiveAndEnabled && !v.f.IsDown) Say(v.f, v.clip, v.level, v.volume, 0.3f, false);
            }
            for (int i = _crowdLater.Count - 1; i >= 0; i--)
            {
                if (unow < _crowdLater[i].at) continue;
                var v = _crowdLater[i];
                _crowdLater.RemoveAt(i);
                PlayCrowd(v.clip, v.volume);
            }

            // 10. A hurt boxer trapped: the hall rumbles before the punch that might end it.
            float danger = 0f;
            Fighter trapped = null;
            if (fight)
                foreach (Fighter f in _all)
                {
                    if (f == null || !f.isActiveAndEnabled || f.IsDown) continue;
                    float d = f.Daze01 * (f.OnTheRopes ? 1f : 0.55f);
                    if (d > danger) { danger = d; trapped = f; }
                }
            _anticipation = Mathf.MoveTowards(_anticipation, danger, dt * (danger > _anticipation ? 1.5f : 0.5f));
            if (danger > 0.6f && unow - _lastAnticipate > 8f && synth && ImpactSynth.CrowdOoh != null)
            {
                _lastAnticipate = unow;
                float bias = trapped != null && trapped.opponent != null ? HumanVoice.HomeBias(trapped.opponent.corner, homeCorner) : 1f;
                CrowdLater(0.1f, ImpactSynth.CrowdOoh, Mathf.Lerp(0.3f, 0.6f, danger) * Mathf.Min(1.2f, bias));
            }
        }

        /// <summary>Before the bell: each boxer's habit takes and the two corners' chants.</summary>
        void WarmHuman()
        {
            foreach (Fighter f in _all)
            {
                if (f == null) continue;
                if (habits) for (int h = 0; h < 5; h++) HabitTake(f, (HumanVoice.Habit)h);
            }
            Bout b = bout != null ? bout : Bout.Instance;
            if (chants && b != null)
            {
                if (b.red != null) ChantOf(b.red);
                if (b.blue != null) ChantOf(b.blue);
            }
        }
    }
}
