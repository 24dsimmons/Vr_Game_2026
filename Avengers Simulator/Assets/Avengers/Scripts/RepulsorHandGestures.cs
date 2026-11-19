using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace Avengers
{
    /// <summary>
    /// Hands-free repulsors: with hand tracking, hold an open hand out with the palm
    /// facing away from you. After a short charge, a bolt fires from your palm,
    /// then repeats every <c>m_Cooldown</c> seconds while you hold the pose.
    /// </summary>
    public class RepulsorHandGestures : MonoBehaviour
    {
        [SerializeField] Projectile m_ProjectilePrefab;
        [SerializeField, Tooltip("Optional emissive material for the palm charge glow.")]
        Material m_GlowMaterial;

        [Header("Gesture tuning")]
        [SerializeField, Tooltip("How directly the palm must face forward (dot product, 0-1).")]
        float m_MinPalmFacing = 0.6f;
        [SerializeField, Tooltip("How far the hand must be from the head, in metres.")]
        float m_MinReach = 0.3f;
        [SerializeField, Tooltip("Fingertip-to-palm distance that counts as an open finger, in metres.")]
        float m_OpenFingerDistance = 0.07f;
        [SerializeField] float m_ChargeTime = 0.25f;
        [SerializeField] float m_Cooldown = 0.4f;
        [SerializeField, Tooltip("Flip if bolts come out of the back of your hand.")]
        bool m_InvertPalmNormal;

        class HandState
        {
            public float Charge;
            public float NextFire;
            public Transform Glow;
        }

        static readonly List<XRHandSubsystem> s_Subsystems = new List<XRHandSubsystem>();

        XRHandSubsystem m_Subsystem;
        XROrigin m_Origin;
        Camera m_Head;
        readonly HandState m_Left = new HandState();
        readonly HandState m_Right = new HandState();

        void Start()
        {
            m_Origin = FindFirstObjectByType<XROrigin>();
            m_Head = m_Origin != null && m_Origin.Camera != null ? m_Origin.Camera : Camera.main;
            m_Left.Glow = CreateGlow("Left Palm Glow");
            m_Right.Glow = CreateGlow("Right Palm Glow");
        }

        void OnDisable()
        {
            m_Left.Charge = m_Right.Charge = 0f;
            HideGlow(m_Left);
            HideGlow(m_Right);
        }

        void Update()
        {
            if (m_Subsystem == null || !m_Subsystem.running)
            {
                m_Subsystem = null;
                SubsystemManager.GetSubsystems(s_Subsystems);
                foreach (var s in s_Subsystems)
                {
                    if (s.running)
                    {
                        m_Subsystem = s;
                        break;
                    }
                }
            }

            if (m_Subsystem == null || m_Head == null)
            {
                HideGlow(m_Left);
                HideGlow(m_Right);
                return;
            }

            UpdateHand(m_Subsystem.leftHand, m_Left);
            UpdateHand(m_Subsystem.rightHand, m_Right);
        }

        void UpdateHand(XRHand hand, HandState state)
        {
            if (!hand.isTracked || !hand.GetJoint(XRHandJointID.Palm).TryGetPose(out var palmLocal))
            {
                state.Charge = 0f;
                HideGlow(state);
                return;
            }

            var space = m_Origin != null ? m_Origin.CameraFloorOffsetObject.transform : null;
            var palmPos = space != null ? space.TransformPoint(palmLocal.position) : palmLocal.position;
            var palmRot = space != null ? space.rotation * palmLocal.rotation : palmLocal.rotation;
            var palmNormal = palmRot * (m_InvertPalmNormal ? Vector3.up : Vector3.down);

            var head = m_Head.transform;
            var toHand = palmPos - head.position;
            var facing = Vector3.Dot(palmNormal, head.forward);
            var reachedOut = toHand.magnitude >= m_MinReach;
            var open = IsOpen(hand, palmLocal.position);

            if (facing >= m_MinPalmFacing && reachedOut && open)
            {
                state.Charge = Mathf.Min(state.Charge + Time.deltaTime, m_ChargeTime);
                if (state.Charge >= m_ChargeTime && Time.time >= state.NextFire)
                {
                    state.NextFire = Time.time + m_Cooldown;
                    Projectile.Fire(m_ProjectilePrefab, palmPos + palmNormal * 0.08f, palmNormal);
                }
            }
            else
            {
                state.Charge = Mathf.Max(0f, state.Charge - Time.deltaTime * 2f);
            }

            if (state.Glow != null)
            {
                var t = m_ChargeTime > 0f ? state.Charge / m_ChargeTime : 1f;
                state.Glow.gameObject.SetActive(t > 0.01f);
                state.Glow.SetPositionAndRotation(palmPos + palmNormal * 0.03f, palmRot);
                state.Glow.localScale = Vector3.one * Mathf.Lerp(0.01f, 0.05f, t);
            }
        }

        bool IsOpen(XRHand hand, Vector3 palmLocal)
        {
            return FingerOpen(hand, XRHandJointID.IndexTip, palmLocal)
                && FingerOpen(hand, XRHandJointID.MiddleTip, palmLocal)
                && FingerOpen(hand, XRHandJointID.RingTip, palmLocal);
        }

        bool FingerOpen(XRHand hand, XRHandJointID tip, Vector3 palmLocal)
        {
            return hand.GetJoint(tip).TryGetPose(out var pose)
                && Vector3.Distance(pose.position, palmLocal) >= m_OpenFingerDistance;
        }

        Transform CreateGlow(string glowName)
        {
            if (m_GlowMaterial == null)
                return null;

            var glow = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            glow.name = glowName;
            Destroy(glow.GetComponent<Collider>());
            glow.GetComponent<Renderer>().sharedMaterial = m_GlowMaterial;
            glow.transform.SetParent(transform, false);
            glow.SetActive(false);
            return glow.transform;
        }

        static void HideGlow(HandState state)
        {
            if (state.Glow != null)
                state.Glow.gameObject.SetActive(false);
        }
    }
}
