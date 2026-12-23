using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Mujoco;
using PoBox.Fx;
using PoBox.Mj;
using PoBox.Sim;
using Unity.InferenceEngine;
using UnityEditor;
using UnityEngine;
using BodyPart = PoBox.Sim.BodyPart;   // UnityEditor has one too (for avatars)

namespace PoBox.EditorTools
{
    /// <summary>
    /// The retrofit's importer: a boxer's MuJoCo model, as the trainer wrote it, becomes a prefab of the
    /// MuJoCo plugin's components with the owner's mesh riding on it; and the check that what the plugin
    /// compiles from the scene is the trainer's model. Run from the menu or with `unity command eval`.
    /// It is an importer, not a scene builder: what it leaves is a prefab and objects in the open scene,
    /// which are then placed, saved and edited like any others.
    /// </summary>
    public static class MjRetrofit
    {
        const string Models = "Training/models/v2", Rigs = "Training/rigs/v2", BoxersDir = "Assets/_Project/Agents/Boxers";

        // The boxers whose body is the next version (models/v3: de Leva's masses, the trunk's range the right way round,
        // human force each way), one at a time as each passes its exam on it (Sokol, 2026-11-02; Nick the same day, on
        // the owner's word, at five of six lines: carrying on 84%). Their brains were trained on that body and fall in
        // the old one; the rest stay on v2 until theirs pass.
        static readonly HashSet<string> OnV3 = new HashSet<string> { "maya", "nick", "rachel", "matt", "alan", "kim", "grandma", "grandpa" };   // Timmy, Soldat off the roster 2026-12-02; Rachel took Zombie's slot 2026-12-15, Alan Trump's 2026-12-16, Maya Sokol's 2026-12-23
        // The ring's people who are not boxers (2026-11-03): their own bodies (Training/tools/build_crew.py), meshes and folder.
        static readonly Dictionary<string, string> Crew = new Dictionary<string, string>
        {
            { "referee", "Assets/_Project/Environments/Models/SK_Referee.glb" }, { "cardwalker", "Assets/_Project/Environments/Models/SK_RingCardWalker.glb" },
        };
        const string CrewDir = "Assets/_Project/Agents/Crew";
        // Generic human-player humanoids (2026-12-08, Training/tools/build_player.py): outside the 8-boxer AI roster/cup.
        static readonly Dictionary<string, string> Players = new Dictionary<string, string>
        {
            { "bob", "Assets/_Project/Environments/Models/SK_Bob.glb" },
        };
        const string PlayerDir = "Assets/_Project/Agents/Player";
        static string ModelsOf(string name) => Crew.ContainsKey(name) ? "Training/models/crew" : Players.ContainsKey(name) ? "Training/models/player" : OnV3.Contains(name) ? "Training/models/v3" : Models;
        static string RigsOf(string name) => Crew.ContainsKey(name) ? "Training/rigs/crew" : Players.ContainsKey(name) ? "Training/rigs/player" : OnV3.Contains(name) ? "Training/rigs/v3" : Rigs;
        static string DirOf(string name) => $"{(Crew.ContainsKey(name) ? CrewDir : Players.ContainsKey(name) ? PlayerDir : BoxersDir)}/{Title(name)}";
        /// <summary>The trained brains (ONNX) of every boxer and crew member: RL_Models/NAME/{policy,match,getup}.onnx.</summary>
        const string BrainsDir = "Assets/_Project/RL_Models";
        static string BrainDirOf(string name) => Players.ContainsKey(name) ? $"{BrainsDir}/Player/{Title(name)}" : $"{BrainsDir}/{Title(name)}";

        static string Title(string name) => char.ToUpperInvariant(name[0]) + name.Substring(1);

        /// <summary>One boxer's corner prefab put in a scene, wired to the ring, switched off. Null when there is no such prefab.</summary>
        internal static Fighter PlaceCorner(string name, string corner, Transform parent, MjRing ring, Vector3 at)
        {
            string title = Title(name);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{BoxersDir}/{title}/{title} {corner}.prefab");
            if (prefab == null) return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.position = at;
            var f = go.GetComponent<Fighter>();
            f.ring = ring;
            f.ringCentre = Vector3.zero;
            f.ringHalf = ring.ringHalf;
            go.GetComponent<MjBrain>().ring = ring;
            go.SetActive(false);
            return f;
        }

        /// <summary>The boxers there are: a folder of Assets/_Project/Agents/Boxers with a prefab in it, by name.</summary>
        public static string[] Boxers()
        {
            if (!AssetDatabase.IsValidFolder(BoxersDir)) return new string[0];
            return AssetDatabase.GetSubFolders(BoxersDir)
                .Select(Path.GetFileName)
                .Where(t => File.Exists($"{BoxersDir}/{t}/{t}.prefab"))
                .Select(t => t.ToLowerInvariant())
                .OrderBy(n => n, System.StringComparer.Ordinal)
                .ToArray();
        }

        /// <summary>The name on the scoreboard: the rig file's "display" ("LIL MATT"), otherwise the name in capitals.</summary>
        public static string DisplayName(string name)
        {
            string rig = $"{RigsOf(name)}/{name}.json";
            if (File.Exists(rig))
            {
                Match m = Regex.Match(File.ReadAllText(rig), "\"display\"\\s*:\\s*\"([^\"]+)\"");
                if (m.Success) return m.Groups[1].Value.ToUpperInvariant();
            }
            return name.ToUpperInvariant();
        }

        /// <summary>A boxer's card on the first screen: name, size, and the portrait taken with the dev command 'portraits'.</summary>
        public static PoBox.UI.MenuView.Boxer Card(string name)
        {
            var cfg = JsonUtility.FromJson<Sizes>(File.ReadAllText($"{BoxersDir}/{Title(name)}/config.json"));
            string portrait = $"{Paths.PortraitDir}/{name}.png";
            if (File.Exists(portrait))
            {
                AssetDatabase.ImportAsset(portrait);
                var importer = AssetImporter.GetAtPath(portrait) as TextureImporter;
                if (importer != null && (importer.npotScale != TextureImporterNPOTScale.None || importer.mipmapEnabled || importer.wrapMode != TextureWrapMode.Clamp))
                {
                    importer.npotScale = TextureImporterNPOTScale.None;
                    importer.mipmapEnabled = false;
                    importer.wrapMode = TextureWrapMode.Clamp;
                    importer.SaveAndReimport();
                }
            }
            return new PoBox.UI.MenuView.Boxer
            {
                name = name,
                displayName = DisplayName(name),
                detail = cfg.height_m > 0f && cfg.total_mass_kg > 0f ? $"{cfg.height_m:0.00} m · {cfg.total_mass_kg:0} kg" : "",
                portrait = AssetDatabase.LoadAssetAtPath<Texture2D>(portrait),
            };
        }

#pragma warning disable CS0649 // filled by JsonUtility
        [System.Serializable] class Sizes { public float height_m, total_mass_kg; }
#pragma warning restore CS0649

        /// <summary>The owner's mesh for a boxer, Assets/_Project/Environments/Models/NAME.glb (or .fbx), or SK_NAME.glb under the
        /// naming rule (tools/new_boxer.py copies a new mesh in as SK_NAME.glb; Rachel, 2026-12-15).</summary>
        static GameObject Mesh(string name)
        {
            if (Crew.TryGetValue(name, out string crewMesh)) return AssetDatabase.LoadAssetAtPath<GameObject>(crewMesh);
            if (Players.TryGetValue(name, out string playerMesh)) return AssetDatabase.LoadAssetAtPath<GameObject>(playerMesh);
            foreach (string file in new[] { Title(name), "SK_" + Title(name) })
                foreach (string ext in new[] { ".glb", ".fbx" })
                {
                    var go = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/_Project/Environments/Models/{file}{ext}");
                    if (go != null) return go;
                }
            return null;
        }

        /// <summary>Which bone of the mesh is which limb: the rig file's "map".</summary>
        static Dictionary<string, string> BoneMap(string rigJson)
        {
            var map = new Dictionary<string, string>();
            Match block = Regex.Match(rigJson, "\"map\"\\s*:\\s*\\{([^}]*)\\}");
            if (block.Success)
                foreach (Match m in Regex.Matches(block.Groups[1].Value, "\"(\\w+)\"\\s*:\\s*\"([^\"]+)\""))
                    map[m.Groups[1].Value] = m.Groups[2].Value;
            return map;
        }

        /// <summary>Which bone rides on which body, and which limbs are straightened onto the body's before binding (parents before children).</summary>
        static void ConfigureBinder(SkinBinder binder, Dictionary<string, string> bones)
        {
            void Map(string body, string key)
            {
                if (bones.TryGetValue(key, out string bone)) binder.map.Add(new SkinBinder.BoneMap { body = body, bone = bone });
            }
            void Aim(string key, string towardKey, string body, string towardBody)
            {
                if (bones.TryGetValue(key, out string bone) && bones.TryGetValue(towardKey, out string toward))
                    binder.aims.Add(new SkinBinder.Aim { bone = bone, towardBone = toward, body = body, towardBody = towardBody });
            }
            Map("pelvis", "pelvis");
            Map("torso", "spine");
            foreach (string s in new[] { "l", "r" })
            {
                Map($"upper_arm_{s}", $"upper_arm_{s}");
                Map($"forearm_{s}", $"forearm_{s}");
                Aim($"upper_arm_{s}", $"forearm_{s}", $"upper_arm_{s}", $"forearm_{s}");
                Aim($"forearm_{s}", $"hand_{s}", $"forearm_{s}", $"glove_{s}");
            }
            foreach (string s in new[] { "l", "r" })
            {
                Map($"thigh_{s}", $"thigh_{s}");
                Map($"shin_{s}", $"shin_{s}");
                Map($"foot_{s}", $"foot_{s}");
                Aim($"thigh_{s}", $"shin_{s}", $"thigh_{s}", $"shin_{s}");
                Aim($"shin_{s}", $"foot_{s}", $"shin_{s}", $"foot_{s}");
            }
        }

        /// <summary>The boxer's solo model as MjBody, MjGeom, joints and drives under one root in the open scene.</summary>
        public static GameObject Import(string name)
        {
            // The plugin's own default is the built-in pipeline's shader, which this project does not have.
            const string shapeMaterial = "Assets/_Project/Environments/Materials/M_MjShape.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(shapeMaterial);
            if (material == null)
            {
                Directory.CreateDirectory("Assets/_Project/Environments/Materials");
                material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.55f, 0.6f, 0.68f) };
                AssetDatabase.CreateAsset(material, shapeMaterial);
            }
            MjcfImporter.DefaultMujocoMaterial = material;
            var root = new MjcfImporter().ImportString(File.ReadAllText($"{ModelsOf(name)}/{name}_solo.xml"), name);
            root.GetComponentInChildren<MjGlobalSettings>().UseRawGameObjectNames = true;   // the trainer's names, so the two models can be matched
            return root;
        }

        static T Copy<T>(string from, string to) where T : Object
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(from, to, true);
            AssetDatabase.ImportAsset(to);
            return AssetDatabase.LoadAssetAtPath<T>(to);
        }

        /// <summary>
        /// The boxer as a prefab in Assets/_Project/Agents/Boxers/NAME, and an instance of it in the open scene: its bodies,
        /// joints, drives and collision exclusions, its policy config, and its mesh bound to the bodies.
        /// The first boxer brought into a scene also leaves what every MuJoCo scene needs once: the solver
        /// settings, the floor and the pool of cubes. A scene that has them keeps its own.
        /// </summary>
        public static string BuildBoxer(string name)
        {
            string title = Title(name), dir = DirOf(name);
            Directory.CreateDirectory(dir);
            var imported = Import(name);

            var boxer = new GameObject(title);
            foreach (Transform child in imported.transform.Cast<Transform>().ToList())
                if (child.name.StartsWith("a_") || child.name == "actuators" || child.name == "excludes") child.SetParent(boxer.transform, true);
            // The mesh is what is seen; the shapes stay, switched off, for looking at the physics.
            foreach (var r in boxer.GetComponentsInChildren<MeshRenderer>()) r.enabled = false;

            var mj = boxer.AddComponent<MjBoxer>();
            mj.config = Copy<TextAsset>($"{ModelsOf(name)}/{name}_policy_config.json", $"{dir}/config.json");
            Copy<TextAsset>($"{ModelsOf(name)}/{name}_fingerprint.json", $"{dir}/fingerprint.json");
            if (File.Exists($"{ModelsOf(name)}/{name}_reference_hold.json"))
            {
                string refDir = $"tests/fixtures/mujoco/{title}";
                Directory.CreateDirectory(refDir);
                File.Copy($"{ModelsOf(name)}/{name}_reference_hold.json", $"{refDir}/reference_hold.json", true);
            }
            // The trainer's zero_policy.onnx went in the 2026-12-14 cleanup; the game's copy is the same file.
            mj.policy = File.Exists($"{Models}/zero_policy.onnx")
                ? Copy<ModelAsset>($"{Models}/zero_policy.onnx", $"{BrainsDir}/zero_policy.onnx")
                : AssetDatabase.LoadAssetAtPath<ModelAsset>($"{BrainsDir}/zero_policy.onnx");

            string note = "no mesh";
            GameObject mesh = Mesh(name);
            if (mesh != null)
            {
                var skin = (GameObject)PrefabUtility.InstantiatePrefab(mesh);
                skin.name = title + " Mesh";
                skin.transform.SetParent(boxer.transform, false);
                var binder = boxer.AddComponent<SkinBinder>();
                binder.rigRoot = boxer.transform;
                binder.skin = skin;
                ConfigureBinder(binder, BoneMap(File.ReadAllText($"{RigsOf(name)}/{name}.json")));
                note = $"{binder.map.Count} bones bound";
            }

            // What is left of the import is the world: keep it if this scene has none yet.
            bool hasWorld = Object.FindObjectsByType<MjGlobalSettings>().Length > 1;
            if (hasWorld) Object.DestroyImmediate(imported);
            else
            {
                imported.name = "Mj World";
                var pool = new GameObject("Cube Pool");
                pool.transform.SetParent(imported.transform, false);
                foreach (Transform child in imported.transform.Cast<Transform>().ToList())
                    if (child.name.StartsWith("cube_")) child.SetParent(pool.transform, true);
                pool.AddComponent<MjCubePool>();
            }

            PrefabUtility.SaveAsPrefabAssetAndConnect(boxer, $"{dir}/{title}.prefab", InteractionMode.AutomatedAction);
            EditorUtility.SetDirty(boxer);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(boxer.scene);
            return $"{title}: {boxer.GetComponentsInChildren<MjBody>().Length} bodies, {boxer.GetComponentsInChildren<MjBaseJoint>().Length} joints, " +
                   $"{boxer.GetComponentsInChildren<MjActuator>().Length} drives, {boxer.GetComponentsInChildren<MjExclude>().Length} exclusions, {note}; " +
                   $"prefab {dir}/{title}.prefab; world {(hasWorld ? "kept as it was" : "made (settings, floor, cube pool)")}";
        }

        static readonly string[] BodyOrder =
        {
            "pelvis", "torso", "upper_arm_l", "forearm_l", "upper_arm_r", "forearm_r",
            "thigh_l", "shin_l", "foot_l", "thigh_r", "shin_r", "foot_r",
        };
        static readonly Color[] CornerColour = { new Color(0.89f, 0.24f, 0.24f), new Color(0.20f, 0.49f, 0.94f) };
        static readonly Color[] PlayerCornerColour = { new Color(0.88f, 0.18f, 0.18f), new Color(0.14f, 0.76f, 0.30f) };

        static Material EnsurePlayerTintMaterial(string matName, Color color)
        {
            const string dir = "Assets/_Project/Environments/Materials";
            string path = $"{dir}/{matName}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Directory.CreateDirectory(dir);
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = color };
                mat.SetFloat("_Smoothness", 0.55f);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.color = color;
                EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        static void ApplyPlayerTint(GameObject meshRoot, Material tintMat)
        {
            if (meshRoot == null || tintMat == null) return;
            foreach (Renderer r in meshRoot.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    string n = mats[i] != null ? mats[i].name : "";
                    if (n.Contains("M_Bob_Gloves") || n.Contains("M_Bob_Shorts") || n.Contains("M_Bob_Visor"))
                    {
                        mats[i] = tintMat;
                        changed = true;
                    }
                }
                if (changed) r.sharedMaterials = mats;
            }
        }

        static PartKind KindOf(string body)
        {
            if (body == "pelvis") return PartKind.Pelvis;
            if (body == "torso") return PartKind.Torso;
            if (body.StartsWith("upper_arm")) return PartKind.UpperArm;
            if (body.StartsWith("forearm")) return PartKind.Forearm;
            if (body.StartsWith("thigh")) return PartKind.Thigh;
            if (body.StartsWith("shin")) return PartKind.Shin;
            return PartKind.Foot;
        }

        /// <summary>The ladder entry for a boxer, found by the profile's display name so the file's name is free to follow the repo's standard.</summary>
        static League.PolicyProfile LeagueProfile(string name)
        {
            string want = Title(name).ToUpperInvariant();
            foreach (string guid in AssetDatabase.FindAssets("t:PolicyProfile", new[] { Paths.LeagueDir }))
            {
                var profile = AssetDatabase.LoadAssetAtPath<League.PolicyProfile>(AssetDatabase.GUIDToAssetPath(guid));
                if (profile != null && profile.displayName == want) return profile;
            }
            return null;
        }

        /// <summary>
        /// The boxer dressed for each corner: Assets/_Project/Agents/Boxers/NAME/NAME Red.prefab and NAME Blue.prefab, variants of
        /// its prefab with the game's parts on it (Fighter, MjBrain, FighterSkin, a BodyPart on every body with
        /// the joints that move it). The blue one's objects are named b_ in place of a_, so that a boxer can
        /// meet itself: the plugin names MuJoCo's objects after them. A policy promoted onto the prefab reaches both.
        /// </summary>
        public static string BuildCorners(string name)
        {
            string title = Title(name), dir = DirOf(name);
            bool isPlayer = Players.ContainsKey(name);
            var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{dir}/{title}.prefab");
            var cfg = JsonUtility.FromJson<BoxerConfig>(File.ReadAllText($"{dir}/config.json"));
            var overlay = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Environments/Materials/M_Fighter_Overlay.mat");
            var trail = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Environments/Materials/M_Fx_Trail.mat");
            var profile = LeagueProfile(name);
            var sb = new StringBuilder(title);
            for (int corner = 0; corner < 2; corner++)
            {
                string prefix = corner == 0 ? "a_" : "b_";
                string side = corner == 0 ? "Red" : (isPlayer ? "Green" : "Blue");
                Color color = isPlayer ? PlayerCornerColour[corner] : CornerColour[corner];
                var go = (GameObject)PrefabUtility.InstantiatePrefab(basePrefab);
                go.name = $"{title} {side}";
                if (corner == 1)
                    foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
                        if (t.name.StartsWith("a_")) t.name = "b_" + t.name.Substring(2);
                // The exclusions carry no prefix of their own (exclude_0): two boxers in one model may not share one.
                foreach (MjExclude e in go.GetComponentsInChildren<MjExclude>(true))
                    if (!e.name.StartsWith(prefix)) e.name = prefix + e.name;
                var mj = go.GetComponent<MjBoxer>();
                mj.prefix = prefix;

                var fighter = go.AddComponent<Fighter>();
                var brain = go.AddComponent<MjBrain>();
                var skin = go.AddComponent<FighterSkin>();
                go.AddComponent<PoBox.Audio.LipSync>();   // 2026-11-25: the voice moves the jaw or mouth
                go.AddComponent<PoBox.Fx.FaceExpressionController>();

                var byName = new Dictionary<string, BodyPart>();
                foreach (string body in BodyOrder)
                {
                    Transform t = go.transform.FindDeep(prefix + body) ?? throw new System.InvalidOperationException($"{title}: no body {prefix}{body}");
                    var part = t.gameObject.AddComponent<BodyPart>();
                    part.owner = fighter;
                    part.kind = KindOf(body);
                    part.side = body.EndsWith("_l") ? -1 : body.EndsWith("_r") ? 1 : 0;
                    // The joints that move this body are the joint components on it (not those of the bodies below).
                    part.joints = t.Cast<Transform>().Select(c => c.GetComponent<MjBaseJoint>()).Where(j => j != null && !(j is MjFreeJoint))
                        .Select(j => System.Array.IndexOf(cfg.joint_order, j.name.Substring(2))).Where(i => i >= 0).ToArray();
                    part.renderers = new Renderer[0];   // the shapes stay off; the mesh is what is drawn
                    byName[body] = part;
                }
                Transform head = go.transform.FindDeep(prefix + "head_geom");

                fighter.corner = corner;
                fighter.cornerColor = color;
                fighter.displayName = DisplayName(name);
                fighter.profile = profile;
                fighter.parts = BodyOrder.Select(b => byName[b]).ToArray();
                fighter.pelvis = byName["pelvis"]; fighter.torso = byName["torso"];
                fighter.upperArmL = byName["upper_arm_l"]; fighter.forearmL = byName["forearm_l"];
                fighter.upperArmR = byName["upper_arm_r"]; fighter.forearmR = byName["forearm_r"];
                fighter.thighL = byName["thigh_l"]; fighter.shinL = byName["shin_l"]; fighter.footL = byName["foot_l"];
                fighter.thighR = byName["thigh_r"]; fighter.shinR = byName["shin_r"]; fighter.footR = byName["foot_r"];
                fighter.headAnchor = head;
                fighter.boxer = mj;
                fighter.standingPelvisHeight = (float)cfg.stand_height;
                fighter.totalMass = (float)cfg.total_mass_kg;
                // The daze rule on, with Fighter's own numbers (the review fix a8cd70d made knockdowns common:
                // 3.5 s, 9 to 26, body 0.45). This line set 2.5/14/42/0.3 until 2026-11-02 and undid that on a rebuild.
                fighter.dazeRule = true;
                fighter.graceSeconds = 2f;
                fighter.impulseFloor = Fighter.PunchMass;
                fighter.damagePerNs = 0.045f;      // 2026-10-16: 0.018 left a boxer at 94% after 194 punches

                brain.fighter = fighter;
                brain.boxer = mj;
                if (isPlayer)
                {
                    var input = go.AddComponent<PlayerCommandInput>();
                    input.boxer = mj;
                    input.fighter = fighter;
                    input.playerSlot = corner;
                    input.humanControlled = true;
                }

                // The skin's parts: pelvis, torso, head, then the limbs, the order the cameras expect.
                var parts = new List<FighterSkin.Part>();
                for (int i = 0; i < fighter.parts.Length; i++)
                {
                    parts.Add(new FighterSkin.Part { bone = fighter.parts[i].transform, renderers = new Renderer[0] });
                    if (i == 1) parts.Add(new FighterSkin.Part { bone = head, renderers = new Renderer[0] });
                }
                skin.fighter = fighter;
                skin.parts = parts.ToArray();
                skin.rimColor = color;
                skin.headOffset = Vector3.zero;
                skin.trails = new[] { Trail(go.transform.FindDeep(prefix + "glove_l"), trail, color),
                                      Trail(go.transform.FindDeep(prefix + "glove_r"), trail, color) };
                var mesh = go.GetComponent<SkinBinder>()?.skin;
                if (isPlayer)
                    ApplyPlayerTint(mesh, EnsurePlayerTintMaterial(corner == 0 ? "M_Bob_Red" : "M_Bob_Green", color));
                // The glove spheres are MuJoCo's (punches are measured with them) but not drawn: the owner took
                // the red and blue gloves off on 2026-10-14, and the mesh's own hands show.
                foreach (string hand in new[] { "glove_l", "glove_r" })
                {
                    var r = go.transform.FindDeep(prefix + hand)?.GetComponent<MeshRenderer>();
                    if (r != null) r.enabled = false;
                }
                skin.extraRenderers = mesh != null ? mesh.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
                skin.overlayRenderers = Overlays(skin.extraRenderers, overlay);

                string path = $"{dir}/{title} {side}.prefab";
                PrefabUtility.SaveAsPrefabAsset(go, path);
                Object.DestroyImmediate(go);
                sb.Append($"; {side}: {fighter.parts.Sum(p => p.joints.Length)} joints on {fighter.parts.Length} parts");
            }
            return sb.ToString();
        }

        public static string BuildAllCorners() => string.Join("\n", Boxers().Select(BuildCorners));

        /// <summary>
        /// One of the crew (referee, cardwalker) made ready for the ring: Assets/_Project/Agents/Crew/NAME/NAME Ring.prefab, a variant of its
        /// prefab (BuildBoxer) with its objects named with its own prefix (r_, w_: never a boxer's a_ to h_), the MjCrew
        /// that steps it and the game's part that tells it what to do (Fx/Referee, Fx/RingCardWalker). Its glove spheres
        /// are not drawn. Its brain is the footwork policy promoted onto the prefab (Promote).
        /// </summary>
        public static string BuildCrew(string name, string prefix)
        {
            string title = Title(name), dir = DirOf(name);
            var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{dir}/{title}.prefab");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(basePrefab);
            go.name = $"{title} Ring";
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("a_")) t.name = prefix + t.name.Substring(2);
            foreach (MjExclude e in go.GetComponentsInChildren<MjExclude>(true))
                if (!e.name.StartsWith(prefix)) e.name = prefix + e.name;
            var mj = go.GetComponent<MjBoxer>();
            mj.prefix = prefix;
            var crew = go.AddComponent<MjCrew>();
            crew.body = mj;
            foreach (string hand in new[] { "glove_l", "glove_r" })
            {
                var r = go.transform.FindDeep(prefix + hand)?.GetComponent<MeshRenderer>();
                if (r != null) r.enabled = false;
            }
            if (name == "referee") { crew.collideWithBoxers = true; go.AddComponent<Referee>().crew = crew; }
            else go.AddComponent<RingCardWalker>().crew = crew;
            string path = $"{dir}/{title} Ring.prefab";
            PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            return $"{title}: {path}, prefix {prefix}";
        }

        /// <summary>What the fight does to a boxer, drawn on its own mesh: a second skinned renderer over each of the mesh's, sharing its bones.</summary>
        static Renderer[] Overlays(Renderer[] renderers, Material overlay)
        {
            var made = new List<Renderer>();
            if (overlay != null)
                foreach (Renderer r in renderers)
                {
                    if (!(r is SkinnedMeshRenderer source) || source.sharedMesh == null) continue;
                    var go = new GameObject(source.name + " (overlay)");
                    go.transform.SetParent(source.transform, false);
                    var copy = go.AddComponent<SkinnedMeshRenderer>();
                    copy.sharedMesh = source.sharedMesh;
                    copy.bones = source.bones;
                    copy.rootBone = source.rootBone;
                    copy.localBounds = source.localBounds;
                    copy.updateWhenOffscreen = true;
                    copy.sharedMaterials = Enumerable.Repeat(overlay, source.sharedMesh.subMeshCount).ToArray();
                    copy.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    copy.receiveShadows = false;
                    made.Add(copy);
                }
            return made.ToArray();
        }

        static TrailRenderer Trail(Transform glove, Material material, Color colour)
        {
            var go = new GameObject("Trail");
            go.transform.SetParent(glove, false);
            var trail = go.AddComponent<TrailRenderer>();
            trail.time = 0.14f;
            trail.minVertexDistance = 0.02f;
            trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
            trail.widthMultiplier = 0.14f;
            trail.sharedMaterial = material;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(colour, 0f), new GradientColorKey(colour, 1f) },
                             new[] { new GradientAlphaKey(0.55f, 0f), new GradientAlphaKey(0f, 1f) });
            trail.colorGradient = gradient;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.emitting = false;
            return trail;
        }

        /// <summary>
        /// A trained rung into the game: the run's policy becomes the boxer's (Assets/_Project/RL_Models/NAME/policy.onnx, set on
        /// its prefab), with the recordings from plain C MuJoCo that the gate tests hold Unity to, if they exist.
        /// </summary>
        public static string Promote(string name, string run)
        {
            string title = Title(name), dir = DirOf(name), from = $"Training/checkpoints/{run}";
            var policy = Copy<ModelAsset>($"{from}/latest.onnx", $"{BrainDirOf(name)}/policy.onnx");
            // The body's config goes with it: the rules a policy was trained under (speed limit, fatigue) are in there.
            Copy<TextAsset>($"{ModelsOf(name)}/{name}_policy_config.json", $"{dir}/config.json");
            if (File.Exists($"{from}/falls.json")) Copy<TextAsset>($"{from}/falls.json", $"{dir}/falls.json");
            if (File.Exists($"{from}/reference_trajectory.json"))
            {
                string refDir = $"tests/fixtures/mujoco/{title}";
                Directory.CreateDirectory(refDir);
                File.Copy($"{from}/reference_trajectory.json", $"{refDir}/reference_trajectory.json", true);
            }
            string prefabPath = $"{dir}/{title}.prefab";
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            root.GetComponent<MjBoxer>().policy = policy;
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            PrefabUtility.UnloadPrefabContents(root);
            return $"{title} now runs {from}/latest.onnx";
        }

        /// <summary>
        /// A boxer's boxing into the game: the match run's policy (Training/checkpoints/MATCHRUN/latest_NAME.onnx) and
        /// the get-up run's, as Assets/_Project/RL_Models/NAME/match.onnx and getup.onnx, set on its prefab's MjBoxer. The corner
        /// prefabs are variants of it, so both corners have them.
        /// </summary>
        public static string PromoteBoxing(string name, string matchRun, string getUpRun)
        {
            string title = Title(name), dir = $"{BoxersDir}/{title}", prefabPath = $"{dir}/{title}.prefab";
            var match = Copy<ModelAsset>($"Training/checkpoints/{matchRun}/latest_{name}.onnx", $"{BrainDirOf(name)}/match.onnx");
            var getUp = Copy<ModelAsset>($"Training/checkpoints/{getUpRun}/latest_{name}.onnx", $"{BrainDirOf(name)}/getup.onnx");
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            var mj = root.GetComponent<MjBoxer>();
            mj.matchPolicy = match;
            mj.getUpPolicy = getUp;
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            PrefabUtility.UnloadPrefabContents(root);
            return $"{title} boxes with {matchRun} and gets up with {getUpRun}";
        }

        /// <summary>The differences between the model the plugin compiles from the open scene and the trainer's, one a line.</summary>
        public static unsafe string Check(string name)
        {
            bool made = !MjScene.InstanceExists;
            var scene = MjScene.Instance;
            // The plugin takes MuJoCo's step from Unity's fixed step. In play the testbed sets it; here it is set for the check.
            float fixedStep = Time.fixedDeltaTime;
            Time.fixedDeltaTime = 0.005f;
            try
            {
                var doc = scene.CreateScene(skipCompile: true);
                Directory.CreateDirectory("Temp");
                File.WriteAllText($"Temp/mj_{name}.xml", doc.OuterXml);
                var model = MjEngineTool.LoadModelFromString(doc.OuterXml);
                try
                {
                    var diffs = ModelFingerprint.FromJson(File.ReadAllText($"{ModelsOf(name)}/{name}_fingerprint.json")).Differences(model);
                    var kinds = diffs.GroupBy(x => x.Split(' ')[0]).Select(g => $"{g.Count()} {g.Key}");
                    var sb = new StringBuilder($"{name}: {diffs.Count} difference(s) [{string.Join(", ", kinds)}]; generated MJCF in Temp/mj_{name}.xml\n");
                    foreach (var line in diffs) sb.AppendLine(line);
                    return sb.ToString();
                }
                finally { MujocoLib.mj_deleteModel(model); }
            }
            finally
            {
                Time.fixedDeltaTime = fixedStep;
                if (made) Object.DestroyImmediate(scene.gameObject);
            }
        }

        /// <summary>Every boxer's prefab, put in the open scene's world one at a time in place of whoever is there, and checked.</summary>
        public static string CheckAll()
        {
            var present = Object.FindObjectsByType<MjBoxer>().Select(b => b.gameObject).ToList();
            foreach (var go in present) go.SetActive(false);
            var sb = new StringBuilder();
            try
            {
                foreach (string dir in Directory.GetDirectories(BoxersDir))
                {
                    string title = Path.GetFileName(dir), name = title.ToLowerInvariant();
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{dir}/{title}.prefab");
                    if (prefab == null) continue;
                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                    try { sb.AppendLine(Check(name).Trim()); }
                    finally { Object.DestroyImmediate(instance); }
                }
            }
            finally { foreach (var go in present) go.SetActive(true); }
            return sb.ToString();
        }

        /// <summary>How many of Unity's own physics components the open scenes hold. The fight is MuJoCo's: the answer has to be none.</summary>
        public static string PhysXCensus()
        {
            int bodies = Object.FindObjectsByType<Rigidbody>(FindObjectsInactive.Include).Length;
            int articulations = Object.FindObjectsByType<ArticulationBody>(FindObjectsInactive.Include).Length;
            int colliders = Object.FindObjectsByType<Collider>(FindObjectsInactive.Include).Length;
            int joints = Object.FindObjectsByType<Joint>(FindObjectsInactive.Include).Length;
            return $"Rigidbody {bodies}, ArticulationBody {articulations}, Collider {colliders}, Joint {joints}";
        }

        /// <summary>Builds Bob's base prefab and Red/Blue corner prefabs in Assets/_Project/Agents/Player/Bob, and checks MuJoCo parity.</summary>
        public static string BuildPlayer(string name = "bob")
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
            string baseReport = BuildBoxer(name);
            string cornerReport = BuildCorners(name);
            string checkReport = Check(name).Trim();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return $"{baseReport}\n{cornerReport}\n{checkReport}";
        }

        /// <summary>Promotes a trained 108-input player run (Training/checkpoints/RUN/latest.onnx) onto Bob.prefab (shared by Red & Green Bob).</summary>
        public static string PromotePlayer(string name, string run)
        {
            string title = Title(name), dir = DirOf(name), from = $"Training/checkpoints/{run}";
            var brain = Copy<ModelAsset>($"{from}/latest.onnx", $"{BrainDirOf(name)}/policy.onnx");
            string cfgSrc = $"{from}/latest_policy_config.json";
            string cfgDst = $"{dir}/config.json";
            if (File.Exists(cfgSrc))
            {
                // Keep Bob's full body config and stamp the trained run's action_filter into rules_footwork & rules_match.
                string raw = File.ReadAllText(cfgDst);
                var cfg = JsonUtility.FromJson<BoxerConfig>(raw);
                string runJson = File.ReadAllText(cfgSrc);
                Match af = Regex.Match(runJson, "\"action_filter\"\\s*:\\s*([0-9.eE+-]+)");
                if (af.Success && double.TryParse(af.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double filter))
                {
                    cfg.rules_footwork ??= new BrainRules();
                    cfg.rules_match ??= new BrainRules();
                    cfg.rules_footwork.action_filter = filter;
                    cfg.rules_match.action_filter = filter;
                    File.WriteAllText(cfgDst, JsonUtility.ToJson(cfg, true));
                    AssetDatabase.ImportAsset(cfgDst);
                }
            }
            string prefabPath = $"{dir}/{title}.prefab";
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            var mj = root.GetComponent<MjBoxer>();
            mj.policy = brain;
            mj.matchPolicy = brain;
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            PrefabUtility.UnloadPrefabContents(root);
            AssetDatabase.SaveAssets();
            return $"{title} now runs {from}/latest.onnx (shared by {title} Red & {title} Green)";
        }

        /// <summary>Places Bob Red and Bob Green (switched off) into Arena.unity and wires MatchSetup.playerRed / playerGreen.</summary>
        public static string WirePlayersInArena()
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(Paths.ArenaScene, UnityEditor.SceneManagement.OpenSceneMode.Single);
            var setup = Object.FindAnyObjectByType<MatchSetup>();
            var ring = Object.FindAnyObjectByType<MjRing>();
            if (setup == null || ring == null) return "arena: failed, missing MatchSetup or MjRing";

            Transform parent = setup.boxers != null && setup.boxers.Length > 0 && setup.boxers[0].red != null
                ? setup.boxers[0].red.transform.parent
                : ring.transform.parent;

            Fighter PlaceOrReuse(Fighter existing, string prefabPath, string objName, Vector3 at)
            {
                if (existing != null)
                {
                    existing.ring = ring;
                    existing.ringCentre = Vector3.zero;
                    existing.ringHalf = ring.ringHalf;
                    if (existing.TryGetComponent(out MjBrain b)) b.ring = ring;
                    if (existing.TryGetComponent(out PlayerCommandInput inp)) inp.ring = ring;
                    existing.gameObject.SetActive(false);
                    return existing;
                }
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null) return null;
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
                go.name = objName;
                go.transform.position = at;
                var f = go.GetComponent<Fighter>();
                f.ring = ring;
                f.ringCentre = Vector3.zero;
                f.ringHalf = ring.ringHalf;
                if (go.TryGetComponent(out MjBrain br)) br.ring = ring;
                if (go.TryGetComponent(out PlayerCommandInput pi)) pi.ring = ring;
                go.SetActive(false);
                return f;
            }

            setup.playerRed = PlaceOrReuse(setup.playerRed, $"{PlayerDir}/Bob/Bob Red.prefab", "Bob Red", new Vector3(-0.75f, 0f, 0f));
            setup.playerGreen = PlaceOrReuse(setup.playerGreen, $"{PlayerDir}/Bob/Bob Green.prefab", "Bob Green", new Vector3(0.75f, 0f, 0f));
            EditorUtility.SetDirty(setup);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
            return $"arena: wired Bob Red ({setup.playerRed != null}) and Bob Green ({setup.playerGreen != null}) into {Paths.ArenaScene}";
        }

        /// <summary>Promotes Bob's trained 108-input player brain and optional 103-input getup brain onto Bob.prefab.</summary>
        public static string PromotePlayerWithGetUp(string name, string playerRun, string getUpRun)
        {
            string report = PromotePlayer(name, playerRun);
            if (string.IsNullOrEmpty(getUpRun)) return report;
            string title = Title(name), dir = DirOf(name), from = $"Training/checkpoints/{getUpRun}";
            string src = File.Exists($"{from}/latest_{name}.onnx") ? $"{from}/latest_{name}.onnx" : $"{from}/latest.onnx";
            if (!File.Exists(src)) return report + $"; no getup ONNX in {from}";
            var getup = Copy<ModelAsset>(src, $"{BrainDirOf(name)}/getup.onnx");
            string prefabPath = $"{dir}/{title}.prefab";
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            root.GetComponent<MjBoxer>().getUpPolicy = getup;
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            PrefabUtility.UnloadPrefabContents(root);
            AssetDatabase.SaveAssets();
            return report + $"; getup {src}";
        }

        [MenuItem("PoBox/Player/Wire Bob Into Arena")] static void WireArenaMenu() => Debug.Log(WirePlayersInArena());

        /// <summary>Batchmode entrypoint: wires Bob Red/Green into Arena.unity and rebuilds TrainingBag.unity.</summary>
        public static void WireArenaAndRebuildBagBatch()
        {
            Debug.Log("[MjRetrofit] " + WirePlayersInArena());
            Debug.Log("[TrainingBagScene] " + TrainingBagScene.Make());
        }

        /// <summary>Batchmode entrypoint: promotes Stage 2 + getup onto Bob.prefab.</summary>
        public static void PromoteStage2AndGetUpBatch()
        {
            string playerRun = File.Exists("Training/checkpoints/player_bob_s2/latest.onnx") ? "player_bob_s2" : "player_bob_s1b";
            string getUpRun = File.Exists("Training/checkpoints/getup_bob/latest.onnx") || File.Exists("Training/checkpoints/getup_bob/latest_bob.onnx") ? "getup_bob" : "";
            Debug.Log("[MjRetrofit] " + PromotePlayerWithGetUp("bob", playerRun, getUpRun));
        }

        /// <summary>Batchmode entrypoint: promotes player_bob_s1b onto Bob.prefab and builds TrainingBag.unity.</summary>
        public static void PromoteBobAndBuildTrainingBagBatch()
        {
            Debug.Log("[MjRetrofit] " + PromotePlayer("bob", "player_bob_s1b"));
            Debug.Log("[TrainingBagScene] " + TrainingBagScene.Make());
        }

        /// <summary>Batchmode entrypoint: -executeMethod PoBox.EditorTools.MjRetrofit.BuildPlayerBobBatch</summary>
        public static void BuildPlayerBobBatch()
        {
            string report = BuildPlayer("bob");
            Debug.Log("[MjRetrofit.BuildPlayerBobBatch]\n" + report);
        }

        [MenuItem("PoBox/Player/Build Bob Prefabs")] static void BuildBobMenu() => Debug.Log(BuildPlayer("bob"));
        [MenuItem("PoBox/Mj/Dress Every Boxer For Both Corners")] static void Corners() => Debug.Log(BuildAllCorners());
        [MenuItem("PoBox/Mj/Check Every Boxer Against Training")] static void CheckEvery() => Debug.Log(CheckAll());
    }
}
