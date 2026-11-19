using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace Avengers
{
    /// <summary>
    /// A glowing gate that loads another scene. Travel by selecting it (point at it and pinch /
    /// pull the trigger, or touch it and grab), by walking through it, or by calling
    /// <see cref="Travel"/> (e.g. from a hand-menu button).
    /// The target scene must be in Build Settings.
    /// </summary>
    public class ScenePortal : MonoBehaviour
    {
        [SerializeField, Tooltip("Scene to load (name as listed in Build Settings).")]
        string m_SceneName;
        [SerializeField, Tooltip("Centre of the ring; its local Z is the portal's facing.")]
        Transform m_Gate;
        [SerializeField, Tooltip("Walking through counts when your head passes within this many metres of the ring centre (sideways).")]
        float m_WalkInHalfWidth = 0.5f;
        [SerializeField, Tooltip("Ignore walk-ins for this long after the scene loads, so you don't bounce straight back.")]
        float m_ArmDelay = 2f;

        XRBaseInteractable m_Interactable;
        Transform m_Head;
        bool m_Travelling;

        void Awake() => m_Interactable = GetComponent<XRBaseInteractable>();

        void OnEnable()
        {
            if (m_Interactable != null)
                m_Interactable.selectEntered.AddListener(OnSelected);
        }

        void OnDisable()
        {
            if (m_Interactable != null)
                m_Interactable.selectEntered.RemoveListener(OnSelected);
        }

        void OnSelected(SelectEnterEventArgs args) => Travel();

        void Update()
        {
            if (m_Travelling || m_Gate == null || Time.timeSinceLevelLoad < m_ArmDelay)
                return;

            if (m_Head == null)
            {
                var cam = Camera.main;
                if (cam == null)
                    return;
                m_Head = cam.transform;
            }

            // Head inside the ring's doorway (gate is unscaled, so local units are metres).
            var local = m_Gate.InverseTransformPoint(m_Head.position);
            if (Mathf.Abs(local.z) < 0.3f && Mathf.Abs(local.x) < m_WalkInHalfWidth && Mathf.Abs(local.y) < 0.8f)
                Travel();
        }

        /// <summary>Load the destination scene.</summary>
        public void Travel()
        {
            if (m_Travelling)
                return;
            if (string.IsNullOrEmpty(m_SceneName) || !Application.CanStreamedLevelBeLoaded(m_SceneName))
            {
                Debug.LogWarning($"[Avengers] Portal can't load scene '{m_SceneName}'. Build it (Avengers menu) and make sure it's in Build Settings.", this);
                return;
            }

            m_Travelling = true;
            SceneManager.LoadSceneAsync(m_SceneName, LoadSceneMode.Single);
        }
    }
}
