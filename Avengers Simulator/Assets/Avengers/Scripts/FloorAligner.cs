using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace Avengers
{
    /// <summary>
    /// Keeps the training floor (visual + collider) level with your real floor.
    /// Uses a plane classified as Floor (Quest room setup) when there is one,
    /// otherwise the lowest upward-facing plane well below your head.
    /// Until a plane is found it stays at the tracking-space floor (y = 0).
    /// </summary>
    public class FloorAligner : MonoBehaviour
    {
        [SerializeField] ARPlaneManager m_PlaneManager;
        [SerializeField, Tooltip("Unclassified planes must be at least this far below your head to count as floor.")]
        float m_MinDropBelowHead = 0.9f;
        [SerializeField] float m_SmoothTime = 0.3f;

        float m_TargetY;
        float m_Velocity;

        /// <summary>True once a real floor plane has been found.</summary>
        public bool HasRealFloor { get; private set; }

        void OnEnable()
        {
            m_TargetY = transform.position.y;
            if (m_PlaneManager == null)
                m_PlaneManager = FindFirstObjectByType<ARPlaneManager>(FindObjectsInactive.Include);
            if (m_PlaneManager != null)
                m_PlaneManager.planesChanged += OnPlanesChanged;
        }

        void OnDisable()
        {
            if (m_PlaneManager != null)
                m_PlaneManager.planesChanged -= OnPlanesChanged;
        }

        void OnPlanesChanged(ARPlanesChangedEventArgs args) => Recompute();

        void Recompute()
        {
            var head = Camera.main != null ? Camera.main.transform.position.y : float.PositiveInfinity;
            float? classifiedFloor = null;
            float? lowestCandidate = null;

            foreach (var plane in m_PlaneManager.trackables)
            {
                if (plane.alignment != PlaneAlignment.HorizontalUp)
                    continue;

                var y = plane.center.y;
                if (plane.classification == PlaneClassification.Floor)
                {
                    if (classifiedFloor == null || y < classifiedFloor)
                        classifiedFloor = y;
                }
                else if (head - y >= m_MinDropBelowHead && (lowestCandidate == null || y < lowestCandidate))
                {
                    lowestCandidate = y;
                }
            }

            var floor = classifiedFloor ?? lowestCandidate;
            if (floor.HasValue)
            {
                m_TargetY = floor.Value;
                HasRealFloor = true;
            }
        }

        void Update()
        {
            // Until a real floor is found, stay where the range placed us.
            if (!HasRealFloor)
                return;

            var p = transform.position;
            if (Mathf.Abs(p.y - m_TargetY) < 0.0005f)
                return;
            p.y = Mathf.SmoothDamp(p.y, m_TargetY, ref m_Velocity, m_SmoothTime);
            transform.position = p;
        }
    }
}
