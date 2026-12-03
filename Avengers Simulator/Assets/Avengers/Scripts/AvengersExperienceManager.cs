using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace Avengers
{
    /// <summary>
    /// Runs the experience in place of the MR template's onboarding tutorial:
    /// starts straight into the experience with plane detection on, and backs the
    /// hand-menu controls (Sanctum background, floor, hand repulsors, recall, reset).
    /// </summary>
    public class AvengersExperienceManager : MonoBehaviour
    {
        [Header("Template systems")]
        [SerializeField, Tooltip("Fades the template's virtual environment / skybox in and out.")]
        FadeMaterial m_FadeMaterial;
        [SerializeField] Toggle m_PassthroughToggle;
        [SerializeField] ARPlaneManager m_PlaneManager;
        [SerializeField, Tooltip("Also detect walls (vertical planes) so thrown weapons and bolts bounce off them. " +
                                 "The template rig only detects horizontal planes by default.")]
        bool m_DetectWalls = true;
        [SerializeField, Tooltip("Template objects to switch off when the experience starts (tutorial UI, video player).")]
        GameObject[] m_HideOnStart;

        [Header("Experience")]
        [SerializeField, Tooltip("Virtual background that replaces your real room when shown.")]
        GameObject m_Sanctum;
        [SerializeField, Tooltip("Start with the Sanctum background on (off = start in passthrough / your real room).")]
        bool m_StartWithSanctum = true;
        [SerializeField] GameObject m_FloorVisual;
        [SerializeField] RepulsorHandGestures m_HandRepulsors;
        [SerializeField] TestRangeScoreboard m_Scoreboard;
        [SerializeField] PlaceInFrontOfPlayer m_RangePlacer;
        [SerializeField, Tooltip("Switch off the rig's Jump and Grab Move. The MR template turns gravity off, so " +
                                 "jumping (right A button) or grab-moving (squeeze grip with an empty hand and pull) " +
                                 "lifts you into the air and leaves you there. In MR you walk around your room instead.")]
        bool m_DisableJumpAndGrabMove = true;

        void Start()
        {
            foreach (var go in m_HideOnStart)
                if (go != null)
                    go.SetActive(false);

            if (m_DisableJumpAndGrabMove)
                DisableJumpAndGrabMove();

            if (m_PlaneManager != null)
            {
                if (m_DetectWalls)
                    m_PlaneManager.requestedDetectionMode |= PlaneDetectionMode.Horizontal | PlaneDetectionMode.Vertical;
                m_PlaneManager.enabled = true;
            }

            // The template's own virtual room is replaced by the Sanctum: fade it out for good.
            if (m_FadeMaterial != null)
                m_FadeMaterial.FadeSkybox(true);

            SetSanctum(m_StartWithSanctum);
            if (m_PassthroughToggle != null)
                m_PassthroughToggle.SetIsOnWithoutNotify(m_StartWithSanctum); // hand-menu toggle is now "Sanctum"
        }

        /// <summary>Turns off the locomotion that can move you up and away from the real floor.</summary>
        static void DisableJumpAndGrabMove()
        {
            foreach (var jump in FindObjectsByType<UnityEngine.XR.Interaction.Toolkit.Locomotion.Jump.JumpProvider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                jump.enabled = false;
            foreach (var grab in FindObjectsByType<UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement.GrabMoveProvider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                grab.enabled = false;
            foreach (var twoHanded in FindObjectsByType<UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement.TwoHandedGrabMoveProvider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                twoHanded.enabled = false;
        }

        /// <summary>On = the Sanctum surrounds you. Off = passthrough (your real room).</summary>
        public void SetSanctum(bool on)
        {
            if (m_Sanctum != null)
                m_Sanctum.SetActive(on);
        }

        /// <summary>On = see your real room. Off = the Sanctum background.</summary>
        public void SetPassthrough(bool on) => SetSanctum(!on);

        /// <summary>Shows or hides the floor grid. The floor collider always stays.</summary>
        public void SetFloorVisible(bool visible)
        {
            if (m_FloorVisual != null)
                m_FloorVisual.SetActive(visible);
        }

        public void SetHandRepulsors(bool on)
        {
            if (m_HandRepulsors != null)
                m_HandRepulsors.enabled = on;
        }

        public void RecallAllWeapons()
        {
            foreach (var weapon in FindObjectsByType<ThrowableWeapon>(FindObjectsSortMode.None))
                weapon.ReturnHome();
        }

        /// <summary>Re-centres the range in front of the player and resets everything in it.</summary>
        public void ResetRange()
        {
            if (m_RangePlacer != null)
                m_RangePlacer.PlaceNow();
            RecallAllWeapons();
            foreach (var target in FindObjectsByType<AvengersTarget>(FindObjectsSortMode.None))
                target.Respawn();
            foreach (var prop in FindObjectsByType<ResetWhenDisturbed>(FindObjectsSortMode.None))
                prop.ResetPose();
            if (m_Scoreboard != null)
                m_Scoreboard.ResetScore();
        }
    }
}
