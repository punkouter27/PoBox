using System;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;
using PoBox.Audio;

namespace PoBox.Fx
{
    /// <summary>
    /// Interactive UI Toolkit workbench for FacialExpressionLab.unity. Zero PhysX, zero IMGUI OnGUI.
    /// Switches between the 9-fighter lineup and tight face close-ups, inspects all 6 moods, tunes live mood targets
    /// and per-fighter amplitudes saved to Resources/FaceExpressionPresets.json (used directly by live bouts),
    /// triggers PoBox procedural + animal voice lip-sync, and captures live PNGs to docs/face_captures/.
    /// Uses legacy UnityEngine.Input because PoBox.Runtime does not reference Unity.InputSystem.
    /// </summary>
    public sealed class FacialExpressionLabController : MonoBehaviour
    {
        public static bool UsesPhysX => false;

        public string[] fighterIds = Array.Empty<string>();
        public FaceExpressionController[] faces = Array.Empty<FaceExpressionController>();
        public Transform[] headTargets = Array.Empty<Transform>();
        public float[] closeDistances = Array.Empty<float>();
        public float[] centerOffsetsY = Array.Empty<float>();
        public Camera labCamera;
        public UIDocument uiDocument;

        public int FocusedIndex { get; private set; } = -1; // -1 = All 9 lineup
        public FaceMood ActiveMood { get; private set; } = FaceMood.Happy;
        public bool AutoCycle { get; private set; } = true;
        public bool ShowOverlay { get; private set; }

        AudioSource _voiceSource;
        VoiceMatrix _voiceMatrix;
        Label _telemetryLabel;
        Label _statusLabel;
        Button[] _focusButtons = Array.Empty<Button>();
        Button[] _moodButtons = Array.Empty<Button>();
        Button _autoButton;
        Button _overlayButton;

        Slider _smileSlider, _browSlider, _eyeSlider, _mouthSlider, _ampSlider;
        Label _ampHeader;

        Vector3 _camTargetPos = new(0f, 1.66f, 8.20f);
        Vector3 _camTargetLook = new(0f, 1.63f, 0f);
        float _camTargetFov = 25f;
        float _autoTimer;

        static readonly FaceMood[] AllMoods =
        {
            FaceMood.Neutral, FaceMood.Happy, FaceMood.Sad, FaceMood.Angry, FaceMood.Hurt, FaceMood.Celebrate,
            FaceMood.Dazed, FaceMood.KnockedOut
        };

        void OnEnable()
        {
            _voiceMatrix ??= new VoiceMatrix();
            _voiceSource = GetComponent<AudioSource>();
            if (_voiceSource == null)
            {
                _voiceSource = gameObject.AddComponent<AudioSource>();
                _voiceSource.playOnAwake = false;
                _voiceSource.spatialBlend = 0f;
            }
            BuildHud();
            AutoCycle = true;
            if (_autoButton != null) _autoButton.text = "AUTO: ON";
            SelectFocus(-1, snap: true);
            SetMood(FaceMood.Happy);
        }

        void BuildHud()
        {
            if (uiDocument == null) return;
            var root = uiDocument.rootVisualElement;
            if (root == null) return;
            root.Clear();
            root.style.flexGrow = 1f;
            root.style.justifyContent = Justify.SpaceBetween;
            root.style.paddingLeft = 18;
            root.style.paddingRight = 18;
            root.style.paddingTop = 14;
            root.style.paddingBottom = 16;

            // Top row: Telemetry card (left) + Expression Setup Workbench (right)
            var topRow = new VisualElement();
            topRow.style.flexDirection = FlexDirection.Row;
            topRow.style.justifyContent = Justify.SpaceBetween;
            topRow.style.alignItems = Align.FlexStart;

            var topCard = MakeCard(12, 14, 10);
            var title = new Label("POBOX FACIAL EXPRESSION LAB");
            title.style.fontSize = 15;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.color = new Color(0.95f, 0.97f, 1f);
            title.style.marginBottom = 4;
            topCard.Add(title);

            _telemetryLabel = new Label("Loading...");
            _telemetryLabel.style.fontSize = 12;
            _telemetryLabel.style.color = new Color(0.76f, 0.85f, 0.96f);
            _telemetryLabel.style.whiteSpace = WhiteSpace.Normal;
            topCard.Add(_telemetryLabel);

            var hint = new Label("Keys: 1-8 moods  |  A all 9  |  Left/Right cycle  |  Space speak");
            hint.style.fontSize = 11;
            hint.style.color = new Color(0.56f, 0.66f, 0.78f);
            hint.style.marginTop = 4;
            topCard.Add(hint);
            topRow.Add(topCard);

            // Right-side Expression Setup Workbench
            var bench = MakeCard(12, 14, 10);
            bench.style.width = 278;
            var bTitle = new Label("EXPRESSION SETUP");
            bTitle.style.fontSize = 13;
            bTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            bTitle.style.color = new Color(0.95f, 0.97f, 1f);
            bTitle.style.marginBottom = 6;
            bench.Add(bTitle);

            _smileSlider = MakeSlider(bench, "Smile / Frown", -1f, 1f, _ => OnMoodSliderChanged());
            _browSlider = MakeSlider(bench, "Brow (Angry / Up)", -1f, 1f, _ => OnMoodSliderChanged());
            _eyeSlider = MakeSlider(bench, "Eye Open", 0f, 1f, _ => OnMoodSliderChanged());
            _mouthSlider = MakeSlider(bench, "Mouth / Jaw Open", 0f, 1f, _ => OnMoodSliderChanged());

            _ampHeader = new Label("Fighter Scale");
            _ampHeader.style.fontSize = 11;
            _ampHeader.style.color = new Color(0.78f, 0.86f, 0.96f);
            _ampHeader.style.marginTop = 4;
            bench.Add(_ampHeader);
            _ampSlider = new Slider(0.4f, 1.6f) { value = 1.0f };
            _ampSlider.RegisterValueChangedCallback(evt => OnAmpSliderChanged(evt.newValue));
            bench.Add(_ampSlider);

            var btnRow = MakeRow();
            btnRow.style.marginTop = 8;
            btnRow.Add(MakeButton("SAVE PRESETS", SavePresets, accent: new Color(0.18f, 0.56f, 0.42f, 0.95f)));
            btnRow.Add(MakeButton("RESET MOOD", ResetCurrentMood));
            btnRow.Add(MakeButton("CAPTURE PNG", CaptureScreenshot));
            bench.Add(btnRow);

            _statusLabel = new Label("Ready (edits persist to FaceExpressionPresets.json)");
            _statusLabel.style.fontSize = 10;
            _statusLabel.style.color = new Color(0.62f, 0.78f, 0.72f);
            _statusLabel.style.whiteSpace = WhiteSpace.Normal;
            _statusLabel.style.marginTop = 5;
            bench.Add(_statusLabel);
            topRow.Add(bench);
            root.Add(topRow);

            // Bottom control dock
            var dock = MakeCard(14, 10, 8);
            dock.style.alignSelf = Align.Center;

            var row1 = MakeRow();
            int focusCount = fighterIds.Length + 1;
            _focusButtons = new Button[focusCount];
            _focusButtons[0] = MakeButton($"ALL {fighterIds.Length}", () => SelectFocus(-1));
            row1.Add(_focusButtons[0]);
            for (int i = 0; i < fighterIds.Length; i++)
            {
                int idx = i;
                _focusButtons[i + 1] = MakeButton(fighterIds[i], () => SelectFocus(idx));
                row1.Add(_focusButtons[i + 1]);
            }
            dock.Add(row1);

            var row2 = MakeRow();
            row2.style.marginTop = 6;
            _moodButtons = new Button[AllMoods.Length];
            for (int i = 0; i < AllMoods.Length; i++)
            {
                var m = AllMoods[i];
                _moodButtons[i] = MakeButton(m.ToString().ToUpperInvariant(), () => SetMood(m));
                row2.Add(_moodButtons[i]);
            }
            row2.Add(MakeButton("SPEAK", TriggerSpeak, accent: new Color(0.18f, 0.56f, 0.42f, 0.95f)));
            _autoButton = MakeButton("AUTO: ON", ToggleAuto);
            row2.Add(_autoButton);
            _overlayButton = MakeButton("SDF: OFF", ToggleOverlay);
            row2.Add(_overlayButton);
            dock.Add(row2);

            root.Add(dock);
        }

        static VisualElement MakeCard(float radius, float padX, float padY)
        {
            var el = new VisualElement();
            el.style.backgroundColor = new Color(0.06f, 0.08f, 0.13f, 0.86f);
            el.style.borderTopLeftRadius = radius;
            el.style.borderTopRightRadius = radius;
            el.style.borderBottomLeftRadius = radius;
            el.style.borderBottomRightRadius = radius;
            el.style.paddingLeft = padX;
            el.style.paddingRight = padX;
            el.style.paddingTop = padY;
            el.style.paddingBottom = padY;
            el.style.borderTopWidth = 1;
            el.style.borderBottomWidth = 1;
            el.style.borderLeftWidth = 1;
            el.style.borderRightWidth = 1;
            var border = new Color(0.45f, 0.65f, 0.95f, 0.30f);
            el.style.borderTopColor = border;
            el.style.borderBottomColor = border;
            el.style.borderLeftColor = border;
            el.style.borderRightColor = border;
            return el;
        }

        static Slider MakeSlider(VisualElement parent, string label, float min, float max, Action<float> onChanged)
        {
            var lbl = new Label(label);
            lbl.style.fontSize = 11;
            lbl.style.color = new Color(0.78f, 0.86f, 0.96f);
            lbl.style.marginTop = 3;
            parent.Add(lbl);
            var s = new Slider(min, max);
            s.RegisterValueChangedCallback(evt => onChanged?.Invoke(evt.newValue));
            parent.Add(s);
            return s;
        }

        static VisualElement MakeRow()
        {
            var r = new VisualElement();
            r.style.flexDirection = FlexDirection.Row;
            r.style.justifyContent = Justify.Center;
            r.style.flexWrap = Wrap.Wrap;
            return r;
        }

        static Button MakeButton(string text, Action onClick, Color? accent = null)
        {
            var b = new Button(onClick) { text = text };
            b.style.marginLeft = 3;
            b.style.marginRight = 3;
            b.style.marginTop = 2;
            b.style.paddingLeft = 8;
            b.style.paddingRight = 8;
            b.style.paddingTop = 5;
            b.style.paddingBottom = 5;
            b.style.fontSize = 10;
            b.style.unityFontStyleAndWeight = FontStyle.Bold;
            b.style.color = Color.white;
            b.style.backgroundColor = accent ?? new Color(0.16f, 0.21f, 0.31f, 0.95f);
            b.style.borderTopLeftRadius = 7;
            b.style.borderTopRightRadius = 7;
            b.style.borderBottomLeftRadius = 7;
            b.style.borderBottomRightRadius = 7;
            b.style.borderTopWidth = 0;
            b.style.borderBottomWidth = 0;
            b.style.borderLeftWidth = 0;
            b.style.borderRightWidth = 0;
            return b;
        }

        string ActiveFighterId =>
            FocusedIndex >= 0 && FocusedIndex < fighterIds.Length ? fighterIds[FocusedIndex]
            : (fighterIds.Length > 0 ? fighterIds[0] : "MATT");

        void OnMoodSliderChanged()
        {
            if (_smileSlider == null || _browSlider == null || _eyeSlider == null || _mouthSlider == null) return;
            StopAutoCycle();
            FaceExpressionController.SetLiveMoodTargets(
                ActiveMood, _smileSlider.value, _browSlider.value, _eyeSlider.value, _mouthSlider.value);
            ApplyAllFaces();
            SetStatus($"Tuned {ActiveMood} (unsaved)");
        }

        void OnAmpSliderChanged(float val)
        {
            StopAutoCycle();
            string id = ActiveFighterId;
            FaceExpressionController.SetFighterAmplitude(id, val);
            if (_ampHeader != null) _ampHeader.text = $"Fighter Scale ({id}): {val:0.00}×";
            ApplyAllFaces();
            SetStatus($"Set {id} amplitude = {val:0.00}× (unsaved)");
        }

        void SyncSliders()
        {
            FaceExpressionController.GetTargetsFor(ActiveMood, out float s, out float b, out float e, out float m);
            _smileSlider?.SetValueWithoutNotify(s);
            _browSlider?.SetValueWithoutNotify(b);
            _eyeSlider?.SetValueWithoutNotify(e);
            _mouthSlider?.SetValueWithoutNotify(m);

            string id = ActiveFighterId;
            float amp = FaceExpressionController.GetFighterAmplitude(id);
            _ampSlider?.SetValueWithoutNotify(amp);
            if (_ampHeader != null) _ampHeader.text = $"Fighter Scale ({id}): {amp:0.00}×";
        }

        void SavePresets()
        {
            try
            {
                string json = JsonUtility.ToJson(FaceExpressionController.Presets, true);
#if UNITY_EDITOR
                string path = Path.Combine(Application.dataPath, "_Project/Data/Resources/FaceExpressionPresets.json");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, json);
                UnityEditor.AssetDatabase.Refresh();
                SetStatus("Saved FaceExpressionPresets.json!");
#else
                string path = Path.Combine(Application.persistentDataPath, "FaceExpressionPresets.json");
                File.WriteAllText(path, json);
                SetStatus($"Saved {Path.GetFileName(path)}!");
#endif
            }
            catch (Exception ex)
            {
                SetStatus($"Save failed: {ex.Message}");
            }
        }

        void ResetCurrentMood()
        {
            StopAutoCycle();
            FaceExpressionController.DefaultTargetsFor(ActiveMood, out float s, out float b, out float e, out float m);
            FaceExpressionController.SetLiveMoodTargets(ActiveMood, s, b, e, m);
            SyncSliders();
            ApplyAllFaces();
            SetStatus($"Reset {ActiveMood} to defaults");
        }

        void CaptureScreenshot()
        {
            string root = Path.GetDirectoryName(Application.dataPath);
            string dir = Path.Combine(root, "docs", "face_captures");
            Directory.CreateDirectory(dir);
            string who = FocusedIndex >= 0 ? ActiveFighterId : "LINEUP";
            string file = $"lab_{who}_{ActiveMood}_{DateTime.Now:HHmmss}.png";
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, file));
            SetStatus($"Captured {file}");
        }

        void StopAutoCycle()
        {
            if (!AutoCycle) return;
            AutoCycle = false;
            if (_autoButton != null) _autoButton.text = "AUTO: OFF";
            RefreshHighlights();
        }

        void SetStatus(string msg)
        {
            if (_statusLabel != null) _statusLabel.text = msg;
        }

        void ApplyAllFaces()
        {
            float pulse = ActiveMood == FaceMood.Celebrate ? 0.55f : 0f;
            for (int i = 0; i < faces.Length; i++)
                if (faces[i] != null) faces[i].ApplyExpressionNow(ActiveMood, pulse);
        }

        public void SelectFocus(int index, bool snap = false)
        {
            FocusedIndex = Mathf.Clamp(index, -1, headTargets.Length - 1);
            if (FocusedIndex < 0 || headTargets.Length == 0)
            {
                _camTargetLook = new Vector3(0f, 1.63f, 0f);
                _camTargetPos = new Vector3(0f, 1.66f, 8.20f);
                _camTargetFov = 25f;
            }
            else
            {
                float dist = closeDistances != null && FocusedIndex < closeDistances.Length ? closeDistances[FocusedIndex] : 0.72f;
                float yOff = centerOffsetsY != null && FocusedIndex < centerOffsetsY.Length ? centerOffsetsY[FocusedIndex] : 0.06f;
                var ht = headTargets[FocusedIndex];
                Vector3 c = ht != null ? ht.position + Vector3.up * yOff : Vector3.up * 1.62f;
                _camTargetLook = c;
                _camTargetPos = c + new Vector3(0f, 0.01f, dist);
                _camTargetFov = 25f;
            }

            if (snap && labCamera != null)
            {
                labCamera.transform.position = _camTargetPos;
                labCamera.transform.LookAt(_camTargetLook);
                labCamera.fieldOfView = _camTargetFov;
            }
            SyncSliders();
            RefreshHighlights();
        }

        public void SetMood(FaceMood mood)
        {
            ActiveMood = mood;
            ApplyAllFaces();
            SyncSliders();
            RefreshHighlights();
        }

        void TriggerSpeak()
        {
            int start = FocusedIndex >= 0 ? FocusedIndex : 0;
            int end = FocusedIndex >= 0 ? FocusedIndex + 1 : faces.Length;
            for (int i = start; i < end; i++)
                if (faces[i] != null) faces[i].TriggerSpeechPulse(0.95f);

            string id = ActiveFighterId;
            bool isHigh = string.Equals(id, "KIM", StringComparison.OrdinalIgnoreCase)
                || string.Equals(id, "GRANDMA", StringComparison.OrdinalIgnoreCase)
                || string.Equals(id, "RACHEL", StringComparison.OrdinalIgnoreCase);
            var emo5 = ActiveMood switch
            {
                FaceMood.Happy => Emotion5.Happy,
                FaceMood.Celebrate => Emotion5.Celebrate,
                FaceMood.Sad => Emotion5.Hurt,
                FaceMood.Angry => Emotion5.Angry,
                FaceMood.Hurt or FaceMood.Dazed or FaceMood.KnockedOut => Emotion5.Hurt,
                _ => Emotion5.Happy,
            };

            if (_voiceSource != null)
            {
                _voiceMatrix ??= new VoiceMatrix();
                var profile = VoiceProfile.For(id, 78f, isHigh);
                var vox = _voiceMatrix.Pick(id, emo5, 4, profile);
                if (vox != null) _voiceSource.PlayOneShot(vox, 0.8f);
                var ani = AnimalVoiceSynth.MakeClip(id, emo5, 4, 0);
                if (ani != null) _voiceSource.PlayOneShot(ani, 0.55f);
            }
        }

        void ToggleAuto()
        {
            AutoCycle = !AutoCycle;
            _autoTimer = 0f;
            if (_autoButton != null) _autoButton.text = AutoCycle ? "AUTO: ON" : "AUTO: OFF";
            RefreshHighlights();
        }

        void ToggleOverlay()
        {
            ShowOverlay = !ShowOverlay;
            for (int i = 0; i < faces.Length; i++)
                if (faces[i] != null) faces[i].SetOverlayEnabled(ShowOverlay);
            if (_overlayButton != null) _overlayButton.text = ShowOverlay ? "SDF: ON" : "SDF: OFF";
            RefreshHighlights();
        }

        void RefreshHighlights()
        {
            var activeCol = new Color(0.24f, 0.52f, 0.92f, 1f);
            var idleCol = new Color(0.16f, 0.21f, 0.31f, 0.95f);
            for (int i = 0; i < _focusButtons.Length; i++)
                if (_focusButtons[i] != null) _focusButtons[i].style.backgroundColor = (i - 1 == FocusedIndex) ? activeCol : idleCol;
            for (int i = 0; i < _moodButtons.Length; i++)
                if (_moodButtons[i] != null) _moodButtons[i].style.backgroundColor = (AllMoods[i] == ActiveMood) ? activeCol : idleCol;
            if (_autoButton != null) _autoButton.style.backgroundColor = AutoCycle ? activeCol : idleCol;
            if (_overlayButton != null) _overlayButton.style.backgroundColor = ShowOverlay ? activeCol : idleCol;
        }

        bool _capturing;

        void Start()
        {
            foreach (string a in Environment.GetCommandLineArgs())
                if (a == "-faceCapture") { StartCoroutine(CaptureRoutine()); break; }
        }

        System.Collections.IEnumerator CaptureRoutine()
        {
            _capturing = true;
            AutoCycle = false;
            for (int i = 0; i < 5; i++) yield return null;
            foreach (var f in faces) if (f != null) f.disableBlink = true;
            string root = Path.GetDirectoryName(Application.dataPath);
            string dir = Path.Combine(root, "docs", "face_captures");
            Directory.CreateDirectory(dir);
            foreach (var old in Directory.GetFiles(dir, "*.png")) File.Delete(old);
            var sb = new System.Text.StringBuilder("{\"captures\":[");
            bool first = true;
            var moods = (FaceMood[])Enum.GetValues(typeof(FaceMood));
            var rt = new RenderTexture(1800, 600, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            foreach (var mood in moods)
            {
                SetMood(mood);
                for (int i = 0; i < 4; i++) yield return null;
                yield return Shot(rt, new Vector3(0f, 1.66f, 8.20f), new Vector3(0f, 1.63f, 0f), 1800, 600, Path.Combine(dir, $"lineup_{mood}.png"));
                sb.Append((first ? "" : ",") + $"{{\"fighter\":\"LINEUP\",\"mood\":\"{mood}\"}}"); first = false;
                for (int k = 0; k < fighterIds.Length; k++)
                {
                    float dist = closeDistances.Length > k ? closeDistances[k] : 0.72f;
                    float yOff = centerOffsetsY.Length > k ? centerOffsetsY[k] : 0.06f;
                    Vector3 c = headTargets[k].position + Vector3.up * yOff;
                    yield return Shot(rt, c + new Vector3(0f, 0.01f, dist), c, 512, 512, Path.Combine(dir, $"{fighterIds[k]}_{mood}.png"));
                    sb.Append($",{{\"fighter\":\"{fighterIds[k]}\",\"mood\":\"{mood}\"}}");
                }
            }
            sb.Append("]}");
            File.WriteAllText(Path.Combine(dir, "manifest.json"), sb.ToString());
            Debug.Log("[FacialExpressionLab] play-mode capture done");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#else
            Application.Quit();
#endif
        }

        System.Collections.IEnumerator Shot(RenderTexture lineupRt, Vector3 pos, Vector3 look, int w, int h, string path)
        {
            var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
            labCamera.transform.position = pos;
            labCamera.transform.rotation = Quaternion.LookRotation(look - pos, Vector3.up);
            labCamera.fieldOfView = 25f;
            yield return null;
            labCamera.targetTexture = rt;
            labCamera.Render();
            labCamera.targetTexture = null;
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Destroy(tex);
            RenderTexture.ReleaseTemporary(rt);
        }

        void Update()
        {
            if (_capturing) return;
            HandleKeyboard();

            if (AutoCycle)
            {
                _autoTimer += Time.unscaledDeltaTime;
                if (_autoTimer >= 2.2f)
                {
                    _autoTimer = 0f;
                    int next = ((int)ActiveMood + 1) % AllMoods.Length;
                    SetMood(AllMoods[next]);
                }
            }

            if (labCamera != null)
            {
                float k = 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime);
                labCamera.transform.position = Vector3.Lerp(labCamera.transform.position, _camTargetPos, k);
                var wantRot = Quaternion.LookRotation(_camTargetLook - labCamera.transform.position, Vector3.up);
                labCamera.transform.rotation = Quaternion.Slerp(labCamera.transform.rotation, wantRot, k);
                labCamera.fieldOfView = Mathf.Lerp(labCamera.fieldOfView, _camTargetFov, k);
            }

            UpdateTelemetry();
        }

        void HandleKeyboard()
        {
            if (Input.GetKeyDown(KeyCode.Alpha1)) SetMood(FaceMood.Neutral);
            if (Input.GetKeyDown(KeyCode.Alpha2)) SetMood(FaceMood.Happy);
            if (Input.GetKeyDown(KeyCode.Alpha3)) SetMood(FaceMood.Sad);
            if (Input.GetKeyDown(KeyCode.Alpha4)) SetMood(FaceMood.Angry);
            if (Input.GetKeyDown(KeyCode.Alpha5)) SetMood(FaceMood.Hurt);
            if (Input.GetKeyDown(KeyCode.Alpha6)) SetMood(FaceMood.Celebrate);
            if (Input.GetKeyDown(KeyCode.Alpha7)) SetMood(FaceMood.Dazed);
            if (Input.GetKeyDown(KeyCode.Alpha8)) SetMood(FaceMood.KnockedOut);
            if (Input.GetKeyDown(KeyCode.A)) SelectFocus(-1);
            if (Input.GetKeyDown(KeyCode.Space)) TriggerSpeak();
            if (Input.GetKeyDown(KeyCode.RightArrow) && fighterIds.Length > 0) SelectFocus((FocusedIndex + 1) % fighterIds.Length);
            if (Input.GetKeyDown(KeyCode.LeftArrow) && fighterIds.Length > 0) SelectFocus(FocusedIndex <= 0 ? fighterIds.Length - 1 : FocusedIndex - 1);
        }

        void UpdateTelemetry()
        {
            if (_telemetryLabel == null || faces.Length == 0) return;
            int idx = FocusedIndex >= 0 && FocusedIndex < faces.Length ? FocusedIndex : 0;
            var f = faces[idx];
            string who = FocusedIndex >= 0 && FocusedIndex < fighterIds.Length
                ? fighterIds[FocusedIndex]
                : $"ALL {fighterIds.Length} (showing {fighterIds[idx]})";
            if (f == null) { _telemetryLabel.text = who; return; }
            var (smile, frown, jaw, browDown, browUp, blink) = f.AppliedWeights;
            _telemetryLabel.text =
                $"Focus: {who}  |  Mood: {ActiveMood}  |  BlendShapes: {f.BlendShapeCount}  |  Mode: {(ShowOverlay ? "3D + SDF" : "3D BlendShapes")}\n" +
                $"mouthSmile {smile:0}%  |  mouthFrown {frown:0}%  |  jawOpen {jaw:0}%  |  browDown {browDown:0}%  |  browUp {browUp:0}%  |  eyeBlink {blink:0}%";
        }
    }
}
