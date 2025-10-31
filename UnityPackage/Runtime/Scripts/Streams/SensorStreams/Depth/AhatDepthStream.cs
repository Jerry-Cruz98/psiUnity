#if ENABLE_WINMD_SUPPORT
using HoloLens2ResearchMode;
#endif

namespace PsiIntegration
{
    public class AhatDepthStream : DepthStream
    {
#if ENABLE_WINMD_SUPPORT
        protected override ResearchModeSensorType _sensorType => ResearchModeSensorType.DepthAhat;
#endif
    }
}
