#if ENABLE_WINMD_SUPPORT
using HoloLens2ResearchMode;
#endif

namespace PsiIntegration
{
    public class MagnetometerStream : ImuStream
    {
#if ENABLE_WINMD_SUPPORT
        protected override ResearchModeSensorType _sensorType => ResearchModeSensorType.ImuMag;

        /// <inheritdoc/>
        protected override void ProcessSensorFrame(IResearchModeSensorFrame sensorFrame)
        {
            PublishSamples(
                sensorFrame,
                (sensorFrame as ResearchModeMagFrame).GetMagnetometerSamples(),
                f => (f.X, f.Y, f.Z),
                f => f.VinylHupTicks);
        }
#endif
    }
}
