// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license.

namespace Microsoft.Psi.MixedReality
{
    using System.Numerics;
    using MathNet.Spatial.Euclidean;
    using Microsoft.Psi.Spatial.Euclidean;
    using static Microsoft.Psi.Spatial.Euclidean.Operators;

    /// <summary>
    /// Implements operators.
    /// </summary>
    public static partial class Operators
    {
        private static readonly CoordinateSystem HoloLensBasis = new (default, UnitVector3D.ZAxis.Negate(), UnitVector3D.XAxis.Negate(), UnitVector3D.YAxis);
        private static readonly CoordinateSystem HoloLensBasisInverted = HoloLensBasis.Invert();

        /// <summary>
        /// Converts and rebases a MathNet <see cref="CoordinateSystem"/> to a HoloLens <see cref="Matrix4x4"/>.
        /// </summary>
        /// <param name="coordinateSystem">The MathNet basis <see cref="CoordinateSystem"/>.</param>
        /// <returns>The HoloLens basis <see cref="Matrix4x4"/>.</returns>
        /// <remarks>The HoloLens basis assumes that Forward=-Z, Left=-X, and Up=Y.
        /// The MathNet basis assumes that Forward=X, Left=Y, and Up=Z.</remarks>
        public static Matrix4x4 RebaseToHoloLensSystemMatrix(this CoordinateSystem coordinateSystem)
        {
            var rebased = new CoordinateSystem(HoloLensBasis * coordinateSystem * HoloLensBasisInverted);
            return rebased.ToSystemNumericsMatrix();
        }

        /// <summary>
        /// Converts and rebases a HoloLens <see cref="Matrix4x4"/> to a MathNet <see cref="CoordinateSystem"/>.
        /// </summary>
        /// <param name="holoLensMatrix">The HoloLens basis <see cref="Matrix4x4"/>.</param>
        /// <returns>The MathNet basis <see cref="CoordinateSystem"/>.</returns>
        /// <remarks>The HoloLens basis assumes that Forward=-Z, Left=-X, and Up=Y.
        /// The MathNet basis assumes that Forward=X, Left=Y, and Up=Z.</remarks>
        public static CoordinateSystem RebaseToMathNetCoordinateSystem(this Matrix4x4 holoLensMatrix)
        {
            var cs = holoLensMatrix.ToCoordinateSystem();
            return new CoordinateSystem(HoloLensBasisInverted * cs * HoloLensBasis);
        }
    }
}
