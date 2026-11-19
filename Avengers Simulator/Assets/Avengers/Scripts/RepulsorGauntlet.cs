using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace Avengers
{
    /// <summary>
    /// Fires a repulsor bolt when the held interactable is activated
    /// (controller trigger while gripping it). Hold the trigger for auto-fire.
    /// </summary>
    [RequireComponent(typeof(XRBaseInteractable))]
    public class RepulsorGauntlet : MonoBehaviour
    {
        [SerializeField] Projectile m_ProjectilePrefab;
        [SerializeField] Transform m_Muzzle;
        [SerializeField] float m_FireInterval = 0.25f;

        XRBaseInteractable m_Interactable;
        ThrowableWeapon m_Weapon;
        bool m_Firing;
        float m_NextFireTime;

        void Awake()
        {
            m_Interactable = GetComponent<XRBaseInteractable>();
            m_Weapon = m_Interactable as ThrowableWeapon;
            if (m_Muzzle == null)
                m_Muzzle = transform;
        }

        void OnEnable()
        {
            m_Interactable.activated.AddListener(OnActivated);
            m_Interactable.deactivated.AddListener(OnDeactivated);
            m_Interactable.selectExited.AddListener(OnReleased);
        }

        void OnDisable()
        {
            m_Interactable.activated.RemoveListener(OnActivated);
            m_Interactable.deactivated.RemoveListener(OnDeactivated);
            m_Interactable.selectExited.RemoveListener(OnReleased);
        }

        void OnActivated(ActivateEventArgs args) => m_Firing = true;
        void OnDeactivated(DeactivateEventArgs args) => m_Firing = false;
        void OnReleased(SelectExitEventArgs args) => m_Firing = false;

        void Update()
        {
            var firing = m_Firing || WornTriggerPressed();
            if (firing && Time.time >= m_NextFireTime)
                Fire();
        }

        /// <summary>
        /// When the gauntlet is worn (equip-on-grab) it isn't "held", so XRI's activate event doesn't fire.
        /// Read the trigger of the controller on that hand directly instead.
        /// </summary>
        bool WornTriggerPressed()
        {
            if (m_Weapon == null || !m_Weapon.IsEquipped)
                return false;

            var controller = m_Weapon.EquippedHandedness == InteractorHandedness.Left
                ? UnityEngine.InputSystem.XR.XRController.leftHand
                : UnityEngine.InputSystem.XR.XRController.rightHand;
            if (controller == null)
                return false; // hand tracking: use the open-palm repulsor gesture instead

            var trigger = controller.TryGetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("trigger");
            return trigger != null && trigger.ReadValue() > 0.6f;
        }

        /// <summary>Fire once. Public so it can also be wired to UI buttons or UnityEvents.</summary>
        public void Fire()
        {
            m_NextFireTime = Time.time + m_FireInterval;
            Projectile.Fire(m_ProjectilePrefab, m_Muzzle.position, m_Muzzle.forward, this);
        }
    }
}
