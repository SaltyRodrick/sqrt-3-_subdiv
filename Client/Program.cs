using System;
using System.Collections.Generic;
using Framework;
using MeshBrowser.SlimDXRenderer;

namespace Client
{
    class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length < 6)
            {
                Console.WriteLine("Not enough arguments. Please provide paths to at least 6 obj files.");
                return;
            }

            ObjLoader loader = new ObjLoader();

            TriangleMesh lion1 = loader.Execute(args[0]);
            TriangleMesh lion2 = loader.Execute(args[1]);
            TriangleMesh elliptical = loader.Execute(args[2]);
            TriangleMesh hyperbolical = loader.Execute(args[3]);
            TriangleMesh parabolic = loader.Execute(args[4]);
            TriangleMesh sphere1 = loader.Execute(args[5]);

            TriangleMesh currMesh = sphere1;

            //TestUniform(currMesh, 2);
            TestAdaptive(currMesh);
        }

        private static void TestUniform(TriangleMesh inputMesh, int iterations)
        {
            Console.WriteLine("--- Running UNIFORM Subdivision Test ---");
            List<TriangleMesh> meshSeq = new List<TriangleMesh>();

            TriangleMesh meshOriginal = inputMesh.DeepCopy();
            meshOriginal.ColorizeByLaplacian();
            meshSeq.Add(meshOriginal);

            UniformSubdivider uniformSubdivider = new UniformSubdivider();
            Console.WriteLine("Subdividing...");
            TriangleMesh currDiv = uniformSubdivider.SubdivideMultiStep(meshOriginal, iterations);

            currDiv.ColorizeByLaplacian();
            meshSeq.Add(currDiv);

            Console.WriteLine("Snapping to limit surface...");
            TriangleMesh snapped = currDiv.DeepCopy();
            snapped.SnapSqrt3();

            snapped.ColorizeByLaplacian();
            meshSeq.Add(snapped);

            Console.WriteLine($"Original Vertices: {meshOriginal.Points.Length}");
            Console.WriteLine($"Final Vertices:    {currDiv.Points.Length}");

            ShowVisualizer(meshSeq);
        }

        private static void TestAdaptive(TriangleMesh inputMesh, double thresholdEdge = 0.1, double thresholdCurvature = 0.08, double thresholdError = 0.05, int maxIterations = 10)
        {
            Console.WriteLine("--- Running ADAPTIVE Subdivision Test ---");
            List<TriangleMesh> meshSeq = new List<TriangleMesh>();

            TriangleMesh meshOriginal = inputMesh.DeepCopy();
            meshOriginal.ColorizeByLaplacian();
            meshSeq.Add(meshOriginal);

            AdaptiveSubdivider adaptiveSubdivider = new AdaptiveSubdivider();

            Console.WriteLine($"Computing: Edge Length (Threshold: {thresholdEdge})...");
            TriangleMesh meshEdge = adaptiveSubdivider.Subdivide(inputMesh, 0, thresholdEdge, maxIterations);
            meshEdge.ColorizeByLaplacian();
            meshSeq.Add(meshEdge);

            Console.WriteLine($"Computing: Curvature (Threshold: {thresholdCurvature})...");
            TriangleMesh meshCurvature = adaptiveSubdivider.Subdivide(inputMesh, 1, thresholdCurvature, maxIterations);
            meshCurvature.ColorizeByLaplacian();
            meshSeq.Add(meshCurvature);

            Console.WriteLine($"Computing: Approx. Error (Threshold: {thresholdError})...");
            TriangleMesh meshError = adaptiveSubdivider.Subdivide(inputMesh, 2, thresholdError, maxIterations);
            meshError.ColorizeByLaplacian();
            meshSeq.Add(meshError);

            Console.WriteLine("\n--- RESULTS (Vertex Count) ---");
            Console.WriteLine($"1. Original:  {meshOriginal.Points.Length}");
            Console.WriteLine($"2. Edge:      {meshEdge.Points.Length}");
            Console.WriteLine($"3. Curvature: {meshCurvature.Points.Length}");
            Console.WriteLine($"4. Error:     {meshError.Points.Length}");

            ShowVisualizer(meshSeq);
        }

        private static void ShowVisualizer(List<TriangleMesh> meshes)
        {
            SlimDXRenderer renderer = new SlimDXRenderer();
            renderer.ShowColorAttribute = true;
            renderer.ShowRenderWindow(meshes.ToArray());
        }
    }
}