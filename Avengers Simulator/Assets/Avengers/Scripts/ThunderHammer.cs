using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace Avengers
{
    /// <summary>
    /// Lightning for the hammer: arcs crackle around the head (stronger while held or thrown), and a
    /// Thunder Strike calls lightning down on every target at once.
    /// Strike: pull the trigger while holding the hammer, or (hand tracking) hold it above your head.
    /// </summary>
    [RequireComponent(typeof(XRBaseInteractable))]
    public class ThunderHammer : MonoBehaviour
    {
        [Header("Look")]
        [SerializeField, Tooltip("Unscaled transform at the centre of the hammer head; arcs and light live here.")]
        Transform m_Anchor;
        [SerializeField] Material m_LightningMaterial;
        [SerializeField, Tooltip("Half-size of the box around the anchor the crackling arcs jump across.")]
        Vector3 m_ArcExtents = new Vector3(0.12f, 0.08f, 0.08f);
        [SerializeField] int m_ArcCount = 3;
        [SerializeField, Tooltip("Seconds between arc reshapes.")]
        float m_ArcFlickerInterval = 0.05f;
        [SerializeField] Color m_LightColor = new Color(0.6f, 0.8f, 1f);

        [Header("Thunder Strike")]
        [SerializeField] float m_Cooldown = 3f;
        [SerializeField, Tooltip("Wind-up before the bolts land.")]
        float m_ChargeTime = 0.35f;
        [SerializeField, Tooltip("Delay between successive target strikes, for a rolling barrage.")]
        float m_StrikeStagger = 0.07f;
        [SerializeField, Tooltip("Hands-free trigger: hold the hammer this far above your head...")]
        float m_RaiseAboveHead = 0.2f;
        [SerializeField, Tooltip("...for this long. 0 disables raising to strike.")]
        float m_RaiseHoldTime = 0.5f;

        XRBaseInteractable m_Interactable;
        ThrowableWeapon m_Weapon;
        readonly List<LineRenderer> m_Arcs = new List<LineRenderer>();
        Light m_Light;
        float m_NextArcTime;
        float m_NextStrikeTime;
        float m_RaisedFor;
        float m_Charge;           // 0..1 extra intensity while charging / just after a strike
        bool m_Striking;
        Transform m_Head;

        void Awake()
        {
            m_Interactable = GetComponent<XRBaseInteractable>();
            m_Weapon = m_Interactable as ThrowableWeapon;
            if (m_Anchor == null)
                m_Anchor = transform;

            for (var i = 0; i < m_ArcCount; i++)
            {
                var arc = CreateLine($"Arc {i}", m_Anchor, 0.006f, worldSpace: false);
                arc.positionCount = 7;
                m_Arcs.Add(arc);
            }

            var lightGo = new GameObject("Lightning Light");
            lightGo.transform.SetParent(m_Anchor, false);
            m_Light = lightGo.AddComponent<Light>();
            m_Light.type = LightType.Point;
            m_Light.color = m_LightColor;
            m_Light.range = 1.2f;
            m_Light.intensity = 0f;
            m_Light.shadows = LightShadows.None;
        }

        void OnEnable() => m_Interactable.activated.AddListener(OnActivated);
        void OnDisable() => m_Interactable.activated.RemoveListener(OnActivated);

        void OnActivated(ActivateEventArgs args)
        {
            if (TryStrike())
                (args.interactorObject as XRBaseInputInteractor)?.SendHapticImpulse(0.9f, 0.35f);
        }

        void Update()
        {
            CheckRaiseToStrike();
            UpdateCrackle();
        }

        // ---------- Strike ----------

        /// <summary>Calls lightning down on every live target. Returns false if on cooldown.
        /// Public so it can also be wired to a button or UnityEvent.</summary>
        public bool TryStrike()
        {
            if (m_Striking || Time.time < m_NextStrikeTime)
                return false;
            StartCoroutine(StrikeRoutine());
            return true;
        }

        void CheckRaiseToStrike()
        {
            if (m_RaiseHoldTime <= 0f || !m_Interactable.isSelected)
            {
                m_RaisedFor = 0f;
                return;
            }
            if (m_Head == null)
            {
                if (Camera.main == null)
                    return;
                m_Head = Camera.main.transform;
            }

            if (m_Anchor.position.y > m_Head.position.y + m_RaiseAboveHead)
            {
                m_RaisedFor += Time.deltaTime;
                if (m_RaisedFor >= m_RaiseHoldTime)
                {
                    m_RaisedFor = 0f;
                    if (TryStrike())
                        foreach (var interactor in m_Interactable.interactorsSelecting)
                            (interactor as XRBaseInputInteractor)?.SendHapticImpulse(0.9f, 0.35f);
                }
            }
            else
            {
                m_RaisedFor = 0f;
            }
        }

        IEnumerator StrikeRoutine()
        {
            m_Striking = true;
            m_NextStrikeTime = Time.time + m_Cooldown;

            // Wind up: arcs and glow build.
            for (var t = 0f; t < m_ChargeTime; t += Time.deltaTime)
            {
                m_Charge = t / m_ChargeTime;
                yield return null;
            }
            m_Charge = 1f;

            // Lightning from the sky into the hammer.
            var hammerPos = m_Anchor.position;
            SpawnBolt(hammerPos + Vector3.up * 4f + Random.insideUnitSphere * 0.4f, hammerPos, 0.05f, 0.4f);

            // Then a bolt onto every live target, nearest first.
            var targets = new List<AvengersTarget>();
            foreach (var target in FindObjectsByType<AvengersTarget>(FindObjectsSortMode.None))
                if (target.IsAlive)
                    targets.Add(target);
            targets.Sort((a, b) => (a.transform.position - hammerPos).sqrMagnitude
                .CompareTo((b.transform.position - hammerPos).sqrMagnitude));

            foreach (var target in targets)
            {
                if (target == null || !target.IsAlive)
                    continue;
                var p = target.transform.position;
                var sky = p + Vector3.up * 5f + new Vector3(Random.Range(-0.8f, 0.8f), 0f, Random.Range(-0.8f, 0.8f));
                SpawnBolt(sky, p, 0.045f, 0.35f);
                SpawnBolt(hammerPos, p, 0.012f, 0.2f); // thin arc linking hammer to target
                target.Hit(p, Vector3.down * 3f);
                yield return new WaitForSeconds(m_StrikeStagger);
            }

            // Let the glow die down.
            for (var t = 0f; t < 0.5f; t += Time.deltaTime)
            {
                m_Charge = 1f - t / 0.5f;
                yield return null;
            }
            m_Charge = 0f;
            m_Striking = false;
        }

        // ---------- Crackle ----------

        void UpdateCrackle()
        {
            // Idle on the rack: occasional faint sparks. Held / flying: steady crackle. Charging: wild.
            var active = m_Interactable.isSelected || (m_Weapon != null && m_Weapon.IsInFlight);
            var intensity = Mathf.Max(active ? 0.6f : 0.15f, m_Charge);

            m_Light.intensity = intensity * (1.5f + Random.value * 1.5f) + m_Charge * 4f;
            m_Light.range = 1.2f + m_Charge * 2.5f;

            if (Time.time < m_NextArcTime)
                return;
            m_NextArcTime = Time.time + m_ArcFlickerInterval;

            foreach (var arc in m_Arcs)
            {
                var visible = Random.value < intensity;
                arc.enabled = visible;
                if (!visible)
                    continue;

                arc.widthMultiplier = Mathf.Lerp(0.004f, 0.012f, intensity);
                var reach = 1f + m_Charge * 1.5f;   // arcs leap further while charging
                var a = RandomInBox() * reach;
                var b = RandomInBox() * reach;
                Jag(arc, a, b, 0.03f * reach);
            }
        }

        Vector3 RandomInBox() => new Vector3(
            Random.Range(-m_ArcExtents.x, m_ArcExtents.x),
            Random.Range(-m_ArcExtents.y, m_ArcExtents.y),
            Random.Range(-m_ArcExtents.z, m_ArcExtents.z));

        // ---------- Bolts ----------

        /// <summary>A one-off jagged bolt from <paramref name="from"/> to <paramref name="to"/> that flickers and fades.</summary>
        void SpawnBolt(Vector3 from, Vector3 to, float width, float life)
        {
            var bolt = CreateLine("Lightning Bolt", null, width, worldSpace: true);
            var segments = Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(from, to) / 0.25f), 6, 24);
            bolt.positionCount = segments + 1;
            StartCoroutine(BoltRoutine(bolt, from, to, width, life));
        }

        IEnumerator BoltRoutine(LineRenderer bolt, Vector3 from, Vector3 to, float width, float life)
        {
            var jitter = Vector3.Distance(from, to) * 0.06f;
            for (var t = 0f; t < life; t += Time.deltaTime)
            {
                if (bolt == null)
                    yield break;
                Jag(bolt, from, to, jitter);
                bolt.widthMultiplier = width * (1f - t / life) * (0.6f + Random.value * 0.6f);
                yield return null;
            }
            if (bolt != null)
                Destroy(bolt.gameObject);
        }

        /// <summary>Lays the line out from a to b with random sideways kinks (ends stay fixed).</summary>
        static void Jag(LineRenderer line, Vector3 a, Vector3 b, float jitter)
        {
            var count = line.positionCount;
            var dir = b - a;
            var side1 = Vector3.Cross(dir, Vector3.up);
            if (side1.sqrMagnitude < 1e-6f)
                side1 = Vector3.Cross(dir, Vector3.right);
            side1.Normalize();
            var side2 = Vector3.Cross(dir.normalized, side1);

            for (var i = 0; i < count; i++)
            {
                var f = i / (count - 1f);
                var p = a + dir * f;
                if (i > 0 && i < count - 1)
                {
                    var taper = Mathf.Sin(f * Mathf.PI); // kinks biggest mid-bolt
                    p += (side1 * Random.Range(-1f, 1f) + side2 * Random.Range(-1f, 1f)) * (jitter * taper);
                }
                line.SetPosition(i, p);
            }
        }

        LineRenderer CreateLine(string name, Transform parent, float width, bool worldSpace)
        {
            var go = new GameObject(name);
            if (parent != null)
                go.transform.SetParent(parent, false);
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = worldSpace;
            line.widthMultiplier = width;
            line.numCapVertices = 2;
            line.sharedMaterial = m_LightningMaterial;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }
    }
}
