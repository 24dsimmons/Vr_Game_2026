using System.Collections;
using TMPro;
using UnityEngine;

namespace Avengers
{
    /// <summary>
    /// Runs the Doom fight around the <see cref="DoomBoss"/>: the player's health, both health bars,
    /// the status board, a red flash when a bolt hits you, and the win / lose / rematch flow.
    /// </summary>
    public class DoomFightManager : MonoBehaviour
    {
        [SerializeField] DoomBoss m_Boss;
        [SerializeField] int m_PlayerMaxHealth = 5;
        [SerializeField, Tooltip("Seconds after being hit during which further bolts don't hurt.")]
        float m_PlayerHitCooldown = 1f;

        [Header("Board")]
        [SerializeField] TMP_Text m_Status;
        [SerializeField, Tooltip("Pivot at the left end of the boss bar; its X scale is set to the health fraction.")]
        Transform m_BossBarFill;
        [SerializeField] Transform m_PlayerBarFill;

        [Header("Feedback")]
        [SerializeField, Tooltip("Transparent unlit material for the red flash in front of your eyes.")]
        Material m_DamageFlashMaterial;
        [SerializeField] float m_LoseRestartDelay = 6f;
        [SerializeField] float m_WinRestartDelay = 15f;

        int m_PlayerHealth;
        float m_NextPlayerHitTime;
        bool m_Over;
        string m_Message = "";
        Coroutine m_Restart;
        Renderer m_Flash;
        MaterialPropertyBlock m_FlashBlock;
        float m_FlashAlpha;

        void OnEnable()
        {
            DoomBolt.PlayerHit += OnPlayerHit;
            if (m_Boss != null)
            {
                m_Boss.HealthChanged += OnBossHealthChanged;
                m_Boss.Defeated += OnBossDefeated;
                m_Boss.Respawned += OnBossRespawned;
            }
        }

        void OnDisable()
        {
            DoomBolt.PlayerHit -= OnPlayerHit;
            if (m_Boss != null)
            {
                m_Boss.HealthChanged -= OnBossHealthChanged;
                m_Boss.Defeated -= OnBossDefeated;
                m_Boss.Respawned -= OnBossRespawned;
            }
        }

        void Start()
        {
            CreateDamageFlash();
            ResetPlayer();
            m_Message = "Grab a weapon. Dodge or block his bolts.";
            Refresh();
        }

        void Update()
        {
            if (m_Flash == null)
                return;
            m_FlashAlpha = Mathf.MoveTowards(m_FlashAlpha, 0f, Time.unscaledDeltaTime * 1.5f);
            m_Flash.enabled = m_FlashAlpha > 0f;
            if (m_Flash.enabled)
            {
                m_FlashBlock.SetColor("_BaseColor", new Color(0.9f, 0.05f, 0.05f, m_FlashAlpha));
                m_Flash.SetPropertyBlock(m_FlashBlock);
            }
        }

        void OnPlayerHit()
        {
            if (m_Over || m_Boss == null || !m_Boss.IsAlive || Time.time < m_NextPlayerHitTime)
                return;

            m_NextPlayerHitTime = Time.time + m_PlayerHitCooldown;
            m_PlayerHealth = Mathf.Max(0, m_PlayerHealth - 1);
            m_FlashAlpha = 0.55f;

            if (m_PlayerHealth == 0)
            {
                m_Over = true;
                m_Message = "<color=#ff5050>DEFEATED</color>  Doom returns for a rematch...";
                m_Boss.Gloat();
                RestartAfter(m_LoseRestartDelay);
            }
            else
            {
                m_Message = "You're hit! Dodge, block with the shield, or shoot his bolts down.";
            }
            Refresh();
        }

        void OnBossHealthChanged(DoomBoss boss)
        {
            if (!m_Over && boss.Enraged && boss.Health > 0)
                m_Message = "He's angry: triple volleys and a force field. Wait for it to drop!";
            Refresh();
        }

        void OnBossDefeated(DoomBoss boss)
        {
            m_Over = true;
            m_Message = "<color=#7dff7d>VICTORY!</color>  Doom is defeated. (He'll be back.)";
            Refresh();
            RestartAfter(m_WinRestartDelay);
        }

        void OnBossRespawned(DoomBoss boss)
        {
            if (m_Restart != null)
                StopCoroutine(m_Restart);
            m_Restart = null;
            ResetPlayer();
            m_Message = "Doom rises. Fight!";
            Refresh();
        }

        void RestartAfter(float seconds)
        {
            if (m_Restart != null)
                StopCoroutine(m_Restart);
            m_Restart = StartCoroutine(RestartRoutine(seconds));
        }

        IEnumerator RestartRoutine(float seconds)
        {
            yield return new WaitForSecondsRealtime(seconds);
            m_Restart = null;
            if (m_Boss != null)
                m_Boss.Respawn(); // raises Respawned -> ResetPlayer
        }

        void ResetPlayer()
        {
            m_PlayerHealth = m_PlayerMaxHealth;
            m_Over = false;
            m_FlashAlpha = 0f;
        }

        void Refresh()
        {
            var bossFraction = m_Boss != null && m_Boss.MaxHealth > 0 ? (float)m_Boss.Health / m_Boss.MaxHealth : 0f;
            SetBar(m_BossBarFill, bossFraction);
            SetBar(m_PlayerBarFill, (float)m_PlayerHealth / Mathf.Max(1, m_PlayerMaxHealth));

            if (m_Status != null)
                m_Status.text = $"DOCTOR DOOM\n<size=45%>{m_Message}</size>";
        }

        static void SetBar(Transform fill, float fraction)
        {
            if (fill == null)
                return;
            var s = fill.localScale;
            s.x = Mathf.Max(0.0001f, Mathf.Clamp01(fraction)); // zero scale upsets physics/rendering
            fill.localScale = s;
        }

        /// <summary>A red quad just in front of the camera that flashes when you're hit.</summary>
        void CreateDamageFlash()
        {
            var cam = Camera.main;
            if (cam == null || m_DamageFlashMaterial == null)
                return;

            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "Damage Flash";
            Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(cam.transform, false);
            quad.transform.localPosition = new Vector3(0f, 0f, Mathf.Max(cam.nearClipPlane * 1.5f, 0.12f));
            quad.transform.localRotation = Quaternion.identity;
            quad.transform.localScale = new Vector3(1.2f, 1.2f, 1f);
            m_Flash = quad.GetComponent<Renderer>();
            m_Flash.sharedMaterial = m_DamageFlashMaterial;
            m_Flash.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_Flash.receiveShadows = false;
            m_Flash.enabled = false;
            m_FlashBlock = new MaterialPropertyBlock();
        }
    }
}
