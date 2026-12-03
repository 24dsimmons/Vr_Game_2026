using System;
using Unity.XR.CoreUtils;
using UnityEngine;

namespace Avengers
{
    /// <summary>
    /// Doom's green energy bolt. Flies at the player (homing a little at first), and hurts them if it
    /// reaches their head or upper body. Dodge it, block it with a weapon (the shield is ideal), or
    /// shoot it down with a repulsor bolt.
    /// A kinematic trigger: it moves itself, so it never shoves or is shoved by anything.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class DoomBolt : MonoBehaviour
    {
        /// <summary>Raised when a bolt reaches the player.</summary>
        public static event Action PlayerHit;
        /// <summary>Raised when a bolt is stopped by a weapon or shot down.</summary>
        public static event Action Blocked;

        [SerializeField] float m_Speed = 4.5f;
        [SerializeField] float m_Lifetime = 6f;
        [SerializeField, Tooltip("Seconds after launch during which the bolt curves toward the player.")]
        float m_HomingTime = 0.6f;
        [SerializeField] float m_HomingDegreesPerSecond = 35f;
        [SerializeField, Tooltip("Hits the player within this many metres of the head-to-chest line.")]
        float m_PlayerRadius = 0.22f;
        [SerializeField, Tooltip("How far below the head the player's hittable upper body reaches.")]
        float m_BodyLength = 0.6f;
        [SerializeField] int m_BurstCount = 6;

        Rigidbody m_Body;
        Transform m_Head;
        Transform m_Owner;
        Vector3 m_Velocity;
        float m_Age;
        bool m_Done;

        /// <summary>Spawns a bolt from <paramref name="prefab"/> and launches it along <paramref name="direction"/>.</summary>
        public static DoomBolt Fire(DoomBolt prefab, Vector3 position, Vector3 direction, Component owner)
        {
            if (prefab == null)
                return null;
            var bolt = Instantiate(prefab, position, Quaternion.LookRotation(direction));
            bolt.m_Owner = owner != null ? owner.transform : null;
            bolt.m_Velocity = direction.normalized * bolt.m_Speed;
            return bolt;
        }

        void Awake()
        {
            m_Body = GetComponent<Rigidbody>();
            m_Body.isKinematic = true;
            m_Body.useGravity = false;
            m_Body.interpolation = RigidbodyInterpolation.Interpolate;
            var cam = Camera.main;
            m_Head = cam != null ? cam.transform : null;
        }

        void FixedUpdate()
        {
            if (m_Done)
                return;

            var dt = Time.fixedDeltaTime;
            m_Age += dt;
            if (m_Age > m_Lifetime)
            {
                Burst();
                return;
            }

            var position = m_Body.position;
            if (m_Head != null)
            {
                var chest = m_Head.position + Vector3.down * 0.25f;
                if (m_Age < m_HomingTime)
                    m_Velocity = Vector3.RotateTowards(m_Velocity, chest - position, m_HomingDegreesPerSecond * Mathf.Deg2Rad * dt, 0f);

                if (DistanceToSegment(position, m_Head.position, m_Head.position + Vector3.down * m_BodyLength) < m_PlayerRadius)
                {
                    PlayerHit?.Invoke();
                    Burst();
                    return;
                }
            }

            var next = position + m_Velocity * dt;
            m_Body.MovePosition(next);
            if (m_Velocity.sqrMagnitude > 0.0001f)
                m_Body.MoveRotation(Quaternion.LookRotation(m_Velocity));
        }

        void OnTriggerEnter(Collider other)
        {
            if (m_Done)
                return;
            if (m_Owner != null && other.transform.IsChildOf(m_Owner))
                return;
            if (other.GetComponentInParent<DoomBolt>() != null)
                return;

            var weapon = other.GetComponentInParent<ThrowableWeapon>();
            // The rig's own colliders (hands, body): let the distance check decide whether it's a hit.
            if (weapon == null && other.GetComponentInParent<XROrigin>() != null)
                return;

            var projectile = other.GetComponentInParent<Projectile>();
            if (projectile != null)
                Destroy(projectile.gameObject); // it can't see our trigger, so pop it too

            var arrow = other.GetComponentInParent<BowArrow>(); // arrows fly on through

            if (weapon != null || projectile != null || arrow != null)
                Blocked?.Invoke();
            Burst();
        }

        /// <summary>Pops into a few glowing sparks and removes the bolt.</summary>
        void Burst()
        {
            if (m_Done)
                return;
            m_Done = true;

            var mat = GetComponentInChildren<Renderer>()?.sharedMaterial;
            for (var i = 0; i < m_BurstCount; i++)
            {
                var spark = GameObject.CreatePrimitive(PrimitiveType.Cube);
                spark.name = "Doom Spark";
                Destroy(spark.GetComponent<Collider>());
                spark.transform.position = transform.position;
                spark.transform.rotation = UnityEngine.Random.rotation;
                spark.transform.localScale = Vector3.one * UnityEngine.Random.Range(0.015f, 0.035f);
                if (mat != null)
                    spark.GetComponent<Renderer>().sharedMaterial = mat;
                var rb = spark.AddComponent<Rigidbody>();
                rb.mass = 0.01f;
                rb.velocity = UnityEngine.Random.insideUnitSphere * 1.5f - m_Velocity * 0.1f;
                Destroy(spark, 0.8f);
            }
            Destroy(gameObject);
        }

        static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            var ab = b - a;
            var t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 0.0001f));
            return Vector3.Distance(p, a + ab * t);
        }
    }
}
