using UnityEngine;
using UnityEngine.UIElements;
using PoBox.Audio;
using PoBox.Diag;
using PoBox.Fx;
using PoBox.League;

namespace PoBox.UI
{
    /// <summary>
    /// Shared settings sheet (Assets/_Project/UI/Settings.uxml) used by Menu, Arena HUD, and Melee:
    /// two balanced 2x2 tabs (AUDIO: sound, voice, slow-mo, motion; PLAY: quality, FPS, PRO 3:00, reset).
    /// Developer physics overlays (X-RAY) live in <see cref="DiagOverlay"/> (Tab).
    /// </summary>
    public sealed class SettingsPage
    {
        static readonly string[] TabNames = { "sound", "view" };

        /// <summary>Optional extended broadcast readouts (radar gun sensitivity, melee favourite; toggled via F3 / two-finger tap).</summary>
        public static bool Stats;

        readonly Button[] _tabs = new Button[2];
        readonly VisualElement[] _pages = new VisualElement[2];
        readonly Button _sound, _quality, _voice, _motion, _bullet, _fps, _pro, _blood, _reset;
        readonly Label _qualityBadge, _bloodBadge, _resetWord;
        readonly Glyph _resetGlyph;
        readonly LeagueTable _league;
        float _armedUntil;

        /// <summary>RESET has been pressed once and is waiting for confirmation.</summary>
        public bool Armed => Time.unscaledTime < _armedUntil + 0.3f;
        public int Tab { get; private set; }

        public SettingsPage(VisualElement root, LeagueTable league, bool brain = false, bool xray = true)
        {
            _league = league;
            for (int i = 0; i < 2; i++)
            {
                int tab = i;
                _tabs[i] = root.Q<Button>("s-tab-" + TabNames[i]);
                _pages[i] = root.Q<VisualElement>("s-page-" + TabNames[i]);
                if (_tabs[i] != null) _tabs[i].clicked += () => ShowTab(tab);
            }
            _sound = root.Q<Button>("s-sound");
            _quality = root.Q<Button>("s-quality"); _qualityBadge = root.Q<Label>("s-quality-badge");
            _voice = root.Q<Button>("s-voice");
            _motion = root.Q<Button>("s-motion");
            _bullet = root.Q<Button>("s-bullet");
            _fps = root.Q<Button>("s-fps");
            _pro = root.Q<Button>("s-pro");
            _blood = root.Q<Button>("s-blood"); _bloodBadge = root.Q<Label>("s-blood-badge");
            _reset = root.Q<Button>("s-reset"); _resetWord = root.Q<Label>("s-reset-word"); _resetGlyph = root.Q<Glyph>("s-reset-glyph");
            _reset?.EnableInClassList("hidden", league == null);
            root.Q<VisualElement>("s-reset-row")?.EnableInClassList("hidden", league == null);

            Hook(_sound, () => AudioDirector.Muted = !AudioDirector.Muted);
            Hook(_voice, () => SpeechCommentary.Enabled = !SpeechCommentary.Enabled);
            Hook(_motion, () => PictureMotion.Enabled = !PictureMotion.Enabled);
            Hook(_bullet, () => ArenaMood.BulletTime = !ArenaMood.BulletTime);
            Hook(_pro, () => Sim.Bout.FullRounds = !Sim.Bout.FullRounds);
            Hook(_blood, () => FighterFluidSim.BloodSetting = (FighterFluidSim.BloodSetting + 1) % 3);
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
            if (_reset != null) _reset.clicked += () =>
            {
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
            Tab = Mathf.Clamp(tab, 0, 1);
            for (int i = 0; i < 2; i++)
            {
                _tabs[i]?.EnableInClassList("seg-btn--on", i == Tab);
                _pages[i]?.EnableInClassList("hidden", i != Tab);
            }
            Refresh();
        }

        /// <summary>Toggles extended broadcast readouts (F3 / two-finger tap).</summary>
        public static void ToggleStats()
        {
            Stats = !Stats;
            PlayerPrefs.SetInt("pobox.stats", Stats ? 1 : 0);
            PlayerPrefs.Save();
        }

        /// <summary>Restores saved settings once per scene load.</summary>
        public static void Load()
        {
            AudioDirector.Muted = PlayerPrefs.GetInt("pobox.muted", 0) == 1;
            SpeechCommentary.Enabled = PlayerPrefs.GetInt("pobox.voice", 1) == 1;
            PictureMotion.Enabled = PlayerPrefs.GetInt("pobox.motion", 1) == 1;
            ArenaMood.BulletTime = PlayerPrefs.GetInt("pobox.bullettime", 1) == 1;
            Stats = PlayerPrefs.GetInt("pobox.stats", 0) == 1;
            Sim.Bout.FullRounds = PlayerPrefs.GetInt("pobox.fullrounds", 0) == 1;
            FighterFluidSim.LoadBloodSetting();
            int quality = PlayerPrefs.GetInt("pobox.quality", -1);
            if (Application.isPlaying && quality < 0 && !Application.isMobilePlatform && Screen.width >= 1024)
            {
                int pc = System.Array.FindIndex(QualitySettings.names, n => string.Equals(n, "PC", System.StringComparison.OrdinalIgnoreCase));
                if (pc >= 0) quality = pc;
            }
            if (Application.isPlaying && quality >= 0 && quality < QualitySettings.names.Length && quality != QualitySettings.GetQualityLevel()) QualitySettings.SetQualityLevel(quality, true);
            PerfTelemetry perf = PerfTelemetry.Instance;
            if (perf != null) perf.SetTargetFps(PlayerPrefs.GetInt("pobox.fps", perf.targetFps));
        }

        static void Save()
        {
            PlayerPrefs.SetInt("pobox.muted", AudioDirector.Muted ? 1 : 0);
            PlayerPrefs.SetInt("pobox.voice", SpeechCommentary.Enabled ? 1 : 0);
            PlayerPrefs.SetInt("pobox.motion", PictureMotion.Enabled ? 1 : 0);
            PlayerPrefs.SetInt("pobox.bullettime", ArenaMood.BulletTime ? 1 : 0);
            PlayerPrefs.SetInt("pobox.stats", Stats ? 1 : 0);
            PlayerPrefs.SetInt("pobox.fullrounds", Sim.Bout.FullRounds ? 1 : 0);
            PlayerPrefs.SetInt("pobox.blood", FighterFluidSim.BloodSetting);
            PlayerPrefs.SetInt("pobox.quality", QualitySettings.GetQualityLevel());
            if (PerfTelemetry.Instance != null) PlayerPrefs.SetInt("pobox.fps", PerfTelemetry.Instance.targetFps);
            PlayerPrefs.Save();
        }

        public void Refresh()
        {
            Toggle(_sound, "Sound", !AudioDirector.Muted);
            Toggle(_voice, "Voice", SpeechCommentary.Enabled);
            Toggle(_motion, "Motion", PictureMotion.Enabled);
            Toggle(_bullet, "Bullet time", ArenaMood.BulletTime);
            Toggle(_pro, "Full rounds", Sim.Bout.FullRounds);
            if (_qualityBadge != null)
            {
                string[] names = QualitySettings.names;
                int level = QualitySettings.GetQualityLevel();
                string qName = level >= 0 && level < names.Length ? names[level].ToUpperInvariant() : "-";
                // Avoid showing "PC" on narrow mobile portrait viewports.
                if (qName == "PC" && (Application.isMobilePlatform || Screen.width < 700)) qName = "HIGH";
                _qualityBadge.text = qName;
            }
            if (_fps != null) _fps.text = (PerfTelemetry.Instance != null ? PerfTelemetry.Instance.targetFps : 60) + " FPS";
            if (_bloodBadge != null) _bloodBadge.text = FighterFluidSim.BloodLabel;
            if (_blood != null) _blood.EnableInClassList("btn--on", FighterFluidSim.BloodSetting > 0);
            if (_reset != null)
            {
                bool armed = Time.unscaledTime < _armedUntil;
                if (_resetWord != null) _resetWord.text = armed ? "TAP AGAIN TO RESET" : "RESET LEAGUE";
                // Always show danger styling on RESET LEAGUE so destructive action is clearly signposted.
                _reset.EnableInClassList("btn--danger", true);
                _reset.EnableInClassList("btn--on", armed);
                if (_resetGlyph != null) _resetGlyph.MarkDirtyRepaint();
            }
        }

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
