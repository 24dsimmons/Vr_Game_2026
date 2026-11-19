using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace Avengers
{
    /// <summary>
    /// Gem gauntlet: hold it and keep the trigger pulled for a steady purple beam from the knuckles.
    /// The beam destroys targets it touches and blasts loose props away. Firing builds heat; at full
    /// heat it overheats and has to cool down completely before it fires again.
    /// </summary>
    [RequireComponent(typeof(XRBaseInteractable))]
    public class GemGauntlet : MonoBehaviour
    {
        [Header("Beam")]
        [SerializeField, Tooltip("Where the beam starts; its +Z is the beam direction.")]
        Transform m_Muzzle;
        [SerializeField] Material m_BeamMaterial;
        [SerializeField] Material m_CoreMaterial;
        [SerializeField] float m_Range = 15f;
        [SerializeField, Tooltip("Thickness of the beam for hitting things.")]
        float m_HitRadius = 0.06f;
        [SerializeField] float m_BeamWidth = 0.06f;
        [SerializeField, Tooltip("Push on loose props per second of contact.")]
        float m_PushForce = 25f;
        [SerializeField] Color m_LightColor = new Color(0.7f, 0.3f, 1f);

        [Header("Heat")]
        [SerializeField, Tooltip("Seconds of continuous fire before it overheats.")]
        float m_MaxFireTime = 4f;
        [SerializeField, Tooltip("Seconds to cool from full heat to zero.")]
        float m_CoolTime = 2f;
        [SerializeField, Tooltip("Gem renderers that flicker while overheated.")]
        Renderer[] m_Gems;

        XRBaseInteractable m_Interactable;
        LineRenderer m_Glow;
        LineRenderer m_Core;
        Transform m_Impact;
        Light m_Light;
        bool m_Trigger;
        bool m_Overheated;
        float m_Heat;            // 0..1
        float m_NextBuzz;
        float m_BeamPower;       // 0..1 ramp so the beam swells in and out

        static readonly RaycastHit[] s_Hits = new RaycastHit[32];

        /// <summary>0..1 heat level (1 = overheated).</summary>
        public float Heat => m_Heat;

        void Awake()
        {
            m_Interactable = GetComponent<XRBaseInteractable>();
            if (m_Muzzle == null)
                m_Muzzle = transform;

            m_Glow = CreateLine("Beam Glow", m_BeamMaterial);
            m_Core = CreateLine("Beam Core", m_CoreMaterial != null ? m_CoreMaterial : m_BeamMaterial);

            var impact = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            impact.name = "Beam Impact";
            Destroy(impact.GetComponent<Collider>());
            var impactRenderer = impact.GetComponent<Renderer>();
            impactRenderer.sharedMaterial = m_BeamMaterial;
            impactRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_Impact = impact.transform;
            m_Impact.gameObject.SetActive(false);

            var lightGo = new GameObject("Beam Light");
            lightGo.transform.SetParent(m_Muzzle, false);
            m_Light = lightGo.AddComponent<Light>();
            m_Light.type = LightType.Point;
            m_Light.color = m_LightColor;
            m_Light.range = 2f;
            m_Light.intensity = 0f;
            m_Light.shadows = LightShadows.None;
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
            m_Trigger = false;
            HideBeam();
        }

        void OnDestroy()
        {
            if (m_Glow != null) Destroy(m_Glow.gameObject);
            if (m_Core != null) Destroy(m_Core.gameObject);
            if (m_Impact != null) Destroy(m_Impact.gameObject);
        }

        void OnActivated(ActivateEventArgs args) => m_Trigger = true;
        void OnDeactivated(DeactivateEventArgs args) => m_Trigger = false;
        void OnReleased(SelectExitEventArgs args) => m_Trigger = false;

        void Update()
        {
            var dt = Time.deltaTime;
            var firing = m_Trigger && m_Interactable.isSelected && !m_Overheated;

            // Heat: builds while firing, cools otherwise. Overheating locks it until fully cool.
            if (firing)
            {
                m_Heat += dt / Mathf.Max(0.1f, m_MaxFireTime);
                if (m_Heat >= 1f)
                {
                    m_Heat = 1f;
                    m_Overheated = true;
                    firing = false;
                    Buzz(0.8f, 0.3f);
                }
            }
            else
            {
                m_Heat = Mathf.Max(0f, m_Heat - dt / Mathf.Max(0.1f, m_CoolTime));
                if (m_Overheated && m_Heat <= 0f)
                    m_Overheated = false;
            }

            m_BeamPower = Mathf.MoveTowards(m_BeamPower, firing ? 1f : 0f, dt * 8f);
            if (m_BeamPower <= 0f)
                HideBeam();
            else
                FireBeam(dt, firing);

            UpdateGems();
        }

        void FireBeam(float dt, bool dealingDamage)
        {
            var origin = m_Muzzle.position;
            var direction = m_Muzzle.forward;
            var end = origin + direction * m_Range;
            var hitSomething = false;

            if (FindFirstHit(origin, direction, out var hit))
            {
                end = hit.point;
                hitSomething = true;

                if (dealingDamage)
                {
                    var target = hit.collider.GetComponentInParent<AvengersTarget>();
                    if (target != null)
                    {
                        target.Hit(hit.point, direction * 2f);
                    }
                    else if (hit.rigidbody != null && !hit.rigidbody.isKinematic)
                    {
                        hit.rigidbody.AddForceAtPosition(direction * (m_PushForce * dt), hit.point, ForceMode.Impulse);
                    }
                }
            }

            // Beam: wide flickering glow around a thin bright core, with an impact flare where it lands.
            var flicker = 0.85f + Random.value * 0.3f;
            DrawLine(m_Glow, origin, end, m_BeamWidth * m_BeamPower * flicker);
            DrawLine(m_Core, origin, end, m_BeamWidth * 0.35f * m_BeamPower);

            m_Impact.gameObject.SetActive(hitSomething);
            if (hitSomething)
            {
                m_Impact.position = end;
                m_Impact.localScale = Vector3.one * (m_BeamWidth * 2.5f * m_BeamPower * (0.8f + Random.value * 0.5f));
            }

            m_Light.intensity = 3f * m_BeamPower * flicker;
            m_Light.range = 2f + m_BeamPower;

            if (dealingDamage && Time.time >= m_NextBuzz)
            {
                m_NextBuzz = Time.time + 0.1f;
                Buzz(0.25f + m_Heat * 0.4f, 0.08f);
            }
        }

        /// <summary>Nearest hit along the beam, ignoring the gauntlet itself and trigger colliders.</summary>
        bool FindFirstHit(Vector3 origin, Vector3 direction, out RaycastHit nearest)
        {
            nearest = default;
            var found = false;
            var count = Physics.SphereCastNonAlloc(origin, m_HitRadius, direction, s_Hits, m_Range,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (var i = 0; i < count; i++)
            {
                var hit = s_Hits[i];
                if (hit.distance <= 0f || hit.collider.transform.IsChildOf(transform))
                    continue;
                // Pass through anything you're holding (e.g. the Time Eye in your other hand).
                var held = hit.collider.GetComponentInParent<XRBaseInteractable>();
                if (held != null && held.isSelected)
                    continue;
                if (!found || hit.distance < nearest.distance)
                {
                    nearest = hit;
                    found = true;
                }
            }
            return found;
        }

        void HideBeam()
        {
            if (m_Glow != null) m_Glow.enabled = false;
            if (m_Core != null) m_Core.enabled = false;
            if (m_Impact != null) m_Impact.gameObject.SetActive(false);
            if (m_Light != null) m_Light.intensity = m_Heat * 0.5f;
        }

        void UpdateGems()
        {
            if (m_Gems == null)
                return;
            // While overheated the gems sputter on and off.
            var show = !m_Overheated || Random.value > 0.35f;
            foreach (var gem in m_Gems)
                if (gem != null)
                    gem.enabled = show;
        }

        static void DrawLine(LineRenderer line, Vector3 from, Vector3 to, float width)
        {
            line.enabled = width > 0.0005f;
            line.SetPosition(0, from);
            line.SetPosition(1, to);
            line.widthMultiplier = width;
        }

        LineRenderer CreateLine(string name, Material material)
        {
            var go = new GameObject(name);
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = 2;
            line.numCapVertices = 4;
            line.sharedMaterial = material;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.enabled = false;
            return line;
        }

        void Buzz(float amplitude, float duration)
        {
            foreach (var interactor in m_Interactable.interactorsSelecting)
                (interactor as XRBaseInputInteractor)?.SendHapticImpulse(amplitude, duration);
        }
    }
}
