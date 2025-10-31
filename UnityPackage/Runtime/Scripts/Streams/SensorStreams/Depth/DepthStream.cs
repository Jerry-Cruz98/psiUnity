using MathNet.Spatial.Euclidean;
using Microsoft.Psi;
using Microsoft.Psi.Calibration;
using Microsoft.Psi.Imaging;
using Microsoft.Psi.Interop.Transport;
using Microsoft.Psi.MixedReality;
using Microsoft.Psi.Spatial.Euclidean;
using System;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

using Matrix4x4 = System.Numerics.Matrix4x4;

#if ENABLE_WINMD_SUPPORT
using HoloLens2ResearchMode;
using Microsoft.Psi.MixedReality.ResearchMode;
using Windows.Foundation;
using Windows.Perception;
using Windows.Perception.Spatial;
using Windows.Perception.Spatial.Preview;
using Windows.Storage;
#endif

namespace PsiIntegration
{
    public abstract class DepthStream : DataStream<DepthImageCameraView>
    {
        // Camera basis (x - right, y - down, z - forward) relative
        // to the HoloLens basis (x - right, y - up, z - back)
        private static readonly Matrix4x4 CameraBasis = new(
            1, 0, 0, 0,
            0, -1, 0, 0,
            0, 0, -1, 0,
            0, 0, 0, 1);

        private const byte InvalidMask = 0x80;
        private const ushort InvalidAhatValue = 4090;

#if ENABLE_WINMD_SUPPORT
        protected abstract ResearchModeSensorType _sensorType { get; }

        private DepthCameraConfiguration _configuration;
        private ResearchModeSensorDevice _sensorDevice;
        private ResearchModeCameraSensor _cameraSensor;
        private Task<ResearchModeSensorConsent> _requestCameraAccessTask;
        private SpatialLocator _rigNodeLocator;
#endif

        private Shared<DepthImage> _depthImage = null;
        private CameraIntrinsics _cameraIntrinsics = null;
        private CoordinateSystem _cameraPose = null;
        private CalibrationPointsMap _calibrationPointsMap = null;
        private Matrix4x4? _invertedCameraExtrinsics = null;
        private Thread _captureThread;
        private bool _shutdown;

        private void Start()
        {
#if ENABLE_WINMD_SUPPORT
            _configuration = new()
            {
                DepthSensorType = _sensorType,
                OutputCameraIntrinsics = false,
                OutputPose = false,
                OutputDepthImage = false,
                OutputInfraredImage = false,
                OutputDepthImageCameraView = true,
                OutputInfraredImageCameraView = false,
                OutputCalibrationPointsMap = false,
                OutputCalibrationPointsMapMinInterval = TimeSpan.FromHours(1)
            };
            
            _sensorDevice = new();
            _requestCameraAccessTask = _sensorDevice.RequestCameraAccessAsync().AsTask();
            _cameraSensor = (ResearchModeCameraSensor)_sensorDevice.GetSensor(_configuration.DepthSensorType);

            Guid rigNodeGuid = _sensorDevice.GetRigNodeId();
            _rigNodeLocator = SpatialGraphInteropPreview.CreateLocatorForNode(rigNodeGuid);
#endif
        }

        public override void Setup(TcpWriter<DepthImageCameraView> tcpWriter)
        {
            base.Setup(tcpWriter);

#if ENABLE_WINMD_SUPPORT
            var consent = _requestCameraAccessTask.Result;
            CheckConsentAndThrow(consent);
#endif

            _captureThread = new Thread(CaptureThread);
            _captureThread.Start();
        }

        public override void Cleanup()
        {
            _shutdown = true;
            _captureThread?.Join(5000);
            _captureThread = null;
            _depthImage = null;

            base.Cleanup();
        }

#if ENABLE_WINMD_SUPPORT
        /// <summary>
        /// Calibrates the camera sensor.
        /// </summary>
        public void Calibrate()
        {
            if (_captureController.IsPipelineRunning)
            {
                throw new InvalidOperationException($"The {nameof(Calibrate)}() method should only be called before the pipeline has started running.");
            }

            _calibrationPointsMap = ComputeCalibrationPointsMap();
            _cameraIntrinsics = _calibrationPointsMap.ComputeCameraIntrinsics();
        }

        /// <summary>
        /// Calibrates the camera sensor, using stored files.
        /// </summary>
        /// <param name="calibrationFolder">The device folder containing calibration files. Defaults to Documents.</param>
        /// <returns>True when complete.</returns>
        /// <remarks>
        /// Camera intrinsics are loaded from the file: {calibrationFolder}/{ResearchModeSensorType}Intrinsics.xml,
        /// and the map of calibration points are loaded from the file: {calibrationFolder}/{ResearchModeSensorType}Points.map.
        /// Follow these steps to give your app read/write access to the Documents folder:
        /// https://docs.microsoft.com/en-us/uwp/api/windows.storage.knownfolders.documentslibrary?view=winrt-22000#prerequisites
        /// If the files do not already exist, they will be created, and calibration will be computed from scratch and saved.
        /// </remarks>
        public async Task<bool> CalibrateFromFileAsync(StorageFolder calibrationFolder = null)
        {
            if (_captureController.IsPipelineRunning)
            {
                throw new InvalidOperationException($"The {nameof(CalibrateFromFileAsync)}() method should only be called before the pipeline has started running.");
            }

            // Use the Documents folder by default.
            calibrationFolder ??= KnownFolders.DocumentsLibrary;

            // Attempt to load from file
            var sensorType = _cameraSensor.GetSensorType();
            string calibrationPointsMapFileName = $"{sensorType}Points.map";
            string cameraIntrinsicsFileName = $"{sensorType}Intrinsics.xml";

            try
            {
                // Get the file (throws FileNotFoundException if it doesn't exist, handled below).
                var calibrationPointsMapFile = await calibrationFolder.GetFileAsync(calibrationPointsMapFileName);
                _calibrationPointsMap = await calibrationPointsMapFile.DeserializeCalibrationPointsMapAsync();
            }
            catch (FileNotFoundException)
            {
                // Create the file if it didn't exist.
                var calibrationPointsMapFile = await calibrationFolder.CreateFileAsync(calibrationPointsMapFileName, CreationCollisionOption.FailIfExists);

                // Compute and serialize
                _calibrationPointsMap = ComputeCalibrationPointsMap();
                await _calibrationPointsMap.SerializeAsync(calibrationPointsMapFile);
            }

            try
            {
                // Get the file (throws FileNotFoundException if it doesn't exist, handled below).
                var cameraIntrinsicsFile = await calibrationFolder.GetFileAsync(cameraIntrinsicsFileName);
                _cameraIntrinsics = await cameraIntrinsicsFile.DeserializeCameraIntrinsicsAsync();
            }
            catch (FileNotFoundException)
            {
                // Create the file if it didn't exist.
                var cameraIntrinsicsFile = await calibrationFolder.CreateFileAsync(cameraIntrinsicsFileName, CreationCollisionOption.FailIfExists);

                // Compute and serialize
                _cameraIntrinsics = _calibrationPointsMap.ComputeCameraIntrinsics();
                await _cameraIntrinsics.SerializeAsync(cameraIntrinsicsFile);
            }

            return true;
        }

        /// <summary>
        /// Converts the rig node location to the camera pose.
        /// </summary>
        /// <param name="rigNodeLocation">The rig node location.</param>
        /// <returns>The coordinate system representing the camera pose.</returns>
        protected CoordinateSystem ToCameraPose(SpatialLocation rigNodeLocation)
        {
            if (rigNodeLocation == null)
            {
                return null;
            }

            var q = rigNodeLocation.Orientation;
            var m = Matrix4x4.CreateFromQuaternion(q);
            var p = rigNodeLocation.Position;
            m.Translation = p;

            // Extrinsics of the camera relative to the rig node
            if (!_invertedCameraExtrinsics.HasValue)
            {
                Matrix4x4.Invert(_cameraSensor.GetCameraExtrinsicsMatrix(), out var invertedMatrix);
                _invertedCameraExtrinsics = invertedMatrix;
            }

            // Transform the rig node location to camera pose in world coordinates
            var cameraPose = CameraBasis * _invertedCameraExtrinsics.Value * m;

            // Convert to \psi basis
            return cameraPose.RebaseToMathNetCoordinateSystem();
        }
#endif
        private void CaptureThread()
        {
#if ENABLE_WINMD_SUPPORT
            // ResearchMode requires that OpenStream() and GetNextBuffer() are called from the same thread
            _cameraSensor.OpenStream();

            try
            {
                // Compute the map of calibration points if we don't have it already, and we need
                // it, either b/c we need to compute camera intrinsics, or b/c we need to emit them.
                if (_calibrationPointsMap is null)
                {
                    _calibrationPointsMap = ComputeCalibrationPointsMap();
                }

                if (_cameraIntrinsics is null)
                {
                    _cameraIntrinsics = _calibrationPointsMap.ComputeCameraIntrinsics();
                }

                // Main capture loop
                while (!_shutdown)
                {
                    var sensorFrame = _cameraSensor.GetNextBuffer();
                    var frameTicks = sensorFrame.GetTimeStamp().HostTicks;
                    var resolution = sensorFrame.GetResolution();

                    int imageWidth = (int)resolution.Width;
                    int imageHeight = (int)resolution.Height;
                    var originatingTime = _captureController.PsiPipeline.GetCurrentTimeFromElapsedTicks((long)frameTicks);

                    // Sensor-specific processing implemented by derived class
                    if (!_shutdown)
                    {
                        // compute the camera pose
                        // TODO: Fix for Unity
                        var timestamp = PerceptionTimestampHelper.FromSystemRelativeTargetTime(TimeSpan.FromTicks((long)frameTicks));
                        //var rigNodeLocation = _RigNodeLocator.TryLocateAtTimestamp(timestamp, MixedReality.WorldSpatialCoordinateSystem);

                        // Compute the camera pose from the rig node location. The pose will be null if the rig node was not locatable.
                        _cameraPose = null;//ToCameraPose(rigNodeLocation);

                        try
                        {
                            ProcessDepthFrame(sensorFrame, resolution, frameTicks, originatingTime);
                        }
                        catch (Exception ex)
                        {
                            Debug.LogError($"Encountered an error while processing depth sensor frame: {ex.Message}");
                            Debug.LogException(ex);
                        }
                    }
                }
            }
            finally
            {
                _cameraSensor.CloseStream();
            }
#endif
        }

#if ENABLE_WINMD_SUPPORT
        /// <summary>
        /// Processes a depth frame received from the sensor.
        /// </summary>
        /// <param name="sensorFrame">The sensor frame.</param>
        /// <param name="resolution">The resolution of the sensor frame.</param>
        /// <param name="frameTicks">The sensor frame ticks.</param>
        /// <param name="originatingTime">The originating time for the sensor frame.</param>
        private void ProcessDepthFrame(IResearchModeSensorFrame sensorFrame, ResearchModeSensorResolution resolution, ulong frameTicks, DateTime originatingTime)
        {
            if (!_isReadyToPublish)
                return;

            var depthFrame = sensorFrame as ResearchModeSensorDepthFrame;
            int depthImageWidth = (int)resolution.Width;
            int depthImageHeight = (int)resolution.Height;

            byte[] sigmaBuffer = null;
            var depthBuffer = depthFrame.GetBuffer();

            if (_sensorType == ResearchModeSensorType.DepthLongThrow)
            {
                sigmaBuffer = depthFrame.GetSigmaBuffer(); // Long-throw only
                Debug.Assert(depthBuffer.Length == sigmaBuffer.Length, "Depth and sigma buffers should be of equal size!");
            }

            if (_depthImage == null)
            {
                _depthImage = DepthImagePool.GetOrCreate(
                    depthImageWidth,
                    depthImageHeight,
                    DepthValueSemantics.DistanceToPoint,
                    0.001);
            }
            Debug.Assert(_depthImage.Resource.Size == depthBuffer.Length * sizeof(ushort), "DepthImage size does not match raw depth buffer size!");

            unsafe
            {
                ushort* depthData = (ushort*)_depthImage.Resource.ImageData.ToPointer();
                for (int i = 0; i < depthBuffer.Length; ++i)
                {
                    bool invalid = _sensorType switch
                    {
                        ResearchModeSensorType.DepthLongThrow => (sigmaBuffer[i] & InvalidMask) > 0,
                        ResearchModeSensorType.DepthAhat => depthBuffer[i] >= InvalidAhatValue,
                        _ => true
                    };

                    *depthData++ = invalid ? (ushort)0 : depthBuffer[i];
                }
            }

            using var depthImageCameraView = new DepthImageCameraView(_depthImage, _cameraIntrinsics, _cameraPose);
            Publish(depthImageCameraView, originatingTime);
        }

        private void CheckConsentAndThrow(ResearchModeSensorConsent consent)
        {
            switch (consent)
            {
                case ResearchModeSensorConsent.Allowed:
                    return;
                case ResearchModeSensorConsent.DeniedBySystem:
                    throw new UnauthorizedAccessException("Access to the camera was denied by the system");
                case ResearchModeSensorConsent.DeniedByUser:
                    throw new UnauthorizedAccessException("Access to the camera was denied by the user");
                case ResearchModeSensorConsent.NotDeclaredByApp:
                    throw new UnauthorizedAccessException("Webcam capability was not declared in the app manifest");
                case ResearchModeSensorConsent.UserPromptRequired:
                    throw new UnauthorizedAccessException("Permission to access to the camera must be requested first");
            }
        }

        private CalibrationPointsMap ComputeCalibrationPointsMap()
        {
            int width, height;
            switch (_cameraSensor.GetSensorType())
            {
                case ResearchModeSensorType.DepthLongThrow:
                    width = 320;
                    height = 288;
                    break;
                case ResearchModeSensorType.DepthAhat:
                    width = 512;
                    height = 512;
                    break;
                case ResearchModeSensorType.LeftFront:
                case ResearchModeSensorType.RightFront:
                case ResearchModeSensorType.LeftLeft:
                case ResearchModeSensorType.RightRight:
                    width = 640;
                    height = 480;
                    break;
                default:
                    throw new InvalidOperationException("Invalid research mode camera for computing calibration.");
            }

            // Compute a lookup table of calibration points
            double[] cameraUnitPlanePoints = new double[width * height * 2];

            int ci = 0;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    // Check the return value for success (HRESULT == S_OK)
                    if (_cameraSensor.MapImagePointToCameraUnitPlane(new Point(x + 0.5, y + 0.5), out var xy) == 0)
                    {
                        // Add the camera space mapping for the image pixel
                        cameraUnitPlanePoints[ci++] = xy.X;
                        cameraUnitPlanePoints[ci++] = xy.Y;
                    }
                    else
                    {
                        cameraUnitPlanePoints[ci++] = double.NaN;
                        cameraUnitPlanePoints[ci++] = double.NaN;
                    }
                }
            }

            return new CalibrationPointsMap()
            {
                Width = width,
                Height = height,
                CameraUnitPlanePoints = cameraUnitPlanePoints,
            };
        }
#endif
    }
}
