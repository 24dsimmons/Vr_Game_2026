using Unity.XR.CoreUtils;
using UnityEngine;

namespace Avengers
{
    /// <summary>
    /// An arrow shot from the <see cref="ArcheryBow"/>. Flies under gravity, always pointing along its
    /// flight, and hits anything solid: targets (drones, Doom) take a hit, loose props like crates get
    /// knocked away, and the arrow sticks into whatever it hit for a few seconds.
    ///
    /// Arrows are fast (up to ~30 m/s, 60 cm per physics step) and crates are only 30 cm wide, so
    /// relying on physics contacts alone lets them pass straight through. Each step the arrow sweeps
    /// a ray ahead of its tip and handles the first thing in the way itself.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class BowArrow : MonoBehaviour
    {
        [SerializeField] float m_Lifetime = 8f;
        [SerializeField, Tooltip("How long an arrow stays stuck in something before vanishing.")]
        float m_StuckLifetime = 6f;
        [SerializeField, Tooltip("Push given to loose props (crates etc.) per m/s of arrow speed.")]
        float m_KnockbackPerSpeed = 0.12f;
        [SerializeField, Tooltip("How far the tip sinks into what it hits.")]
        float m_Embed = 0.06f;

        static readonly RaycastHit[] s_Hits = new RaycastHit[8];

        Rigidbody m_Body;
        Collider[] m_OwnColliders;
        Collider[] m_Ignore;
        Vector3 m_LastVelocity;
        float m_HalfLength = 0.36f;
        bool m_Flying;

        /// <summary>Spawns an arrow pointing along <paramref name="velocity"/> and launches it.</summary>
        public static BowArrow Fire(BowArrow prefab, Vector3 position, Vector3 velocity, Collider[] ignore)
        {
            if (prefab == null || velocity.sqrMagnitude < 0.0001f)
                return null;
            var arrow = Instantiate(prefab, position, Quaternion.LookRotation(velocity));
            arrow.m_Ignore = ignore;
            if (ignore != null)
                foreach (var mine in arrow.m_OwnColliders)
                    foreach (var theirs in ignore)
                        if (theirs != null)
                            Physics.IgnoreCollision(mine, theirs);
            arrow.m_Body.velocity = velocity;
            arrow.m_LastVelocity = velocity;
            arrow.m_Flying = true;
            Destroy(arrow.gameObject, arrow.m_Lifetime);
            return arrow;
        }

        void Awake()
        {
            m_Body = GetComponent<Rigidbody>();
            m_Body.useGravity = true;
            m_Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            m_Body.interpolation = RigidbodyInterpolation.Interpolate;
            m_OwnColliders = GetComponentsInChildren<Collider>();
            if (TryGetComponent(out CapsuleCollider capsule))
                m_HalfLength = capsule.height * 0.5f;
        }

        void FixedUpdate()
        {
            if (!m_Flying)
                return;

            var velocity = m_Body.velocity;
            m_LastVelocity = velocity;
            var speed = velocity.magnitude;
            if (speed < 0.01f)
                return;

            // Look ahead from the tip for this step's travel (plus a little margin).
            var direction = velocity / speed;
            var tip = m_Body.position + direction * m_HalfLength;
            if (Sweep(tip, direction, speed * Time.fixedDeltaTime * 1.2f, out var hit))
            {
                var center = hit.point - direction * m_HalfLength;
                m_Body.position = center;
                transform.position = center;
                Impact(hit.collider, hit.rigidbody, hit.point, direction);
                return;
            }

            m_Body.MoveRotation(Quaternion.LookRotation(velocity));
        }

        /// <summary>Fallback for anything the sweep missed (e.g. something moving into the arrow).</summary>
        void OnCollisionEnter(Collision collision)
        {
            if (!m_Flying)
                return;
            var point = collision.contactCount > 0 ? collision.GetContact(0).point : transform.position;
            var direction = m_LastVelocity.sqrMagnitude > 0.0001f ? m_LastVelocity.normalized : transform.forward;
            Impact(collision.collider, collision.rigidbody, point, direction);
        }

        void Impact(Collider other, Rigidbody body, Vector3 point, Vector3 direction)
        {
            if (!m_Flying)
                return;
            m_Flying = false;
            var speed = m_LastVelocity.magnitude;

            var target = other.GetComponentInParent<AvengersTarget>();
            if (target != null)
            {
                target.Hit(point, m_LastVelocity * 0.1f);
                if (!target.IsAlive)
                {
                    Destroy(gameObject); // drone burst: nothing left to stick in
                    return;
                }
                Stick(direction, target.transform); // e.g. Doom: ride along with him
                return;
            }

            if (body != null && !body.isKinematic)
            {
                body.AddForceAtPosition(direction * (speed * m_KnockbackPerSpeed), point, ForceMode.Impulse);
                Stick(direction, body.transform); // stuck in the crate, tumbles with it
                return;
            }
            Stick(direction, null);
        }

        /// <summary>First solid thing ahead, skipping this arrow, the bow that fired it and the player's rig.</summary>
        bool Sweep(Vector3 from, Vector3 direction, float distance, out RaycastHit nearest)
        {
            nearest = default;
            var found = false;
            var count = Physics.RaycastNonAlloc(from, direction, s_Hits, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (var i = 0; i < count; i++)
            {
                var h = s_Hits[i];
                if (h.collider.transform.IsChildOf(transform) || IsIgnored(h.collider))
                    continue;
                if (h.collider.GetComponentInParent<XROrigin>() != null)
                    continue;
                if (!found || h.distance < nearest.distance)
                {
                    nearest = h;
                    found = true;
                }
            }
            return found;
        }

        bool IsIgnored(Collider c)
        {
            if (m_Ignore == null)
                return false;
            foreach (var ignored in m_Ignore)
                if (ignored == c)
                    return true;
            return false;
        }

        /// <summary>Freezes the arrow where it hit, tip slightly buried, optionally riding on <paramref name="carrier"/>.</summary>
        void Stick(Vector3 direction, Transform carrier)
        {
            foreach (var c in m_OwnColliders)
                c.enabled = false;
            var trail = GetComponentInChildren<TrailRenderer>();
            if (trail != null)
                trail.emitting = false;

            // Restore the flight direction (a physics contact may have turned it) and push the tip in a little.
            transform.rotation = Quaternion.LookRotation(direction);
            transform.position += direction * m_Embed;
            Destroy(m_Body); // no physics once stuck (and no nested rigidbodies when parented)
            if (carrier != null)
                transform.SetParent(carrier, true);

            Destroy(gameObject, m_StuckLifetime);
        }
    }
}
