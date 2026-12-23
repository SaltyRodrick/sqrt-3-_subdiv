using System;

namespace Framework
{
    /// <summary>
    /// Base class containing the core numeric masks and helpers used by the sqrt3 subdivision implementations (uniform & adaptive).
    /// </summary>
    public abstract class Sqrt3SubdividerBase
    {
        // --- CORE COEFFICIENTS FOR THE SQRT(3) SCHEME ---

        /// <summary>
        /// Computes the valence-dependent relaxation coefficient for an interior vertex.
        /// </summary>
        /// <param name="n">Vertex valence.</param>
        /// <returns>Relaxation weight.</returns>
        public static double CalculateAlpha(int n)
        {
            if (n < 2) return 0; // degenerate valence -> no relaxation
            return (4.0 - 2.0 * Math.Cos(2.0 * Math.PI / n)) / 9.0;
        }

        /// <summary>
        /// Computes the limit-surface projection weight from a relaxation coefficient.
        /// </summary>
        /// <param name="alpha">Relaxation weight.</param>
        /// <returns>Limit weight.</returns>
        public static double CalculateLimitBeta(double alpha)
        {
            return (3.0 * alpha) / (1.0 + 3.0 * alpha);
        }



        // --- POSITION FORMULAS (INTERIOR VERTICES) ---

        /// <summary>
        /// Computes one smoothing step for an interior vertex from its neighbor sum.
        /// </summary>
        /// <param name="pOld">Current vertex position.</param>
        /// <param name="sumNeighbors">Sum of 1-ring neighbor positions.</param>
        /// <param name="n">Vertex valence.</param>
        /// <param name="alpha">Relaxation weight.</param>
        /// <returns>Relaxed vertex position.</returns>
        public static Point3D CalculateRelaxedInteriorPos(Point3D pOld, Point3D sumNeighbors, int n, double alpha)
        {
            if (n == 0) return pOld;
            return pOld * (1.0 - alpha) + (sumNeighbors / n) * alpha;
        }

        /// <summary>
        /// Computes the limit surface position for an interior vertex.
        /// </summary>
        /// <param name="pOld">Current vertex position.</param>
        /// <param name="sumNeighbors">Sum of 1-ring neighbor positions.</param>
        /// <param name="n">Vertex valence.</param>
        /// <returns>Limit position of the vertex.</returns>
        public static Point3D CalculateLimitInteriorPos(Point3D pOld, Point3D sumNeighbors, int n)
        {
            if (n == 0) return pOld;
            double alpha = CalculateAlpha(n);
            double beta = CalculateLimitBeta(alpha);
            return pOld * (1.0 - beta) + (sumNeighbors / n) * beta;
        }



        // --- BOUNDARY / CREASE MASKS ---

        /// <summary>
        /// Computes the smoothed position of an existing boundary vertex from its boundary neighbors.
        /// </summary>
        public static Point3D CalculateBoundarySmoothingPos(Point3D pPrev, Point3D pCurr, Point3D pNext)
        {
            return (pPrev * 4.0 + pCurr * 19.0 + pNext * 4.0) / 27.0;
        }

        /// <summary>
        /// Computes a newly inserted boundary split point along a boundary edge.
        /// </summary>
        /// <param name="pOuter">Outer boundary neighbor beyond the near endpoint.</param>
        /// <param name="pNear">Closer endpoint of the split edge.</param>
        /// <param name="pFar">Farther endpoint of the split edge.</param>
        public static Point3D CalculateBoundarySplitPos(Point3D pOuter, Point3D pNear, Point3D pFar)
        {
            return (pOuter * 1.0 + pNear * 16.0 + pFar * 10.0) / 27.0;
        }

        /// <summary>
        /// Computes the limit position for a boundary or crease vertex.
        /// </summary>
        /// <param name="pPrev">Previous boundary neighbor.</param>
        /// <param name="pCurr">Current vertex position.</param>
        /// <param name="pNext">Next boundary neighbor.</param>
        /// <returns>Limit position on the boundary curve.</returns>
        public static Point3D CalculateBoundaryLimitPos(Point3D pPrev, Point3D pCurr, Point3D pNext)
        {
            return (pPrev + pCurr * 4.0 + pNext) / 6.0;
        }



        // --- SMALL GEOMETRIC HELPERS ---

        /// <summary>
        /// Returns the centroid (arithmetic mean) of three points.
        /// </summary>
        /// <param name="p1">First point.</param>
        /// <param name="p2">Second point.</param>
        /// <param name="p3">Third point.</param>
        /// <returns>Centroid position.</returns>
        public static Point3D GetCentroid(Point3D p1, Point3D p2, Point3D p3)
        {
            return (p1 + p2 + p3) / 3.0;
        }
    }
}