using System.Collections.Generic;
using System.Linq;
using Mujoco;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using PoBox.Audio;
using PoBox.Broadcast;
using PoBox.Mj;
using PoBox.UI;

namespace PoBox.EditorTools
{
    /// <summary>
    /// Authors the walk race (Assets/_Project/Scenes/WalkRace.unity), the first behaviour test scene: the 50 m straight of
    /// a 400 m track (eight lanes of 1.22 m, the start and finish lines, a finish gantry, the kerb and distance cones, the
    /// infield, a stand with a roof, floodlights, lane numbers painted behind the start, a finish tape a lane in hinged
    /// halves), every boxer's base prefab switched off at the start of its lane, the race
    /// (<see cref="MjTrack"/>, with the testbed's cube pool for its hazards), its camera (<see cref="TrackCamera"/>), what
    /// on the track answers the race (<see cref="TrackDressing"/>), its sound (<see cref="RaceAudio"/>) and its screen
    /// (<see cref="WalkRaceView"/>).
    /// MuJoCo's global settings, the world with its floor geom, the sun and the camera are copied from the testbed, so the
    /// physics is the testbed's. Everything is made of primitives with their colliders taken off (no PhysX in a MuJoCo
    /// scene) and the M_Track* materials, and saved in the scene: edit it there from then on, or run this again to start
    /// over (it overwrites the scene). The scene goes into the build after the free-for-all.
    ///
    /// Batchmode: Unity.exe -batchmode -projectPath . -executeMethod PoBox.EditorTools.WalkRaceScene.Build -quit
    /// </summary>
    public static class WalkRaceScene
    {
        public const string ScenePath = "Assets/_Project/Scenes/WalkRace.unity";
        const string Materials = "Assets/_Project/Environments/Materials";
        const string Boxers = "Assets/_Project/Agents/Boxers";
        const string Uxml = "Assets/_Project/UI/WalkRace.uxml";
        const string Panel = "Assets/_Project/UI/PoBoxPanel.asset";
        const string Mixer = "Assets/_Project/Environments/Audio/PoBox.mixer";
        const string Sounds = "Assets/_Project/Environments/Audio/Real";
        const string Voice = "Assets/_Project/Environments/Announcer/Voice";
        static readonly string[] Field = { "Matt", "Zombie", "Nick", "Trump", "Grandma", "Grandpa", "Kim", "Sokol" };

        const int Lanes = 8;
        const float LaneW = 1.22f, Line = 0.05f, Distance = 50f;
        const float X0 = -40f, X1 = 110f;                 // the stretch of track built, metres along +x
        static float Half => Lanes * LaneW * 0.5f;        // centre to the outside line of lane 1 or 8

        /// <summary>Opens the walk race and plays it: the menu item, or `Unity.exe -projectPath . -executeMethod
        /// PoBox.EditorTools.WalkRaceScene.Play` to start the editor straight into the race.</summary>
        [MenuItem("PoBox/Scene/Play Walk Race")]
        public static void Play()
        {
            if (EditorApplication.isPlaying) return;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            EditorApplication.isPlaying = true;
        }

        [MenuItem("PoBox/Scene/Build Walk Race")]
        public static void BuildFromMenu() => Debug.Log(Make());

        /// <summary>For -executeMethod: builds the scene and logs what it made.</summary>
        public static void Build()
        {
            string said = Make();
            Debug.Log(said);
            if (Application.isBatchMode && said.StartsWith("walk race: failed")) EditorApplication.Exit(1);
        }

        public static string Make()
        {
            Scene src = EditorSceneManager.OpenScene(Paths.TestbedScene, OpenSceneMode.Single);
            Scene dst = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            var copied = new List<string>();
            GameObject camera = null;
            foreach (GameObject root in src.GetRootGameObjects())
            {
                bool floor = root.GetComponentsInChildren<MjGeom>(true).Any(g => g.name == "floor");
                bool keep = floor || root.GetComponent<MjGlobalSettings>() != null || root.GetComponent<Light>() != null || root.GetComponent<Camera>() != null;
                if (!keep) continue;
                GameObject copy = Object.Instantiate(root);
                copy.name = root.name;
                SceneManager.MoveGameObjectToScene(copy, dst);
                copied.Add(copy.name);
                if (copy.GetComponent<Camera>() != null) camera = copy;
                // The floor geom stays MuJoCo's ground; the track draws over it.
                foreach (MjGeom g in copy.GetComponentsInChildren<MjGeom>(true))
                    if (g.name == "floor" && g.TryGetComponent(out MeshRenderer r)) r.enabled = false;
            }
            EditorSceneManager.CloseScene(src, true);
            SceneManager.SetActiveScene(dst);
            if (camera == null || !copied.Any()) return "walk race: failed, the testbed has no camera or floor to copy";

            Transform trackRoot = BuildTrack();
            BuildStadium();
            MjTrack track = BuildField(out int placed);
            if (placed != Field.Length) return $"walk race: failed, {placed} of {Field.Length} boxer prefabs found under {Boxers}";
            track.cubes = Object.FindObjectsByType<MjCubePool>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(c => c.gameObject.scene == dst);
            BuildDressing(trackRoot, track);
            TrackCamera shots = BuildCamera(camera, track);
            int sounds = BuildAudio(track);
            if (!BuildScreen(track, shots)) return $"walk race: failed, no {Uxml} or {Panel}";

            EditorSceneManager.SaveScene(dst, ScenePath);
            AddToBuild();
            return $"walk race: wrote {ScenePath} (copied {string.Join(", ", copied)}; {placed} runners; cubes {(track.cubes != null ? track.cubes.transform.childCount.ToString() : "none")}; {sounds} sounds; in the build)";
        }

        // ------------------------------------------------------------ the track

        static Transform BuildTrack()
        {
            Transform t = new GameObject("Track").transform;
            float len = X1 - X0, mid = (X0 + X1) * 0.5f, edge = Half + 0.3f;
            Box(t, "Surface", new Vector3(mid, -0.01f, 0f), new Vector3(len, 0.02f, edge * 2f), Mat("M_TrackSurface", new Color(0.70f, 0.24f, 0.16f), 0.15f));
            Material white = Mat("M_TrackLine", new Color(0.95f, 0.95f, 0.93f), 0.2f);
            for (int k = 0; k <= Lanes; k++)
                Box(t, $"Lane Line {k}", new Vector3(mid, 0.001f, -Half + k * LaneW), new Vector3(len, 0.004f, Line), white);
            Box(t, "Start Line", new Vector3(0f, 0.0015f, 0f), new Vector3(Line, 0.004f, Half * 2f), white);
            Box(t, "Finish Line", new Vector3(Distance, 0.0015f, 0f), new Vector3(Line * 2f, 0.004f, Half * 2f), white);
            // The kerb on the infield side and a cone every ten metres on it.
            Box(t, "Kerb", new Vector3(mid, 0.03f, -edge - 0.05f), new Vector3(len, 0.06f, 0.1f), Mat("M_TrackKerb", new Color(0.82f, 0.82f, 0.80f), 0.3f));
            Material cone = Mat("M_TrackCone", new Color(1f, 0.55f, 0.1f), 0.4f);
            for (int m = 10; m < Distance; m += 10)
                Primitive(t, PrimitiveType.Cylinder, $"Cone {m} m", new Vector3(m, 0.15f, -edge - 0.25f), new Vector3(0.18f, 0.15f, 0.18f), cone);
            // The finish gantry: two posts and a chequered beam over the line.
            Material steel = Mat("M_TrackSteel", new Color(0.55f, 0.57f, 0.6f), 0.6f, metal: 0.8f);
            Material black = Mat("M_TrackChequer", new Color(0.06f, 0.06f, 0.07f), 0.3f);
            float post = Half + 0.6f;
            for (int s = -1; s <= 1; s += 2)
                Primitive(t, PrimitiveType.Cylinder, s < 0 ? "Gantry Post In" : "Gantry Post Out", new Vector3(Distance, 1.6f, s * post), new Vector3(0.16f, 1.6f, 0.16f), steel);
            int squares = 14;
            float w = post * 2f / squares;
            for (int i = 0; i < squares; i++)
                Box(t, $"Gantry {i}", new Vector3(Distance, 3.25f, -post + (i + 0.5f) * w), new Vector3(0.12f, 0.36f, w), i % 2 == 0 ? white : black);
            // The infield, and a concrete apron between the outside lane and the stand.
            Box(t, "Infield", new Vector3(mid, -0.02f, -edge - 0.1f - 27.5f), new Vector3(len, 0.02f, 55f), Mat("M_TrackGrass", new Color(0.24f, 0.50f, 0.20f), 0.05f));
            Box(t, "Apron", new Vector3(mid, -0.015f, edge + 1.65f), new Vector3(len, 0.02f, 3.3f), Mat("M_TrackConcrete", new Color(0.55f, 0.55f, 0.56f), 0.1f));

            // Each lane's number painted behind the start line, the right way up from behind the runners.
            var numbers = new GameObject("Lane Numbers").transform;
            numbers.SetParent(t, false);
            for (int k = 0; k < Lanes; k++)
                Digit(numbers, k + 1, -1.3f, -Half + (k + 0.5f) * LaneW, white);
            return t;
        }

        // The seven segments: a top, b top right, c bottom right, d bottom, e bottom left, f top left, g middle.
        static readonly string[] Segments = { "", "bc", "abged", "abgcd", "fgbc", "afgcd", "afgedc", "abc", "abcdefg" };

        /// <summary>A digit 0.8 m long and 0.5 m wide flat on the track, its top toward +x and its right toward -z (as seen
        /// from behind the start, looking down the track).</summary>
        static void Digit(Transform parent, int n, float x, float z, Material m)
        {
            const float H = 0.8f, W = 0.5f, T = 0.08f;
            var d = new GameObject($"Lane {n}").transform;
            d.SetParent(parent, false);
            foreach (char seg in Segments[n])
            {
                // (u across to the right, v up the digit), and whether the stroke runs across or up.
                (float u, float v, bool across) = seg switch
                {
                    'a' => (0f, H / 2f, true), 'd' => (0f, -H / 2f, true), 'g' => (0f, 0f, true),
                    'b' => (W / 2f, H / 4f, false), 'c' => (W / 2f, -H / 4f, false),
                    'e' => (-W / 2f, -H / 4f, false), _ => (-W / 2f, H / 4f, false),
                };
                Vector3 size = across ? new Vector3(T, 0.004f, W + T) : new Vector3(H / 2f + T, 0.004f, T);
                Box(d, $"Segment {seg}", new Vector3(x + v, 0.002f, z - u), size, m);
            }
        }

        /// <summary>The finish tape (a lane in two halves hinged on its lane lines) and what moves it.</summary>
        static void BuildDressing(Transform t, MjTrack track)
        {
            var dressing = t.gameObject.AddComponent<TrackDressing>();
            dressing.track = track;
            Material tape = Mat("M_TrackTape", new Color(0.86f, 0.12f, 0.14f), 0.4f);
            var tapeRoot = new GameObject("Finish Tape").transform;
            tapeRoot.SetParent(t, false);
            var inside = new List<Transform>();
            var outside = new List<Transform>();
            float half = LaneW * 0.5f - 0.05f;
            for (int k = 0; k < Lanes; k++)
            {
                float z = -Half + (k + 0.5f) * LaneW;
                for (int side = -1; side <= 1; side += 2)
                {
                    var hinge = new GameObject($"Tape {k + 1} {(side < 0 ? "Inside" : "Outside")}").transform;
                    hinge.SetParent(tapeRoot, false);
                    hinge.localPosition = new Vector3(Distance, 1.1f, z + side * (LaneW * 0.5f - 0.02f));
                    // The half reaches from its hinge toward the lane's middle.
                    GameObject piece = Box(hinge, "Tape", new Vector3(0f, 0f, -side * half * 0.5f), new Vector3(0.015f, 0.05f, half), tape);
                    piece.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
                    GameObjectUtility.SetStaticEditorFlags(piece, 0);      // it swings open: not batched with the static track
                    (side < 0 ? inside : outside).Add(hinge);
                }
            }
            dressing.tapeInside = inside.ToArray();
            dressing.tapeOutside = outside.ToArray();
        }

        static void BuildStadium()
        {
            Transform t = new GameObject("Stadium").transform;
            float front = Half + 0.3f + 3.3f, len = X1 - X0 - 20f, mid = (X0 + X1) * 0.5f;
            Material concrete = Mat("M_TrackConcrete", new Color(0.55f, 0.55f, 0.56f), 0.1f);
            Material seatA = Mat("M_TrackSeat", new Color(0.12f, 0.30f, 0.62f), 0.35f);
            Material seatB = Mat("M_TrackSeatAlt", new Color(0.16f, 0.38f, 0.74f), 0.35f);
            Material steel = Mat("M_TrackSteel", new Color(0.55f, 0.57f, 0.6f), 0.6f, metal: 0.8f);
            Box(t, "Front Wall", new Vector3(mid, 0.6f, front + 0.15f), new Vector3(len, 1.2f, 0.3f), concrete);
            const int tiers = 10;
            const float depth = 0.85f, rise = 0.42f;
            for (int k = 0; k < tiers; k++)
            {
                float top = 1.2f + (k + 1) * rise, z = front + 0.3f + (k + 0.5f) * depth;
                Box(t, $"Tier {k + 1}", new Vector3(mid, top * 0.5f, z), new Vector3(len, top, depth), k % 2 == 0 ? seatA : seatB);
            }
            float back = front + 0.3f + tiers * depth;
            Box(t, "Back Wall", new Vector3(mid, 4f, back + 0.2f), new Vector3(len, 8f, 0.4f), concrete);
            Box(t, "Roof", new Vector3(mid, 9.6f, (front + back) * 0.5f + 0.5f), new Vector3(len, 0.3f, back - front + 2f), steel);
            for (float x = mid - len * 0.5f + 5f; x <= mid + len * 0.5f - 5f; x += 15f)
                Primitive(t, PrimitiveType.Cylinder, $"Column {x:0}", new Vector3(x, 4.8f, back - 0.3f), new Vector3(0.4f, 4.8f, 0.4f), steel);
            // Floodlights on the infield side, their heads turned to the track.
            Material glow = Mat("M_TrackLamp", new Color(1f, 0.97f, 0.88f), 0.5f, emission: new Color(1f, 0.95f, 0.85f) * 3f);
            foreach (float x in new[] { -15f, 20f, 55f, 90f })
            {
                Primitive(t, PrimitiveType.Cylinder, $"Light Pole {x:0}", new Vector3(x, 12f, -22f), new Vector3(0.5f, 12f, 0.5f), steel);
                Box(t, $"Light Head {x:0}", new Vector3(x, 24.5f, -21.6f), new Vector3(3.2f, 1.8f, 0.3f), glow).transform.rotation = Quaternion.Euler(-25f, 0f, 0f);
            }
        }

        // ------------------------------------------------------------ the runners, the camera, the screen

        static MjTrack BuildField(out int placed)
        {
            var race = new GameObject("Race");
            var track = race.AddComponent<MjTrack>();
            track.distance = Distance;
            var runners = new List<MjBoxer>();
            for (int i = 0; i < Field.Length; i++)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Boxers}/{Field[i]}/{Field[i]}.prefab");
                if (prefab == null) continue;
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, race.scene);
                go.name = Field[i];
                // Lane 1 inside (the infield side, -z) to lane 8 outside; the pelvis starts on the start line.
                go.transform.SetPositionAndRotation(new Vector3(0f, 0f, -Half + (i + 0.5f) * LaneW), Quaternion.identity);
                go.SetActive(false);         // MjTrack gives each a prefix of its own and switches it on before MuJoCo compiles
                runners.Add(go.GetComponent<MjBoxer>());
            }
            track.runners = runners.ToArray();
            placed = runners.Count(r => r != null);
            return track;
        }

        static TrackCamera BuildCamera(GameObject camera, MjTrack track)
        {
            camera.name = "Main Camera";
            camera.tag = "MainCamera";
            var cam = camera.GetComponent<Camera>();
            cam.fieldOfView = 50f;
            cam.farClipPlane = 400f;
            cam.clearFlags = CameraClearFlags.Skybox;
            var follow = camera.GetComponent<TrackCamera>();
            if (follow == null) follow = camera.AddComponent<TrackCamera>();
            follow.track = track;
            camera.transform.SetPositionAndRotation(new Vector3(-8f, 5f, 0f), Quaternion.Euler(24f, 90f, 0f));
            return follow;
        }

        /// <summary>The race's sound from the boxing's clips; how many were found.</summary>
        static int BuildAudio(MjTrack track)
        {
            var go = new GameObject("Race Audio");
            var a = go.AddComponent<RaceAudio>();
            a.track = track;
            a.mixer = AssetDatabase.LoadAssetAtPath<UnityEngine.Audio.AudioMixer>(Mixer);
            AudioClip Clip(string path) => AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            a.crowdBed = Clip($"{Sounds}/A_crowdBed.wav");
            a.crowdSwell = Clip($"{Sounds}/A_crowdSwell.wav");
            a.applause = Clip($"{Sounds}/A_crowdApplause.wav");
            a.groan = Clip($"{Sounds}/A_crowdGroan.wav");
            a.beep = Clip($"{Sounds}/A_countBeep.wav");
            a.bell = Clip($"{Sounds}/A_lapBell.wav");
            a.winner = Clip($"{Voice}/A_winner.wav");
            a.down = Clip($"{Voice}/A_down.wav");
            a.names = Field.Select(n => Clip($"{Voice}/A_{n.ToLowerInvariant()}.wav")).Where(c => c != null).ToArray();
            return new Object[] { a.crowdBed, a.crowdSwell, a.applause, a.groan, a.beep, a.bell, a.winner, a.down }.Count(c => c != null) + a.names.Length;
        }

        static bool BuildScreen(MjTrack track, TrackCamera shots)
        {
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Uxml);
            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(Panel);
            if (uxml == null || panel == null) return false;
            var hud = new GameObject("HUD");
            var doc = hud.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            doc.visualTreeAsset = uxml;
            var view = hud.AddComponent<WalkRaceView>();
            view.track = track;
            view.shots = shots;
            return true;
        }

        static void AddToBuild()
        {
            var scenes = EditorBuildSettings.scenes.ToList();
            if (scenes.Any(s => s.path == ScenePath)) return;
            int at = scenes.FindIndex(s => s.path == Paths.MeleeScene);
            scenes.Insert(at >= 0 ? at + 1 : scenes.Count, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        // ------------------------------------------------------------ pieces

        static GameObject Box(Transform parent, string name, Vector3 at, Vector3 size, Material m) => Primitive(parent, PrimitiveType.Cube, name, at, size, m);

        /// <summary>A primitive with its collider taken off, static, in the material given.</summary>
        static GameObject Primitive(Transform parent, PrimitiveType kind, string name, Vector3 at, Vector3 scale, Material m)
        {
            GameObject go = GameObject.CreatePrimitive(kind);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            go.transform.localScale = scale;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = m;
            // Flat things on the ground cast nothing worth the cost.
            if (scale.y < 0.1f) r.shadowCastingMode = ShadowCastingMode.Off;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            return go;
        }

        /// <summary>A URP Lit material under Environments/Materials, made once and given these values every build.</summary>
        static Material Mat(string name, Color colour, float smooth, float metal = 0f, Color? emission = null)
        {
            string path = $"{Materials}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(m, path);
            }
            m.SetColor("_BaseColor", colour);
            m.SetFloat("_Smoothness", smooth);
            m.SetFloat("_Metallic", metal);
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            EditorUtility.SetDirty(m);
            return m;
        }
    }
}
