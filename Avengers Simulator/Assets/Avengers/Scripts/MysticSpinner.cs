using UnityEngine;

namespace Avengers
{
    /// <summary>Slowly spins (and optionally bobs) decorative objects like the Sanctum's mystic rings and relics.</summary>
    public class MysticSpinner : MonoBehaviour
    {
        [SerializeField] Vector3 m_Axis = Vector3.forward;
        [SerializeField] float m_DegreesPerSecond = 20f;
        [SerializeField] float m_BobHeight;
        [SerializeField] float m_BobSpeed = 1f;

        Vector3 m_StartLocalPosition;

        void Awake() => m_StartLocalPosition = transform.localPosition;

        void Update()
        {
            transform.Rotate(m_Axis, m_DegreesPerSecond * Time.deltaTime, Space.Self);
            if (m_BobHeight > 0f)
                transform.localPosition = m_StartLocalPosition + Vector3.up * (Mathf.Sin(Time.time * m_BobSpeed) * m_BobHeight);
        }
    }
}
