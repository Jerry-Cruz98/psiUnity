using MathNet.Spatial.Euclidean;
using UnityEngine;
using UnityEngine.InputSystem;

using Quaternion = UnityEngine.Quaternion;

namespace PsiIntegration
{
    public class HeadStream : PeriodicDataStream<CoordinateSystem>
    {
        [SerializeField] private InputActionAsset _mrtkInputActions;

        private InputAction _headPositionAction;
        private InputAction _headRotationAction;
        
        protected override float _defaultInterval => 1 / 45.0f;

        private void Start()
        {
            InputActionMap hmdActionMap = _mrtkInputActions.FindActionMap("MRTK HMD");
            _headPositionAction = hmdActionMap.FindAction("Position");
            _headRotationAction = hmdActionMap.FindAction("Rotation");
        }

        protected override CoordinateSystem GenerateDataPoint()
        {
            Vector3 headPosition = _headPositionAction.ReadValue<Vector3>();
            Quaternion headRotation = _headRotationAction.ReadValue<Quaternion>();
            Pose headPose = new(headPosition, headRotation);
            return headPose.ToCoordinateSystem();
        }
    }
}
