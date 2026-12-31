using System;
using System.Collections.Generic;
using UnityEngine;
using PoBox.Sim;

namespace PoBox.Fx
{
    /// <summary>
    /// Auto-binds <see cref="BurstXpbdCloth"/> accents (trunks tassel/sash, walk-on robe, or hair strands)
    /// to a boxer's MuJoCo bone transforms at runtime with zero PhysX colliders. Respects boxer identity
    /// and hides walk-on robes cleanly once the bout transitions from WalkOn to Fight.
    /// </summary>
    public class BurstXpbdClothBinder : MonoBehaviour
    {
        public enum AttachmentKind
        {
            TrunkHem,
            WalkOnRobe,
            HairStrands,
        }

        [Header("Binding")]
        [SerializeField] Fighter fighter;
        [SerializeField] AttachmentKind kind = AttachmentKind.TrunkHem;
        [SerializeField] Color accentTint = new Color(0.88f, 0.2f, 0.2f, 1f);
        [SerializeField] bool hideDuringFight;

        BurstXpbdCloth _cloth;
        MeshRenderer _renderer;
        bool _bound;

        void Start()
        {
            if (fighter == null) fighter = GetComponentInParent<Fighter>();
            Bind();
        }

        void OnEnable() => SimBus.PhaseChanged += OnPhaseChanged;
        void OnDisable() => SimBus.PhaseChanged -= OnPhaseChanged;

        void OnPhaseChanged(BoutPhase from, BoutPhase to)
        {
            if (_renderer == null || !hideDuringFight) return;
            _renderer.enabled = to == BoutPhase.WalkOn || to == BoutPhase.Intro || to == BoutPhase.Results;
        }

        /// <summary>Discovers MuJoCo limb bones on <see cref="fighter"/> and spawns a Burst XPBD cloth mesh.</summary>
        public void Bind()
        {
            if (_bound || fighter == null) return;
            Transform anchor = ResolveAnchor(fighter.transform, kind);
            if (anchor == null) return;

            var host = new GameObject($"XPBD_{kind}");
            host.transform.SetParent(anchor, false);
            host.transform.localPosition = LocalOffset(kind);

            _cloth = host.AddComponent<BurstXpbdCloth>();
            _renderer = host.GetComponent<MeshRenderer>();
            if (_renderer != null)
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (lit != null)
                {
                    var mat = new Material(lit) { hideFlags = HideFlags.HideAndDontSave };
                    Color col = kind == AttachmentKind.HairStrands ? accentTint : Color.Lerp(fighter.cornerColor, accentTint, 0.35f);
                    mat.color = col;
                    if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
                    if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", kind == AttachmentKind.WalkOnRobe ? 0.55f : 0.25f);
                    _renderer.sharedMaterial = mat;
                }
            }

            _bound = true;
            if (hideDuringFight && Bout.Instance != null)
                OnPhaseChanged(Bout.Instance.Phase, Bout.Instance.Phase);
        }

        static Transform ResolveAnchor(Transform root, AttachmentKind k)
        {
            string[] candidates = k switch
            {
                AttachmentKind.HairStrands => new[] { "head", "Head" },
                AttachmentKind.WalkOnRobe => new[] { "torso", "chest", "spine", "Spine" },
                _ => new[] { "pelvis", "hips", "Hips", "Pelvis" },
            };
            var all = root.GetComponentsInChildren<Transform>(true);
            for (int c = 0; c < candidates.Length; c++)
                for (int i = 0; i < all.Length; i++)
                    if (all[i].name.IndexOf(candidates[c], StringComparison.OrdinalIgnoreCase) >= 0)
                        return all[i];
            return root;
        }

        static Vector3 LocalOffset(AttachmentKind k) => k switch
        {
            AttachmentKind.HairStrands => new Vector3(0f, 0.08f, -0.09f),
            AttachmentKind.WalkOnRobe => new Vector3(0f, 0.14f, -0.11f),
            _ => new Vector3(0f, -0.04f, -0.08f),
        };
    }
}
