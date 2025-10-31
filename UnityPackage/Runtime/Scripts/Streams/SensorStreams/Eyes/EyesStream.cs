using MathNet.Spatial.Euclidean;
using MixedReality.Toolkit.Input;
using UnityEngine;

using WinRTEyes = Microsoft.Psi.MixedReality.WinRT.Eyes;

namespace PsiIntegration
{
    public class EyesStream : PeriodicDataStream<WinRTEyes>
    {
        [SerializeField] private EyeCalibrationChecker _eyeCalibrationChecker;
        [SerializeField] private GazeInteractor _gazeInteractor;

        protected override float _defaultInterval => 1 / 45.0f;

        protected override WinRTEyes GenerateDataPoint()
        {
            bool isCalibrated = _eyeCalibrationChecker.CalibratedStatus == EyeCalibrationStatus.Calibrated;
            Ray3D? gazeRay = isCalibrated ? GetPsiGazeRay() : null;
            return new(gazeRay, isCalibrated);
        }

        private Ray3D GetPsiGazeRay()
        {
            _gazeInteractor.GetLineOriginAndDirection(out Vector3 origin, out Vector3 direction);
            return new Ray3D(origin.ToPoint3D(), direction.ToVector3D());
        }
    }
}
