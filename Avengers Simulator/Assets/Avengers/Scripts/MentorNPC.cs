using System.Collections;
using TMPro;
using UnityEngine;

namespace Avengers
{
    /// <summary>
    /// Background mentor character: watches the player, waves hello, breathes,
    /// pulses his chest light, and comments on hits / gives tips via a speech bubble.
    /// </summary>
    public class MentorNPC : MonoBehaviour
    {
        [Header("Rig")]
        [SerializeField] Transform m_Head;
        [SerializeField] Transform m_Torso;
        [SerializeField] Transform m_WaveArm;
        [SerializeField] Renderer m_ChestLight;
        [SerializeField] TMP_Text m_Speech;

        [Header("Behaviour")]
        [SerializeField] float m_MaxHeadYaw = 70f;
        [SerializeField] float m_MaxHeadPitch = 25f;
        [SerializeField] float m_HeadTurnSpeed = 4f;
        [SerializeField] float m_BubbleSeconds = 3.5f;
        [SerializeField] float m_MinSecondsBetweenQuips = 4f;
        [SerializeField] float m_IdleTipInterval = 25f;
        [SerializeField, Tooltip("Seconds after start before the greeting. Stagger these between characters.")]
        float m_GreetDelay = 1.5f;

        [Header("Lines")]
        [SerializeField, TextArea] string[] m_Greetings =
        {
            "Welcome to the range. Grab something shiny.",
            "There you are. Pick a weapon, any weapon.",
        };

        [SerializeField, TextArea] string[] m_HitLines =
        {
            "Nice shot.",
            "Show-off.",
            "I'd give that a nine. Style points pending.",
            "Now do it without looking.",
            "That drone cost more than your car. Worth it.",
            "Okay, I'm impressed. Don't tell anyone.",
        };

        [SerializeField, TextArea] string[] m_Tips =
        {
            "Bounce the shield off a wall. It knows the way back.",
            "Hammer's heavier than it looks. Commit to the throw.",
            "Palm out, arm straight. Repulsors, lesson one.",
            "Lost a weapon? Hand menu, Recall. You're welcome.",
            "The crates are there to be knocked over. Obviously.",
        };

        // Shared across all characters so they don't talk over each other.
        const float k_GlobalQuipGap = 3f;
        static float s_LastAnyQuipTime = -100f;

        Transform m_Player;
        Quaternion m_HeadRest;
        Quaternion m_ArmRest;
        Vector3 m_TorsoRestScale;
        MaterialPropertyBlock m_Block;
        Color m_ChestBase = Color.white;
        float m_LastQuipTime = -100f;
        float m_NextTipTime;
        Coroutine m_BubbleRoutine;
        Coroutine m_WaveRoutine;
        int m_HitCount;

        void Awake()
        {
            if (m_Head != null) m_HeadRest = m_Head.localRotation;
            if (m_WaveArm != null) m_ArmRest = m_WaveArm.localRotation;
            if (m_Torso != null) m_TorsoRestScale = m_Torso.localScale;
            if (m_ChestLight != null && m_ChestLight.sharedMaterial != null && m_ChestLight.sharedMaterial.HasProperty("_BaseColor"))
                m_ChestBase = m_ChestLight.sharedMaterial.GetColor("_BaseColor");
            m_Block = new MaterialPropertyBlock();
            if (m_Speech != null)
                m_Speech.gameObject.SetActive(false);
        }

        void OnEnable() => AvengersTarget.Destroyed += OnTargetDestroyed;
        void OnDisable() => AvengersTarget.Destroyed -= OnTargetDestroyed;

        IEnumerator Start()
        {
            m_Player = Camera.main != null ? Camera.main.transform : null;
            m_NextTipTime = Time.time + m_GreetDelay + m_IdleTipInterval;

            // Give the range a moment to be placed in front of the player first.
            yield return new WaitForSeconds(m_GreetDelay);
            Wave();
            Say(Pick(m_Greetings), force: true);
        }

        void Update()
        {
            if (m_Player == null && Camera.main != null)
                m_Player = Camera.main.transform;

            LookAtPlayer();
            Breathe();
            PulseChestLight();
            FaceBubbleToPlayer();

            if (Time.time >= m_NextTipTime)
            {
                m_NextTipTime = Time.time + m_IdleTipInterval;
                Say(Pick(m_Tips));
            }
        }

        void OnTargetDestroyed(AvengersTarget target)
        {
            m_HitCount++;
            // Don't comment on every single hit.
            if (m_HitCount == 1 || Random.value < 0.45f)
                Say(Pick(m_HitLines));
        }

        public void Say(string line, bool force = false)
        {
            if (m_Speech == null || string.IsNullOrEmpty(line))
                return;
            if (!force && (Time.time - m_LastQuipTime < m_MinSecondsBetweenQuips || Time.time - s_LastAnyQuipTime < k_GlobalQuipGap))
                return;

            m_LastQuipTime = Time.time;
            s_LastAnyQuipTime = Time.time;
            m_NextTipTime = Time.time + m_IdleTipInterval;
            if (m_BubbleRoutine != null)
                StopCoroutine(m_BubbleRoutine);
            m_BubbleRoutine = StartCoroutine(ShowBubble(line));
        }

        public void Wave()
        {
            if (m_WaveArm == null)
                return;
            if (m_WaveRoutine != null)
                StopCoroutine(m_WaveRoutine);
            m_WaveRoutine = StartCoroutine(WaveRoutine());
        }

        IEnumerator ShowBubble(string line)
        {
            m_Speech.text = line;
            m_Speech.gameObject.SetActive(true);
            yield return new WaitForSeconds(m_BubbleSeconds);
            m_Speech.gameObject.SetActive(false);
        }

        IEnumerator WaveRoutine()
        {
            // Raise the arm, wave side to side, lower it.
            var raised = m_ArmRest * Quaternion.Euler(0f, 0f, 150f);
            yield return RotateArm(m_ArmRest, raised, 0.35f);
            for (var t = 0f; t < 1.6f; t += Time.deltaTime)
            {
                m_WaveArm.localRotation = raised * Quaternion.Euler(0f, 0f, Mathf.Sin(t * 12f) * 18f);
                yield return null;
            }
            yield return RotateArm(m_WaveArm.localRotation, m_ArmRest, 0.4f);
        }

        IEnumerator RotateArm(Quaternion from, Quaternion to, float seconds)
        {
            for (var t = 0f; t < seconds; t += Time.deltaTime)
            {
                m_WaveArm.localRotation = Quaternion.Slerp(from, to, Mathf.SmoothStep(0f, 1f, t / seconds));
                yield return null;
            }
            m_WaveArm.localRotation = to;
        }

        void LookAtPlayer()
        {
            if (m_Head == null || m_Player == null || m_Head.parent == null)
                return;

            // Direction to the player in the head's parent space, clamped to a natural range.
            var local = m_Head.parent.InverseTransformPoint(m_Player.position) - m_Head.localPosition;
            var yaw = Mathf.Clamp(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, -m_MaxHeadYaw, m_MaxHeadYaw);
            var flat = new Vector2(local.x, local.z).magnitude;
            var pitch = Mathf.Clamp(-Mathf.Atan2(local.y, flat) * Mathf.Rad2Deg, -m_MaxHeadPitch, m_MaxHeadPitch);
            var target = m_HeadRest * Quaternion.Euler(pitch, yaw, 0f);
            m_Head.localRotation = Quaternion.Slerp(m_Head.localRotation, target, 1f - Mathf.Exp(-m_HeadTurnSpeed * Time.deltaTime));
        }

        void Breathe()
        {
            if (m_Torso == null)
                return;
            var s = 1f + Mathf.Sin(Time.time * 1.6f) * 0.012f;
            m_Torso.localScale = new Vector3(m_TorsoRestScale.x * s, m_TorsoRestScale.y, m_TorsoRestScale.z * s);
        }

        void PulseChestLight()
        {
            if (m_ChestLight == null)
                return;
            var k = 0.75f + 0.25f * Mathf.Sin(Time.time * 2.2f);
            m_ChestLight.GetPropertyBlock(m_Block);
            m_Block.SetColor("_BaseColor", m_ChestBase * k);
            m_ChestLight.SetPropertyBlock(m_Block);
        }

        void FaceBubbleToPlayer()
        {
            if (m_Speech == null || m_Player == null || !m_Speech.gameObject.activeSelf)
                return;
            // TMP text reads correctly when its forward points away from the viewer.
            var away = m_Speech.transform.position - m_Player.position;
            away.y = 0f;
            if (away.sqrMagnitude > 0.0001f)
                m_Speech.transform.rotation = Quaternion.LookRotation(away, Vector3.up);
        }

        static string Pick(string[] lines) => lines == null || lines.Length == 0 ? null : lines[Random.Range(0, lines.Length)];
    }
}
