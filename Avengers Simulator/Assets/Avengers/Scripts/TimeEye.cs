using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace Avengers
{
    /// <summary>
    /// Time amulet: while held, pull the trigger (or, hands-free, hold it up in front of your eyes)
    /// to slow time for everything in the world. Your own head and hands still move at full speed,
    /// since tracking isn't affected by Time.timeScale. Use it again to end early.
    /// </summary>
    [RequireComponent(typeof(XRBaseInteractable))]
    public class TimeEye : MonoBehaviour
    {
        [Header("Time")]
        [SerializeField, Range(0.05f, 1f), Tooltip("World speed while active (0.25 = quarter speed).")]
        float m_SlowScale = 0.25f;
        [SerializeField, Tooltip("Real-time seconds the slow-down lasts.")]
        float m_Duration = 5f;
        [SerializeField, Tooltip("Real-time seconds after it ends before it can be used again.")]
        float m_Cooldown = 1.5f;
        [SerializeField, Tooltip("Real-time seconds to ease in and out of slow motion.")]
        float m_RampTime = 0.35f;

        [Header("Hands-free use")]
        [SerializeField, Tooltip("Hold it up in front of your eyes to use it (for hand tracking).")]
        bool m_GazeToActivate = true;
        [SerializeField] float m_GazeMaxDistance = 0.4f;
        [SerializeField] float m_GazeHoldTime = 0.6f;

        [Header("Look")]
        [SerializeField] Transform m_UpperLid;
        [SerializeField] Transform m_LowerLid;
        [SerializeField, Tooltip("How far each lid slides when the eye is fully open.")]
        float m_LidTravel = 0.022f;
        [SerializeField, Tooltip("Rings that appear and spin around the eye while time is slowed.")]
        Transform[] m_TimeRings;
        [SerializeField] Color m_LightColor = new Color(0.3f, 1f, 0.5f);

        static float s_BaseFixedDeltaTime = -1f;

        XRBaseInteractable m_Interactable;
        Light m_Light;
        Vector3 m_UpperLidClosed, m_LowerLidClosed;
        float m_ActiveUntil = -1f;   // unscaled time
        float m_NextUseTime;         // unscaled time
        float m_Blend;               // 0 = normal time, 1 = fully slowed
        float m_LidOpen;
        float m_GazeTimer;
        bool m_GazeLatched;          // must look away before gazing can trigger again
        Transform m_Head;

        /// <summary>True while time is (being) slowed.</summary>
        public bool IsActive => Time.unscaledTime < m_ActiveUntil;

        void Awake()
        {
            m_Interactable = GetComponent<XRBaseInteractable>();
            // Remember the project's physics step so it can be restored (only valid while time is normal).
            if (Mathf.Approximately(Time.timeScale, 1f))
                s_BaseFixedDeltaTime = Time.fixedDeltaTime;

            if (m_UpperLid != null) m_UpperLidClosed = m_UpperLid.localPosition;
            if (m_LowerLid != null) m_LowerLidClosed = m_LowerLid.localPosition;
            SetRings(0f);

            var lightGo = new GameObject("Time Light");
            lightGo.transform.SetParent(transform, false);
            m_Light = lightGo.AddComponent<Light>();
            m_Light.type = LightType.Point;
            m_Light.color = m_LightColor;
            m_Light.range = 1.5f;
            m_Light.intensity = 0f;
            m_Light.shadows = LightShadows.None;
        }

        void OnEnable() => m_Interactable.activated.AddListener(OnActivated);

        void OnDisable()
        {
            m_Interactable.activated.RemoveListener(OnActivated);
            // Never leave the world in slow motion (e.g. when a portal loads another scene).
            if (m_Blend > 0f)
            {
                m_Blend = 0f;
                m_ActiveUntil = -1f;
                ApplyTimeScale(1f);
            }
        }

        void OnActivated(ActivateEventArgs args) => Toggle();

        /// <summary>Start slowing time, or end it early if it's already active.
        /// Public so it can also be wired to a button or UnityEvent.</summary>
        public void Toggle()
        {
            var now = Time.unscaledTime;
            if (IsActive)
            {
                m_ActiveUntil = now;
                Buzz(0.4f, 0.1f);
                return;
            }
            if (now < m_NextUseTime)
                return;
            m_ActiveUntil = now + m_Duration;
            Buzz(0.7f, 0.25f);
        }

        void Update()
        {
            var dt = Time.unscaledDeltaTime;
            CheckGaze(dt);

            var previous = m_Blend;
            m_Blend = Mathf.MoveTowards(m_Blend, IsActive ? 1f : 0f, dt / Mathf.Max(0.01f, m_RampTime));
            if (m_Blend > 0f || previous > 0f)
                ApplyTimeScale(Mathf.Lerp(1f, m_SlowScale, Mathf.SmoothStep(0f, 1f, m_Blend)));
            if (previous > 0f && m_Blend == 0f)
                m_NextUseTime = Time.unscaledTime + m_Cooldown;

            UpdateVisuals(dt);
        }

        static void ApplyTimeScale(float scale)
        {
            if (s_BaseFixedDeltaTime <= 0f)
                s_BaseFixedDeltaTime = 0.02f;
            Time.timeScale = scale;
            // Keep physics steps short in real time so slow-motion stays smooth.
            Time.fixedDeltaTime = s_BaseFixedDeltaTime * scale;
        }

        void CheckGaze(float dt)
        {
            if (!m_GazeToActivate || !m_Interactable.isSelected)
            {
                m_GazeTimer = 0f;
                m_GazeLatched = false;
                return;
            }
            if (m_Head == null)
            {
                if (Camera.main == null)
                    return;
                m_Head = Camera.main.transform;
            }

            // Held up in front of your eyes, roughly centred in view.
            var local = m_Head.InverseTransformPoint(transform.position);
            var inView = local.z > 0.05f && local.z < m_GazeMaxDistance && Mathf.Abs(local.x) < 0.12f && Mathf.Abs(local.y) < 0.12f;
            if (!inView)
            {
                m_GazeTimer = 0f;
                m_GazeLatched = false;
                return;
            }
            if (m_GazeLatched)
                return;

            m_GazeTimer += dt;
            if (m_GazeTimer >= m_GazeHoldTime)
            {
                m_GazeLatched = true;
                Toggle();
            }
        }

        void UpdateVisuals(float dt)
        {
            // Lids part slightly while held, fully while time is slowed.
            var lidTarget = Mathf.Max(m_Blend, m_Interactable.isSelected ? 0.3f : 0f);
            m_LidOpen = Mathf.MoveTowards(m_LidOpen, lidTarget, dt * 4f);
            if (m_UpperLid != null) m_UpperLid.localPosition = m_UpperLidClosed + Vector3.up * (m_LidTravel * m_LidOpen);
            if (m_LowerLid != null) m_LowerLid.localPosition = m_LowerLidClosed + Vector3.down * (m_LidTravel * m_LidOpen);

            SetRings(m_Blend);
            if (m_TimeRings != null)
                for (var i = 0; i < m_TimeRings.Length; i++)
                    if (m_TimeRings[i] != null)
                        m_TimeRings[i].Rotate(Vector3.forward, (i % 2 == 0 ? 1f : -1f) * (90f + 45f * i) * dt, Space.Self);

            m_Light.intensity = m_LidOpen * 0.6f + m_Blend * (2f + Mathf.Sin(Time.unscaledTime * 6f) * 0.4f);
            m_Light.range = 1f + m_Blend * 2f;
        }

        void SetRings(float amount)
        {
            if (m_TimeRings == null)
                return;
            var scale = Mathf.SmoothStep(0f, 1f, amount);
            foreach (var ring in m_TimeRings)
            {
                if (ring == null)
                    continue;
                ring.gameObject.SetActive(scale > 0.001f);
                ring.localScale = Vector3.one * scale;
            }
        }

        void Buzz(float amplitude, float duration)
        {
            foreach (var interactor in m_Interactable.interactorsSelecting)
                (interactor as XRBaseInputInteractor)?.SendHapticImpulse(amplitude, duration);
        }
    }
}
