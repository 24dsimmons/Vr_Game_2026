using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace Avengers
{
    /// <summary>
    /// A grabbable weapon that floats on its display stand, can be thrown, and then
    /// flies back to the hand that threw it (or to its stand if that hand is gone).
    ///
    /// Shield preset: no gravity in flight, bouncy, spins, returns after a few bounces.
    /// Hammer preset: heavy, falls with gravity, flies back after a short delay.
    /// </summary>
    public class ThrowableWeapon : XRGrabInteractable
    {
        enum State { Resting, Held, Flying, Returning, Hovering, Equipped }

        [Header("Throw")]
        [SerializeField, Tooltip("Ignore gravity while flying (shield-style throw).")]
        bool m_FlyWithoutGravity;
        [SerializeField, Tooltip("Multiplies the hand's release velocity.")]
        float m_ThrowSpeedMultiplier = 1.5f;
        [SerializeField, Tooltip("Releases slower than this count as a drop, not a throw.")]
        float m_MinThrowSpeed = 1.2f;
        [SerializeField, Tooltip("Spin speed (deg/s) around the local spin axis while flying.")]
        float m_SpinSpeed;
        [SerializeField]
        Vector3 m_SpinAxis = Vector3.forward;
        [SerializeField, Tooltip("Hammer-style throw: flies dead straight at a constant speed (no gravity, no tumbling), " +
                                 "smashes through targets and loose props, and turns back when it hits something solid.")]
        bool m_FlyStraight;
        [SerializeField, Tooltip("Fly Straight: minimum flight speed (m/s), so even a gentle throw flies with purpose.")]
        float m_StraightFlightSpeed = 9f;
        [SerializeField, Tooltip("Fly Straight: local axis that leads in flight (e.g. right = a hammer striking face first).")]
        Vector3 m_LeadingAxis = Vector3.up;
        [SerializeField, Tooltip("Fly Straight: either end of the leading axis may lead (whichever needs less turning). " +
                                 "Use for symmetric things like a two-faced hammer head.")]
        bool m_LeadEitherEnd;

        [Header("Return")]
        [SerializeField, Tooltip("Fly back to the throwing hand. If off, returns to the stand.")]
        bool m_ReturnToHand = true;
        [SerializeField, Tooltip("Seconds after release before it comes back.")]
        float m_ReturnDelay = 2.5f;
        [SerializeField, Tooltip("Comes back early after this many bounces (0 = ignore).")]
        int m_MaxBounces;
        [SerializeField]
        float m_ReturnSpeed = 7f;
        [SerializeField, Tooltip("How long it hovers at your hand waiting to be grabbed.")]
        float m_CatchWindow = 2.5f;
        [SerializeField, Tooltip("Teleport home if it falls below this height.")]
        float m_ResetBelowY = -3f;

        [Header("Solid Return")]
        [SerializeField, Tooltip("On the way back to your hand it stays solid and homes in, so walls and obstacles " +
                                 "deflect it and it ricochets back. Off = flies straight back through everything.")]
        bool m_SolidReturn;
        [SerializeField, Tooltip("How hard it turns toward your hand (m/s²). Lower = wider curves and more ricochets.")]
        float m_ReturnSteering = 22f;
        [SerializeField, Tooltip("Within this distance of your hand it flies straight in.")]
        float m_DirectReturnDistance = 0.6f;
        [SerializeField, Tooltip("If it gets no closer for this long (stuck behind something), it phases through the rest of the way.")]
        float m_StuckTime = 1.5f;
        [SerializeField, Tooltip("Phase through regardless after this many seconds of returning.")]
        float m_MaxSolidReturnTime = 6f;
        [SerializeField, Tooltip("Solid Return: instead of bouncing off obstacles, look ahead and curve around them " +
                                 "(hammer style). Targets and loose props are still smashed through.")]
        bool m_AvoidObstacles;
        [SerializeField, Tooltip("Avoid Obstacles: clearance radius used when looking ahead.")]
        float m_AvoidRadius = 0.18f;
        [SerializeField, Tooltip("Avoid Obstacles: how fast it can turn (degrees per second).")]
        float m_AvoidTurnRate = 540f;

        [Header("Holding")]
        [SerializeField, Tooltip("Exempt from the one-weapon-at-a-time rule: can be held in your other hand alongside a " +
                                 "weapon (e.g. the Time Eye), and doesn't stop you picking one up.")]
        bool m_HoldAlongsideOthers;
        [SerializeField, Tooltip("While held, your other hand can't grab it away (e.g. the bow, whose string you pull " +
                                 "with the other hand).")]
        bool m_KeepFirstHand;

        [Header("Equip")]
        [SerializeField, Tooltip("Once grabbed, it locks onto that hand and the grab is released, so the hand " +
                                 "can pick up other things. Recall / Reset sends it back to the rack.")]
        bool m_EquipOnGrab;

        Rigidbody m_Body;
        Transform m_EquipHand;
        Vector3 m_EquipLocalPosition;
        Quaternion m_EquipLocalRotation;

        /// <summary>True while worn on a hand (equip-on-grab weapons only).</summary>
        public bool IsEquipped => m_State == State.Equipped;

        /// <summary>
        /// While worn, the weapon isn't "held", so XRI's activate event doesn't fire. This reads the
        /// trigger of the controller on the wearing hand directly. False with hand tracking (no controller).
        /// </summary>
        public bool WornTriggerPressed(float threshold = 0.6f)
        {
            if (!IsEquipped)
                return false;
            var controller = EquippedHandedness == InteractorHandedness.Left
                ? UnityEngine.InputSystem.XR.XRController.leftHand
                : UnityEngine.InputSystem.XR.XRController.rightHand;
            if (controller == null)
                return false;
            var trigger = controller.TryGetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("trigger");
            return trigger != null && trigger.ReadValue() > threshold;
        }

        /// <summary>True while thrown or flying back.</summary>
        public bool IsInFlight => m_State == State.Flying || m_State == State.Returning;

        /// <summary>Which hand it's worn on, when <see cref="IsEquipped"/>.</summary>
        public InteractorHandedness EquippedHandedness { get; private set; }
        Collider[] m_WeaponColliders;
        State m_State = State.Resting;
        Transform m_LastHand;
        // Home pose is stored relative to the parent so it follows the range when it's re-centred.
        Transform m_HomeParent;
        Vector3 m_HomeLocalPosition;
        Quaternion m_HomeLocalRotation;
        Vector3 m_HomePosition => m_HomeParent != null ? m_HomeParent.TransformPoint(m_HomeLocalPosition) : m_HomeLocalPosition;
        Quaternion m_HomeRotation => m_HomeParent != null ? m_HomeParent.rotation * m_HomeLocalRotation : m_HomeLocalRotation;
        float m_StateTime;
        int m_Bounces;
        bool m_ReturningToHand;
        bool m_StraightFlight;         // currently in a Fly Straight throw
        Vector3 m_FlightVelocity;      // the locked velocity for that throw
        float m_LastThrowSpeed;        // Fly Straight: comes back at the speed it was thrown (0 = use m_ReturnSpeed)
        bool m_ReturnIsSolid;          // currently colliding on the way back (solid return, not yet phased)
        float m_BestReturnDistance;    // closest it has got to the hand this return
        float m_LastProgressTime;      // m_StateTime when it last got meaningfully closer

        protected override void Awake()
        {
            base.Awake();
            m_Body = GetComponent<Rigidbody>();
            m_WeaponColliders = GetComponentsInChildren<Collider>();
            m_HomeParent = transform.parent;
            m_HomeLocalPosition = transform.localPosition;
            m_HomeLocalRotation = transform.localRotation;
            EnterResting();
        }

        // ---------- One weapon at a time ----------

        static readonly System.Collections.Generic.List<ThrowableWeapon> s_AllWeapons = new System.Collections.Generic.List<ThrowableWeapon>();

        /// <summary>True if a weapon other than <paramref name="except"/> is currently being held.</summary>
        static bool AnotherWeaponHeld(ThrowableWeapon except)
        {
            foreach (var w in s_AllWeapons)
                if (w != except && w.isSelected && !w.m_HoldAlongsideOthers)
                    return true;
            return false;
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            if (!s_AllWeapons.Contains(this))
                s_AllWeapons.Add(this);
        }

        protected override void OnDisable()
        {
            s_AllWeapons.Remove(this);
            Application.onBeforeRender -= FollowEquipHand;
            base.OnDisable();
        }

        /// <summary>While another weapon is held, this one can't be grabbed (or even highlighted).
        /// A worn (equipped) weapon can't be grabbed at all; it doesn't count as "held" either.</summary>
        public override bool IsSelectableBy(IXRSelectInteractor interactor)
        {
            if (m_State == State.Equipped || !base.IsSelectableBy(interactor))
                return false;
            if (m_KeepFirstHand && isSelected && !interactorsSelecting.Contains(interactor))
                return false;
            return isSelected || m_HoldAlongsideOthers || !AnotherWeaponHeld(this);
        }

        public override bool IsHoverableBy(IXRHoverInteractor interactor)
        {
            if (m_State == State.Equipped || !base.IsHoverableBy(interactor))
                return false;
            if (m_KeepFirstHand && isSelected && !(interactor is IXRSelectInteractor select && interactorsSelecting.Contains(select)))
                return false;
            return isSelected || m_HoldAlongsideOthers || !AnotherWeaponHeld(this);
        }

        // ---------- Equip on grab ----------

        System.Collections.IEnumerator EquipAfterGrab(IXRSelectInteractor interactor)
        {
            // Wait a frame so XRI has finished setting up the grab (attach points in place).
            yield return null;
            if (!isSelected || interactor == null || !interactorsSelecting.Contains(interactor))
                yield break;

            // Work out the fully snapped pose (our attach point lined up with the hand's attach
            // point) instead of using the current pose, which may still be mid attach-ease.
            var hand = interactor.transform;
            var handAttach = interactor.GetAttachTransform(this);
            var myAttach = GetAttachTransform(interactor);
            var attachLocalRotation = Quaternion.Inverse(transform.rotation) * myAttach.rotation;
            var attachLocalOffset = Quaternion.Inverse(transform.rotation) * (myAttach.position - transform.position);
            var snappedRotation = handAttach.rotation * Quaternion.Inverse(attachLocalRotation);
            var snappedPosition = handAttach.position - snappedRotation * attachLocalOffset;

            m_EquipHand = hand;
            m_EquipLocalPosition = hand.InverseTransformPoint(snappedPosition);
            m_EquipLocalRotation = Quaternion.Inverse(hand.rotation) * snappedRotation;
            EquippedHandedness = interactor.handedness;

            // Mark as equipped first so Detach() knows this isn't a throw, then free the hand.
            // Detach() (end of this frame) applies the worn physics state.
            m_State = State.Equipped;
            interactionManager.SelectExit(interactor, this);
        }

        void ApplyEquippedState()
        {
            m_Body.isKinematic = true;
            m_Body.interpolation = RigidbodyInterpolation.None;
            if (m_WeaponColliders != null)
                foreach (var c in m_WeaponColliders)
                    c.enabled = false; // don't block grabbing/hovering other things or bump into them
            Application.onBeforeRender -= FollowEquipHand;
            Application.onBeforeRender += FollowEquipHand;
            FollowEquipHand();
        }

        void Unequip()
        {
            if (m_State != State.Equipped)
                return;
            Application.onBeforeRender -= FollowEquipHand;
            m_EquipHand = null;
            if (m_WeaponColliders != null)
                foreach (var c in m_WeaponColliders)
                    c.enabled = true;
            m_Body.isKinematic = false;
            m_Body.interpolation = RigidbodyInterpolation.Interpolate;
            m_State = State.Resting; // EnterReturning / EnterResting takes it from here
        }

        void Update()
        {
            if (m_State == State.Equipped && m_EquipHand == null)
            {
                // The hand object was destroyed; send the weapon home.
                Unequip();
                EnterReturning(false);
            }
        }

        void LateUpdate() => FollowEquipHand();

        void FollowEquipHand()
        {
            if (m_State != State.Equipped || m_EquipHand == null)
                return;
            transform.SetPositionAndRotation(
                m_EquipHand.TransformPoint(m_EquipLocalPosition),
                m_EquipHand.rotation * m_EquipLocalRotation);
        }

        /// <summary>Call to summon the weapon back immediately (e.g. from a button or gesture).</summary>
        public void Recall()
        {
            if (m_State == State.Equipped)
            {
                Unequip();
                EnterReturning(false);
                return;
            }
            if (m_State == State.Flying || m_State == State.Resting)
                EnterReturning(m_ReturnToHand && m_LastHand != null);
        }

        /// <summary>Send the weapon back to its rack (ignored while someone is holding it).</summary>
        public void ReturnHome()
        {
            if (isSelected)
                return;
            if (m_State == State.Equipped)
            {
                Unequip();
                EnterReturning(false);
                return;
            }
            if (m_State == State.Resting && (transform.position - m_HomePosition).sqrMagnitude < 0.0025f)
                return;
            EnterReturning(false);
        }

        protected override void OnSelectEntered(SelectEnterEventArgs args)
        {
            base.OnSelectEntered(args);
            m_State = State.Held;
            m_StraightFlight = false;
            m_LastHand = args.interactorObject.transform;
            SetTrigger(false);

            if (m_EquipOnGrab)
                StartCoroutine(EquipAfterGrab(args.interactorObject));
        }

        protected override void Detach()
        {
            base.Detach(); // applies the throw velocity

            if (m_State == State.Equipped)
            {
                // Released because it was put on the hand, not thrown.
                ApplyEquippedState();
                return;
            }

            m_Body.isKinematic = false;

            // XRI measures the throw over scaled time, so in slow motion (Time Eye) the hand looks
            // 1/timeScale times faster than it really is. Convert back to real-world speed so a throw
            // in slow-mo moves slowly with everything else instead of launching at 4x.
            if (Time.timeScale > 0f && Time.timeScale < 1f)
            {
                m_Body.velocity *= Time.timeScale;
                m_Body.angularVelocity *= Time.timeScale;
            }

            var thrown = m_Body.velocity.magnitude >= m_MinThrowSpeed;
            m_StraightFlight = false;
            m_LastThrowSpeed = 0f;
            if (thrown)
            {
                m_Body.velocity *= m_ThrowSpeedMultiplier;
                m_Body.useGravity = !m_FlyWithoutGravity;

                if (m_FlyStraight)
                {
                    // Lock in the throw direction; speed is at least the minimum.
                    var velocity = m_Body.velocity;
                    m_FlightVelocity = velocity.normalized * Mathf.Max(velocity.magnitude, m_StraightFlightSpeed);
                    m_Body.velocity = m_FlightVelocity;
                    m_Body.angularVelocity = Vector3.zero;
                    m_Body.useGravity = false;
                    m_StraightFlight = true;
                    m_LastThrowSpeed = m_FlightVelocity.magnitude;
                }
            }
            else
            {
                // Dropped: fall, then return to the stand rather than the hand.
                m_Body.useGravity = true;
                m_LastHand = null;
            }

            m_State = State.Flying;
            m_StateTime = 0f;
            m_Bounces = 0;
        }

        public override void ProcessInteractable(XRInteractionUpdateOrder.UpdatePhase updatePhase)
        {
            base.ProcessInteractable(updatePhase);

            if (updatePhase != XRInteractionUpdateOrder.UpdatePhase.Fixed || isSelected || m_State == State.Equipped)
                return;

            var dt = Time.fixedDeltaTime;
            m_StateTime += dt;

            if (transform.position.y < m_ResetBelowY)
            {
                SnapHome();
                return;
            }

            switch (m_State)
            {
                case State.Flying:
                    if (m_StraightFlight)
                    {
                        // Hold course and speed (undoes any deflection from smashing through a target),
                        // and turn the leading end into the direction of travel.
                        m_Body.velocity = m_FlightVelocity;
                        FaceTravel(m_FlightVelocity, dt);
                    }
                    else if (m_SpinSpeed != 0f && !m_Body.useGravity)
                        m_Body.angularVelocity = transform.TransformDirection(m_SpinAxis.normalized) * (m_SpinSpeed * Mathf.Deg2Rad);

                    if (m_StateTime >= m_ReturnDelay || (m_MaxBounces > 0 && m_Bounces >= m_MaxBounces))
                        EnterReturning(m_ReturnToHand && m_LastHand != null);
                    break;

                case State.Returning:
                {
                    var handGone = m_ReturningToHand && (m_LastHand == null || !m_LastHand.gameObject.activeInHierarchy);
                    if (handGone)
                    {
                        m_ReturningToHand = false;
                        SetReturnSolid(false); // going to the rack instead: phase straight there
                    }

                    var target = m_ReturningToHand ? m_LastHand.position : m_HomePosition;
                    // Fly Straight weapons come back exactly like they went out: same speed, leading end first.
                    var speed = m_FlyStraight && m_LastThrowSpeed > 0f ? m_LastThrowSpeed : m_ReturnSpeed;
                    bool arrived;
                    if (m_ReturnIsSolid && (target - m_Body.position).magnitude > m_DirectReturnDistance)
                    {
                        if (m_AvoidObstacles)
                        {
                            AvoidTowards(target, dt, speed);
                            if (m_FlyStraight)
                                FaceTravel(m_Body.velocity, dt);
                        }
                        else
                        {
                            HomeTowards(target, dt);
                        }
                        arrived = false;
                    }
                    else
                    {
                        arrived = SteerTowards(target, dt, speed);
                        if (m_FlyStraight && !arrived)
                            FaceTravel(m_Body.velocity, dt);
                    }

                    if (arrived)
                    {
                        if (m_ReturningToHand)
                        {
                            m_State = State.Hovering;
                            m_StateTime = 0f;
                            SetTrigger(false);
                        }
                        else
                        {
                            SnapHome();
                        }
                    }
                    else if (m_SpinSpeed != 0f)
                    {
                        m_Body.angularVelocity = transform.TransformDirection(m_SpinAxis.normalized) * (m_SpinSpeed * Mathf.Deg2Rad);
                    }
                    break;
                }

                case State.Hovering:
                    // Float at the hand so a simple grab catches it.
                    if (m_LastHand == null || m_StateTime > m_CatchWindow)
                    {
                        EnterReturning(false);
                        break;
                    }
                    SteerTowards(m_LastHand.position, dt);
                    m_Body.angularVelocity = Vector3.zero;
                    break;

                case State.Resting:
                    // Keep floating on the stand unless something knocks it off.
                    if (m_Body.useGravity == false && (transform.position - m_HomePosition).sqrMagnitude > 0.0025f)
                        m_Body.useGravity = true;
                    if (m_Body.useGravity && m_StateTime > 5f && (transform.position - m_HomePosition).sqrMagnitude > 0.01f)
                        EnterReturning(false);
                    break;
            }
        }

        void OnCollisionEnter(Collision collision)
        {
            if (m_State != State.Flying)
                return;
            m_Bounces++;

            // Straight flight smashes through targets and loose props; anything solid sends it home.
            if (m_StraightFlight && !SmashesThrough(collision))
            {
                m_StraightFlight = false;
                EnterReturning(m_ReturnToHand && m_LastHand != null);
            }
        }

        static bool SmashesThrough(Collision collision)
        {
            if (collision.collider.GetComponentInParent<AvengersTarget>() != null)
                return true;
            var body = collision.rigidbody;
            return body != null && !body.isKinematic; // crates etc. get knocked aside
        }

        void EnterReturning(bool toHand)
        {
            m_State = State.Returning;
            m_StateTime = 0f;
            m_ReturningToHand = toHand;
            m_StraightFlight = false;
            m_Body.useGravity = false;
            if (m_SpinSpeed == 0f)
                m_Body.angularVelocity = Vector3.zero;

            // Solid only when flying back to a hand; trips to the rack always pass through.
            m_BestReturnDistance = float.PositiveInfinity;
            m_LastProgressTime = 0f;
            SetReturnSolid(m_SolidReturn && toHand);
        }

        /// <summary>Solid = bounces off walls on the way back. Otherwise passes through walls/furniture.</summary>
        void SetReturnSolid(bool solid)
        {
            m_ReturnIsSolid = solid;
            SetTrigger(!solid);
        }

        /// <summary>
        /// Turns the current velocity toward the target at a limited rate instead of setting it outright,
        /// so a bounce off a wall sends it away and it curves back, ricocheting around obstacles.
        /// Gives up and phases through if it stops getting closer.
        /// </summary>
        void HomeTowards(Vector3 target, float dt)
        {
            var toTarget = target - m_Body.position;
            var distance = toTarget.magnitude;
            if (GiveUpIfStuck(distance))
                return;

            var desired = toTarget / distance * m_ReturnSpeed;
            var velocity = Vector3.MoveTowards(m_Body.velocity, desired, m_ReturnSteering * dt);
            m_Body.velocity = Vector3.ClampMagnitude(velocity, m_ReturnSpeed * 1.5f);
        }

        /// <summary>Tracks progress toward the hand; if none for a while (or it's taking too long), switches to phasing.</summary>
        bool GiveUpIfStuck(float distance)
        {
            if (distance < m_BestReturnDistance - 0.1f)
            {
                m_BestReturnDistance = distance;
                m_LastProgressTime = m_StateTime;
            }
            if (m_StateTime - m_LastProgressTime > m_StuckTime || m_StateTime > m_MaxSolidReturnTime)
            {
                SetReturnSolid(false);
                return true;
            }
            return false;
        }

        static readonly RaycastHit[] s_AvoidHits = new RaycastHit[16];

        /// <summary>
        /// Flies toward the target at a constant speed, looking ahead with a sphere cast. When something solid
        /// is in the way it slides along it (over or around), turning at a limited rate so the path curves.
        /// </summary>
        void AvoidTowards(Vector3 target, float dt, float speed)
        {
            var position = m_Body.position;
            var toTarget = target - position;
            var distance = toTarget.magnitude;
            if (GiveUpIfStuck(distance))
                return;

            var desired = toTarget / distance;
            var lookAhead = Mathf.Min(distance, Mathf.Clamp(speed * 0.35f, 1f, 3f));
            var direction = desired;

            // Deflect up to a few times (e.g. off a wall, then off the floor) to find a clear heading.
            for (var i = 0; i < 3; i++)
            {
                if (!FindObstacle(position, direction, lookAhead, out var hit))
                    break;

                var slide = Vector3.ProjectOnPlane(desired, hit.normal);
                if (slide.sqrMagnitude < 0.01f)
                    slide = Vector3.ProjectOnPlane(Vector3.up, hit.normal); // head-on: go over it
                if (slide.sqrMagnitude < 0.01f)
                    slide = Vector3.Cross(hit.normal, Vector3.up);          // head-on into a floor/ceiling
                // The closer the obstacle, the harder it pushes away from it.
                var push = 1f - hit.distance / lookAhead;
                direction = (slide.normalized + hit.normal * (0.3f + push)).normalized;
            }

            var current = m_Body.velocity.sqrMagnitude > 0.01f ? m_Body.velocity.normalized : direction;
            var turned = Vector3.RotateTowards(current, direction, m_AvoidTurnRate * Mathf.Deg2Rad * dt, 0f);
            m_Body.velocity = turned * speed;
        }

        /// <summary>Nearest solid thing along the path, ignoring itself, targets, loose props and other weapons.</summary>
        bool FindObstacle(Vector3 origin, Vector3 direction, float distance, out RaycastHit nearest)
        {
            nearest = default;
            var found = false;
            var count = Physics.SphereCastNonAlloc(origin, m_AvoidRadius, direction, s_AvoidHits, distance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (var i = 0; i < count; i++)
            {
                var hit = s_AvoidHits[i];
                if (hit.distance <= 0f) // overlapping at the start: not useful for steering
                    continue;
                var body = hit.rigidbody;
                if (body == m_Body)
                    continue;
                if (body != null && !body.isKinematic) // crates etc.: smash through
                    continue;
                if (hit.collider.GetComponentInParent<AvengersTarget>() != null || hit.collider.GetComponentInParent<ThrowableWeapon>() != null)
                    continue;
                if (!found || hit.distance < nearest.distance)
                {
                    nearest = hit;
                    found = true;
                }
            }
            return found;
        }

        void EnterResting()
        {
            m_State = State.Resting;
            m_StateTime = 0f;
            m_Body.isKinematic = false;
            m_Body.useGravity = false;
            m_Body.velocity = Vector3.zero;
            m_Body.angularVelocity = Vector3.zero;
            m_ReturnIsSolid = false;
            m_StraightFlight = false;
            SetTrigger(false);
        }

        void SnapHome()
        {
            var homePosition = m_HomePosition;
            var homeRotation = m_HomeRotation;
            m_Body.position = homePosition;
            m_Body.rotation = homeRotation;
            transform.SetPositionAndRotation(homePosition, homeRotation);
            m_LastHand = null;
            EnterResting();
        }

        /// <summary>Turns the leading axis (see m_LeadingAxis) into the direction of travel.</summary>
        void FaceTravel(Vector3 velocity, float dt)
        {
            if (velocity.sqrMagnitude < 0.01f)
                return;
            m_Body.angularVelocity = Vector3.zero;
            var lead = m_Body.rotation * m_LeadingAxis.normalized;
            if (m_LeadEitherEnd && Vector3.Dot(lead, velocity) < 0f)
                lead = -lead;
            var facing = Quaternion.FromToRotation(lead, velocity.normalized) * m_Body.rotation;
            m_Body.MoveRotation(Quaternion.Slerp(m_Body.rotation, facing, 12f * dt));
        }

        /// <summary>
        /// On the way back the weapon is a trigger (it passes through walls), so physical hits don't happen.
        /// Fly Straight weapons still smash targets and knock loose props aside, just like on the throw.
        /// </summary>
        void OnTriggerEnter(Collider other)
        {
            if (m_State != State.Returning || !m_FlyStraight)
                return;

            var target = other.GetComponentInParent<AvengersTarget>();
            if (target != null)
            {
                if (target.IsAlive)
                    target.Hit(other.ClosestPoint(m_Body.position), m_Body.velocity * 0.3f);
                return;
            }

            var body = other.attachedRigidbody;
            if (body != null && body != m_Body && !body.isKinematic && other.GetComponentInParent<ThrowableWeapon>() == null)
                body.AddForceAtPosition(m_Body.velocity.normalized * 3f, other.ClosestPoint(m_Body.position), ForceMode.Impulse);
        }

        /// <summary>Sets velocity toward target. Returns true when it has arrived.</summary>
        bool SteerTowards(Vector3 target, float dt) => SteerTowards(target, dt, m_ReturnSpeed);

        bool SteerTowards(Vector3 target, float dt, float maxSpeed)
        {
            var toTarget = target - m_Body.position;
            var distance = toTarget.magnitude;
            if (distance < 0.06f)
            {
                m_Body.velocity = Vector3.zero;
                return true;
            }

            var speed = Mathf.Min(maxSpeed, distance / dt);
            m_Body.velocity = toTarget / distance * speed;
            return false;
        }

        void SetTrigger(bool isTrigger)
        {
            if (m_WeaponColliders == null)
                return;
            foreach (var c in m_WeaponColliders)
            {
                // Convex mesh colliders are required for triggers; skip anything else.
                if (c is MeshCollider mc && !mc.convex)
                    continue;
                c.isTrigger = isTrigger;
            }
        }
    }
}
