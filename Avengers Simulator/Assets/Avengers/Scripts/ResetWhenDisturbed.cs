using UnityEngine;

namespace Avengers
{
    /// <summary>Puts a knock-over prop (crate, etc.) back where it started a while after it moves.</summary>
    [RequireComponent(typeof(Rigidbody))]
    public class ResetWhenDisturbed : MonoBehaviour
    {
        [SerializeField] float m_ResetDelay = 8f;

        Rigidbody m_Body;
        Transform m_Parent;
        Vector3 m_StartLocalPosition;
        Quaternion m_StartLocalRotation;
        float m_DisturbedAt = -1f;

        // Start pose is relative to the parent so it follows the range when it's re-centred.
        Vector3 StartPosition => m_Parent != null ? m_Parent.TransformPoint(m_StartLocalPosition) : m_StartLocalPosition;
        Quaternion StartRotation => m_Parent != null ? m_Parent.rotation * m_StartLocalRotation : m_StartLocalRotation;

        void Awake()
        {
            m_Body = GetComponent<Rigidbody>();
            m_Parent = transform.parent;
            m_StartLocalPosition = transform.localPosition;
            m_StartLocalRotation = transform.localRotation;
        }

        /// <summary>While true (e.g. held by a web line) it never resets; the timer restarts once released.</summary>
        public bool Held { get; set; }

        void Update()
        {
            if (Held)
            {
                m_DisturbedAt = -1f;
                return;
            }

            var moved = (transform.position - StartPosition).sqrMagnitude > 0.0025f
                || Quaternion.Angle(transform.rotation, StartRotation) > 5f;

            if (!moved)
            {
                m_DisturbedAt = -1f;
                return;
            }

            if (m_DisturbedAt < 0f)
                m_DisturbedAt = Time.time;
            else if (Time.time - m_DisturbedAt > m_ResetDelay)
                ResetPose();
        }

        public void ResetPose()
        {
            var position = StartPosition;
            var rotation = StartRotation;
            m_Body.velocity = Vector3.zero;
            m_Body.angularVelocity = Vector3.zero;
            m_Body.position = position;
            m_Body.rotation = rotation;
            transform.SetPositionAndRotation(position, rotation);
            m_DisturbedAt = -1f;
        }
    }
}
