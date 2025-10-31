using MathNet.Spatial.Euclidean;
using MixedReality.Toolkit;
using MixedReality.Toolkit.Subsystems;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

using OpenXRHand = Microsoft.Psi.MixedReality.OpenXR.Hand;

namespace PsiIntegration
{
    public class HandsStream : PeriodicDataStream<(OpenXRHand Left, OpenXRHand Right)>
    {
        private HandsAggregatorSubsystem _handsAggregator;

        protected override float _defaultInterval => 20 * 0.001f; // 20 ms

        private void Start()
        {
            StartCoroutine(WaitForHandsAggregator());
        }

        private IEnumerator WaitForHandsAggregator()
        {
            yield return new WaitUntil(() =>
            {
                _handsAggregator = XRSubsystemHelpers.GetFirstRunningSubsystem<HandsAggregatorSubsystem>();
                return _handsAggregator != null;
            });
        }

        protected override (OpenXRHand Left, OpenXRHand Right) GenerateDataPoint()
            => (GetHand(Handedness.Left), GetHand(Handedness.Right));

        private OpenXRHand GetHand(Handedness handedness)
        {
            if (_handsAggregator == null)
                return null;

            XRNode hand = handedness.ToXRNode().Value;
            bool handFound = _handsAggregator.TryGetEntireHand(hand, out _);
            if (!handFound)
                return default;

            List<CoordinateSystem> joints = new();
            List<bool> jointsValid = new();
            List<bool> jointsTracked = new();

            for (TrackedHandJoint joint = default; joint < TrackedHandJoint.TotalJoints; joint++)
            {
                bool jointFound = _handsAggregator.TryGetJoint(joint, hand, out HandJointPose jointPose);
                joints.Add(jointPose.Pose.ToCoordinateSystem());
                jointsValid.Add(jointFound);
                jointsTracked.Add(jointFound);
            }

            return new(handFound, joints.ToArray(), jointsValid.ToArray(), jointsTracked.ToArray());
        }
    }
}
