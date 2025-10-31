
using MathNet.Spatial.Euclidean;
using Microsoft.Psi;
using Microsoft.Psi.Interop.Transport;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

#if ENABLE_WINMD_SUPPORT
using HoloLens2ResearchMode;
#endif

namespace PsiIntegration
{
    public abstract class ImuStream : DataStream<(Vector3D Sample, DateTime OriginatingTime)[]>
    {
#if ENABLE_WINMD_SUPPORT
        protected abstract ResearchModeSensorType _sensorType { get; }

        private ResearchModeSensorDevice _sensorDevice;
        private ResearchModeImuSensor _imuSensor;
        private Task<ResearchModeSensorConsent> _requestImuAccessTask;
#endif

        private Thread _captureThread;
        private bool _shutdown;
        private DateTime _lastSampleOriginatingTime = DateTime.MinValue;

        private void Start()
        {
#if ENABLE_WINMD_SUPPORT
            _sensorDevice = new ResearchModeSensorDevice();
            _requestImuAccessTask = _sensorDevice.RequestIMUAccessAsync().AsTask();
            _imuSensor = (ResearchModeImuSensor)_sensorDevice.GetSensor(_sensorType);
#endif
        }

        public override void Setup(TcpWriter<(Vector3D Sample, DateTime OriginatingTime)[]> tcpWriter)
        {
            base.Setup(tcpWriter);

#if ENABLE_WINMD_SUPPORT
            var consent = _requestImuAccessTask.Result;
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

            base.Cleanup();
        }

#if ENABLE_WINMD_SUPPORT
        /// <summary>
        /// Processes a sensor frame received from the sensor.
        /// </summary>
        /// <param name="sensorFrame">The sensor frame.</param>
        protected abstract void ProcessSensorFrame(IResearchModeSensorFrame sensorFrame);

        /// <summary>
        /// Publish sensor frame samples.
        /// </summary>
        /// <typeparam name="T">Type of sensor sample.</typeparam>
        /// <param name="sensorFrame">Sensor frame containing samples.</param>
        /// <param name="samples">Sensor samples.</param>
        /// <param name="toValueFn">Function mapping sample to float tuple value.</param>
        /// <param name="toNanos">Function getting sample nanoseconds.</param>
        protected void PublishSamples<T>(IResearchModeSensorFrame sensorFrame, T[] samples, Func<T, (float X, float Y, float Z)> toValueFn, Func<T, ulong> toNanos)
        {
            if (samples.Length == 0 || !_isReadyToPublish)
            {
                return;
            }

            // Frames of samples arrive with a time stamp in 100ns "host ticks", which we convert to pipeline time.
            // Individual samples within the frames have "VinylHupTicks", extracted by the toNanos function, which
            // are in nanoseconds and are rooted at an arbitrary epoch (HololLens boot). To compute the originating
            // time of individual samples, we find the difference between a particular sample and the last sample
            // in the frame and apply this as a relative (negative) offset to the frame originating time, which also
            // corresponds with the last sample but is rooted in a proper epoch.
            var frameOriginatingTime = _captureController.PsiPipeline.GetCurrentTimeFromElapsedTicks((long)sensorFrame.GetTimeStamp().HostTicks);
            var lastRecentSampleNanos = toNanos(samples.Last()); // nanoseconds of last sample (arbitrary epoch)
            var frameSamples = samples
                .Select(sample =>
                {
                    var sensorTicksOffsetFromFrame = (long)(toNanos(sample) - lastRecentSampleNanos) / 100; // negative offset in tick from last sample
                    var sampleOriginatingTime = frameOriginatingTime.AddTicks(sensorTicksOffsetFromFrame); // sample originating time relative to frame
                    var val = toValueFn(sample);
                    return (new Vector3D(-val.Z, -val.X, val.Y) /* \psi basis */, sampleOriginatingTime);
                })
                .Where(sample => sample.sampleOriginatingTime > _lastSampleOriginatingTime)
                .ToArray();

            if (frameSamples.Length > 0)
            {
                _lastSampleOriginatingTime = frameSamples.Last().sampleOriginatingTime;
                Publish(frameSamples, frameOriginatingTime);
            }
        }
#endif

        private void CaptureThread()
        {
#if ENABLE_WINMD_SUPPORT
            // ResearchMode requires that OpenStream() and GetNextBuffer() are called from the same thread
            _imuSensor.OpenStream();

            try
            {
                while (!_shutdown)
                {
                    var sensorFrame = _imuSensor.GetNextBuffer();
                    if (!_shutdown)
                    {
                        ProcessSensorFrame(sensorFrame);
                    }
                }
            }
            finally
            {
                _imuSensor.CloseStream();
            }
#endif
        }

#if ENABLE_WINMD_SUPPORT
        private void CheckConsentAndThrow(ResearchModeSensorConsent consent)
        {
            switch (consent)
            {
                case ResearchModeSensorConsent.Allowed:
                    return;
                case ResearchModeSensorConsent.DeniedBySystem:
                    throw new UnauthorizedAccessException("Access to the IMU was denied by the system");
                case ResearchModeSensorConsent.DeniedByUser:
                    throw new UnauthorizedAccessException("Access to the IMU was denied by the user");
                case ResearchModeSensorConsent.NotDeclaredByApp:
                    throw new UnauthorizedAccessException("IMU capability was not declared in the app manifest (DeviceCapability backgroundSpatialPerception)");
                case ResearchModeSensorConsent.UserPromptRequired:
                    throw new UnauthorizedAccessException("Permission to access to the IMU must be requested first");
            }
        }
#endif
    }
}
