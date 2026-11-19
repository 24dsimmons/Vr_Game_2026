using System.Collections;
using Unity.XR.CoreUtils;
using UnityEngine;

namespace Avengers
{
    /// <summary>
    /// Moves this object (the whole test range) so it's laid out around the player:
    /// centred on where they're standing, facing the way they're looking, on the floor.
    /// Runs once head tracking has started, and again whenever <see cref="PlaceNow"/> is called.
    ///
    /// Needed because in MR the player rarely stands at the world origin (Quest guardian
    /// origin, XR Simulation start pose, etc.), so content placed at fixed world
    /// coordinates can end up behind or far away from them.
    /// </summary>
    public class PlaceInFrontOfPlayer : MonoBehaviour
    {
        [SerializeField, Tooltip("Longest wait for head tracking before placing anyway.")]
        float m_MaxWait = 3f;

        XROrigin m_Origin;
        Transform m_Head;

        IEnumerator Start()
        {
            m_Origin = FindFirstObjectByType<XROrigin>();
            m_Head = m_Origin != null && m_Origin.Camera != null
                ? m_Origin.Camera.transform
                : Camera.main != null ? Camera.main.transform : null;
            if (m_Head == null)
                yield break;

            // Wait until the headset reports a real pose (the first frames are often identity).
            var start = Time.time;
            yield return null;
            while (m_Head.localPosition == Vector3.zero && Time.time - start < m_MaxWait)
                yield return null;
            yield return new WaitForSeconds(0.25f);

            PlaceNow();
        }

        /// <summary>Re-centre the range on the player's current position and facing.</summary>
        public void PlaceNow()
        {
            if (m_Head == null)
                return;

            var headPos = m_Head.position;
            if (!float.IsFinite(headPos.x) || !float.IsFinite(headPos.y) || !float.IsFinite(headPos.z))
            {
                Debug.LogWarning($"[Avengers] Head pose isn't valid yet ({headPos}); not moving the range.", this);
                return;
            }

            var forward = Vector3.ProjectOnPlane(m_Head.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.001f)
                forward = Vector3.ProjectOnPlane(m_Head.up, Vector3.up); // looking straight down
            if (forward.sqrMagnitude < 0.001f)
                forward = Vector3.forward;

            // Only move horizontally. The range is authored at tracking-space floor height (y = 0),
            // and the XR Origin's transform can't be trusted for floor height (XR Simulation moves it),
            // so keep the current height; FloorAligner fine-tunes the floor to the real one.
            var position = new Vector3(m_Head.position.x, transform.position.y, m_Head.position.z);
            transform.SetPositionAndRotation(position, Quaternion.LookRotation(forward.normalized, Vector3.up));
            Physics.SyncTransforms();
            Debug.Log($"[Avengers] Range placed at {position:F2}, facing {forward.normalized:F2} (head at {headPos:F2}).", this);
        }
    }
}
