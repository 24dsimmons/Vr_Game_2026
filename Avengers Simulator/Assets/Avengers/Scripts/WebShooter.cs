using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace Avengers
{
    /// <summary>
    /// Web shooter on a <see cref="ThrowableWeapon"/>. Hold it and pull the trigger (or, if the weapon is
    /// set to equip-on-grab, trigger / pinch on the wearing hand) to fire a web line. If it hits a loose
    /// prop (crate), the prop is yanked over and hangs in front of your hand. Swing and release the
    /// trigger to throw it; a light aim assist bends the throw onto a nearby target.
    /// </summary>
    [RequireComponent(typeof(ThrowableWeapon))]
    public class WebShooter : MonoBehaviour
    {
        [Header("Web")]
        [SerializeField, Tooltip("Where the web leaves the shooter; its +Z is the aim direction.")]
        Transform m_Nozzle;
        [SerializeField] Material m_WebMaterial;
        [SerializeField] float m_WebWidth = 0.008f;
        [SerializeField] float m_Range = 10f;
        [SerializeField, Tooltip("Aim forgiveness: props within this radius of your aim line can be latched.")]
        float m_AimRadius = 0.3f;
        [SerializeField, Tooltip("Heavier things than this can't be pulled.")]
        float m_MaxMass = 20f;
        [SerializeField, Tooltip("Seconds for the web to fly out.")]
        float m_ShotTime = 0.08f;

        [Header("Hold")]
        [SerializeField, Tooltip("Where a latched prop hangs, in metres in front of the nozzle.")]
        float m_HoldDistance = 0.75f;
        [SerializeField, Tooltip("How snappily it follows your hand (seconds). Smaller = tighter.")]
        float m_FollowTime = 0.1f;
        [SerializeField] float m_MaxPullSpeed = 14f;

        [Header("Throw")]
        [SerializeField, Tooltip("Multiplies your swing speed.")]
        float m_ThrowMultiplier = 2.2f;
        [SerializeField, Tooltip("Slower releases just drop the prop.")]
        float m_MinThrowSpeed = 1.5f;
        [SerializeField, Tooltip("Throws within this angle of a target are bent onto it. 0 = off.")]
        float m_AimAssistAngle = 15f;

        [Header("Hand tracking")]
        [SerializeField, Tooltip("Thumb-index distance (m) that counts as a pinch.")]
        float m_PinchOn = 0.02f;
        [SerializeField] float m_PinchOff = 0.035f;

        ThrowableWeapon m_Weapon;
        LineRenderer m_Line;
        bool m_HeldTrigger;   // XRI activate while held in the hand
        bool m_WasPressed;
        bool m_Pinching;

        Rigidbody m_Held;
        bool m_HeldUsedGravity;
        ResetWhenDisturbed m_HeldReset;
        float m_ShotStartTime;
        Vector3 m_MissPoint;
        float m_MissUntil = -1f;

        Vector3 m_LastNozzlePosition;
        bool m_HaveLastPosition;
        Vector3 m_HandVelocity;

        static readonly RaycastHit[] s_Hits = new RaycastHit[32];
        static readonly List<XRHandSubsystem> s_HandSubsystems = new List<XRHandSubsystem>();
        XRHandSubsystem m_Hands;

        void Awake()
        {
            m_Weapon = GetComponent<ThrowableWeapon>();
            if (m_Nozzle == null)
                m_Nozzle = transform;

            var lineGo = new GameObject("Web Line");
            m_Line = lineGo.AddComponent<LineRenderer>();
            m_Line.useWorldSpace = true;
            m_Line.positionCount = 2;
            m_Line.widthMultiplier = m_WebWidth;
            m_Line.numCapVertices = 2;
            m_Line.sharedMaterial = m_WebMaterial;
            m_Line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_Line.receiveShadows = false;
            m_Line.enabled = false;
        }

        void OnEnable()
        {
            m_Weapon.activated.AddListener(OnActivated);
            m_Weapon.deactivated.AddListener(OnDeactivated);
            m_Weapon.selectExited.AddListener(OnSelectExited);
        }

        void OnActivated(UnityEngine.XR.Interaction.Toolkit.ActivateEventArgs args) => m_HeldTrigger = true;
        void OnDeactivated(UnityEngine.XR.Interaction.Toolkit.DeactivateEventArgs args) => m_HeldTrigger = false;
        void OnSelectExited(UnityEngine.XR.Interaction.Toolkit.SelectExitEventArgs args) => m_HeldTrigger = false;

        void OnDisable()
        {
            m_Weapon.activated.RemoveListener(OnActivated);
            m_Weapon.deactivated.RemoveListener(OnDeactivated);
            m_Weapon.selectExited.RemoveListener(OnSelectExited);
            Release(throwIt: false);
            if (m_Line != null)
                m_Line.enabled = false;
        }

        void OnDestroy()
        {
            if (m_Line != null)
                Destroy(m_Line.gameObject);
        }

        void Update()
        {
            TrackHandVelocity();

            var inHand = m_Weapon.isSelected || m_Weapon.IsEquipped;
            var pressed = (m_Weapon.isSelected && m_HeldTrigger)
                || (m_Weapon.IsEquipped && (m_Weapon.WornTriggerPressed() || HandPinching()));

            // Shooter dropped / taken off while holding something: just let go of it.
            if (!inHand)
            {
                Release(throwIt: false);
                m_WasPressed = false;
            }
            else
            {
                if (pressed && !m_WasPressed)
                    Shoot();
                else if (!pressed && m_WasPressed)
                    Release(throwIt: true);
                m_WasPressed = pressed;
            }

            DrawWeb();
        }

        void FixedUpdate()
        {
            if (m_Held == null)
                return;

            // Pull the prop to its hang point in front of the hand, following it as you swing.
            var target = m_Nozzle.position + m_Nozzle.forward * m_HoldDistance;
            var velocity = (target - m_Held.worldCenterOfMass) / Mathf.Max(0.02f, m_FollowTime);
            m_Held.velocity = Vector3.ClampMagnitude(velocity, m_MaxPullSpeed);
            m_Held.angularVelocity *= 0.9f;
        }

        // ---------- Shoot / release ----------

        void Shoot()
        {
            m_ShotStartTime = Time.unscaledTime;
            var origin = m_Nozzle.position;
            var direction = m_Nozzle.forward;

            // Nearest solid thing straight ahead (walls etc.) limits how far the web can reach.
            var reach = m_Range;
            var blocked = Physics.Raycast(origin, direction, out var wallHit, m_Range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                && !IsLatchable(wallHit.rigidbody);
            if (blocked)
                reach = wallHit.distance;

            // Forgiving search for a prop near the aim line, no further than the blocker.
            Rigidbody best = null;
            var bestDistance = float.PositiveInfinity;
            var count = Physics.SphereCastNonAlloc(origin, m_AimRadius, direction, s_Hits, reach + 0.3f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (var i = 0; i < count; i++)
            {
                var body = s_Hits[i].rigidbody;
                if (!IsLatchable(body))
                    continue;
                var distance = s_Hits[i].distance <= 0f ? Vector3.Distance(origin, body.worldCenterOfMass) : s_Hits[i].distance;
                if (distance < bestDistance)
                {
                    best = body;
                    bestDistance = distance;
                }
            }

            if (best != null)
            {
                Latch(best);
                return;
            }

            // Missed: show the strand hitting the wall (or running out) for a moment.
            m_MissPoint = blocked ? wallHit.point : origin + direction * m_Range;
            m_MissUntil = Time.unscaledTime + m_ShotTime + 0.15f;
        }

        bool IsLatchable(Rigidbody body)
        {
            return body != null && !body.isKinematic && body.mass <= m_MaxMass
                && body.GetComponentInParent<ThrowableWeapon>() == null
                && body.GetComponent<Projectile>() == null;
        }

        void Latch(Rigidbody body)
        {
            m_Held = body;
            m_HeldUsedGravity = body.useGravity;
            body.useGravity = false;
            m_HeldReset = body.GetComponent<ResetWhenDisturbed>();
            if (m_HeldReset != null)
                m_HeldReset.Held = true;
            m_MissUntil = -1f;
        }

        void Release(bool throwIt)
        {
            if (m_Held == null)
                return;

            var body = m_Held;
            m_Held = null;
            body.useGravity = m_HeldUsedGravity;
            if (m_HeldReset != null)
                m_HeldReset.Held = false;
            m_HeldReset = null;

            if (!throwIt)
                return;

            var velocity = m_HandVelocity * m_ThrowMultiplier;
            if (velocity.magnitude < m_MinThrowSpeed)
                return; // a gentle let-go just drops it

            body.velocity = AimAssist(body.worldCenterOfMass, velocity);
        }

        /// <summary>If the throw is heading roughly at a live target, bend it onto a ballistic arc that hits it.</summary>
        Vector3 AimAssist(Vector3 from, Vector3 velocity)
        {
            if (m_AimAssistAngle <= 0f)
                return velocity;

            AvengersTarget best = null;
            var bestAngle = m_AimAssistAngle;
            foreach (var target in FindObjectsByType<AvengersTarget>(FindObjectsSortMode.None))
            {
                if (!target.IsAlive)
                    continue;
                var angle = Vector3.Angle(velocity, target.transform.position - from);
                if (angle < bestAngle)
                {
                    best = target;
                    bestAngle = angle;
                }
            }
            if (best == null)
                return velocity;

            // Keep the throw's speed; solve for a launch that lands on the target under gravity.
            var toTarget = best.transform.position - from;
            var speed = Mathf.Max(velocity.magnitude, 6f);
            var flightTime = toTarget.magnitude / speed;
            return toTarget / flightTime - 0.5f * Physics.gravity * flightTime;
        }

        // ---------- Input / tracking ----------

        void TrackHandVelocity()
        {
            var position = m_Nozzle.position;
            var dt = Time.unscaledDeltaTime; // real-world swing speed, even with time slowed
            if (m_HaveLastPosition && dt > 0f)
            {
                var instant = (position - m_LastNozzlePosition) / dt;
                m_HandVelocity = Vector3.Lerp(m_HandVelocity, instant, 0.5f);
            }
            m_LastNozzlePosition = position;
            m_HaveLastPosition = true;
        }

        /// <summary>Thumb-index pinch on the wearing hand (hand tracking only).</summary>
        bool HandPinching()
        {
            if (m_Hands == null || !m_Hands.running)
            {
                m_Hands = null;
                SubsystemManager.GetSubsystems(s_HandSubsystems);
                foreach (var s in s_HandSubsystems)
                    if (s.running)
                    {
                        m_Hands = s;
                        break;
                    }
                if (m_Hands == null)
                    return false;
            }

            var hand = m_Weapon.EquippedHandedness == InteractorHandedness.Left ? m_Hands.leftHand : m_Hands.rightHand;
            if (!hand.isTracked
                || !hand.GetJoint(XRHandJointID.ThumbTip).TryGetPose(out var thumb)
                || !hand.GetJoint(XRHandJointID.IndexTip).TryGetPose(out var index))
            {
                m_Pinching = false;
                return false;
            }

            var gap = Vector3.Distance(thumb.position, index.position);
            m_Pinching = m_Pinching ? gap < m_PinchOff : gap < m_PinchOn;
            return m_Pinching;
        }

        // ---------- Visuals ----------

        void DrawWeb()
        {
            Vector3? end = null;
            if (m_Held != null)
                end = m_Held.worldCenterOfMass;
            else if (Time.unscaledTime < m_MissUntil)
                end = m_MissPoint;

            if (end == null)
            {
                m_Line.enabled = false;
                return;
            }

            // The strand shoots out over m_ShotTime, then stays attached.
            var start = m_Nozzle.position;
            var t = m_ShotTime > 0f ? Mathf.Clamp01((Time.unscaledTime - m_ShotStartTime) / m_ShotTime) : 1f;
            m_Line.enabled = true;
            m_Line.SetPosition(0, start);
            m_Line.SetPosition(1, Vector3.Lerp(start, end.Value, t));
        }
    }
}
