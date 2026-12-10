using UnityEngine;
using UnityEngine.UIElements;
using PoBox.Audio;
using PoBox.Diag;
using PoBox.Fx;
using PoBox.League;
using PoBox.Online;

namespace PoBox.UI
{
    /// <summary>
    /// The settings (Assets/_Project/UI/Settings.uxml), the same on the HUD's menu, the first screen and the free-for-all: three
    /// tabs on one sheet, every option of the game. SOUND: sound, the commentator's voice, the buzz of a hit, the
    /// picture's motion (shake, ripples and wipes), bullet time. VIEW: quality, the frame rate, INTENT and MAP (off by default), STATS (the numbers over the picture) and BETS (the coin pick before the
    /// bell), both off by default, and PRO (full-length rounds, 3:00 and a minute's rest, off by default). MORE: the collision shapes, the brain cam, the readings, throwing the ladder away,
    /// the Twitch channel for chat plays and the cornerman's proxy. Every choice is kept on the device. RESET is only
    /// offered where there is a ladder, BRAIN only where there is a brain cam (the arena), X-RAY only where there are
    /// boxers.
    /// </summary>
    public sealed class SettingsPage
    {
        static readonly string[] TabNames = { "sound", "view", "more" };

        /// <summary>The brain cam over the arena's picture (HudView draws it).</summary>
        public static bool BrainCam;
        /// <summary>The numbers over the picture (hit maps, balance, the punch card, glove speed, the frame rate, DEBUG, the version). Off: the plain broadcast.</summary>
        public static bool Stats;
        /// <summary>The coin pick before the first bell (League/Prediction.cs).</summary>
        public static bool Bets;
        /// <summary>The ring from above over the picture (UI/RingMap.cs; HudView shows it). Arrows in the ring are Fx.IntentArrows.On.</summary>
        public static bool Map;

        readonly Button[] _tabs = new Button[3];
        readonly VisualElement[] _pages = new VisualElement[3];
        readonly Button _sound, _quality, _voice, _buzz, _motion, _bullet, _fps, _stats, _bets, _intent, _map, _pro, _dev, _xray, _brain, _reset;
        readonly Label _qualityBadge, _resetWord;
        readonly Glyph _resetGlyph;
        readonly TextField _twitch, _corner, _board;
        readonly LeagueTable _league;
        float _armedUntil;

        /// <summary>RESET LADDER has been pressed once and is waiting for the second: the page needs refreshing until it lapses.</summary>
        public bool Armed => Time.unscaledTime < _armedUntil + 0.3f;
        public int Tab { get; private set; }

        /// <param name="readings">What READINGS does: opens the screen's debug panel. Null hides the button.</param>
        /// <param name="brain">The screen has a brain cam, so BRAIN is offered.</param>
        /// <param name="xray">The screen has boxers to draw the collision shapes over, so X-RAY is offered.</param>
        public SettingsPage(VisualElement root, LeagueTable league, System.Action readings = null, bool brain = false, bool xray = true)
        {
            _league = league;
            for (int i = 0; i < 3; i++)
            {
                int tab = i;
                _tabs[i] = root.Q<Button>("s-tab-" + TabNames[i]);
                _pages[i] = root.Q<VisualElement>("s-page-" + TabNames[i]);
                if (_tabs[i] != null) _tabs[i].clicked += () => ShowTab(tab);
            }
            _dev = root.Q<Button>("s-dev");
            if (_dev != null) _dev.clicked += () => ShowTab(2);
            _sound = root.Q<Button>("s-sound");
            _quality = root.Q<Button>("s-quality"); _qualityBadge = root.Q<Label>("s-quality-badge");
            _voice = root.Q<Button>("s-voice");
            _buzz = root.Q<Button>("s-buzz");
            _motion = root.Q<Button>("s-motion");
            _bullet = root.Q<Button>("s-bullet");
            _fps = root.Q<Button>("s-fps");
            _stats = root.Q<Button>("s-stats");
            _bets = root.Q<Button>("s-bets");
            _intent = root.Q<Button>("s-intent");
            _map = root.Q<Button>("s-map");
            _pro = root.Q<Button>("s-pro");
            _xray = root.Q<Button>("s-xray");
            _brain = root.Q<Button>("s-brain");
            _reset = root.Q<Button>("s-reset"); _resetWord = root.Q<Label>("s-reset-word"); _resetGlyph = root.Q<Glyph>("s-reset-glyph");
            _twitch = root.Q<TextField>("s-twitch");
            _corner = root.Q<TextField>("s-corner");
            _board = root.Q<TextField>("s-board");
            _reset?.EnableInClassList("hidden", league == null);
            _brain?.EnableInClassList("hidden", !brain);
            _xray?.EnableInClassList("hidden", !xray);
            _bets?.EnableInClassList("hidden", league == null);

            Hook(_sound, () => AudioDirector.Muted = !AudioDirector.Muted);
            Hook(_voice, () => SpeechCommentary.Enabled = !SpeechCommentary.Enabled);
            Hook(_buzz, () => Haptics.Enabled = !Haptics.Enabled);
            Hook(_motion, () => PictureMotion.Enabled = !PictureMotion.Enabled);
            Hook(_bullet, () => ArenaMood.BulletTime = !ArenaMood.BulletTime);
            Hook(_xray, () => PhysicsXray.On = !PhysicsXray.On);
            Hook(_brain, () => BrainCam = !BrainCam);
            Hook(_stats, () => Stats = !Stats);
            Hook(_bets, () => Bets = !Bets);
            Hook(_intent, () => IntentArrows.On = !IntentArrows.On);
            Hook(_map, () => Map = !Map);
            Hook(_pro, () => Sim.Bout.FullRounds = !Sim.Bout.FullRounds);
            Hook(_quality, () =>
            {
                int n = QualitySettings.names.Length;
                if (n > 0) QualitySettings.SetQualityLevel((QualitySettings.GetQualityLevel() + 1) % n, true);
            });
            Hook(_fps, () =>
            {
                PerfTelemetry perf = PerfTelemetry.Instance;
                if (perf != null) perf.SetTargetFps(perf.targetFps >= 60 ? 30 : 60);
            });
            Button telemetry = root.Q<Button>("s-telemetry");
            if (telemetry != null)
            {
                telemetry.EnableInClassList("hidden", readings == null);
                if (readings != null) telemetry.clicked += readings;
            }
            if (_twitch != null)
            {
                _twitch.value = PlayerPrefs.GetString(TwitchChat.PrefKey, "");
                _twitch.RegisterValueChangedCallback(e =>
                {
                    PlayerPrefs.SetString(TwitchChat.PrefKey, (e.newValue ?? "").Trim().TrimStart('#').ToLowerInvariant());
                    PlayerPrefs.Save();
                });
            }
            if (_corner != null)
            {
                _corner.value = CornerAI.Url;
                _corner.RegisterValueChangedCallback(e =>
                {
                    PlayerPrefs.SetString(CornerAI.PrefKey, (e.newValue ?? "").Trim());
                    PlayerPrefs.Save();
                });
            }
            if (_board != null)
            {
                _board.value = Leaderboard.Url;
                _board.RegisterValueChangedCallback(e =>
                {
                    PlayerPrefs.SetString(Leaderboard.PrefKey, (e.newValue ?? "").Trim());
                    PlayerPrefs.Save();
                });
            }
            if (_reset != null) _reset.clicked += () =>
            {
                // Twice, because it throws away every result the ladder has.
                if (Time.unscaledTime < _armedUntil)
                {
                    if (_league != null) _league.ResetAll();
                    _armedUntil = 0f;
                }
                else _armedUntil = Time.unscaledTime + 3f;
                Refresh();
            };
            ShowTab(0);
        }

        void Hook(Button b, System.Action change)
        {
            if (b != null) b.clicked += () => { change(); Save(); Refresh(); };
        }

        public void ShowTab(int tab)
        {
            Tab = Mathf.Clamp(tab, 0, 2);
            for (int i = 0; i < 3; i++)
            {
                bool active = i == Tab || (Tab == 2 && i == 1 && _tabs[2] == null);
                _tabs[i]?.EnableInClassList("seg-btn--on", active);
                _pages[i]?.EnableInClassList("hidden", i != Tab);
            }
            Refresh();
        }

        /// <summary>Toggles the detailed broadcast stats, used by the TAB keyboard shortcut.</summary>
        public static void ToggleStats()
        {
            Stats = !Stats;
            PlayerPrefs.SetInt("pobox.stats", Stats ? 1 : 0);
            PlayerPrefs.Save();
        }

        /// <summary>What was chosen last time, put back. Run once a scene, before anything makes a sound.</summary>
        public static void Load()
        {
            AudioDirector.Muted = PlayerPrefs.GetInt("pobox.muted", 0) == 1;
            SpeechCommentary.Enabled = PlayerPrefs.GetInt("pobox.voice", 1) == 1;
            Haptics.Enabled = PlayerPrefs.GetInt("pobox.haptics", 1) == 1;
            PictureMotion.Enabled = PlayerPrefs.GetInt("pobox.motion", 1) == 1;
            ArenaMood.BulletTime = PlayerPrefs.GetInt("pobox.bullettime", 1) == 1;
            PhysicsXray.On = PlayerPrefs.GetInt("pobox.xray", 0) == 1;
            BrainCam = PlayerPrefs.GetInt("pobox.brain", 0) == 1;
            Stats = PlayerPrefs.GetInt("pobox.stats", 0) == 1;
            Bets = PlayerPrefs.GetInt("pobox.bets", 0) == 1;
            IntentArrows.On = PlayerPrefs.GetInt("pobox.intent", 0) == 1;
            Map = PlayerPrefs.GetInt("pobox.map", 0) == 1;
            Sim.Bout.FullRounds = PlayerPrefs.GetInt("pobox.fullrounds", 0) == 1;
            int quality = PlayerPrefs.GetInt("pobox.quality", -1);
            // Only in play: in the editor the documents are built out of play too, and the project's level is the project's.
            if (Application.isPlaying && quality >= 0 && quality < QualitySettings.names.Length && quality != QualitySettings.GetQualityLevel()) QualitySettings.SetQualityLevel(quality, true);
            PerfTelemetry perf = PerfTelemetry.Instance;
            if (perf != null) perf.SetTargetFps(PlayerPrefs.GetInt("pobox.fps", perf.targetFps));
        }

        static void Save()
        {
            PlayerPrefs.SetInt("pobox.muted", AudioDirector.Muted ? 1 : 0);
            PlayerPrefs.SetInt("pobox.voice", SpeechCommentary.Enabled ? 1 : 0);
            PlayerPrefs.SetInt("pobox.haptics", Haptics.Enabled ? 1 : 0);
            PlayerPrefs.SetInt("pobox.motion", PictureMotion.Enabled ? 1 : 0);
            PlayerPrefs.SetInt("pobox.bullettime", ArenaMood.BulletTime ? 1 : 0);
            PlayerPrefs.SetInt("pobox.xray", PhysicsXray.On ? 1 : 0);
            PlayerPrefs.SetInt("pobox.brain", BrainCam ? 1 : 0);
            PlayerPrefs.SetInt("pobox.stats", Stats ? 1 : 0);
            PlayerPrefs.SetInt("pobox.bets", Bets ? 1 : 0);
            PlayerPrefs.SetInt("pobox.intent", IntentArrows.On ? 1 : 0);
            PlayerPrefs.SetInt("pobox.map", Map ? 1 : 0);
            PlayerPrefs.SetInt("pobox.fullrounds", Sim.Bout.FullRounds ? 1 : 0);
            PlayerPrefs.SetInt("pobox.quality", QualitySettings.GetQualityLevel());
            if (PerfTelemetry.Instance != null) PlayerPrefs.SetInt("pobox.fps", PerfTelemetry.Instance.targetFps);
            PlayerPrefs.Save();
        }

        public void Refresh()
        {
            Toggle(_sound, "Sound", !AudioDirector.Muted);
            Toggle(_voice, "Voice", SpeechCommentary.Enabled);
            Toggle(_buzz, "Buzz", Haptics.Enabled);
            Toggle(_motion, "Motion", PictureMotion.Enabled);
            Toggle(_bullet, "Bullet time", ArenaMood.BulletTime);
            Toggle(_xray, "X-ray", PhysicsXray.On);
            Toggle(_brain, "Brain cam", BrainCam);
            Toggle(_stats, "Stats", Stats);
            Toggle(_bets, "Bets", Bets);
            Toggle(_intent, "Intent arrows", IntentArrows.On);
            Toggle(_map, "Ring map", Map);
            Toggle(_pro, "Full rounds", Sim.Bout.FullRounds);
            if (_qualityBadge != null)
            {
                string[] names = QualitySettings.names;
                int level = QualitySettings.GetQualityLevel();
                _qualityBadge.text = level >= 0 && level < names.Length ? names[level].ToUpperInvariant() : "-";
            }
            if (_fps != null) _fps.text = (PerfTelemetry.Instance != null ? PerfTelemetry.Instance.targetFps : 60) + " FPS";
            if (_reset != null)
            {
                bool armed = Time.unscaledTime < _armedUntil;
                if (_resetWord != null) _resetWord.text = armed ? "SURE?" : "RESET";
                _reset.EnableInClassList("btn--danger", armed);
                // The glyph takes the text colour, which the armed state changes.
                if (_resetGlyph != null) _resetGlyph.MarkDirtyRepaint();
            }
        }

        /// <summary>
        /// The dot is lit by btn--on; the tooltip says it in words, after what the switch does (Settings.uxml's tooltip,
        /// kept the first time: it was being replaced by the bare label, so X-RAY or INTENT went unexplained).
        /// </summary>
        static void Toggle(Button b, string label, bool on)
        {
            if (b == null) return;
            b.EnableInClassList("btn--on", on);
            if (!(b.userData is string about))
            {
                about = string.IsNullOrEmpty(b.tooltip) ? label : b.tooltip;
                b.userData = about;
            }
            b.tooltip = about + (on ? " · ON" : " · OFF");
        }
    }
}
