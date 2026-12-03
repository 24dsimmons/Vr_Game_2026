using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace Avengers
{
    /// <summary>
    /// Recurve bow. Hold it in one hand and either:
    ///  - grab the string with your other hand (grip / pinch), pull back and let go, or
    ///  - hold the trigger to draw it, release the trigger to shoot.
    /// The further you draw, the faster the arrow. While you hold the bow, a reticle sits where the
    /// arrow will land (gravity included); while drawing, a dotted arc shows the flight path and the
    /// reticle turns red when it's on a target, orange on something it can knock over (crates etc.).
    /// Bow axes: +Z = shooting direction, +Y = up the limbs; the string sits behind the grip (-Z).
    /// </summary>
    [RequireComponent(typeof(ThrowableWeapon))]
    public class ArcheryBow : MonoBehaviour
    {
        [Header("Parts")]
        [SerializeField] BowArrow m_ArrowPrefab;
        [SerializeField] BowNock m_Nock;
        [SerializeField, Tooltip("Middle of the string at rest. Its forward is the shooting direction.")]
        Transform m_StringRest;
        [SerializeField] Transform m_TopTip;
        [SerializeField] Transform m_BottomTip;
        [SerializeField] LineRenderer m_String;
        [SerializeField, Tooltip("Arrow shown on the bow, pivot at its nock end, pointing +Z.")]
        Transform m_NockedArrow;
        [SerializeField] float m_ArrowLength = 0.72f;

        [Header("Draw")]
        [SerializeField] float m_MaxDraw = 0.55f;
        [SerializeField] float m_MinSpeed = 8f;
        [SerializeField] float m_MaxSpeed = 30f;
        [SerializeField, Tooltip("Draws shorter than this fraction don't shoot.")]
        float m_MinDrawToFire = 0.15f;
        [SerializeField, Tooltip("Seconds to reach full draw with the trigger.")]
        float m_TriggerDrawTime = 0.9f;
        [SerializeField] float m_ReloadTime = 0.3f;

        [Header("Aim")]
        [SerializeField] Transform m_Reticle;
        [SerializeField] LineRenderer m_Arc;
        [SerializeField] Color m_ReticleColor = new Color(1f, 0.9f, 0.6f);
        [SerializeField] Color m_OnTargetColor = new Color(1f, 0.15f, 0.15f);
        [SerializeField, Tooltip("Reticle colour on loose props an arrow will knock over (crates etc.).")]
        Color m_OnPropColor = new Color(1f, 0.55f, 0.1f);
        [SerializeField] float m_MaxFlightTime = 2.5f;
        [SerializeField] float m_SimulationStep = 0.02f;

        ThrowableWeapon m_Weapon;
        Collider[] m_BowColliders;
        Collider m_NockCollider;
        Renderer[] m_ReticleRenderers;
        MaterialPropertyBlock m_Block;
        Vector3[] m_ArcPoints;
        static readonly RaycastHit[] s_Hits = new RaycastHit[16];

        float m_Draw;          // 0..1
        bool m_TriggerHeld;
        bool m_TriggerDrawing; // drawing with the trigger (vs. the string hand)
        float m_ReadyTime;

        void Awake()
        {
            m_Weapon = GetComponent<ThrowableWeapon>();
            m_BowColliders = GetComponentsInChildren<Collider>();
            m_Block = new MaterialPropertyBlock();
            m_ArcPoints = new Vector3[Mathf.CeilToInt(m_MaxFlightTime / m_SimulationStep) + 2];
            if (m_Reticle != null)
                m_ReticleRenderers = m_Reticle.GetComponentsInChildren<Renderer>(true);

            if (m_Nock != null)
            {
                m_NockCollider = m_Nock.GetComponent<Collider>();
                if (m_NockCollider != null)
                    foreach (var c in m_BowColliders)
                        Physics.IgnoreCollision(c, m_NockCollider);
            }
            ShowAim(false, false);
        }

        void OnEnable()
        {
            m_Weapon.activated.AddListener(OnTriggerDown);
            m_Weapon.deactivated.AddListener(OnTriggerUp);
            m_Weapon.selectExited.AddListener(OnBowReleased);
            if (m_Nock != null)
                m_Nock.selectExited.AddListener(OnStringReleased);
            Application.onBeforeRender += UpdateVisuals;
        }

        void OnDisable()
        {
            m_Weapon.activated.RemoveListener(OnTriggerDown);
            m_Weapon.deactivated.RemoveListener(OnTriggerUp);
            m_Weapon.selectExited.RemoveListener(OnBowReleased);
            if (m_Nock != null)
                m_Nock.selectExited.RemoveListener(OnStringReleased);
            Application.onBeforeRender -= UpdateVisuals;
        }

        bool Held => m_Weapon.isSelected;
        bool Ready => Time.time >= m_ReadyTime;
        float PullDistance => m_Draw * m_MaxDraw;
        Vector3 Forward => m_StringRest.forward;
        Vector3 NockPosition => m_StringRest.position - Forward * PullDistance;

        // ---------- Input ----------

        void OnTriggerDown(ActivateEventArgs args) => m_TriggerHeld = true;

        void OnTriggerUp(DeactivateEventArgs args)
        {
            m_TriggerHeld = false;
            if (m_TriggerDrawing)
            {
                m_TriggerDrawing = false;
                Release();
            }
        }

        void OnStringReleased(SelectExitEventArgs args)
        {
            if (Held)
                Release();
            else
                m_Draw = 0f;
        }

        void OnBowReleased(SelectExitEventArgs args)
        {
            m_TriggerHeld = false;
            m_TriggerDrawing = false;
            m_Draw = 0f;
            // Let go of the bow mid-draw: drop the string too.
            if (m_Nock != null && m_Nock.isSelected && m_Nock.interactionManager != null)
                m_Nock.interactionManager.CancelInteractableSelection((UnityEngine.XR.Interaction.Toolkit.Interactables.IXRSelectInteractable)m_Nock);
        }

        void Update()
        {
            if (m_Nock != null && m_NockCollider != null)
                m_NockCollider.enabled = Held; // nothing to grab on the rack

            if (!Held)
            {
                m_Draw = 0f;
                ShowAim(false, false);
                UpdateVisuals();
                return;
            }

            if (Ready && m_Nock != null && m_Nock.TryGetDrawHand(out var hand))
            {
                // How far the hand is behind the string's rest point, along the shooting axis.
                m_TriggerDrawing = false;
                m_Draw = Mathf.Clamp01(Vector3.Dot(m_StringRest.position - hand, Forward) / m_MaxDraw);
            }
            else if (Ready && m_TriggerHeld)
            {
                m_TriggerDrawing = true;
                m_Draw = Mathf.MoveTowards(m_Draw, 1f, Time.unscaledDeltaTime / m_TriggerDrawTime);
            }
            else if (!m_TriggerDrawing)
            {
                m_Draw = Mathf.MoveTowards(m_Draw, 0f, Time.unscaledDeltaTime * 4f); // string springs back
            }

            UpdateAim();
            UpdateVisuals();
        }

        // ---------- Shooting ----------

        float SpeedFor(float draw) => Mathf.Lerp(m_MinSpeed, m_MaxSpeed, draw);

        void Release()
        {
            var draw = m_Draw;
            m_Draw = 0f;
            if (!Held || !Ready || draw < m_MinDrawToFire)
                return;

            m_ReadyTime = Time.time + m_ReloadTime;
            var nock = m_StringRest.position - Forward * draw * m_MaxDraw;
            var center = nock + Forward * (m_ArrowLength * 0.5f);
            var ignore = m_NockCollider != null ? Append(m_BowColliders, m_NockCollider) : m_BowColliders;
            BowArrow.Fire(m_ArrowPrefab, center, Forward * SpeedFor(draw), ignore);
        }

        static Collider[] Append(Collider[] list, Collider extra)
        {
            var result = new Collider[list.Length + 1];
            list.CopyTo(result, 0);
            result[list.Length] = extra;
            return result;
        }

        // ---------- Aim ----------

        void UpdateAim()
        {
            var drawing = m_Draw > 0.02f;
            // Not drawing: show where a full draw would land, so you can line up before pulling.
            var speed = SpeedFor(drawing ? m_Draw : 1f);
            var tip = NockPosition + Forward * m_ArrowLength;
            var velocity = Forward * speed;

            var count = 0;
            m_ArcPoints[count++] = tip;
            var pos = tip;
            var gravity = Physics.gravity;
            var found = false;
            RaycastHit hit = default;
            for (var t = 0f; t < m_MaxFlightTime && count < m_ArcPoints.Length; t += m_SimulationStep)
            {
                var next = pos + velocity * m_SimulationStep + 0.5f * gravity * (m_SimulationStep * m_SimulationStep);
                velocity += gravity * m_SimulationStep;
                if (Cast(pos, next, out hit))
                {
                    m_ArcPoints[count++] = hit.point;
                    found = true;
                    break;
                }
                m_ArcPoints[count++] = next;
                pos = next;
            }

            if (m_Arc != null)
            {
                m_Arc.enabled = drawing;
                if (drawing)
                {
                    m_Arc.positionCount = count;
                    m_Arc.SetPositions(m_ArcPoints);
                }
            }

            ShowAim(found, drawing);
            if (!found || m_Reticle == null)
                return;

            var onTarget = hit.collider.GetComponentInParent<AvengersTarget>() != null;
            var distance = Vector3.Distance(tip, hit.point);
            m_Reticle.SetPositionAndRotation(hit.point + hit.normal * 0.01f, Quaternion.LookRotation(-hit.normal));
            var size = Mathf.Clamp(distance * 0.12f, 0.5f, 3f) * (drawing ? 1f : 0.7f);
            m_Reticle.localScale = Vector3.one * size;

            var onProp = !onTarget && hit.rigidbody != null && !hit.rigidbody.isKinematic;
            var color = onTarget ? m_OnTargetColor : onProp ? m_OnPropColor : m_ReticleColor;
            if (!drawing)
                color *= 0.6f;
            m_Block.SetColor("_BaseColor", color);
            foreach (var r in m_ReticleRenderers)
                if (r != null)
                    r.SetPropertyBlock(m_Block);
        }

        void ShowAim(bool reticle, bool arc)
        {
            if (m_Reticle != null && m_Reticle.gameObject.activeSelf != reticle)
                m_Reticle.gameObject.SetActive(reticle);
            if (m_Arc != null && !arc)
                m_Arc.enabled = false;
        }

        /// <summary>Nearest solid hit between two points, skipping the bow, the player and anything being held.</summary>
        bool Cast(Vector3 from, Vector3 to, out RaycastHit nearest)
        {
            nearest = default;
            var delta = to - from;
            var count = Physics.RaycastNonAlloc(from, delta, s_Hits, delta.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            var found = false;
            for (var i = 0; i < count; i++)
            {
                var h = s_Hits[i];
                if (h.collider.transform.IsChildOf(transform) || h.collider == m_NockCollider)
                    continue;
                if (h.collider.GetComponentInParent<XROrigin>() != null)
                    continue;
                var interactable = h.collider.GetComponentInParent<XRBaseInteractable>();
                if (interactable != null && interactable.isSelected)
                    continue;
                if (!found || h.distance < nearest.distance)
                {
                    nearest = h;
                    found = true;
                }
            }
            return found;
        }

        // ---------- Visuals ----------

        /// <summary>String, nock grab point and the nocked arrow follow the draw. Also runs just before render to avoid lag.</summary>
        void UpdateVisuals()
        {
            if (m_StringRest == null)
                return;
            var nock = NockPosition;

            if (m_String != null && m_TopTip != null && m_BottomTip != null)
            {
                m_String.positionCount = 3;
                m_String.SetPosition(0, m_TopTip.position);
                m_String.SetPosition(1, nock);
                m_String.SetPosition(2, m_BottomTip.position);
            }

            if (m_Nock != null)
                m_Nock.transform.SetPositionAndRotation(nock, m_StringRest.rotation);

            if (m_NockedArrow != null)
            {
                var show = Held && Ready;
                if (m_NockedArrow.gameObject.activeSelf != show)
                    m_NockedArrow.gameObject.SetActive(show);
                if (show)
                    m_NockedArrow.SetPositionAndRotation(nock, m_StringRest.rotation);
            }
        }
    }
}
