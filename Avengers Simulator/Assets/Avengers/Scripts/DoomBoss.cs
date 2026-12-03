using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Avengers
{
    /// <summary>
    /// Doctor Doom boss. Levitates and strafes in front of the player, raises his arm and fires green
    /// <see cref="DoomBolt"/>s at them. Below half health he gets angry: fires three-bolt volleys and
    /// now and then raises a force field that shrugs off hits.
    ///
    /// Derives from <see cref="AvengersTarget"/>, so every weapon that hurts drones (thrown shield or
    /// hammer, lightning, repulsors, gem beam, webbed crates) hurts him: one point per hit, with a short
    /// cooldown so continuous weapons like the beam don't melt him in a second.
    /// <see cref="AvengersTarget.Respawn"/> (hand menu Re-center) restarts the fight.
    /// </summary>
    public class DoomBoss : AvengersTarget
    {
        public event Action<DoomBoss> HealthChanged;
        public event Action<DoomBoss> Defeated;
        public event Action<DoomBoss> Respawned;

        [Header("Health")]
        [SerializeField] int m_MaxHealth = 24;
        [SerializeField, Tooltip("Seconds after a hit during which further hits don't count.")]
        float m_HitCooldown = 0.45f;

        [Header("Movement")]
        [SerializeField] float m_HoverHeight = 0.35f;
        [SerializeField, Tooltip("Side-to-side drift, metres either way.")]
        float m_StrafeWidth = 1.6f;
        [SerializeField] float m_StrafeSpeed = 0.45f;
        [SerializeField] float m_TurnSpeed = 4f;

        [Header("Attacks")]
        [SerializeField] DoomBolt m_BoltPrefab;
        [SerializeField] Transform m_Muzzle;
        [SerializeField, Tooltip("Arm pivot that raises to aim. Hangs along its local -Y.")]
        Transform m_CastArm;
        [SerializeField, Tooltip("Glowing orb at the hand that grows while charging (inactive otherwise).")]
        Transform m_ChargeOrb;
        [SerializeField] float m_IntroDelay = 4f;
        [SerializeField] float m_FireInterval = 2.6f;
        [SerializeField] float m_EnragedFireInterval = 1.7f;
        [SerializeField] float m_ChargeTime = 0.6f;
        [SerializeField, Tooltip("Degrees between bolts in an enraged volley.")]
        float m_VolleySpread = 14f;

        [Header("Force field (enraged)")]
        [SerializeField] GameObject m_ForceField;
        [SerializeField] float m_ShieldInterval = 9f;
        [SerializeField] float m_ShieldDuration = 2.5f;

        [Header("Presentation")]
        [SerializeField, Tooltip("Visual root: pushed back on hits and flashed.")]
        Transform m_Visual;
        [SerializeField] TMP_Text m_Speech;
        [SerializeField] float m_BubbleSeconds = 3f;

        [Header("Lines")]
        [SerializeField, TextArea] string[] m_IntroLines =
        {
            "So. The heroes send a trainee to face me.",
            "Admire my trophies. Your gear will join them.",
            "First the Four, then the Avengers. Now you.",
            "Kneel, and I may yet be merciful.",
            "You stand before your better. Begin.",
        };
        [SerializeField, TextArea] string[] m_HurtLines =
        {
            "A lucky strike.",
            "You scratch the armor. Nothing more.",
            "Insolent pest!",
            "Is that the best your teachers could manage?",
        };
        [SerializeField, TextArea] string[] m_EnrageLines =
        {
            "Enough! Now you face my full power!",
        };
        [SerializeField, TextArea] string[] m_ShieldLines =
        {
            "Science and sorcery, as one.",
            "Strike all you like. You cannot reach me.",
        };
        [SerializeField, TextArea] string[] m_BlockedHitLines =
        {
            "Futile!",
            "My shield is beyond you.",
        };
        [SerializeField, TextArea] string[] m_PlayerHitLines =
        {
            "Did that sting?",
            "Stay down.",
            "Dodge, little hero. Dodge.",
        };
        [SerializeField, TextArea] string[] m_BoltBlockedLines =
        {
            "You merely delay the inevitable.",
            "Clever. It will not save you.",
        };
        [SerializeField, TextArea] string[] m_GloatLines =
        {
            "As expected. None can stand against me.",
            "Return when you are worthy.",
        };
        [SerializeField, TextArea] string[] m_DefeatLines =
        {
            "Impossible... this is not... the end...",
            "You have not seen the last of me!",
        };

        public int Health { get; private set; }
        public int MaxHealth => m_MaxHealth;
        public bool Enraged { get; private set; }
        public bool ShieldUp { get; private set; }

        Transform m_Player;
        Quaternion m_ArmRest;
        Vector3 m_VisualRest;
        float m_Recoil;
        float m_NextHitTime;
        float m_MoveTime;
        float m_LastSpeechTime = -100f;
        bool m_Attacking;
        Coroutine m_FightRoutine;
        Coroutine m_BubbleRoutine;
        Coroutine m_FlashRoutine;
        readonly List<Renderer> m_FlashRenderers = new List<Renderer>();
        MaterialPropertyBlock m_FlashBlock;

        protected override void Awake()
        {
            base.Awake();
            Health = m_MaxHealth;
            if (m_CastArm != null) m_ArmRest = m_CastArm.localRotation;
            if (m_Visual != null) m_VisualRest = m_Visual.localPosition;
            if (m_ForceField != null) m_ForceField.SetActive(false);
            if (m_ChargeOrb != null) m_ChargeOrb.gameObject.SetActive(false);
            if (m_Speech != null) m_Speech.gameObject.SetActive(false);

            m_FlashBlock = new MaterialPropertyBlock();
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (r.GetComponent<TMP_Text>() != null)
                    continue;
                if (m_ForceField != null && r.transform.IsChildOf(m_ForceField.transform))
                    continue;
                if (m_ChargeOrb != null && r.transform.IsChildOf(m_ChargeOrb))
                    continue;
                m_FlashRenderers.Add(r);
            }
        }

        void OnEnable()
        {
            DoomBolt.PlayerHit += OnBoltHitPlayer;
            DoomBolt.Blocked += OnBoltBlocked;
            m_FightRoutine = StartCoroutine(FightRoutine());
        }

        void OnDisable()
        {
            DoomBolt.PlayerHit -= OnBoltHitPlayer;
            DoomBolt.Blocked -= OnBoltBlocked;
            StopFight();
        }

        // ---------- Movement ----------

        protected override void FixedUpdate()
        {
            if (!m_Alive)
                return;
            if (m_Player == null && Camera.main != null)
                m_Player = Camera.main.transform;

            var dt = Time.fixedDeltaTime;
            m_MoveTime += dt * m_StrafeSpeed * (Enraged ? 1.6f : 1f);
            var local = m_StartLocalPosition + new Vector3(
                Mathf.Sin(m_MoveTime) * m_StrafeWidth,
                m_HoverHeight + Mathf.Sin(Time.time * 1.3f) * 0.06f,
                Mathf.Sin(m_MoveTime * 0.5f) * 0.4f);
            var world = transform.parent != null ? transform.parent.TransformPoint(local) : local;
            m_Rigidbody.MovePosition(world);

            if (m_Player != null)
            {
                var toPlayer = m_Player.position - world;
                toPlayer.y = 0f;
                if (toPlayer.sqrMagnitude > 0.01f)
                {
                    var face = Quaternion.LookRotation(toPlayer, Vector3.up);
                    m_Rigidbody.MoveRotation(Quaternion.Slerp(m_Rigidbody.rotation, face, 1f - Mathf.Exp(-m_TurnSpeed * dt)));
                }
            }
        }

        void Update()
        {
            // Recoil from hits springs back.
            m_Recoil = Mathf.MoveTowards(m_Recoil, 0f, Time.deltaTime * 0.6f);
            if (m_Visual != null)
                m_Visual.localPosition = m_VisualRest + Vector3.back * m_Recoil;

            if (m_ForceField != null && m_ForceField.activeSelf)
                m_ForceField.transform.localScale = Vector3.one * (2.3f + Mathf.Sin(Time.time * 6f) * 0.05f);

            FaceSpeechToPlayer();
        }

        // ---------- Fight ----------

        IEnumerator FightRoutine()
        {
            m_Attacking = false;
            yield return new WaitForSeconds(m_IntroDelay);
            Say(Pick(m_IntroLines), force: true);
            yield return new WaitForSeconds(2f);

            m_Attacking = true;
            var nextShield = Time.time + m_ShieldInterval * 0.5f;
            while (m_Alive && m_Attacking)
            {
                yield return new WaitForSeconds(Enraged ? m_EnragedFireInterval : m_FireInterval);
                if (!m_Alive || !m_Attacking)
                    yield break;

                if (Enraged && m_ForceField != null && Time.time >= nextShield)
                {
                    yield return ShieldRoutine();
                    nextShield = Time.time + m_ShieldInterval;
                    continue;
                }
                yield return CastRoutine(Enraged ? 3 : 1);
            }
        }

        IEnumerator CastRoutine(int bolts)
        {
            if (m_Player == null || m_Muzzle == null)
                yield break;

            if (m_ChargeOrb != null)
                m_ChargeOrb.gameObject.SetActive(true);
            for (var t = 0f; t < m_ChargeTime; t += Time.deltaTime)
            {
                AimArm(Mathf.SmoothStep(0f, 1f, t / (m_ChargeTime * 0.6f)));
                if (m_ChargeOrb != null)
                    m_ChargeOrb.localScale = Vector3.one * Mathf.Lerp(0.02f, 0.14f, t / m_ChargeTime);
                yield return null;
            }
            if (m_ChargeOrb != null)
                m_ChargeOrb.gameObject.SetActive(false);

            var chest = m_Player.position + Vector3.down * 0.25f;
            var aim = (chest - m_Muzzle.position).normalized;
            for (var i = 0; i < bolts; i++)
            {
                var yaw = (i - (bolts - 1) * 0.5f) * m_VolleySpread;
                DoomBolt.Fire(m_BoltPrefab, m_Muzzle.position, Quaternion.AngleAxis(yaw, Vector3.up) * aim, this);
            }

            for (var t = 0f; t < 0.25f; t += Time.deltaTime)
            {
                AimArm(1f);
                yield return null;
            }
            for (var t = 0f; t < 0.3f; t += Time.deltaTime)
            {
                AimArm(1f - t / 0.3f);
                yield return null;
            }
            ResetArm();
        }

        IEnumerator ShieldRoutine()
        {
            ShieldUp = true;
            m_ForceField.SetActive(true);
            Say(Pick(m_ShieldLines), force: true);
            yield return new WaitForSeconds(m_ShieldDuration);
            m_ForceField.SetActive(false);
            ShieldUp = false;
        }

        /// <summary>Blends the cast arm from rest (0) to pointing at the player (1).</summary>
        void AimArm(float amount)
        {
            if (m_CastArm == null || m_Player == null)
                return;
            var rest = (m_CastArm.parent != null ? m_CastArm.parent.rotation : Quaternion.identity) * m_ArmRest;
            var dir = m_Player.position + Vector3.down * 0.25f - m_CastArm.position;
            var aimed = Quaternion.FromToRotation(Vector3.down, dir.normalized);
            m_CastArm.rotation = Quaternion.Slerp(rest, aimed, amount);
        }

        void ResetArm()
        {
            if (m_CastArm != null)
                m_CastArm.localRotation = m_ArmRest;
            if (m_ChargeOrb != null)
                m_ChargeOrb.gameObject.SetActive(false);
        }

        /// <summary>Stops attacking (the player lost) and gloats.</summary>
        public void Gloat()
        {
            StopFight();
            Say(Pick(m_GloatLines), force: true);
        }

        void StopFight()
        {
            m_Attacking = false;
            if (m_FightRoutine != null)
                StopCoroutine(m_FightRoutine);
            m_FightRoutine = null;
            ResetArm();
            ShieldUp = false;
            if (m_ForceField != null)
                m_ForceField.SetActive(false);
        }

        // ---------- Damage ----------

        public override void Hit(Vector3 point, Vector3 impulse)
        {
            if (!m_Alive || Time.time < m_NextHitTime)
                return;
            m_NextHitTime = Time.time + m_HitCooldown;

            if (ShieldUp)
            {
                Say(Pick(m_BlockedHitLines));
                return;
            }

            Health = Mathf.Max(0, Health - 1);
            m_Recoil = 0.12f;
            Flash();
            HealthChanged?.Invoke(this);

            if (Health == 0)
            {
                Defeat(point, impulse);
                return;
            }

            if (!Enraged && Health <= m_MaxHealth / 2)
            {
                Enraged = true;
                Say(Pick(m_EnrageLines), force: true);
            }
            else if (UnityEngine.Random.value < 0.3f)
            {
                Say(Pick(m_HurtLines));
            }
        }

        void Defeat(Vector3 point, Vector3 impulse)
        {
            StopFight();
            m_Alive = false;
            SpawnDebris(point, impulse);
            SetVisible(false);
            Say(Pick(m_DefeatLines), force: true); // after SetVisible so the last words still show
            RaiseDestroyed();
            Defeated?.Invoke(this);
        }

        /// <summary>Full health, back to the start, and the fight begins again.</summary>
        public override void Respawn()
        {
            StopAllCoroutines();
            m_FightRoutine = null;
            m_BubbleRoutine = null;
            m_FlashRoutine = null;
            ClearFlash();
            StopFight();

            Health = m_MaxHealth;
            Enraged = false;
            m_Recoil = 0f;
            m_MoveTime = 0f;
            transform.position = m_StartPosition;
            SetVisible(true);
            m_Alive = true;
            if (m_Speech != null)
                m_Speech.gameObject.SetActive(false);

            HealthChanged?.Invoke(this);
            Respawned?.Invoke(this);
            if (isActiveAndEnabled)
                m_FightRoutine = StartCoroutine(FightRoutine());
        }

        void Flash()
        {
            if (m_FlashRoutine != null)
                StopCoroutine(m_FlashRoutine);
            m_FlashRoutine = StartCoroutine(FlashRoutine());
        }

        IEnumerator FlashRoutine()
        {
            m_FlashBlock.SetColor("_BaseColor", Color.white);
            foreach (var r in m_FlashRenderers)
                if (r != null)
                    r.SetPropertyBlock(m_FlashBlock);
            yield return new WaitForSeconds(0.08f);
            ClearFlash();
        }

        void ClearFlash()
        {
            foreach (var r in m_FlashRenderers)
                if (r != null)
                    r.SetPropertyBlock(null);
        }

        void OnBoltHitPlayer()
        {
            if (m_Alive && m_Attacking && UnityEngine.Random.value < 0.4f)
                Say(Pick(m_PlayerHitLines));
        }

        void OnBoltBlocked()
        {
            if (m_Alive && m_Attacking && UnityEngine.Random.value < 0.35f)
                Say(Pick(m_BoltBlockedLines));
        }

        // ---------- Speech ----------

        public void Say(string line, bool force = false)
        {
            if (m_Speech == null || string.IsNullOrEmpty(line))
                return;
            if (!force && Time.time - m_LastSpeechTime < m_BubbleSeconds + 1f)
                return;
            m_LastSpeechTime = Time.time;
            if (m_BubbleRoutine != null)
                StopCoroutine(m_BubbleRoutine);
            m_BubbleRoutine = StartCoroutine(ShowBubble(line));
        }

        IEnumerator ShowBubble(string line)
        {
            m_Speech.text = line;
            m_Speech.gameObject.SetActive(true);
            var r = m_Speech.GetComponent<Renderer>();
            if (r != null)
                r.enabled = true; // may have been hidden with the body on defeat
            yield return new WaitForSeconds(m_BubbleSeconds);
            m_Speech.gameObject.SetActive(false);
        }

        void FaceSpeechToPlayer()
        {
            if (m_Speech == null || m_Player == null || !m_Speech.gameObject.activeSelf)
                return;
            var away = m_Speech.transform.position - m_Player.position;
            away.y = 0f;
            if (away.sqrMagnitude > 0.0001f)
                m_Speech.transform.rotation = Quaternion.LookRotation(away, Vector3.up);
        }

        static string Pick(string[] lines) => lines == null || lines.Length == 0 ? null : lines[UnityEngine.Random.Range(0, lines.Length)];
    }
}
