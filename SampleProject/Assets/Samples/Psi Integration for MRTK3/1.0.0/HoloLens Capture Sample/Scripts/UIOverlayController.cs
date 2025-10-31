using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HoloLensCaptureSample
{
    public class UIOverlayController : MonoBehaviour
    {
        [SerializeField] private GameObject _borderRoot;
        [SerializeField] private Image[] _borderObjects;
        [SerializeField] private TextMeshProUGUI _fpsReadout;

        private void Start()
        {
            ResetFrameRateReadout();
            ToggleBorderVisibility(false);
        }

        public void ToggleBorderVisibility(bool shouldShow)
        {
            _borderRoot.SetActive(shouldShow);
        }

        public void UpdateBorderColor(Color color)
        {
            foreach (Image side in _borderObjects)
            {
                side.color = color;
            }
            ToggleBorderVisibility(true);
        }

        public void UpdateFrameRateReadout(float videoFps, float depthFps)
        {
            _fpsReadout.text = $"FPS - Video:{videoFps:0.#} Depth:{depthFps:0.#}";
        }
        
        public void ResetFrameRateReadout()
        {
            _fpsReadout.text = string.Empty;
        }
    }
}
