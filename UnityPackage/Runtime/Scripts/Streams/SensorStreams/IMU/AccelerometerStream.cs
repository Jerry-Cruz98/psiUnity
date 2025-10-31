#if ENABLE_WINMD_SUPPORT
using HoloLens2ResearchMode;
#endif

namespace PsiIntegration
{
    public class AccelerometerStream : ImuStream
    {
#if ENABLE_WINMD_SUPPORT
        protected override ResearchModeSensorType _sensorType => ResearchModeSensorType.ImuAccel;

        /// <inheritdoc/>
        protected override void ProcessSensorFrame(IResearchModeSensorFrame sensorFrame)
        {
            PublishSamples(
                sensorFrame,
                (sensorFrame as ResearchModeAccelFrame).GetCalibratedAccelarationSamples(),
                f => (f.X, f.Y, f.Z),
                f => f.VinylHupTicks);
        }
#endif
    }
}
