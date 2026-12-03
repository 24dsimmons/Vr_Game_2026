using System.Collections.Generic;
using UnityEngine;

namespace Avengers
{
    /// <summary>
    /// Darkens the scene while this object is active (e.g. Doom's throne room): dims the directional
    /// lights and ambient light and adds fog, so glowing things stand out. Everything is restored when
    /// it's switched off (the hand-menu background toggle back to passthrough).
    /// For fog to work on the headset, the scene itself must have fog enabled in its lighting settings
    /// (otherwise Unity strips the fog shader variants from the build); the scene builder does that.
    /// </summary>
    public class MoodLighting : MonoBehaviour
    {
        [SerializeField, Range(0f, 1f), Tooltip("Directional lights are multiplied by this.")]
        float m_DirectionalScale = 0.2f;
        [SerializeField, Range(0f, 1f), Tooltip("Ambient (sky) light is multiplied by this.")]
        float m_AmbientScale = 0.3f;
        [SerializeField] bool m_Fog = true;
        [SerializeField] Color m_FogColor = new Color(0.01f, 0.025f, 0.015f);
        [SerializeField] float m_FogDensity = 0.035f;

        readonly Dictionary<Light, float> m_LightIntensities = new Dictionary<Light, float>();
        float m_AmbientIntensity;
        Color m_AmbientLight;
        bool m_Applied;

        void OnEnable()
        {
            if (m_Applied)
                return;
            m_Applied = true;

            m_LightIntensities.Clear();
            foreach (var light in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (light.type != LightType.Directional)
                    continue;
                m_LightIntensities[light] = light.intensity;
                light.intensity *= m_DirectionalScale;
            }

            m_AmbientIntensity = RenderSettings.ambientIntensity;
            m_AmbientLight = RenderSettings.ambientLight;
            RenderSettings.ambientIntensity = m_AmbientIntensity * m_AmbientScale;
            RenderSettings.ambientLight = m_AmbientLight * m_AmbientScale;
            DynamicGI.UpdateEnvironment(); // skybox ambient only picks up the new intensity after this

            RenderSettings.fog = m_Fog;
            if (m_Fog)
            {
                RenderSettings.fogMode = FogMode.Exponential;
                RenderSettings.fogColor = m_FogColor;
                RenderSettings.fogDensity = m_FogDensity;
            }
        }

        void OnDisable()
        {
            if (!m_Applied)
                return;
            m_Applied = false;

            foreach (var pair in m_LightIntensities)
                if (pair.Key != null)
                    pair.Key.intensity = pair.Value;
            m_LightIntensities.Clear();

            RenderSettings.ambientIntensity = m_AmbientIntensity;
            RenderSettings.ambientLight = m_AmbientLight;
            DynamicGI.UpdateEnvironment();
            RenderSettings.fog = false; // passthrough: no fog over your real room
        }
    }
}
