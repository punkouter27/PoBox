using UnityEngine;
using UnityEngine.Audio;
using PoBox.Broadcast;
using PoBox.Fx;
using PoBox.Mj;
using PoBox.Sim;

namespace PoBox.Audio
{
    /// <summary>
    /// The sound of the fight, placed where it happens, on three buses: hits, crowd and ring.
    ///
    /// A punch is built from layers, each a 3D one-shot at the contact point and each set from what was
    /// measured. The slap of leather is always there, louder with the impulse and pitched up with the speed
    /// the glove arrived at. Under it, from about 6 N s, the thud of the body that took it, which grows
    /// faster than the slap and is pitched down as it gets heavier, so a hard shot is lower and longer and
    /// not just louder. A punch stopped on the gloves has a duller slap and no thud. And a punch harder than
    /// these two usually land draws a gasp from the crowd, a fraction of a second after it.
    ///
    /// A boot dragged or turned on the canvas scrapes: a loop of noise at each boxer's feet, made here, whose
    /// level and pitch follow how fast MuJoCo has the planted foot sliding. A planted foot turned fast (a pivot,
    /// MjRing.FootSpin) squeaks as well: a short rubbery chirp, made here, louder and higher the faster the turn.
    ///
    /// The air a glove moves is heard all the way through a punch, landed or missed: a loop of breathy noise at
    /// each glove, silent under <see cref="whooshSpeed"/>.x and full at .y, rising in pitch with the speed
    /// MuJoCo measures (MjRing.GloveVelocity). Pitch from the speed, not from Doppler, which a cut would jump.
    ///
    /// A punch stopped on the gloves is a leather pop at the gloves, with a crack over it that comes up with
    /// the speed it was coming at. The ropes creak as they are drawn (<see cref="RopeFlex"/>, which bows them
    /// from MuJoCo's rope load, every boxer's): louder and higher the further out the most bowed one is, from
    /// where it is. A boxer that arrives on them hard twangs them.
    ///
    /// The crowd is heard from round the hall: half of the bed as one diffuse layer, the other half from eight
    /// sections on a circle round the ring (3D, the same loop at eight places in it), so it stays where it is
    /// when the camera cuts. The sections behind the corner that just scored (ArenaMood.Side) come up, the other
    /// half goes back a little. The crowd is a looping bed whose level rides the excitement reading, with a swell laid over it on a
    /// big moment and a groan on a knockdown. So that a heavy punch is heard through it, the crowd bus is
    /// ducked for the quarter second the punch lasts and comes back over the next half.
    ///
    /// The mix follows the camera: a close shot brings the gloves and the breathing up and the crowd back, a
    /// wide one the reverse, crossfaded over a third of a second after the cut. When the boxer on camera is
    /// rocked the whole mix is muffled and a heartbeat comes in, both draining with the daze. The phone's
    /// voice (<see cref="SpeechCommentary"/>) ducks the crowd while it talks, and so does the bell as it rings.
    ///
    /// The one-shots are 3D with a linear fall-off from 3 m to 30 m (the camera is never further than that, so
    /// nothing drops out, and a close shot is louder than a wide one) and no Doppler: a cut would jump the
    /// pitch. The hall's reverb is an AudioReverbZone over the ring (PoBox/Do All/Graphics), Unity's own;
    /// Steam Audio and the like are native plugins that each need their Android build checked, for little a
    /// small ring would gain.
    ///
    /// The buses are groups of an AudioMixer when there is one (Assets/_Project/Environments/Audio/PoBox.mixer, where their levels
    /// can be set by hand), and otherwise plain gains here. <see cref="AudioMeter"/> on the listener
    /// measures and limits the sum.
    /// </summary>
    public partial class AudioDirector : MonoBehaviour
    {
        public Bout bout;
        public AudioListener listener;

        [Header("Hits")]
        [Tooltip("The slap of a glove: a clean punch.")]
        public AudioClip[] punchLight = new AudioClip[0];
        [Tooltip("The slap of a hard one.")]
        public AudioClip[] punchHeavy = new AudioClip[0];
        [Tooltip("A punch stopped on the gloves or arms.")]
        public AudioClip[] punchBlocked = new AudioClip[0];
        [Tooltip("The thud of the body that took it, laid under the slap.")]
        public AudioClip[] bodyThud = new AudioClip[0];
        [Tooltip("A glove faster than the first, m/s, is heard moving the air; at the second it is as loud as it gets.")]
        public Vector2 whooshSpeed = new Vector2(3.5f, 9f);
        [Range(0f, 1f)] public float whooshVolume = 0.35f;
        [Tooltip("A planted foot turning faster than this, rad/s, squeaks (louder up to three times it).")]
        public float squeakSpin = 4f;
        [Range(0f, 1f)] public float squeakVolume = 0.35f;
        public AudioClip bodyFall;
        public AudioClip[] footsteps = new AudioClip[0];
        [Tooltip("A planted foot sliding faster than the first, m/s, is heard; at the second it is as loud as it gets.")]
        public Vector2 scrapeSpeed = new Vector2(0.12f, 1.2f);
        [Range(0f, 1f)] public float scrapeVolume = 0.3f;
        [Tooltip("Impulse at which the heavy samples take over, N s.")]
        public float heavyImpulse = 14f;
        [Tooltip("Impulse at which the thud comes in under the slap, N s.")]
        public float thudImpulse = 6f;

        [Header("Synthesised (ImpactSynth, 2026-10-31)")]
        [Tooltip("Punches, blocks, falls, steps and the bell made from what makes them; the clips above stay as a quieter top layer.")]
        public bool synth = true;
        [Range(0f, 1f)] public float clipLayer = 0.55f;

        [Header("Ring")]
        public AudioClip bell;
        public AudioClip countBeep;
        public AudioClip sting;

        [Header("Crowd")]
        public AudioClip crowdBed;
        public AudioClip crowdSwell;
        public AudioClip crowdGroan;
        public AudioClip crowdApplause;
        [Tooltip("The short intake of breath when a punch lands harder than usual.")]
        public AudioClip crowdGasp;
        [Range(0f, 1f)] public float crowdQuiet = 0.22f;
        [Range(0f, 1f)] public float crowdLoud = 0.85f;
        [Tooltip("The eight sections' circle round the ring: radius and height, metres.")]
        public float sectionRadius = 9f, sectionHeight = 3f;
        [Tooltip("How far the scorer's half comes up (and the other half goes back by half of it), as a share of its level.")]
        [Range(0f, 1f)] public float sectionLean = 0.6f;

        [Header("Ropes")]
        [Tooltip("A rope bowed out further than the first, metres (RopeFlex.Strain), creaks; at the second it is as loud as it gets.")]
        public Vector2 ropeBow = new Vector2(0.015f, 0.1f);
        [Tooltip("Arriving on the ropes harder than this, N, twangs them.")]
        public float ropeTwang = 600f;
        [Range(0f, 1f)] public float ropeVolume = 0.35f;

        [Header("Rocked")]
        [Tooltip("Where the low-pass is when the boxer on camera is as dazed as it gets, Hz.")]
        public float rockedCutoff = 900f;
        [Range(0f, 1f)] public float heartbeatVolume = 0.7f;

        [Header("Perspective")]
        [Tooltip("A breathing loop, heard on the close shots (Assets/_Project/Environments/Audio/Real/A_breath.wav).")]
        public AudioClip breath;
        [Range(0f, 1f)] public float breathVolume = 0.25f;
        [Tooltip("On a close shot the hits come up and the crowd goes back by these, dB; on a wide shot the reverse, by half.")]
        public float closeHitsDb = 3f, closeCrowdDb = 6f;
        [Tooltip("How far the crowd is pulled down under the spoken commentary, dB.")]
        public float speechDuckDb = 6f;
        [Tooltip("How far the crowd is pulled down while the bell rings, dB.")]
        public float bellDuckDb = 8f;

        /// <summary>One register of the boxers' voices: takes of each sound (Assets/_Project/Environments/Audio/Synth/A_voice_*.wav).</summary>
        [System.Serializable]
        public class VoiceSet
        {
            public AudioClip[] exhale = new AudioClip[0], effort = new AudioClip[0], pain = new AudioClip[0], groan = new AudioClip[0], pant = new AudioClip[0];
        }

        [Header("Voices (PoBox/Audio/Write Voice WAVs)")]
        [Tooltip("A man's voice and a woman's.")]
        public VoiceSet lowVoice = new VoiceSet(), highVoice = new VoiceSet();
        [Tooltip("The share of punches thrown with a sharp breath out, as boxers breathe on their punches.")]
        [Range(0f, 1f)] public float exhaleChance = 0.85f;
        [Tooltip("The share of hooks, uppercuts and body shots (the punches thrown from the legs) with a grunt as well.")]
        [Range(0f, 1f)] public float effortChance = 0.35f;
        [Range(0f, 1f)] public float exhaleVolume = 0.3f, effortVolume = 0.45f, painVolume = 0.85f, groanVolume = 0.7f, pantVolume = 0.5f;
        [Tooltip("Boxers with a woman's voice, by the name on the scoreboard.")]
        public string[] highVoices = { "KIM", "GRANDMA" };
        [Tooltip("How tired (0 to 1: spent, out of breath or dazed) a boxer has to be before it is heard breathing.")]
        [Range(0f, 1f)] public float tiredFrom = 0.3f;
        [Tooltip("Seconds a boxer down is heard groaning before it goes quiet.")]
        public float groanSeconds = 10f;

        [Header("Mix")]
        [Tooltip("Groups Hits, Crowd and Ring, each with its volume exposed (HitsVolume, CrowdVolume, RingVolume). Empty: the gains below are used.")]
        public AudioMixer mixer;
        [Range(0f, 1f)] public float master = 0.9f;
        [Range(0f, 1.5f)] public float hitsGain = 0.45f, crowdGain = 0.55f, ringGain = 0.6f;
        [Tooltip("How far the crowd is pulled down under a heavy punch, dB.")]
        public float duckDb = 7f;
        public int voices = 14;

        [Header("Hall (2026-11-25)")]
        [Tooltip("Early reflections: four short taps of the hit itself off the four sides of the hall, from where it landed. Off: the hit is heard dry.")]
        public bool reflections = true;
        [Tooltip("How loud the reflections are against the hit itself.")]
        [Range(0f, 1f)] public float reflectGain = 0.22f;
        [Tooltip("How far off the far wall the last tap comes from, metres.")]
        public float reflectReach = 26f;

        public static bool Muted;
        /// <summary>Set by <see cref="SpeechCommentary"/> while the phone's voice is talking.</summary>
        public static bool Speaking;
        public int ActiveVoices { get; private set; }
        /// <summary>The finished mix's peak, dB below full scale. -100 with no meter on the listener.</summary>
        public float PeakDb => AudioMeter.Instance != null ? AudioMeter.Instance.PeakDb : -100f;
        /// <summary>How far the crowd is ducked at this moment, dB.</summary>
        public float DuckNow { get; private set; }

        AudioSource[] _pool;
        AudioSource[] _tap;      // the early reflections: four sources with a low-pass each
        AudioSource _bed, _crowdSource, _ringSource, _heart, _breath;
        readonly AudioSource[] _sections = new AudioSource[8];
        readonly Vector2[] _sectionDir = new Vector2[8];
        readonly AudioSource[] _scrape = new AudioSource[2];
        readonly AudioSource[] _air = new AudioSource[4];      // red left, red right, blue left, blue right
        readonly float[] _squeakAt = new float[2];
        AudioClip _squeak;
        AudioSource _creak;
        float[] _lastRope = new float[0], _lastTwang = new float[0];
        readonly MjBoxer[] _pair = new MjBoxer[2];
        RopeFlex _ropes;
        AudioLowPassFilter _lowPass;
        AudioClip _twang, _clack;
        float _clacksAt = -1f;
        int _clacks;
        Fighter _victim;
        MjRing _ring;
        /// <summary>How loud each boxer's scrape is at this moment, 0 to 1.</summary>
        public float ScrapeNow(int corner) => _scrape[corner] != null ? _scrape[corner].volume : 0f;
        int _next, _lastCount;
        float _lastSwell = -99f, _duck, _gaspAt = -1f, _gaspVolume, _lastStep = -99f, _bedLevel;
        float _close, _rock, _speech, _bell, _hitsK = 1f;
        bool _mixed;
        // Every boxer in the ring, and when each is next heard.
        Fighter[] _all = new Fighter[0];
        readonly System.Collections.Generic.Dictionary<Fighter, float> _nextBreath = new System.Collections.Generic.Dictionary<Fighter, float>(), _downAt = new System.Collections.Generic.Dictionary<Fighter, float>();

        void Awake()
        {
            // With modal sets the fixed punch, block and floor banks are not needed (and not made).
            if (synth) ImpactSynth.Build(contactBanks: impactModes == null);
            AudioMixerGroup hits = Group("Hits"), crowd = Group("Crowd"), ring = Group("Ring");
            _mixed = mixer != null && hits != null && crowd != null && ring != null;

            _pool = new AudioSource[Mathf.Max(6, voices)];
            for (int i = 0; i < _pool.Length; i++)
            {
                var go = new GameObject("Voice " + i);
                go.transform.SetParent(transform, false);
                AudioSource s = go.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.spatialBlend = 1f;
                s.rolloffMode = AudioRolloffMode.Linear;
                s.minDistance = 3f;
                s.maxDistance = 30f;
                s.dopplerLevel = 0f;
                s.outputAudioMixerGroup = hits;
                // The microphone's view (2026-12-09): darker with distance and behind a body. Wide open until a hit says otherwise.
                // AudioLowPassFilter uses FMOD DSP handles unsupported by WebGL WebAudio (causes 1000s of FMOD_ERR 78/36 logs).
#if !UNITY_WEBGL || UNITY_EDITOR
                go.AddComponent<AudioLowPassFilter>().cutoffFrequency = 22000f;
#endif
                _pool[i] = s;
            }

            // Four taps off the four walls of the hall, each with a low-pass (a reflection arrives darker than the hit).
            _tap = new AudioSource[4];
            for (int i = 0; i < _tap.Length; i++)
            {
                var go = new GameObject("Reflection " + i);
                go.transform.SetParent(transform, false);
                AudioSource s = go.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.spatialBlend = 1f;
                s.rolloffMode = AudioRolloffMode.Linear;
                s.minDistance = 3f;
                s.maxDistance = 30f;
                s.dopplerLevel = 0f;
                s.priority = 128;
                s.outputAudioMixerGroup = hits;
#if !UNITY_WEBGL || UNITY_EDITOR
                go.AddComponent<AudioLowPassFilter>();
#endif
                _tap[i] = s;
            }

            AudioClip scrape = ProceduralClips.ScrapeLoop();
            for (int i = 0; i < 2; i++)
            {
                _scrape[i] = Instantiate(_pool[0], transform);
                _scrape[i].name = "Scrape " + i;
                _scrape[i].clip = scrape;
                _scrape[i].loop = true;
                _scrape[i].volume = 0f;
            }
            AudioClip air = ProceduralClips.AirLoop();
            for (int i = 0; i < _air.Length; i++)
            {
                _air[i] = Instantiate(_scrape[0], transform);
                _air[i].name = "Air " + i;
                _air[i].clip = air;
#if !UNITY_WEBGL || UNITY_EDITOR
                _air[i].timeSamples = i * air.samples / _air.Length;   // four gloves, four places in the loop
#endif
            }
            _squeak = ProceduralClips.SqueakClip();
            _creak = Instantiate(_scrape[0], transform);
            _creak.name = "Ropes";
            _creak.clip = ProceduralClips.CreakLoop();
            _twang = ProceduralClips.Twang();
            _clack = ProceduralClips.Clack();
            SetUpFoley();

            _heart = Source2D(null);
            _heart.clip = ProceduralClips.Heartbeat();
            _heart.loop = true;
            _breath = Source2D(hits);
            _breath.clip = breath;
            _breath.loop = true;
            if (listener == null) listener = FindAnyObjectByType<AudioListener>();
#if !UNITY_WEBGL || UNITY_EDITOR
            if (listener != null)
            {
                // On the listener the whole mix goes through it; switched off, it costs nothing.
                _lowPass = listener.GetComponent<AudioLowPassFilter>();
                if (_lowPass == null) _lowPass = listener.gameObject.AddComponent<AudioLowPassFilter>();
                _lowPass.enabled = false;
            }
#endif

            _bed = Source2D(crowd);
            _bed.clip = crowdBed;
            _bed.loop = true;
            _bed.volume = 0f;
            _crowdSource = Source2D(crowd);
            _ringSource = Source2D(ring);
            SetUpReactive(hits, crowd);

            var ringNow = FindAnyObjectByType<MjRing>();
            Vector2 c = ringNow != null ? ringNow.centre : Vector2.zero;
            for (int k = 0; k < _sections.Length; k++)
            {
                float a = (k + 0.5f) * Mathf.PI * 2f / _sections.Length;
                _sectionDir[k] = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                var go = new GameObject("Crowd Section " + k);
                go.transform.SetParent(transform, false);
                go.transform.position = new Vector3(c.x + _sectionDir[k].x * sectionRadius, sectionHeight, c.y + _sectionDir[k].y * sectionRadius);
                AudioSource s = go.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.outputAudioMixerGroup = crowd;
                s.clip = crowdBed;
                s.loop = true;
                s.volume = 0f;
                s.spatialBlend = 1f;
                s.rolloffMode = AudioRolloffMode.Linear;
                s.minDistance = 3f;
                s.maxDistance = 30f;
                s.dopplerLevel = 0f;
                _sections[k] = s;
            }
        }

        AudioMixerGroup Group(string name)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            // AudioMixer DSP routing is unsupported in WebGL WebAudio; use direct source volume scaling instead.
            return null;
#else
            if (mixer == null) return null;
            AudioMixerGroup[] found = mixer.FindMatchingGroups(name);
            return found != null && found.Length > 0 ? found[0] : null;
#endif
        }

        AudioSource Source2D(AudioMixerGroup group)
        {
            AudioSource s = gameObject.AddComponent<AudioSource>();
            s.spatialBlend = 0f;
            s.playOnAwake = false;
            s.outputAudioMixerGroup = group;
            return s;
        }

        void Start()
        {
            if (_bed.clip != null) _bed.Play();
            for (int k = 0; k < _sections.Length; k++)
            {
                if (_sections[k] == null || _sections[k].clip == null) continue;
#if !UNITY_WEBGL || UNITY_EDITOR
                _sections[k].timeSamples = k * _sections[k].clip.samples / _sections.Length;   // eight places in the loop, not one crowd eight times
#endif
                _sections[k].Play();
            }
            // Whoever the scene switched on: the two of a bout, or everybody in a free-for-all.
            _all = FindObjectsByType<Fighter>(FindObjectsInactive.Exclude);
            WarmVoices();
            WarmBreaths();
            WarmMouths();
            WarmHuman();
        }

        void OnEnable()
        {
            Current = this;
            SimBus.GotUp += OnGotUp;
            SimBus.Hit += OnHit;
            SimBus.PunchThrown += OnPunch;
            SimBus.Knockdown += OnKnockdown;
            SimBus.FloorImpact += OnFloor;
            SimBus.FootStep += OnFootStep;
            SimBus.PhaseChanged += OnPhase;
            SimBus.Block += OnBlock;
        }

        void OnDisable()
        {
            if (Current == this) Current = null;
            SimBus.GotUp -= OnGotUp;
            SimBus.Hit -= OnHit;
            SimBus.PunchThrown -= OnPunch;
            SimBus.Knockdown -= OnKnockdown;
            SimBus.FloorImpact -= OnFloor;
            SimBus.FootStep -= OnFootStep;
            SimBus.PhaseChanged -= OnPhase;
            SimBus.Block -= OnBlock;
        }

        // ------------------------------------------------------------ events

        // The room's own reactions (2026-10-31): an "ooh" at a big punch that just missed, boos at a fight that stalls.
        Fighter _swinger;
        float _swungAt = -9f, _lastOoh = -9f, _lastBoo = -9f, _lastLanded, _clinchFor;

        void OnPunch(Fighter f, PunchType type, int hand)
        {
            bool big = type == PunchType.Hook || type == PunchType.Uppercut || type == PunchType.Cross;
            if (big) { _swinger = f; _swungAt = Time.unscaledTime; }
            HumanPunch(f);
            bool heavy = type == PunchType.Hook || type == PunchType.Uppercut || type == PunchType.Body;
            // The effort of a heavy one is the 5x5 layer's angry: an uppercut or hook hardest, a body shot a level less.
            if (heavy && Random.value < effortChance) Play(f, Emotion5.Angry, type == PunchType.Body ? Random.Range(2, 4) : Random.Range(3, 6), effortVolume * Random.Range(0.8f, 1f), 0.3f);
            // The breath of the punch: a hiss through the teeth, let go as the glove nears its speed (AudioDirector.Foley).
            else if (Random.value < exhaleChance) QueueHiss(f, type, hand);
            else BreathAndWhooshSynth.Exhaled(f);
        }

        void OnBlock(Fighter defender, Vector3 at, float speed)
        {
            _swinger = null;                // stopped, not missed
            // Glove on glove: the dull leather of the guard, and over it a pop that comes up with the speed.
            float k = Mathf.InverseLerp(2f, 9f, speed);
            float clips = synth ? clipLayer : 1f;
            // Modal: glove on glove, its crack from the speed (a block carries no impulse).
            if (!PlayModal(ContactKind.GloveOnGlove, -1f, speed, at) && synth)
                PlayAt(ImpactSynth.Pick(ImpactSynth.Block, k), at, Mathf.Lerp(0.35f, 0.9f, k), Random.Range(0.97f, 1.03f));
            PlayAt(Pick(punchBlocked), at, clips * Mathf.Lerp(0.3f, 0.85f, k), Mathf.Lerp(1.02f, 1.2f, k) * Random.Range(0.96f, 1.04f));
            PlayAt(Pick(punchLight), at, clips * Mathf.Lerp(0.08f, 0.35f, k * k), Mathf.Lerp(1.3f, 1.55f, k) * Random.Range(0.96f, 1.04f));
        }

        void OnHit(HitEvent e)
        {
            _swinger = null;
            _lastLanded = Time.unscaledTime;
            // Whoever the close-up will be on.
            BroadcastDirector director = BroadcastDirector.Instance;
            if (e.clean && e.impulse >= (director != null ? director.bigHit : 13f)) _victim = e.victim;

            float k = ContactStrength.Of(e.impulse);
            // Pitch from how fast the glove arrived: a quick one cracks, a slow heavy one thumps.
            float snap = Mathf.Lerp(0.92f, 1.14f, Mathf.Clamp01(e.gloveSpeed / 9f)) * Random.Range(0.96f, 1.04f);
            // The head rings a little higher than the body.
            float where = e.zone == PartKind.Head ? 1.04f : 0.94f;

            float clips = synth ? clipLayer : 1f;
            // Where it landed (2026-12-09): chin, nose, temple, forehead, liver, chest, arm or glove; how hidden it is from us.
            ContactKind kind = ContactZones.Of(e);
            float occluded = OcclusionOf(e.point, e.normal), height = HeightAbove(e.victim, e.point);
            if (!e.clean)
            {
                if (!PlayModal(kind, e.impulse, e.gloveSpeed, e.point, 1f, height, occluded) && synth)
                    PlayAt(ImpactSynth.Pick(ImpactSynth.Block, k), e.point, Mathf.Lerp(0.35f, 0.85f, k), snap, occluded);
                PlayAt(Pick(punchBlocked), e.point, clips * Mathf.Lerp(0.3f, 0.8f, k), snap * 0.95f, occluded);
                return;
            }

            bool heavy = e.impulse >= heavyImpulse;
            // The synthesised body of the hit: what it landed on, as hard as it landed; the clip is the slap on top.
            // Live (2026-12-09): rendered now from this contact's own force, speed, place, sweat and height (ContactSynth).
            if (!PlayModal(kind, e.impulse, e.gloveSpeed, e.point, 1f, height, occluded) && synth)
                PlayAt(ImpactSynth.Pick(ContactZones.IsHead(kind) ? ImpactSynth.Head : ImpactSynth.Body, k), e.point, Mathf.Lerp(0.4f, 1f, k), Mathf.Lerp(0.97f, 1.04f, Mathf.Clamp01(e.gloveSpeed / 9f)), occluded);
            AudioClip slap = Pick(heavy ? punchHeavy : punchLight);
            float slapVolume = clips * Mathf.Lerp(0.35f, 0.95f, k), slapPitch = snap * where;
            // Harder is brighter, not only louder: a soft one has its top taken off (2026-12-10).
            PlayAt(slap, e.point, slapVolume, slapPitch, occluded, k);
            // The same leather off the walls of the hall, a beat later, darker the further it went.
            Reflect(slap, e.point, slapVolume, slapPitch);
            if (e.victim != null)
            {
                // A body shot drives the air out with the contact itself (no delay); a head shot hurts a reaction time
                // after it (HurtLater, 2026-12-10). Hurt, at a level for how hard it landed (1-3 a pain cry; a level 4-5
                // shot knocks a groan out).
                if (ContactZones.IsTrunk(kind)) Wind(e.victim, k);
                else HurtLater(e.victim, k);
            }
            if (e.impulse >= thudImpulse)
            {
                // The thud grows faster than the slap, and sinks as it grows.
                float t = Mathf.InverseLerp(thudImpulse, 22f, e.impulse);
                PlayAt(Pick(bodyThud), e.point, Mathf.Lerp(0.2f, 1f, t * t), Mathf.Lerp(1.05f, 0.78f, t) * where, occluded, Mathf.Max(0.5f, k));
            }

            // How far above what these two usually land: that is what the room reacts to.
            Excitement ex = Excitement.Instance;
            float usual = ex != null ? ex.UsualImpulse : 12f;
            float surprise = Mathf.Clamp01((e.impulse - usual * 1.1f) / Mathf.Max(1f, usual * 0.5f));
            if (heavy || surprise > 0.2f) _duck = Mathf.Max(_duck, Mathf.Lerp(0.35f, 1f, Mathf.Max(surprise, k)));
            HumanHit(e, kind, k, surprise);
            // The crowd's side (2026-12-10): the home corner's big moments cheered harder, the visitor's less.
            float bias = e.attacker != null ? HumanVoice.HomeBias(e.attacker.corner, homeCorner) : 1f;
            if (surprise > 0.15f)
            {
                // The gasp comes after the punch, not with it: a crowd has to see it first (0.2-0.4 s).
                _gaspAt = Time.unscaledTime + HumanVoice.CrowdLag(Random.value);
                _gaspVolume = Mathf.Max(_gaspVolume, Mathf.Lerp(0.25f, 0.8f, surprise));
            }
            // A punch far harder than these two usually land: now and then its thrower laughs at it.
            if (surprise > 0.6f && e.attacker != null && Random.value < bigHitTauntChance * Chatty(e.attacker)) Later(0.7f, e.attacker, Emotion5.Insult, surprise > 0.85f ? 3 : 2, tauntVolume);
            if (surprise > 0.6f && Time.unscaledTime - _lastSwell > 3f)
            {
                _lastSwell = Time.unscaledTime;
                CrowdLater(HumanVoice.CrowdLag(Random.value) + 0.05f, crowdSwell, Mathf.Min(1f, Mathf.Lerp(0.35f, 0.8f, surprise) * bias));
            }
        }

        void OnKnockdown(Fighter f, HitEvent cause)
        {
            _lastSwell = Time.unscaledTime;
            _duck = 1f;
            _victim = f;
            // The hall sees it a beat late; the home crowd roars its own fighter's knockdown, groans at its own going down.
            float bias = cause.attacker != null ? HumanVoice.HomeBias(cause.attacker.corner, homeCorner) : 1f;
            float lag = HumanVoice.CrowdLag(Random.value);
            CrowdLater(lag, crowdSwell, Mathf.Min(1f, 0.95f * Mathf.Max(0.75f, bias)));
            CrowdLater(lag + 0.1f, crowdGroan, 0.5f / Mathf.Max(0.75f, bias));
            if (bias < 1f && synth && ImpactSynth.CrowdBoo != null && Random.value < 0.5f) CrowdLater(lag + 1.2f, ImpactSynth.CrowdBoo, 0.35f);
            if (f != null) Play(f, Emotion5.Hurt, 5, groanVolume, 0.5f, true);
            // The one who put them there laughs at it, a beat after the fall (insult, level 4).
            if (cause.attacker != null && cause.attacker != f && Random.value < tauntChance * Chatty(cause.attacker)) Later(1.1f, cause.attacker, Emotion5.Insult, 4, tauntVolume);
        }

        void OnFloor(Vector3 point, float impulse)
        {
            // A glove or a knee put down is a pat; a body landing is the whole thud, and lower.
            float k = Mathf.Clamp01(impulse / 120f);
            if (!PlayModal(ContactKind.Canvas, impulse, -1f, point) && synth)
                PlayAt(ImpactSynth.Pick(ImpactSynth.Floor, k), point, Mathf.Lerp(0.12f, 1f, k), Random.Range(0.96f, 1.04f));
            float fallVolume = (synth ? clipLayer : 1f) * Mathf.Lerp(0.08f, 1f, k), fallPitch = Mathf.Lerp(1.25f, 0.9f, k) * Random.Range(0.95f, 1.05f);
            PlayAt(bodyFall, point, fallVolume, fallPitch);
            Reflect(bodyFall, point, fallVolume, fallPitch);
        }

        void OnFootStep(Vector3 point, float speed)
        {
            // Boots on canvas: quiet, and only a step that was really taken; a shuffle is the sole brushing it (2026-12-10).
            if (speed < 0.5f) { Shuffle(point, speed); return; }
            if (Time.unscaledTime - _lastStep < 0.08f) return;
            _lastStep = Time.unscaledTime;
            float k = Mathf.Clamp01(speed / 3f);
            if (synth) PlayAt(ImpactSynth.Pick(ImpactSynth.Step, k), point, Mathf.Lerp(0.12f, 0.35f, k), Random.Range(0.92f, 1.08f));
            PlayAt(Pick(footsteps), point, (synth ? clipLayer : 1f) * Mathf.Lerp(0.15f, 0.45f, k), Random.Range(0.85f, 1.1f));
        }

        void OnPhase(BoutPhase from, BoutPhase to)
        {
            HumanPhase(from, to);
            // A boxing bell: one ding to start a round, three to end it (the clip was an athletics lap bell).
            AudioClip start = synth && ImpactSynth.Bell != null ? ImpactSynth.Bell : bell;
            AudioClip end = synth && ImpactSynth.BellEnd != null ? ImpactSynth.BellEnd : bell;
            if (to == BoutPhase.Fight && from == BoutPhase.Intro) PlayRing(start, 0.8f);
            else if (to == BoutPhase.RoundBreak) PlayRing(end, 0.8f);
            else if (to == BoutPhase.WalkOn) { PlayRing(sting, 0.5f); _heardOut.Clear(); _later.Clear(); _speaking.Clear(); _lines.Clear(); matrix.Rewind(); }
            else if (to == BoutPhase.Results)
            {
                ResultVoices();
                PlayRing(end, 0.7f);
                PlayRing(sting, 0.45f);
                PlayCrowd(crowdApplause, 0.6f);
            }
        }

        // ------------------------------------------------------------ per frame

        void Update()
        {
            AudioListener.volume = Muted ? 0f : master;
            float dt = Time.unscaledDeltaTime;
            TenSeconds();

            // The bed follows the excitement squared: a quiet hall most of the time, a roar when it earns one.
            float e = Excitement.Value;
            // With a reactive crowd, the hall's own reading too (whichever is louder).
            // And it rises as a hurt boxer is trapped, before the punch that might end it (2026-12-10).
            float target = Mathf.Lerp(crowdQuiet, crowdLoud, Mathf.Clamp01(BedShare(Mathf.Clamp01(e * e + ArenaMood.Burst * 0.5f)) + anticipationLift * _anticipation));
            _bedLevel = Mathf.MoveTowards(_bedLevel, target, dt * 0.6f);

            // The duck: down at once, back over half a second; and every landed punch's pump (Human).
            _duck = Mathf.MoveTowards(_duck, 0f, dt * 2f);
            Human(dt);
            DuckNow = duckDb * Mathf.Clamp01(_duck) + pumpDb * _pump;
            // The camera's perspective: in close the gloves, out wide the room. The cut is hard, the mix is not.
            Shot shot = BroadcastDirector.Instance != null ? BroadcastDirector.Instance.Current : Shot.Wide;
            _close = Mathf.MoveTowards(_close, Closeness(shot), dt * 3f);
            float side = _close < 0f ? 0.5f : 1f;
            _speech = Mathf.MoveTowards(_speech, Speaking ? 1f : 0f, dt * 4f);
            _bell = Mathf.MoveTowards(_bell, 0f, dt / 1.5f);
            Hall(_close);
            Reactions();
            float hitsDb = _close * side * closeHitsDb, crowdDb = -_close * side * closeCrowdDb - _speech * speechDuckDb - _bell * bellDuckDb;
            float crowdLinear = Mathf.Pow(10f, (crowdDb - DuckNow) / 20f);
            _hitsK = _mixed ? 1f : hitsGain * Mathf.Pow(10f, hitsDb / 20f);
            if (_mixed)
            {
                mixer.SetFloat("HitsVolume", Db(hitsGain) + hitsDb);
                mixer.SetFloat("CrowdVolume", Db(crowdGain) - DuckNow + crowdDb);
                mixer.SetFloat("RingVolume", Db(ringGain));
                _bed.volume = _bedLevel * 0.5f;
                Sections(_bedLevel);
                RoarLayer(1f, dt);
            }
            else
            {
                // No mixer: the same thing with the sources' own volumes.
                _bed.volume = _bedLevel * crowdGain * crowdLinear * 0.5f;
                Sections(_bedLevel * crowdGain * crowdLinear);
                _crowdSource.volume = crowdGain * crowdLinear;
                _ringSource.volume = ringGain;
                RoarLayer(crowdGain * crowdLinear, dt);
            }

            Scrape(dt);
            Ropes(dt);
            Foley(dt);
            _voiceFades.Step(Time.unscaledTime);
            Breathing();
            Feelings();
            Rocked(shot, dt);
            Fade(_breath, Mathf.Max(0f, _close) * breathVolume * _hitsK, dt);

            if (_gaspAt > 0f && Time.unscaledTime >= _gaspAt)
            {
                PlayCrowd(crowdGasp, _gaspVolume);
                _gaspAt = -1f;
                _gaspVolume = 0f;
            }

            if (bout != null && bout.Phase == BoutPhase.Count && bout.Count != _lastCount && bout.Count > 0)
                PlayRing(countBeep, 0.5f);
            _lastCount = bout != null ? bout.Count : 0;

            int active = 0;
            for (int i = 0; i < _pool.Length; i++) if (_pool[i].isPlaying) active++;
            ActiveVoices = active;
        }

        static void Fade(AudioSource s, float level, float rate)
        {
            if (s.clip == null) return;
            s.volume = Mathf.MoveTowards(s.volume, level, rate);
            if (s.volume > 0.001f && !s.isPlaying) s.Play();
            else if (s.volume <= 0.001f && s.isPlaying) s.Pause();
        }

        static float Db(float linear) => linear > 1e-4f ? 20f * Mathf.Log10(linear) : -80f;

        static readonly System.Collections.Generic.Dictionary<AudioClip[], int> LastOf = new System.Collections.Generic.Dictionary<AudioClip[], int>();

        /// <summary>A clip of <paramref name="set"/>, never the one it gave last time (2026-12-10: the ear catches a repeat).</summary>
        static AudioClip Pick(AudioClip[] set)
        {
            if (set == null || set.Length == 0) return null;
            int i = Random.Range(0, set.Length);
            if (set.Length > 1 && LastOf.TryGetValue(set, out int last) && last == i) i = (i + 1 + Random.Range(0, set.Length - 1)) % set.Length;
            LastOf[set] = i;
            return set[i];
        }

        /// <summary>
        /// A one-shot from the pool at <paramref name="position"/>. <paramref name="occlusion"/> 0..1: how far a body is
        /// between it and the listener (quieter and muffled); the air darkens it with distance either way.
        /// <paramref name="tone"/> 0..1, if given: how hard it was, a soft one with its top taken off (to 6 kHz).
        /// </summary>
        AudioSource PlayAt(AudioClip clip, Vector3 position, float volume, float pitch, float occlusion = 0f, float tone = -1f)
        {
            if (clip == null || _pool == null) return null;
            AudioSource s = _pool[_next];
            _next = (_next + 1) % _pool.Length;
            _voiceFades.Forget(s);
            s.transform.position = position;
            s.clip = clip;
            AudioLowPassFilter lp = s.GetComponent<AudioLowPassFilter>();
            if (lp != null)
            {
                float far = listener != null ? Vector3.Distance(listener.transform.position, position) : 3f;
                float c = Cutoff(far, occlusion, farCutoff, occludedCutoff);
                if (tone >= 0f) c = Mathf.Min(c, Mathf.Lerp(6000f, 22000f, Mathf.Clamp01(tone)));
                lp.enabled = c < 21000f;
                lp.cutoffFrequency = c;
            }
            s.volume = volume * _hitsK * Mathf.Lerp(1f, occludedGain, Mathf.Clamp01(occlusion));
            s.pitch = pitch;
            s.Play();
            return s;
        }

        /// <summary>
        /// The hit heard again off the hall (2026-11-25). Four taps of the same clip, one per side of the hall, each
        /// scheduled at the speed of sound from how far the hit was from that side, and darker and quieter the further it
        /// came: four pooled sources with a low-pass each, no convolution, which a browser cannot afford.
        /// </summary>
        void Reflect(AudioClip clip, Vector3 point, float volume, float pitch)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return;
#else
            if (!reflections || _tap == null || clip == null || volume < 0.02f) return;
            Vector2 c = _ring != null ? _ring.centre : Vector2.zero;
            float half = _ring != null ? _ring.ringHalf : 3.05f;
            float dx = point.x - c.x, dz = point.z - c.y;
            double now = AudioSettings.dspTime + 0.02;
            for (int i = 0; i < _tap.Length; i++)
            {
                float toWall = i == 0 ? half + dx : i == 1 ? half - dx : i == 2 ? half + dz : half - dz;
                float dist = Mathf.Clamp((toWall + half) * 2f, 4f, reflectReach);
                float far = Mathf.InverseLerp(4f, Mathf.Max(5f, reflectReach), dist);
                AudioSource s = _tap[i];
                s.transform.position = point;
                s.clip = clip;
                s.pitch = pitch * 0.97f;
                s.volume = volume * reflectGain * Mathf.Lerp(1f, 0.25f, far) * _hitsK;
                AudioLowPassFilter lp = s.GetComponent<AudioLowPassFilter>();
                if (lp != null) lp.cutoffFrequency = Mathf.Lerp(4200f, 800f, far);
                s.PlayScheduled(now + dist / 343f);     // the speed of sound, m/s
            }
#endif
        }

        void PlayCrowd(AudioClip clip, float volume)
        {
            if (clip != null && _crowdSource != null) _crowdSource.PlayOneShot(clip, volume);
        }

        void PlayRing(AudioClip clip, float volume)
        {
            if (clip == bell && clip != null) _bell = 1f;
            if (clip != null && _ringSource != null) _ringSource.PlayOneShot(clip, volume);
        }
    }
}
