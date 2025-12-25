using System;

namespace Framework
{
    public abstract class SubdividerBase
    {
        // --- MATEMATIKA (STATICKÁ) ---

        public static double CalculateAlpha(int n)
        {
            if (n < 2) return 0;
            return (4.0 - 2.0 * Math.Cos(2.0 * Math.PI / n)) / 9.0;
        }

        // --- POMOCNÉ METODY PRO GEOMETRII ---

        protected Point3D GetCentroid(Point3D p1, Point3D p2, Point3D p3)
        {
            return (p1 + p2 + p3) / 3.0;
        }

        protected ColorRGBA GetAverageColor(ColorRGBA c1, ColorRGBA c2, ColorRGBA c3)
        {
            return new ColorRGBA(
                (c1.RedF + c2.RedF + c3.RedF) / 3.0f,
                (c1.GreenF + c2.GreenF + c3.GreenF) / 3.0f,
                (c1.BlueF + c2.BlueF + c3.BlueF) / 3.0f,
                (c1.AlphaF + c2.AlphaF + c3.AlphaF) / 3.0f
            );
        }

        protected Point3D CalculateRelaxedInteriorPos(Point3D pOld, Point3D sumNeighbors, int n)
        {
            if (n == 0) return pOld;
            double alpha = CalculateAlpha(n);
            return pOld * (1.0 - alpha) + (sumNeighbors / n) * alpha;
        }

        protected Point3D CalculateBoundarySmoothingPos(Point3D pPrev, Point3D pCurr, Point3D pNext)
        {
            return (pPrev * 4.0 + pCurr * 19.0 + pNext * 4.0) / 27.0;
        }

        protected Point3D CalculateBoundaryLimitPos(Point3D pPrev, Point3D pCurr, Point3D pNext)
        {
            return (pPrev + pCurr * 4.0 + pNext) / 6.0;
        }
    }
}