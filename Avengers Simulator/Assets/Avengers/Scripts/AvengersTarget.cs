using System;
using System.Collections;
using UnityEngine;

namespace Avengers
{
    /// <summary>
    /// A hovering training drone. Destroyed by projectiles or by a weapon hitting it
    /// hard enough; bursts into debris and respawns after a delay.
    /// Every weapon damages things through <see cref="Hit"/>, so bosses (e.g. <see cref="DoomBoss"/>) derive from this.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class AvengersTarget : MonoBehaviour
    {
        /// <summary>Raised whenever any target is destroyed.</summary>
        public static event Action<AvengersTarget> Destroyed;

        [SerializeField] float m_BobHeight = 0.12f;
        [SerializeField] float m_BobSpeed = 1.2f;
        [SerializeField] float m_SpinSpeed = 45f;
        [SerializeField] float m_MinImpactSpeed = 1.5f;
        [SerializeField] float m_RespawnDelay = 3f;
        [SerializeField] int m_DebrisCount = 8;
        [SerializeField] Material m_DebrisMaterial;

        protected Rigidbody m_Rigidbody;
        protected Vector3 m_StartLocalPosition;
        protected Vector3 m_StartPosition => transform.parent != null ? transform.parent.TransformPoint(m_StartLocalPosition) : m_StartLocalPosition;
        float m_Phase;
        protected bool m_Alive = true;

        /// <summary>False while destroyed and waiting to respawn.</summary>
        public bool IsAlive => m_Alive;

        protected virtual void Awake()
        {
            m_Rigidbody = GetComponent<Rigidbody>();
            m_Rigidbody.isKinematic = true;
            m_StartLocalPosition = transform.localPosition;
            m_Phase = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
        }

        protected virtual void FixedUpdate()
        {
            if (!m_Alive)
                return;

            var t = Time.time * m_BobSpeed + m_Phase;
            m_Rigidbody.MovePosition(m_StartPosition + Vector3.up * Mathf.Sin(t) * m_BobHeight);
            m_Rigidbody.MoveRotation(m_Rigidbody.rotation * Quaternion.Euler(0f, m_SpinSpeed * Time.fixedDeltaTime, 0f));
        }

        void OnCollisionEnter(Collision collision)
        {
            // Projectiles call Hit() themselves; this handles thrown shields, hammers, etc.
            if (collision.collider.GetComponentInParent<Projectile>() != null)
                return;

            if (collision.relativeVelocity.magnitude >= m_MinImpactSpeed)
            {
                var point = collision.contactCount > 0 ? collision.GetContact(0).point : transform.position;
                Hit(point, -collision.relativeVelocity * 0.3f);
            }
        }

        public virtual void Hit(Vector3 point, Vector3 impulse)
        {
            if (!m_Alive)
                return;

            m_Alive = false;
            SpawnDebris(point, impulse);
            SetVisible(false);
            RaiseDestroyed();
            StartCoroutine(RespawnAfterDelay());
        }

        IEnumerator RespawnAfterDelay()
        {
            yield return new WaitForSeconds(m_RespawnDelay);
            Respawn();
        }

        /// <summary>Bring the target back immediately.</summary>
        public virtual void Respawn()
        {
            StopAllCoroutines();
            transform.position = m_StartPosition;
            SetVisible(true);
            m_Alive = true;
        }

        /// <summary>Raises the static <see cref="Destroyed"/> event (scoreboards, mentor quips).</summary>
        protected void RaiseDestroyed() => Destroyed?.Invoke(this);

        protected void SetVisible(bool visible)
        {
            foreach (var r in GetComponentsInChildren<Renderer>())
                r.enabled = visible;
            foreach (var c in GetComponentsInChildren<Collider>())
                c.enabled = visible;
        }

        protected void SpawnDebris(Vector3 point, Vector3 impulse)
        {
            for (var i = 0; i < m_DebrisCount; i++)
            {
                var chunk = GameObject.CreatePrimitive(PrimitiveType.Cube);
                chunk.name = "Debris";
                chunk.transform.position = transform.position + UnityEngine.Random.insideUnitSphere * 0.1f;
                chunk.transform.rotation = UnityEngine.Random.rotation;
                chunk.transform.localScale = Vector3.one * UnityEngine.Random.Range(0.03f, 0.07f);
                if (m_DebrisMaterial != null)
                    chunk.GetComponent<Renderer>().sharedMaterial = m_DebrisMaterial;

                var rb = chunk.AddComponent<Rigidbody>();
                rb.mass = 0.05f;
                var outward = (chunk.transform.position - point).normalized + UnityEngine.Random.insideUnitSphere * 0.5f;
                rb.AddForce(outward * 1.5f + impulse * 0.1f, ForceMode.Impulse);
                rb.AddTorque(UnityEngine.Random.insideUnitSphere * 0.05f, ForceMode.Impulse);
                Destroy(chunk, 2.5f);
            }
        }
    }
}
