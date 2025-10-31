using HoloLensCaptureInterop;
using Microsoft.Psi;
using Microsoft.Psi.Interop.Serialization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

#if ENABLE_WINMD_SUPPORT
using Windows.Storage;
#endif

namespace PsiIntegration
{
    /// <summary>
    /// Controller implementation used to stream HoloLens 2 sensor data to the accompanying HoloLensCaptureServer.
    /// </summary>
    public class DefaultPsiCaptureController : PsiCaptureController
    {
        [SerializeField] private bool _includeImu;
        [SerializeField] private bool _includeHead;
        [SerializeField] private bool _includeEyes;
        [SerializeField] private bool _includeHands;
        [SerializeField] private bool _includeAudio;
        [SerializeField] private bool _includeVideo;
        [SerializeField] private bool _includeDepth;
        [SerializeField] private bool _includeAhat;

        private AccelerometerStream _accelerometerStream;
        private GyroscopeStream _gyroscopeStream;
        private MagnetometerStream _magnetometerStream;
        private HeadStream _headStream;
        private EyesStream _eyesStream;
        private HandsStream _handsStream;
        private AudioStream _audioStream;
        private VideoStream _videoStream;
        private LongThrowDepthStream _depthStream;
        private AhatDepthStream _ahatStream;

        private static readonly string _calibrationFolderName = "Calibration";

        protected override void Start()
        {
            base.Start();
            _accelerometerStream = GetComponent<AccelerometerStream>();
            _gyroscopeStream = GetComponent<GyroscopeStream>();
            _magnetometerStream = GetComponent<MagnetometerStream>();
            _headStream = GetComponent<HeadStream>();
            _eyesStream = GetComponent<EyesStream>();
            _handsStream = GetComponent<HandsStream>();
            _audioStream = GetComponent<AudioStream>();
            _videoStream = GetComponent<VideoStream>();
            _depthStream = GetComponent<LongThrowDepthStream>();
            _ahatStream = GetComponent<AhatDepthStream>();
        }

        protected override bool ShouldCalibrateCameras() => _includeDepth || _includeAhat;

        protected override void PerformCameraCalibrationTasks()
        {
            // Calibrate all cameras with async tasks
            List<Task> calibrationTasks = new();
            Task.Run(async () =>
            {
#if ENABLE_WINMD_SUPPORT
                        // Open (or create) the Documents folder containing calibration files
                        var docs = KnownFolders.DocumentsLibrary;
                        var calibrationFolder = await docs.CreateFolderAsync(_calibrationFolderName, CreationCollisionOption.OpenIfExists);
                        if (_includeDepth) calibrationTasks.Add(_depthStream.CalibrateFromFileAsync(calibrationFolder));
                        if (_includeAhat) calibrationTasks.Add(_ahatStream.CalibrateFromFileAsync(calibrationFolder));
#endif
                await Task.WhenAll(calibrationTasks.Where(t => t is not null).ToArray());
                base.PerformCameraCalibrationTasks();
            });
        }

        protected void SetupStream<T>(bool activate, DataStream<T> stream, string streamName, ref int port, IFormatSerializer<T> serializer, bool supportedInEditor = true, string readableStreamType = null)
        {
            if (activate) SetupStream(stream, streamName, port++, serializer, supportedInEditor, readableStreamType);
        }

        protected override void SetupStreams()
        {
            var port = 30000;

            SetupStream(_includeImu, _accelerometerStream, "Accelerometer", ref port, Serialization.ImuFormat(), false, "IMU stream");
            SetupStream(_includeImu, _gyroscopeStream, "Gyroscope", ref port, Serialization.ImuFormat(), false, "IMU stream");
            SetupStream(_includeImu, _magnetometerStream, "Magnetometer", ref port, Serialization.ImuFormat(), false, "IMU stream");
            SetupStream(_includeHead, _headStream, "Head", ref port, Serialization.CoordinateSystemFormat());
            SetupStream(_includeEyes, _eyesStream, "Eyes", ref port, Serialization.WinRTEyesFormat());
            SetupStream(_includeHands, _handsStream, "Hands", ref port, Serialization.OpenXRHandsFormat());
            SetupStream(_includeAudio, _audioStream, "Audio", ref port, Serialization.AudioBufferFormat());
            SetupStream(_includeVideo, _videoStream, "VideoEncodedImageCameraView", ref port, Serialization.EncodedImageCameraViewFormat(), false, "Video stream");
            SetupStream(_includeDepth, _depthStream, "DepthImageCameraView", ref port, Serialization.DepthImageCameraViewFormat(), false, "Depth stream");
            SetupStream(_includeAhat, _ahatStream, "AhatDepthImageCameraView", ref port, Serialization.DepthImageCameraViewFormat(), false, "Depth stream");
        }
    }
}
