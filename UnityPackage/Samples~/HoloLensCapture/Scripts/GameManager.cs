using PsiIntegration;
using System;
using TMPro;
using UnityEngine;

#if ENABLE_WINMD_SUPPORT
using Windows.Perception.Spatial;
#endif

using static PsiIntegration.PsiCaptureController;

namespace HoloLensCaptureSample
{
    public class GameManager : MonoBehaviour
    {
        [Header("Config")]
        [SerializeField] private float _serverHeartBeatTimeout = 5f; // seconds

        [Header("Asset References")]
        [SerializeField] private PsiCaptureController _psiCaptureController;
        [SerializeField] private TextMeshPro _statusText;
        [SerializeField] private GameObject _startButton;
        [SerializeField] private GameObject _stopButton;
        [SerializeField] private GameObject _exitButton;
        [SerializeField] private UIOverlayController _overlayController;

        private TimeSpan _serverHeartBeatTimeoutSpan;

        private float _topRowButtonYPos;
        private float _secondRowButtonYPos;

#if ENABLE_WINMD_SUPPORT
        private SpatialLocator _spatialLocator;
#endif

        private void Start()
        {
            _serverHeartBeatTimeoutSpan = TimeSpan.FromSeconds(_serverHeartBeatTimeout);

            _topRowButtonYPos = _startButton.transform.position.y;
            _secondRowButtonYPos = _exitButton.transform.position.y;

#if ENABLE_WINMD_SUPPORT
            _spatialLocator = SpatialLocator.GetDefault();
#endif
        }

        private void Update()
        {
            switch (_psiCaptureController.CurrentState)
            {
                case State.WaitingToStart:
                    _statusText.text = $"Server: {_psiCaptureController.CaptureServerAddress}";
                    _overlayController.ToggleBorderVisibility(false);
                    ToggleButtons(true, false, true);
                    break;
                case State.ConstructPipeline:
                    _statusText.text = "Please wait! Constructing capture pipeline ...";
                    _overlayController.UpdateBorderColor(Color.yellow);
                    ToggleButtons(false, false, false);
                    break;
                case State.ConstructingPipeline:
                    string labelText = "Please wait! Constructing capture pipeline ...";
                    if (!string.IsNullOrEmpty(_psiCaptureController.ErrorMessage))
                        labelText = $"Error: {_psiCaptureController.ErrorMessage}";
                    _statusText.text = labelText;
                    _overlayController.UpdateBorderColor(Color.yellow);
                    ToggleButtons(false, false, false);
                    break;
                case State.CalibrateCameras:
                    _statusText.text = "Please wait! Calibrating cameras ...";
                    break;
                case State.CalibratingCameras:
                    labelText = "Please wait! Calibrating cameras ...";
                    if (!string.IsNullOrEmpty(_psiCaptureController.ErrorMessage))
                        labelText = $"Error: {_psiCaptureController.ErrorMessage}";
                    _statusText.text = labelText;
                    break;
                case State.ConnectToCaptureServer:
                    _statusText.text = $"Please wait! Connecting to capture server: {_psiCaptureController.CaptureServerAddress}";
                    break;
                case State.WaitingForCaptureServer:
                    if (!string.IsNullOrEmpty(_psiCaptureController.ErrorMessage))
                    {
                        _statusText.text = $"Error: {_psiCaptureController.ErrorMessage}";
                        ToggleButtons(false, false, true, true);
                    }
                    else
                    {
                        _statusText.text = "Please wait! Waiting for capture server to connect ...";
                        ToggleButtons(false, true, false);
                    }
                    break;
                case State.Capturing:
                    if (!string.IsNullOrEmpty(_psiCaptureController.ErrorMessage))
                    {
                        _statusText.text = $"Error: {_psiCaptureController.ErrorMessage}";
                        _overlayController.ResetFrameRateReadout();
                    }
                    else if (_psiCaptureController.LastServerHeartBeat == DateTime.MaxValue)
                    {
                        _statusText.text = "Please wait! Looking for server heartbeat ...";
                        _overlayController.ResetFrameRateReadout();
                    }
                    else if (DateTime.UtcNow - _psiCaptureController.LastServerHeartBeat > _serverHeartBeatTimeoutSpan)
                    {
                        _statusText.text = $"Server connection lost ({_psiCaptureController.LastServerHeartBeat.ToLocalTime()})";
                        _psiCaptureController.ResetServerFps();
                        _overlayController.ResetFrameRateReadout();
                    }
#if ENABLE_WINMD_SUPPORT
                    else if (_spatialLocator.Locatability != SpatialLocatability.PositionalTrackingActive)
                    {
                        _statusText.text = "Localization temporarily lost! Re-localizing...";
                        _overlayController.UpdateBorderColor(Color.red);
                        _overlayController.ResetFrameRateReadout();
                    }
#endif
                    else
                    {
                        _statusText.text = "Capturing ...";
                        _overlayController.UpdateBorderColor(Color.white);
                        _overlayController.UpdateFrameRateReadout(_psiCaptureController.VideoFps, _psiCaptureController.DepthFps);
                    }
                    ToggleButtons(false, true, false);
                    break;
                case State.StoppingPipeline:
                    labelText = "Please wait! Capture shutting down ...";
                    if (!string.IsNullOrEmpty(_psiCaptureController.ErrorMessage))
                        labelText = $"Error: {_psiCaptureController.ErrorMessage}";
                    _statusText.text = labelText;
                    _overlayController.UpdateBorderColor(Color.yellow);
                    _overlayController.ResetFrameRateReadout();
                    ToggleButtons(false, false, false);
                    break;
                default:
                    _statusText.text = "Error: In unknown state...";
                    ToggleButtons(false, false, true, true);
                    break;
            }
        }

        public void QuitApplication()
        {
            Application.Quit();
        }

        private void ToggleButtons(bool showStartButton, bool showStopButton, bool showExitButton, bool sendExitButtonToTop = false)
        {
            _startButton.SetActive(showStartButton);
            _stopButton.SetActive(showStopButton);
            _exitButton.SetActive(showExitButton);
            AdjustButtonHeight(_exitButton, sendExitButtonToTop ? _topRowButtonYPos : _secondRowButtonYPos);
        }

        private void AdjustButtonHeight(GameObject button, float yPos)
        {
            Vector3 position = button.transform.position;
            position.y = yPos;
            button.transform.position = position;
        }
    }
}
