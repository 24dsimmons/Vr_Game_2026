using TMPro;
using UnityEngine;

namespace Avengers
{
    /// <summary>Counts destroyed targets and shows the total on a TextMeshPro label.</summary>
    public class TestRangeScoreboard : MonoBehaviour
    {
        [SerializeField] TMP_Text m_Label;
        [SerializeField] string m_Title = "AVENGERS TEST RANGE";

        int m_Score;

        void OnEnable()
        {
            AvengersTarget.Destroyed += OnTargetDestroyed;
            Refresh();
        }

        void OnDisable()
        {
            AvengersTarget.Destroyed -= OnTargetDestroyed;
        }

        void OnTargetDestroyed(AvengersTarget target)
        {
            m_Score++;
            Refresh();
        }

        public void ResetScore()
        {
            m_Score = 0;
            Refresh();
        }

        void Refresh()
        {
            if (m_Label != null)
                m_Label.text = $"{m_Title}\n<size=60%>Targets down: {m_Score}</size>";
        }
    }
}
