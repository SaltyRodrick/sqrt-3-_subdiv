using System;
using System.Collections.Generic;
using System.Linq;

namespace Framework
{
    /// <summary>
    /// Implements the adaptive sqrt3 subdivision scheme for triangle meshes as described by Leif Kobbelt (2000)
    /// in the paper sqrt(3)-Subdivision.
    /// 
    /// This implementation performs locally adaptive refinement by strictly following a generation-based 
    /// state machine (1-to-3 split followed by edge flipping) to ensure mesh consistency without the need 
    /// for temporary gap-fixing. It utilizes multi-step smoothing rules to evaluate vertex positions 
    /// at arbitrary refinement levels.
    /// </summary>
    public class AdaptiveSubdivider : SubdividerBase
    {
        // --- CONSTANTS & HELPERS ---
        private const double SharpAlpha = 8.0 / 27.0; /// <summary> Relaxation coefficient for sharp/boundary vertices derived from cubic B-spline analysis.</summary>

                                                      /// <summary>
                                                      /// Computes the decay factor for multi-step smoothing as m -> infinity, gamma -> 0, and the point moves to the limit surface.
                                                      /// </summary>
                                                      /// <param name="alpha">The relaxation parameter α based on valence.</param>
                                                      /// <param name="m">The number of subdivision steps applied (current level - creation level).</param>
                                                      /// <returns>The weight of the original position for the m-th level.</returns>
        private static double CalculateGamma(double alpha, int m) => Math.Pow((2.0 / 3.0) - alpha, m);

        /// <summary>
        /// Interpolates a vertex position at a specific subdivision level 'm' using the closed-form multi-step rule 
        /// </summary>
        /// <param name="originalPos">The vertex position at the time of creation (P(0)).</param>
        /// <param name="limitPos">The precomputed limit position of the vertex (P(infinity)).</param>
        /// <param name="gamma">The decay factor calculated for the current level difference.</param>
        /// <returns>The interpolated position of the vertex.</returns>
        private static Point3D InterpolateMultiStepPos(Point3D originalPos, Point3D limitPos, double gamma) => originalPos * gamma + limitPos * (1.0 - gamma);

        /// <summary>
        /// Calculates the position of a new vertex inserted on a boundary/sharp edge during trisection as per the Cubic B-Spline reproduction in the article.
        /// </summary>
        /// <param name="pOuter">The 'previous' neighbour on the boundary.</param>
        /// <param name="pNear">The endpoint of the edge closer to the new vertex.</param>
        /// <param name="pFar">The endpoint of the edge farther from the new vertex.</param>
        /// <returns>The position for the new vertex.</returns>
        private static Point3D CalculateTrisectionSplitPos(Point3D pOuter, Point3D pNear, Point3D pFar) => (pOuter * 1.0 + pNear * 16.0 + pFar * 10.0) / 27.0;



        // --- INNER CLASSES ---

        /// <summary>
        /// Represents a vertex in the adaptive mesh hierarchy.
        /// Instead of updating positions iteratively, the position at any specific iteration is computed on-the-fly
        /// </summary>
        private class AdaptiveVertex
        {
            /// <summary>Position at the moment of insertion.</summary>
            public Point3D OriginalPos;
            /// <summary>Precalculated limit position.</summary>
            public Point3D LimitPos;
            /// <summary>Valence at the time of creation.</summary>
            public int Valence;
            /// <summary>The global iteration index when this vertex was added.</summary>
            public int CreationIter;
            /// <summary>Information whether the vertex lies on a boundary or sharp feature.</summary>
            public bool IsSharp;

            /// <summary>
            /// Constructor of the class.
            /// </summary>
            /// <param name="orig">Original position.</param>
            /// <param name="limit">Limit position.</param>
            /// <param name="valence">Vertex valence.</param>
            /// <param name="iter">Creation iteration.</param>
            /// <param name="isSharp">Is sharp/boundary?</param>
            public AdaptiveVertex(Point3D orig, Point3D limit, int valence, int iter, bool isSharp)
            {
                OriginalPos = orig; LimitPos = limit; Valence = valence; CreationIter = iter; IsSharp = isSharp;
            }

            /// <summary>
            /// Returns the position of this vertex as it would appear at 'currentIter'.
            /// </summary>
            /// <param name="currentIter">The target refinement level.</param>
            /// <returns>The evaluated 3D position.</returns>
            public Point3D GetPos(int currentIter)
            {
                int m = currentIter - CreationIter;

                if (m <= 0) return OriginalPos; // Vertex is newer than the current query level (shouldnt happen), return original state.

                double alpha = IsSharp ? SharpAlpha : SubdividerBase.CalculateAlpha(Valence); // Select alpha based on whether this is a sharp feature or interior vertex.
                return InterpolateMultiStepPos(OriginalPos, LimitPos, CalculateGamma(alpha, m));
            }
        }



        // --- DATA STRUCTURES ---

        /// <summary> List of all vertices (original + newly inserted).</summary>
        private List<AdaptiveVertex> adaptiveVertices;

        /// <summary> List of all triangles. 'Dead' triangles (removed by split/flip) are marked with -1 indices.</summary>
        private List<Triangle> adaptiveTriangles;

        /// <summary> 
        /// Tracks the refinement state (generation) of each triangle 
        /// Even = original orientation (needs 1-to-3 split), odd = split state (needs edge flip to complete the sqrt3 step).
        /// </summary>
        private List<int> adaptiveGeneration;

        /// <summary> Dynamic corner table for topology navigation.</summary>
        private List<int> adaptiveCornerOpposite;

        /// <summary> Set of edges marked as sharp features.</summary>
        private HashSet<long> adaptiveSharpEdges;

        /// <summary> Cache to ensure sharp edges are split consistently, since a sharp edge is shared by two triangles, the newly created verts must be stored to be reused by the other triangle.</summary>
        private Dictionary<long, int[]> boundarySplitMap;

        /// <summary> Map: Vertex Index -> One Incident Triangle Index, used to accelerate local topology queries (finding the 1-ring).</summary>
        private List<int> vertexIncidentTriangle;


        // --- PUBLIC CALL ---

        /// <summary>
        /// Performs adaptive subdivision on the input mesh.
        /// </summary>
        /// <param name="inputMesh">The base mesh to refine.</param>
        /// <param name="criteriaType">Refinement criteria: 0 = Edge Length, 1 = Local Curvature (Laplacian), 2 = Approx Error.</param>
        /// <param name="threshold">The threshold value for the selected criteria.</param>
        /// <param name="maxIterations">Maximum subdivision depth (prevents infinite loops).</param>
        /// <returns>A new TriangleMesh representing the adaptively refined surface.</returns>
        public TriangleMesh Subdivide(TriangleMesh inputMesh, int criteriaType, double threshold, int maxIterations)
        {
            Initialize(inputMesh);

            for (int iter = 0; iter < maxIterations; iter++) // Iterative refinement loop
            {
                HashSet<int> trianglesToSplit = new HashSet<int>(); // Find all triangles that violate the threshold criteria

                for (int i = 0; i < adaptiveTriangles.Count; i++)
                {
                    if (IsTriangleDead(i)) continue; // Skip removed triangles

                    bool shouldSplit = false;
                    switch (criteriaType)
                    {
                        case 0: shouldSplit = CheckEdgeLength(i, threshold, iter); break;
                        case 1: shouldSplit = CheckLaplacianLocal(i, threshold, iter); break;
                        case 2: shouldSplit = CheckApproximationErrorLocal(i, threshold, iter); break;
                    }

                    if (shouldSplit) trianglesToSplit.Add(i);
                }

                if (trianglesToSplit.Count == 0)
                    break; // No triangles need splitting, then the subdivision is done

                foreach (int triangleId in trianglesToSplit) // Recursively split marked triangles
                {
                    if (triangleId < adaptiveTriangles.Count && !IsTriangleDead(triangleId)) // Check if triangle is still valid (it might have been split as a side-effect of a neighbour)
                        RecursiveSubdivide(triangleId, iter);
                }
            }

            CleanupOddGenerations();
            return BuildResult(maxIterations);
        }

        /// <summary>
        /// Performs a final cleanup pass to flip edges of triangles remaining in an odd generation (split state).
        /// This step ensures that adjacent triangles within the same refinement level are flipped to improve aspect ratios,
        /// addressing cases where the recursive process might have terminated early due to end conditions.
        /// </summary>
        private void CleanupOddGenerations()
        {
            // Iterate repeatedly until no more flips can be performed (to handle cascading flips)
            bool flipPerformed = true;
            int safetyCounter = 0;
            int maxPasses = adaptiveTriangles.Count;

            while (flipPerformed && safetyCounter < maxPasses)
            {
                flipPerformed = false;
                safetyCounter++;

                for (int i = 0; i < adaptiveTriangles.Count; i++)
                {
                    if (IsTriangleDead(i)) continue;

                    int gen = adaptiveGeneration[i];
                    if (gen % 2 != 0) // Only odd gens
                    {
                        int edgeIndex = 2;
                        int oppCorner = GetOppositeCornerSafe(i * 3 + edgeIndex); // The 'original' edge is always opposite to the new center tip.

                        if (oppCorner != -1)
                        {
                            int neighborId = MeshAnalysis.GetTriangleId(oppCorner);

                            if (!IsTriangleDead(neighborId))
                            {
                                int neighborGen = adaptiveGeneration[neighborId];


                                if (neighborGen == gen) // Both must be same odd generation to flip safely
                                {
                                    Triangle t = adaptiveTriangles[i]; // Verify it's not a sharp edge
                                    if (!IsSharpEdge(t.V1, t.V2)) // Edge 2 is between V1 and V2
                                    {
                                        PerformEdgeFlip(i, neighborId);
                                        flipPerformed = true;
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }


        // --- INITIALIZATION & RECONSTRUCTION ---

        /// <summary>
        /// Initializes the internal adaptive data structures from the source mesh.
        /// </summary>
        /// <param name="mesh">The input mesh.</param>
        private void Initialize(TriangleMesh mesh)
        {
            mesh.EnsureTopology();
            int vCount = mesh.points.Length;

            adaptiveSharpEdges = mesh.GetSharpEdges() ?? new HashSet<long>();
            adaptiveVertices = new List<AdaptiveVertex>(vCount);
            vertexIncidentTriangle = new List<int>(vCount);

            for (int i = 0; i < vCount; i++) // Convert standard vertices to AdaptiveVertex
            {
                int valence = mesh.topology.VVIncidence(i).Length;
                if (valence == 0) valence = 6; // Fallback for isolated vertices

                bool isBoundary = mesh.topology.GetBoundaryNeighbours(i) != null;
                int[] sharpNeis = mesh.GetSharpEdgeNeighbours(i);
                bool isSharpVertex = isBoundary || (sharpNeis != null && sharpNeis.Length >= 2); // A vertex is treated as sharp if it is on a boundary or has >= 2 sharp incident edges
                adaptiveVertices.Add(new AdaptiveVertex(mesh.points[i], mesh.GetLimitPosition(i), valence, 0, isSharpVertex)); // We precompute the limit position immediately to allow Multi-step interpolation later

                vertexIncidentTriangle.Add(-1); // Initialize incidence map
            }

            adaptiveTriangles = new List<Triangle>(mesh.triangles);
            adaptiveGeneration = Enumerable.Repeat(0, mesh.triangles.Length).ToList(); // All start at Gen 0
            adaptiveCornerOpposite = new List<int>(mesh.topology.cornerOpposite);
            boundarySplitMap = new Dictionary<long, int[]>();

            for (int i = 0; i < adaptiveTriangles.Count; i++) // Fill incident triangle map
            {
                Triangle t = adaptiveTriangles[i];
                vertexIncidentTriangle[t.V1] = i;
                vertexIncidentTriangle[t.V2] = i;
                vertexIncidentTriangle[t.V3] = i;
            }
        }

        /// <summary>
        /// Reconstructs the final mesh geometry and topology from the adaptive structures.
        /// </summary>
        /// <param name="currentTotalIter">The final iteration count, used to project vertices to their correct smoothed positions.</param>
        /// <returns>The resulting triangle mesh.</returns>
        private TriangleMesh BuildResult(int currentTotalIter)
        {
            Point3D[] finalPoints = new Point3D[adaptiveVertices.Count];
            for (int i = 0; i < adaptiveVertices.Count; i++) // Compute final positions for all vertices
                finalPoints[i] = adaptiveVertices[i].GetPos(currentTotalIter); // Evaluates Eq. 8

            // Collect valid triangles and rebuild corner table
            List<Triangle> finalTriangles = new List<Triangle>();
            int[] mapOldToNewTriIndex = new int[adaptiveTriangles.Count];
            int validCount = 0;

            for (int i = 0; i < adaptiveTriangles.Count; i++)
            {
                if (!IsTriangleDead(i))
                {
                    finalTriangles.Add(adaptiveTriangles[i]);
                    mapOldToNewTriIndex[i] = validCount++;
                }
                else mapOldToNewTriIndex[i] = -1;
            }

            int totalCorners = validCount * 3;
            int[] finalCornerVertex = new int[totalCorners];
            int[] finalCornerOpposite = new int[totalCorners];

            for (int oldTriangleId = 0; oldTriangleId < adaptiveTriangles.Count; oldTriangleId++)
            {
                int newTriangleId = mapOldToNewTriIndex[oldTriangleId];
                if (newTriangleId == -1) continue;

                Triangle t = adaptiveTriangles[oldTriangleId];
                finalCornerVertex[newTriangleId * 3 + 0] = t.V1;
                finalCornerVertex[newTriangleId * 3 + 1] = t.V2;
                finalCornerVertex[newTriangleId * 3 + 2] = t.V3;

                for (int c = 0; c < 3; c++)
                {
                    // Map old opposite pointer to new index space
                    int oldOppPtr = GetOppositeCornerSafe(oldTriangleId * 3 + c);
                    int newOppPtr = -1;
                    if (oldOppPtr != -1)
                    {
                        int oldNeighbourT = MeshAnalysis.GetTriangleId(oldOppPtr);
                        int newNeighbourT = mapOldToNewTriIndex[oldNeighbourT];

                        if (newNeighbourT != -1)
                            newOppPtr = newNeighbourT * 3 + (oldOppPtr % 3);
                    }
                    finalCornerOpposite[newTriangleId * 3 + c] = newOppPtr;
                }
            }

            TriangleMesh result = new TriangleMesh();
            result.points = finalPoints;
            result.triangles = finalTriangles.ToArray();
            //result.topology = new CornerTable(finalCornerVertex, finalCornerOpposite, finalPoints.Length);
            result.SetSharpEdges(new HashSet<long>(adaptiveSharpEdges));
            return result;
        }



        // --- CORE SUBDIV LOGIC ---

        /// <summary>
        /// Implements a state machine based on the generation index 'gen'
        /// Automatically triggers recursive splits on neighbours to maintain mesh consistency.
        /// </summary>
        /// <param name="triangleId">Index of the triangle to subdivide.</param>
        /// <param name="currentGlobalIter">Current iteration.</param>
        private void RecursiveSubdivide(int triangleId, int currentGlobalIter)
        {
            if (IsTriangleDead(triangleId)) return;
            int gen = adaptiveGeneration[triangleId];

            if (gen % 2 == 0) // Even Generation (Standard 1-to-3 Split)
            {
                EnsureOddNeighboursSplit(triangleId, gen, currentGlobalIter);

                if (IsTriangleDead(triangleId)) return; // Triangle might have been invalidated by neighbour updates

                Triangle t = adaptiveTriangles[triangleId];
                Point3D p1 = adaptiveVertices[t.V1].GetPos(currentGlobalIter);
                Point3D p2 = adaptiveVertices[t.V2].GetPos(currentGlobalIter);
                Point3D p3 = adaptiveVertices[t.V3].GetPos(currentGlobalIter);

                // 1. Calculate geometric center (Insertion position)
                Point3D newVertex = GetCentroid(p1, p2, p3);
                Point3D neighborSum = p1 + p2 + p3; // Start with current corners
                int neighborCount = 3;

                for (int i = 0; i < 3; i++)
                {
                    int oppCorner = GetOppositeCornerSafe(triangleId * 3 + i);
                    if (oppCorner != -1)
                    {
                        int oppTriId = MeshAnalysis.GetTriangleId(oppCorner);
                        if (!IsTriangleDead(oppTriId))
                        {
                            // Check generation to decide how to get the "center" of the neighbor
                            int oppGen = adaptiveGeneration[oppTriId];
                            Triangle oppT = adaptiveTriangles[oppTriId];

                            Point3D neighborCenter;

                            // If neighbor is Odd, it is already split. Its V3 is the center vertex we need.
                            if (oppGen % 2 != 0)
                            {
                                neighborCenter = adaptiveVertices[oppT.V3].GetPos(currentGlobalIter);
                            }
                            else // If neighbor is Even, it is not split yet. We calculate where its center WOULD be.
                            {
                                Point3D op1 = adaptiveVertices[oppT.V1].GetPos(currentGlobalIter);
                                Point3D op2 = adaptiveVertices[oppT.V2].GetPos(currentGlobalIter);
                                Point3D op3 = adaptiveVertices[oppT.V3].GetPos(currentGlobalIter);
                                neighborCenter = GetCentroid(op1, op2, op3);
                            }

                            neighborSum += neighborCenter;
                            neighborCount++;
                        }
                    }
                }

                Point3D newLimitVertex = SubdividerBase.CalculateLimitInteriorPos(newVertex, neighborSum, neighborCount); // Apply the limit mask


                // 3. Register vertex and perform split
                int newVertexId = adaptiveVertices.Count;
                adaptiveVertices.Add(new AdaptiveVertex(newVertex, newLimitVertex, 6, currentGlobalIter, false));
                vertexIncidentTriangle.Add(-1);

                Perform1to3Split(triangleId, newVertexId, gen + 1);
            }
            else // Odd Generation (Edge Flip / Trisection)
            {
                // To complete the sqrt3 step, edge shared with its "mate" (the other odd triangle) must be flipped
                // Corner 2 always points to the newly inserted center vertex in the 1-to-3 split implementation
                int sharedCornerLocalId = 2;
                int oppCorner = GetOppositeCornerSafe(triangleId * 3 + sharedCornerLocalId);
                int triangleOppId = (oppCorner != -1) ? MeshAnalysis.GetTriangleId(oppCorner) : -1;

                // If mate is older (lower generation), it must be updated first.
                if (triangleOppId != -1 && !IsTriangleDead(triangleOppId) && adaptiveGeneration[triangleOppId] < gen)
                {
                    RecursiveSubdivide(triangleOppId, currentGlobalIter);
                    if (IsTriangleDead(triangleId)) return;

                    oppCorner = GetOppositeCornerSafe(triangleId * 3 + sharedCornerLocalId); // Refetch mate after potential updates
                    triangleOppId = (oppCorner != -1) ? MeshAnalysis.GetTriangleId(oppCorner) : -1;
                }

                Triangle t = adaptiveTriangles[triangleId];

                bool isSharp = (triangleOppId == -1) || IsSharpEdge(t.V1, t.V2);
                if (isSharp) // Flipping not allowed, trisection
                {
                    if ((gen + 1) % 4 == 0) // Only do this every 2nd odd step to approximate the uniform behavior (gen+1 % 4 == 0)
                        PerformSharpEdgeTrisection(triangleId, gen + 1, currentGlobalIter);
                    else
                        adaptiveGeneration[triangleId]++;
                }
                else if (triangleOppId != -1 && !IsTriangleDead(triangleOppId) && adaptiveGeneration[triangleOppId] == gen)
                {
                    PerformEdgeFlip(triangleId, triangleOppId);
                }
            }
        }

        /// <summary>
        /// Enforces the balancing condition (Before splitting an even-indexed triangle all older odd-indexed neighbours have to be split)
        /// </summary>
        /// <param name="triangleId">Current triangle index.</param>
        /// <param name="myGen">Current generation.</param>
        /// <param name="iter">Global iteration.</param>
        private void EnsureOddNeighboursSplit(int triangleId, int myGen, int iter)
        {
            for (int c = 0; c < 3; c++)
            {
                int oppCorner = GetOppositeCornerSafe(triangleId * 3 + c);
                if (oppCorner != -1)
                {
                    int neighbourId = MeshAnalysis.GetTriangleId(oppCorner);
                    if (!IsTriangleDead(neighbourId))
                    {
                        int nGen = adaptiveGeneration[neighbourId];
                        if (nGen % 2 != 0 && nGen < myGen) // If neighbour is odd and older (smaller gen), it blocks the split.
                        {
                            RecursiveSubdivide(neighbourId, iter);
                            if (IsTriangleDead(triangleId)) return; // Stop if trangle died
                        }
                    }
                }
            }
        }



        // --- TOPOLOGICAL OPERATIONS ---

        /// <summary>
        /// Adds a new triangle to the adaptive mesh lists.
        /// </summary>
        /// <param name="v1">Vertex 1 index.</param>
        /// <param name="v2">Vertex 2 index.</param>
        /// <param name="v3">Vertex 3 index.</param>
        /// <param name="gen">Generation index for the new triangle.</param>
        /// <returns>The index of the newly created triangle.</returns>
        private int AddTriangle(int v1, int v2, int v3, int gen)
        {
            int id = adaptiveTriangles.Count;
            adaptiveTriangles.Add(new Triangle(v1, v2, v3));
            adaptiveGeneration.Add(gen);
            adaptiveCornerOpposite.Add(-1); adaptiveCornerOpposite.Add(-1); adaptiveCornerOpposite.Add(-1);
            return id;
        }

        /// <summary>
        /// Performs the 1-to-3 split (Vertex Insertion).
        /// Replaces the triangle with 3 new triangles connecting old corners to the new center 'C'.
        /// </summary>
        /// <param name="triangleId">Index of the triangle to split.</param>
        /// <param name="newCenterVertexId">Index of the new center vertex.</param>
        /// <param name="newGen">The generation index for the child triangles.</param>
        private void Perform1to3Split(int triangleId, int newCenterVertexId, int newGen)
        {
            Triangle t = adaptiveTriangles[triangleId];
            int v0 = t.V1, v1 = t.V2, v2 = t.V3;

            int[] triangleIds = {
                AddTriangle(v1, v2, newCenterVertexId, newGen),
                AddTriangle(v2, v0, newCenterVertexId, newGen),
                AddTriangle(v0, v1, newCenterVertexId, newGen)
            };

            // Update vertex incidence map
            vertexIncidentTriangle[v1] = triangleIds[0];
            vertexIncidentTriangle[v2] = triangleIds[0];
            vertexIncidentTriangle[v0] = triangleIds[1];
            vertexIncidentTriangle[newCenterVertexId] = triangleIds[0];

            for (int i = 0; i < 3; i++) // Link the new triangles
            {
                Link(triangleIds[i], 0, triangleIds[(i + 1) % 3], 1); // Internal links (around the new vertex)
                LinkAndFixNeighbour(triangleIds[i], 2, GetOppositeCornerSafe(triangleId * 3 + i)); // External links (preserving adjacency to outside)
                // Corner 2 of new triangle corresponds to the original edge i
            }

            adaptiveTriangles[triangleId] = new Triangle(-1, -1, -1); // Mark original triangle as dead
        }

        /// <summary>
        /// Performs boundary or sharp edge trisection based on the Cubic B-Spline boundary rules.
        /// Instead of flipping, the restricted edge (v1-v2) is split into three segments (v1-A-B-v2).
        /// </summary>
        /// <param name="currTriangleId">Triangle index.</param>
        /// <param name="newGen">New generation.</param>
        /// <param name="iter">Current iteration.</param>
        private void PerformSharpEdgeTrisection(int currTriangleId, int newGen, int iter)
        {
            Triangle t = adaptiveTriangles[currTriangleId];
            int v1 = t.V1, v2 = t.V2, tip = t.V3;
            long edgeKey = CornerTable.GetEdgeKey(v1, v2);
            int v1Neighbour, v2Neighbour;

            if (boundarySplitMap.ContainsKey(edgeKey)) // Check whether edge has been already split by neighbour
            {
                int[] cached = boundarySplitMap[edgeKey];
                // Orientation
                v1Neighbour = (v1 < v2) ? cached[0] : cached[1];
                v2Neighbour = (v1 < v2) ? cached[1] : cached[0];
            }
            else
            {
                // New split required, calculate geometry for 2 new vertices
                int vertexMinId = Math.Min(v1, v2);
                int vertexMaxId = Math.Max(v1, v2);

                // Fetch positions
                Point3D pMin = adaptiveVertices[vertexMinId].GetPos(iter);
                Point3D pMax = adaptiveVertices[vertexMaxId].GetPos(iter);

                // Find the previous/next vertices along the sharp chain for B-spline mask
                int vOuterMin = FindOtherSharpNeighbour(vertexMinId, vertexMaxId);
                int vOuterMax = FindOtherSharpNeighbour(vertexMaxId, vertexMinId);
                Point3D pPrev = adaptiveVertices[vOuterMin].GetPos(iter);
                Point3D pNext = adaptiveVertices[vOuterMax].GetPos(iter);

                // Apply Cubic B-Spline Trisection Mask
                Point3D posA = CalculateTrisectionSplitPos(pPrev, pMin, pMax);
                Point3D posB = CalculateTrisectionSplitPos(pNext, pMax, pMin);

                // Compute limits for boundary continuity
                Point3D pMin_new = CalculateBoundarySmoothingPos(pPrev, pMin, pMax);
                Point3D pMax_new = CalculateBoundarySmoothingPos(pMin, pMax, pNext);

                // Register new vertices
                int vertexAId = adaptiveVertices.Count;
                adaptiveVertices.Add(new AdaptiveVertex(posA, CalculateBoundaryLimitPos(pMin_new, posA, posB), 4, iter, true));
                vertexIncidentTriangle.Add(-1);

                int vertexBId = adaptiveVertices.Count;
                adaptiveVertices.Add(new AdaptiveVertex(posB, CalculateBoundaryLimitPos(posA, posB, pMax_new), 4, iter, true));
                vertexIncidentTriangle.Add(-1);

                // Cache results and mark new edges as sharp
                boundarySplitMap[edgeKey] = new int[] { vertexAId, vertexBId };
                v1Neighbour = (v1 < v2) ? vertexAId : vertexBId;
                v2Neighbour = (v1 < v2) ? vertexBId : vertexAId;

                adaptiveSharpEdges.Add(CornerTable.GetEdgeKey(v1, vertexAId));
                adaptiveSharpEdges.Add(CornerTable.GetEdgeKey(vertexAId, vertexBId));
                adaptiveSharpEdges.Add(CornerTable.GetEdgeKey(vertexBId, v2));
            }

            // Replace original triangle with 3 new triangles forming a fan to the tip (v1-A-tip), (A-B-tip), (B-v2-tip)
            int triangle1 = AddTriangle(v1, v1Neighbour, tip, newGen);
            int triangle2 = AddTriangle(v1Neighbour, v2Neighbour, tip, newGen);
            int triangle3 = AddTriangle(v2Neighbour, v2, tip, newGen);

            // Update incident map
            vertexIncidentTriangle[v1] = triangle1;
            vertexIncidentTriangle[v1Neighbour] = triangle1;
            vertexIncidentTriangle[v2Neighbour] = triangle3;
            vertexIncidentTriangle[v2] = triangle3;
            vertexIncidentTriangle[tip] = triangle1;

            // Link internal and external edges
            Link(triangle1, 0, triangle2, 1);
            Link(triangle2, 0, triangle3, 1);
            LinkAndFixNeighbour(triangle1, 1, GetOppositeCornerSafe(currTriangleId * 3 + 1));
            LinkAndFixNeighbour(triangle3, 0, GetOppositeCornerSafe(currTriangleId * 3 + 0));

            adaptiveTriangles[currTriangleId] = new Triangle(-1, -1, -1); // Kill old triangle
        }

        /// <summary>
        /// Performs the edge flip operation for two adjacent "odd" triangles.
        /// </summary>
        /// <param name="triangleAId">First triangle.</param>
        /// <param name="triangleBId">Second triangle.</param>
        private void PerformEdgeFlip(int triangleAId, int triangleBId)
        {
            // V3 is the tip (new center) from the previous 1-to-3 split.
            int vertexA1 = adaptiveTriangles[triangleAId].V1;
            int vertexA2 = adaptiveTriangles[triangleAId].V2;
            int vertexA3Tip = adaptiveTriangles[triangleAId].V3;
            int vertexB3Tip = adaptiveTriangles[triangleBId].V3;

            // Get external neighbour pointers before modifying topology
            int oppCornerA1 = GetOppositeCornerSafe(triangleAId * 3 + 0);
            int oppCornerA2 = GetOppositeCornerSafe(triangleAId * 3 + 1);
            int oppCornerB1 = GetOppositeCornerSafe(triangleBId * 3 + 0);
            int oppCornerB2 = GetOppositeCornerSafe(triangleBId * 3 + 1);

            // Reconfigure triangles to connect the two Tips (flip diagonal)
            adaptiveTriangles[triangleAId] = new Triangle(vertexA3Tip, vertexB3Tip, vertexA2);
            adaptiveTriangles[triangleBId] = new Triangle(vertexB3Tip, vertexA3Tip, vertexA1);

            vertexIncidentTriangle[vertexA3Tip] = triangleAId;
            vertexIncidentTriangle[vertexB3Tip] = triangleAId;
            vertexIncidentTriangle[vertexA1] = triangleBId;
            vertexIncidentTriangle[vertexA2] = triangleAId;

            adaptiveGeneration[triangleAId]++;
            adaptiveGeneration[triangleBId]++;

            // Update connectivity
            LinkAndFixNeighbour(triangleAId, 0, oppCornerB2);
            LinkAndFixNeighbour(triangleAId, 1, oppCornerA1);
            Link(triangleAId, 2, triangleBId, 2); // The new shared edge between tips
            LinkAndFixNeighbour(triangleBId, 0, oppCornerA2);
            LinkAndFixNeighbour(triangleBId, 1, oppCornerB1);
        }



        // --- UTILITY METHODS ---

        /// <summary>
        /// Traverses the 1-ring neighbourhood of a vertex using the current (possibly modifying) topology.
        /// </summary>
        /// <param name="vertexId">The central vertex.</param>
        /// <param name="startTriangleId">A starting triangle incident to the vertex.</param>
        /// <returns>Enumerable of neighbour vertex indices.</returns>
        private IEnumerable<int> GetDynamicOneRing(int vertexId, int startTriangleId)
        {
            if (startTriangleId == -1 || IsTriangleDead(startTriangleId)) yield break;

            Triangle t = adaptiveTriangles[startTriangleId];
            int currTriangle = startTriangleId;
            int currCorner = (t.V1 == vertexId) ? 0 : (t.V2 == vertexId) ? 1 : 2;
            int swingStart = currTriangle * 3 + currCorner;

            int safetyCounter = 0;
            const int MAX_STEPS = 50;

            while (safetyCounter++ < MAX_STEPS) // CW swing to find boundary start
            {
                int prevCorner = MeshAnalysis.PrevCorner(currCorner);
                int oppCorner = GetOppositeCornerSafe(currTriangle * 3 + prevCorner);
                if (oppCorner == -1 || GetOppositeCornerSafe(oppCorner) != currTriangle * 3 + prevCorner) break; // Stop if boundary or topology mismatch

                int nextTriangle = MeshAnalysis.GetTriangleId(oppCorner);
                if (IsTriangleDead(nextTriangle)) break;

                currTriangle = nextTriangle;
                currCorner = oppCorner % 3;
                if (currTriangle * 3 + currCorner == swingStart) break; // Full loop
            }

            int fanStartTriangle = currTriangle;
            int fanStartCorner = currCorner;
            int prevOfStartCorner = MeshAnalysis.PrevCorner(fanStartCorner);
            int prevOppCorner = GetOppositeCornerSafe(fanStartTriangle * 3 + prevOfStartCorner);
            if ((prevOppCorner == -1) || (prevOppCorner != -1 && IsTriangleDead(prevOppCorner / 3)) || // If stopped at boundary, return the first boundary neighbour
                (prevOppCorner != -1 && GetOppositeCornerSafe(prevOppCorner) != fanStartTriangle * 3 + prevOfStartCorner))
                yield return GetVertexId(adaptiveTriangles[fanStartTriangle], prevOfStartCorner);

            safetyCounter = 0;
            do // Swing CCW to collect all neighbours
            {
                yield return GetVertexId(adaptiveTriangles[currTriangle], MeshAnalysis.NextCorner(currCorner));

                int oppPtr = GetOppositeCornerSafe(currTriangle * 3 + MeshAnalysis.NextCorner(currCorner));
                if (oppPtr == -1 || GetOppositeCornerSafe(oppPtr) != currTriangle * 3 + MeshAnalysis.NextCorner(currCorner)) break;

                int nextT = MeshAnalysis.GetTriangleId(oppPtr);
                if (IsTriangleDead(nextT)) break;

                currTriangle = nextT;
                currCorner = oppPtr % 3;
            } while (currTriangle * 3 + currCorner != fanStartTriangle * 3 + fanStartCorner && safetyCounter++ < MAX_STEPS);
        }

        /// <summary>
        /// Checks if a triangle needs splitting based on the local Laplacian curvature estimate.
        /// </summary>
        /// <param name="triangleId">Triangle index.</param>
        /// <param name="threshold">Curvature threshold.</param>
        /// <param name="currentIter">Current iteration.</param>
        /// <returns>True if refinement is needed.</returns>
        private bool CheckLaplacianLocal(int triangleId, double threshold, int currentIter)
        {
            Triangle t = adaptiveTriangles[triangleId];
            return CheckVertLaplace(t.V1, threshold, currentIter, triangleId) ||
                   CheckVertLaplace(t.V2, threshold, currentIter, triangleId) ||
                   CheckVertLaplace(t.V3, threshold, currentIter, triangleId);
        }

        /// <summary>
        /// Computes deviation of a vertex from the centroid of its neighbours.
        /// </summary>
        /// <param name="vertexId">Vertex index.</param>
        /// <param name="threshold">Threshold.</param>
        /// <param name="iter">Iteration.</param>
        /// <param name="contextTriangleId">Context triangle for topology search.</param>
        /// <returns>True if deviation > threshold.</returns>
        private bool CheckVertLaplace(int vertexId, double threshold, int iter, int contextTriangleId)
        {
            if (adaptiveVertices[vertexId].IsSharp) return false; // Sharp vertices have high Laplacian magnitude, would make the program run indifenitely

            Point3D sum = new Point3D(0, 0, 0);
            int count = 0;
            foreach (int neighbourVertexId in GetDynamicOneRing(vertexId, contextTriangleId))
            {
                if (neighbourVertexId >= 0 && neighbourVertexId < adaptiveVertices.Count)
                {
                    if (adaptiveVertices[neighbourVertexId].IsSharp) return false;
                    sum += adaptiveVertices[neighbourVertexId].GetPos(iter);
                    count++;
                }
            }
            return count > 0 && (((sum / count) - adaptiveVertices[vertexId].GetPos(iter)).Abs() > threshold);
        }

        /// <summary>
        /// Finds the next sharp vertex along a feature chain, excluding 'excludeVertex'.
        /// Used for boundary smoothing mask construction.
        /// </summary>
        /// <param name="startVertex">The vertex to search from.</param>
        /// <param name="excludeVertex">The direction to avoid.</param>
        /// <returns>The index of the other sharp neighbour.</returns>
        private int FindOtherSharpNeighbour(int startVertex, int excludeVertex)
        {
            int startTriangleId = vertexIncidentTriangle[startVertex];
            if (startTriangleId == -1 || IsTriangleDead(startTriangleId)) return startVertex;

            Triangle t = adaptiveTriangles[startTriangleId];
            int startCornerSubIndex = (t.V1 == startVertex) ? 0 : (t.V2 == startVertex) ? 1 : 2;
            int currTriangleId = startTriangleId;
            int currCorner = startCornerSubIndex;
            int startAbs = currTriangleId * 3 + currCorner;

            int safetyCounter = 0;
            const int MAX_STEPS = 50;

            // Search CCW
            do
            {
                int neighbourVertexId = GetVertexId(adaptiveTriangles[currTriangleId], MeshAnalysis.NextCorner(currCorner));
                if (neighbourVertexId != excludeVertex && IsSharpEdge(startVertex, neighbourVertexId)) return neighbourVertexId;

                int oppCorner = GetOppositeCornerSafe(currTriangleId * 3 + MeshAnalysis.PrevCorner(currCorner));
                if (oppCorner == -1) break;

                currTriangleId = MeshAnalysis.GetTriangleId(oppCorner);
                currCorner = oppCorner % 3;
            } while (currTriangleId * 3 + currCorner != startAbs && safetyCounter++ < MAX_STEPS);

            // Search CW
            currTriangleId = startTriangleId;
            currCorner = startCornerSubIndex;
            safetyCounter = 0;
            do
            {
                int neighbourVertexId = GetVertexId(adaptiveTriangles[currTriangleId], MeshAnalysis.PrevCorner(currCorner));
                if (neighbourVertexId != excludeVertex && IsSharpEdge(startVertex, neighbourVertexId)) return neighbourVertexId;

                int oppCorner = GetOppositeCornerSafe(currTriangleId * 3 + MeshAnalysis.NextCorner(currCorner));
                if (oppCorner == -1) break;
                currTriangleId = MeshAnalysis.GetTriangleId(oppCorner);
                currCorner = oppCorner % 3;
            } while (currTriangleId * 3 + currCorner != startAbs && safetyCounter++ < MAX_STEPS);

            return startVertex;
        }

        /// <summary>
        /// Checks if a triangle needs splitting based on approximation error (distance to limit surface).
        /// In his article, Kobbelt suggests a more sophisticated scheme to estimate the distance to limit position,
        /// this is implementation is a brutal simplification of the proposed method.
        /// </summary>
        /// <param name="triangleId">Triangle index.</param>
        /// <param name="threshold">Distance threshold.</param>
        /// <param name="currentIter">Iteration.</param>
        /// <returns>True if max vertex error > threshold.</returns>
        private bool CheckApproximationErrorLocal(int triangleId, double threshold, int currentIter)
        {
            Triangle t = adaptiveTriangles[triangleId];
            return DistToLimit(t.V1, currentIter) > threshold ||
                   DistToLimit(t.V2, currentIter) > threshold ||
                   DistToLimit(t.V3, currentIter) > threshold;
        }

        /// <summary>
        /// Computes Euclidean distance between current position and limit position.
        /// </summary>
        /// <param name="vertexId">Vertex index.</param>
        /// <param name="iter">The current subdivision iteration.</param>
        /// <returns>The Euclidean distance to the limit surface.</returns>
        private double DistToLimit(int vertexId, int iter) => adaptiveVertices[vertexId].GetPos(iter).DistanceTo(adaptiveVertices[vertexId].LimitPos);

        /// <summary>
        /// Checks if a triangle needs splitting based on maximum edge length.
        /// </summary>
        /// <param name="t">The triangle.</param>
        /// <param name="maxLen">Max allowed length.</param>
        /// <param name="iter">Iteration.</param>
        /// <returns>True if any edge > maxLen.</returns>
        private bool CheckEdgeLength(int triangleId, double maxLen, int iter)
        {
            Triangle t = adaptiveTriangles[triangleId];
            Point3D p1 = adaptiveVertices[t.V1].GetPos(iter);
            Point3D p2 = adaptiveVertices[t.V2].GetPos(iter);
            Point3D p3 = adaptiveVertices[t.V3].GetPos(iter);
            return p1.DistanceTo(p2) > maxLen ||
                   p2.DistanceTo(p3) > maxLen ||
                   p3.DistanceTo(p1) > maxLen;
        }

        /// <summary>
        /// Safe accessor for opposite corner array.
        /// </summary>
        /// <param name="cornerId">The global index of the corner.</param>
        /// <returns>The index of the opposite corner, or -1 if the index is out of bounds.</returns>
        private int GetOppositeCornerSafe(int cornerId) => (cornerId < 0 || cornerId >= adaptiveCornerOpposite.Count) ? -1 : adaptiveCornerOpposite[cornerId];

        /// <summary>
        /// Updates opposite corner pointers to link two corners (establishing adjacency).
        /// </summary>
        /// <param name="triangleId">The index of the current triangle.</param>
        /// <param name="cornerId">The local corner index (0, 1, or 2) within the current triangle.</param>
        /// <param name="neighbourOppCorner">The global index of the opposite corner in the neighbouring triangle (or -1).</param>
        private void LinkAndFixNeighbour(int triangleId, int cornerId, int neighbourOppCorner)
        {
            adaptiveCornerOpposite[triangleId * 3 + cornerId] = neighbourOppCorner;
            if (neighbourOppCorner != -1) adaptiveCornerOpposite[neighbourOppCorner] = triangleId * 3 + cornerId;
        }

        /// <summary>
        /// Directly links two internal corners, establishing a mutual connection between two specific triangles.
        /// </summary>
        /// <param name="triangleAId">The index of the first triangle.</param>
        /// <param name="localCorner1Id">The local corner index in the first triangle.</param>
        /// <param name="triangleBId">The index of the second triangle.</param>
        /// <param name="localCorner2Id">The local corner index in the second triangle.</param>
        private void Link(int triangleAId, int localCorner1Id, int triangleBId, int localCorner2Id)
        {
            adaptiveCornerOpposite[triangleAId * 3 + localCorner1Id] = triangleBId * 3 + localCorner2Id;
            adaptiveCornerOpposite[triangleBId * 3 + localCorner2Id] = triangleAId * 3 + localCorner1Id;
        }

        /// <summary>
        /// Returns true if the triangle has been removed (invalidated) during the subdivision process.
        /// </summary>
        /// <param name="triangleId">The index of the triangle to check.</param>
        /// <returns>True if the triangle is marked as dead; otherwise false.</returns>
        private bool IsTriangleDead(int triangleId) => adaptiveTriangles[triangleId].V1 == -1;

        /// <summary>
        /// Returns true if the edge between v1 and v2 is marked as a sharp feature.
        /// </summary>
        /// <param name="v1">The index of the first vertex.</param>
        /// <param name="v2">The index of the second vertex.</param>
        /// <returns>True if the edge is sharp; otherwise false.</returns>
        private bool IsSharpEdge(int v1, int v2) => adaptiveSharpEdges != null && adaptiveSharpEdges.Contains(CornerTable.GetEdgeKey(v1, v2));

        /// <summary>
        /// Helper to get the global vertex ID from a triangle by its local index (0, 1, or 2).
        /// </summary>
        /// <param name="t">The triangle structure.</param>
        /// <param name="localVertexId">The local index of the vertex (0, 1, or 2).</param>
        /// <returns>The global index of the vertex.</returns>
        private int GetVertexId(Triangle t, int localVertexId) => localVertexId == 0 ? t.V1 : (localVertexId == 1 ? t.V2 : t.V3);
    }
}