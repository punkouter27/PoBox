using System;
using System.Linq;
using Mujoco;
using PoBox.Mj;
using UnityEngine;

namespace PoBox.Sim
{
    public sealed class NickIntroPreview : MonoBehaviour
    {
        [SerializeField] MjBoxer nickPrefab;
        [SerializeField] TextAsset motion;

        const string Clip = "nick_full";
        readonly double[] _position = new double[3], _rotation = new double[4];
        double[] _joints;
        MjBoxer _nick;
        MjScene _scene;
        IntroClips _clips;
        float[] _rows;
        double _start;

        void Awake()
        {
            _clips = IntroClips.Parse(motion.bytes);
            _rows = _clips.Rows(Clip);
            _nick = Instantiate(nickPrefab);
            if (_clips.Frames(Clip) == 0 || !_clips.Joints.SequenceEqual(_nick.Config.joint_order))
                throw new InvalidOperationException("Nick preview requires the full capture in Nick's joint order.");
            _joints = new double[_nick.Joints];
            gameObject.AddComponent<MjGlobalSettings>().UseRawGameObjectNames = true;
            _scene = MjScene.Instance;
            _scene.postInitEvent += OnModel;

            var camera = gameObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.12f, 0.16f, 0.22f);
            camera.orthographic = true;
            camera.orthographicSize = Mathf.Max(1.3f, 1.1f / camera.aspect);
            transform.SetPositionAndRotation(new Vector3(4f, 1.1f, 0f), Quaternion.LookRotation(Vector3.left));
            var light = new GameObject("Key Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 2f;
            light.transform.rotation = Quaternion.Euler(35f, -65f, 0f);
        }

        void OnModel(object sender, MjStepArgs args)
        {
            _scene.enabled = false; // Pose playback only; never step the simulation.
            _nick.Bind(args);
            _start = Time.unscaledTimeAsDouble;
        }

        void OnDestroy()
        {
            if (_scene != null) _scene.postInitEvent -= OnModel;
        }

        void Update()
        {
            if (!_nick.Bound) return;
            double elapsed = Time.unscaledTimeAsDouble - _start;
            int frame = (int)(elapsed * _clips.Fps % _clips.Frames(Clip));
            int row = frame * _clips.Width;
            double leg = _nick.LegLength;
            for (int i = 0; i < 3; i++) _position[i] = _rows[row + i] * leg;
            for (int i = 0; i < 4; i++) _rotation[i] = _rows[row + 3 + i];
            for (int i = 0; i < _joints.Length; i++) _joints[i] = _rows[row + 7 + i];
            _nick.ShowPose(_position, _rotation, _joints);
            _scene.SyncUnityToMjState();
        }
    }
}
