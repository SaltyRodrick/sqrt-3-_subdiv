using System;

namespace Framework
{
    /// <summary>
    /// Base class containing the core numeric masks and helpers used by the sqrt3 subdivision implementations (uniform & adaptive).
    /// </summary>
    public abstract class SubdividerBase
    {
        // CORE COEFFICIENTS FOR THE sqrt3 SCHEME ---

        /// <summary>
        /// Compute the relaxation coefficient α (alpha) for a vertex of valence n.
        /// This coefficient is used by the iterative relaxation step:
        ///   p_new = (1 - alpha) * p_old + alpha * avg(neighbours)
        /// 
        /// The formula below matches the derivation for the sqrt3 scheme:
        /// alpha = (4 - 2*cos(2π/n)) / 9.
        /// </summary>
        /// <param name="n">Valence (number of 1-ring neighbors).</param>
        /// <returns>Relaxation coefficient α in double precision.</returns>
        public static double CalculateAlpha(int n)
        {
            if (n < 2) return 0; // degenerate valence -> no relaxation
            return (4.0 - 2.0 * Math.Cos(2.0 * Math.PI / n)) / 9.0; // derived closed-form
        }

        /// <summary>
        /// Computes the limit-scheme coefficient β (beta) from α:
        ///   β = (3 * α) / (1 + 3 * α)
        /// Beta is the effective weight applied in the closed-form limit position:
        ///   p_limit = (1 - beta) * p_old + beta * avg(neighbors)
        /// </summary>
        /// <param name="alpha">Relaxation coefficient α.</param>
        /// <returns>Limit weight β.</returns>
        public static double CalculateLimitBeta(double alpha)
        {
            return (3.0 * alpha) / (1.0 + 3.0 * alpha); // algebraic relation from multi-step analysis
        }



        // POSITION FORMULAS (Iterative vs. Limit) ---
        // INTERIOR VERTICES

        /// <summary>
        /// Performs one relaxation (smoothing) step for an interior vertex:
        ///   p_relaxed = (1 - alpha) * pOld + alpha * (sumNeighbors / n)
        /// </summary>
        /// <param name="pOld">Current position of the vertex.</param>
        /// <param name="sumNeighbors">Sum of neighbor positions (not averaged).</param>
        /// <param name="n">Number of neighbors (valence).</param>
        /// <param name="alpha">Relaxation weight α to use.</param>
        /// <returns>Relaxed vertex position after one smoothing iteration.</returns>
        public static Point3D CalculateRelaxedInteriorPos(Point3D pOld, Point3D sumNeighbors, int n, double alpha)
        {
            if (n == 0) return pOld; // no neighbors -> nothing to do
            return pOld * (1.0 - alpha) + (sumNeighbors / n) * alpha; // convex combination
        }

        /// <summary>
        /// Computes the closed-form limit position for an interior vertex (as t -> infinity).
        /// Uses β derived from α for the corresponding valence:
        ///   p_limit = (1 - beta) * pOld + beta * avg(neighbors)
        /// </summary>
        /// <param name="pOld">Original vertex position.</param>
        /// <param name="sumNeighbors">Sum of neighbor positions.</param>
        /// <param name="n">Valence (number of neighbors).</param>
        /// <returns>Limit position of the vertex on the sqrt3 subdivision surface.</returns>
        public static Point3D CalculateLimitInteriorPos(Point3D pOld, Point3D sumNeighbors, int n)
        {
            if (n == 0) return pOld; // guard for isolated vertex
            double alpha = CalculateAlpha(n); // valence-dependent α
            double beta = CalculateLimitBeta(alpha); // compute β from α
            return pOld * (1.0 - beta) + (sumNeighbors / n) * beta; // limit convex combination
        }



        // BOUNDARY / CREASE (Sharp edges and mesh boundary)

        /// <summary>
        /// Smoothing mask for existing boundary vertices (Relaxation step).
        /// Weights: 4/27 * prev + 19/27 * curr + 4/27 * next.
        /// </summary>
        public static Point3D CalculateBoundarySmoothingPos(Point3D pPrev, Point3D pCurr, Point3D pNext)
        {
            return (pPrev * 4.0 + pCurr * 19.0 + pNext * 4.0) / 27.0;
        }

        /// <summary>
        /// Calculation for new vertices inserted on a boundary edge (Split step).
        /// </summary>
        /// <param name="pOuter">The boundary neighbor outside the current edge.</param>
        /// <param name="pNear">The vertex of the current edge closer to the new point.</param>
        /// <param name="pFar">The vertex of the current edge further from the new point.</param>
        public static Point3D CalculateBoundarySplitPos(Point3D pOuter, Point3D pNear, Point3D pFar)
        {
            return (pOuter * 1.0 + pNear * 16.0 + pFar * 10.0) / 27.0;
        }

        /// <summary>
        /// Limit mask for a boundary or crease vertex (used to compute the limit position).
        /// Weights: 1/6 * prev + 4/6 * curr + 1/6 * next.
        /// This yields the limit (steady-state) position along a boundary curve consistent with cubic tri-section.
        /// </summary>
        /// <param name="pPrev">Previous (boundary) neighbour.</param>
        /// <param name="pCurr">Current vertex position.</param>
        /// <param name="pNext">Next (boundary) neighbour.</param>
        /// <returns>Limit position for a boundary/crease vertex.</returns>
        public static Point3D CalculateBoundaryLimitPos(Point3D pPrev, Point3D pCurr, Point3D pNext)
        {
            return (pPrev + pCurr * 4.0 + pNext) / 6.0; // boundary limit convex combination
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