using UnityEngine;

namespace Avengers
{
    /// <summary>
    /// Randomly switches this object's renderers on and off, like a broken light or sparking wires
    /// (e.g. the wrecked trophies in Doom's throne room).
    /// </summary>
    public class Flicker : MonoBehaviour
    {
        [SerializeField, Tooltip("Random time range (seconds) to stay lit.")]
        Vector2 m_OnSeconds = new Vector2(0.05f, 0.5f);
        [SerializeField, Tooltip("Random time range (seconds) to stay dark.")]
        Vector2 m_OffSeconds = new Vector2(0.05f, 0.7f);

        Renderer[] m_Renderers;
        bool m_On = true;
        float m_Next;

        void Awake() => m_Renderers = GetComponentsInChildren<Renderer>(true);

        void Update()
        {
            if (Time.time < m_Next)
                return;
            m_On = !m_On;
            foreach (var r in m_Renderers)
                if (r != null)
                    r.enabled = m_On;
            var range = m_On ? m_OnSeconds : m_OffSeconds;
            m_Next = Time.time + Random.Range(range.x, range.y);
        }
    }
}
