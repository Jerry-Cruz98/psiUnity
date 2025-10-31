using MathNet.Spatial.Euclidean;
using UnityEngine;

namespace PsiIntegration
{
    public static class CoordinateSpaceConverters
    {
        public static CoordinateSystem ToCoordinateSystem(this Pose unityPose)
        {
            Point3D origin = unityPose.position.ToPoint3D();

            Vector3D xAxis = unityPose.forward.ToVector3D();
            Vector3D yAxis = (-unityPose.right).ToVector3D();
            Vector3D zAxis = unityPose.up.ToVector3D();

            return new(origin, xAxis, yAxis, zAxis);
        }

        public static Point3D ToPoint3D(this Vector3 unityCoordinate)
            => new(unityCoordinate.z, -unityCoordinate.x, unityCoordinate.y);
        
        public static Vector3D ToVector3D(this Vector3 unityVector)
            => new(unityVector.z, -unityVector.x, unityVector.y);
    }
}
