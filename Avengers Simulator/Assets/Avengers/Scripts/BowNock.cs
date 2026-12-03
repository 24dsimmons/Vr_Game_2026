using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace Avengers
{
    /// <summary>
    /// The grab point in the middle of the bowstring. Only your <i>other</i> hand can grab it, and only
    /// while the bow is held. <see cref="ArcheryBow"/> moves it and reads where the drawing hand is.
    /// Lives outside the bow's hierarchy so its collider isn't mistaken for part of the bow.
    /// </summary>
    public class BowNock : XRSimpleInteractable
    {
        [SerializeField] ThrowableWeapon m_Bow;

        public ThrowableWeapon Bow => m_Bow;

        bool Allowed(IXRInteractor interactor) =>
            m_Bow != null && m_Bow.isSelected &&
            !(interactor is IXRSelectInteractor select && m_Bow.interactorsSelecting.Contains(select));

        public override bool IsSelectableBy(IXRSelectInteractor interactor) => Allowed(interactor) && base.IsSelectableBy(interactor);

        public override bool IsHoverableBy(IXRHoverInteractor interactor) => Allowed(interactor) && base.IsHoverableBy(interactor);

        /// <summary>World position of the hand drawing the string, if it's grabbed.</summary>
        public bool TryGetDrawHand(out Vector3 position)
        {
            position = default;
            if (!isSelected || interactorsSelecting.Count == 0)
                return false;
            var interactor = interactorsSelecting[0];
            var attach = interactor.GetAttachTransform(this);
            position = attach != null ? attach.position : interactor.transform.position;
            return true;
        }
    }
}
