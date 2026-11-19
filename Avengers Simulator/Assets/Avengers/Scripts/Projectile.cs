using UnityEngine;

namespace Avengers
{
    /// <summary>
    /// Simple energy bolt. Flies straight, damages <see cref="AvengersTarget"/>s,
    /// pushes rigidbodies, and destroys itself on impact or after its lifetime.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class Projectile : MonoBehaviour
    {
        [SerializeField] float m_Speed = 14f;
        [SerializeField] float m_Lifetime = 3f;
        [SerializeField] float m_ImpactForce = 3f;

        Rigidbody m_Rigidbody;
        Vector3 m_LastVelocity;

        /// <summary>Spawns a projectile from a prefab and launches it.</summary>
        public static Projectile Fire(Projectile prefab, Vector3 position, Vector3 direction, Component owner = null)
        {
            if (prefab == null)
                return null;

            var p = Instantiate(prefab, position, Quaternion.LookRotation(direction));
            p.Launch(direction, owner);
            return p;
        }

        void Awake()
        {
            m_Rigidbody = GetComponent<Rigidbody>();
            m_Rigidbody.useGravity = false;
            m_Rigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            m_Rigidbody.interpolation = RigidbodyInterpolation.Interpolate;
        }

        public void Launch(Vector3 direction, Component owner = null)
        {
            // Don't collide with whatever fired us (e.g. the gauntlet).
            if (owner != null)
            {
                var mine = GetComponentsInChildren<Collider>();
                foreach (var theirs in owner.GetComponentsInChildren<Collider>())
                    foreach (var c in mine)
                        Physics.IgnoreCollision(theirs, c);
            }

            m_Rigidbody.velocity = direction.normalized * m_Speed;
            m_LastVelocity = m_Rigidbody.velocity;
            Destroy(gameObject, m_Lifetime);
        }

        void FixedUpdate()
        {
            m_LastVelocity = m_Rigidbody.velocity;
        }

        void OnCollisionEnter(Collision collision)
        {
            var hitPoint = collision.contactCount > 0 ? collision.GetContact(0).point : transform.position;
            var push = m_LastVelocity.normalized * m_ImpactForce;

            var target = collision.collider.GetComponentInParent<AvengersTarget>();
            if (target != null)
                target.Hit(hitPoint, push);
            else if (collision.rigidbody != null && !collision.rigidbody.isKinematic)
                collision.rigidbody.AddForceAtPosition(push, hitPoint, ForceMode.Impulse);

            Destroy(gameObject);
        }
    }
}
