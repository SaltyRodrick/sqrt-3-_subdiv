using System;
using System.Collections.Generic;
using Framework;
using MeshBrowser.SlimDXRenderer;

namespace Client
{
    class Program2
    {
        [STAThread]
        // Přejmenováno na Main pro snadné spuštění (pokud toto je startup object)
        static void sMain(string[] args) 
        {
            if (args.Length == 0) return;

            ObjLoader loader = new ObjLoader();
            
            // ZMĚNA: Oprava indexu na args[0], aby to odpovídalo standardnímu spuštění "Program.exe model.obj"
            TriangleMesh mesh = loader.Execute(args[1]);

            List<TriangleMesh> meshSeq = new List<TriangleMesh>();

            // --- 1. ORIGINAL ---
            Console.WriteLine("Adding: Original mesh...");
            TriangleMesh meshOriginal = mesh.DeepCopy();
            meshOriginal.ColorizeByLaplacian();
            meshSeq.Add(meshOriginal);

            // ==========================================
            // MANUAL THRESHOLDS
            // ==========================================
            double thresholdEdge = 0.1;
            double thresholdCurvature = 0.08;
            double thresholdError = 0.05;
            // ==========================================

            // Instance subdivideru (stačí jedna pro všechna volání)
            AdaptiveSubdivider adaptiveSubdivider = new AdaptiveSubdivider();

            // --- 2. EDGE LENGTH ---
            Console.WriteLine($"Computing: Edge Length (Threshold: {thresholdEdge})...");
            // Volání přes instanci adaptiveSubdivider
            TriangleMesh meshEdge = adaptiveSubdivider.Subdivide(mesh, 0, thresholdEdge, 10);
            meshEdge.ColorizeByLaplacian();
            meshSeq.Add(meshEdge);

            // --- 3. CURVATURE ---
            Console.WriteLine($"Computing: Curvature (Threshold: {thresholdCurvature})...");
            TriangleMesh meshCurvature = adaptiveSubdivider.Subdivide(mesh, 1, thresholdCurvature, 10);
            meshCurvature.ColorizeByLaplacian();
            meshSeq.Add(meshCurvature);

            // --- 4. APPROXIMATION ERROR ---
            Console.WriteLine($"Computing: Approx. Error (Threshold: {thresholdError})...");
            TriangleMesh meshError = adaptiveSubdivider.Subdivide(mesh, 2, thresholdError, 10);
            meshError.ColorizeByLaplacian();
            meshSeq.Add(meshError);

            // --- RENDER ---
            Console.WriteLine("\n--- RESULTS (Vertex Count) ---");
            Console.WriteLine($"1. Original: {meshOriginal.Points.Length}"); // Property Points s velkým P
            Console.WriteLine($"2. Edge:     {meshEdge.Points.Length}");
            Console.WriteLine($"3. Curvature:{meshCurvature.Points.Length}");
            Console.WriteLine($"4. Error:    {meshError.Points.Length}");

            SlimDXRenderer renderer = new SlimDXRenderer();
            renderer.ShowColorAttribute = true;
            renderer.ShowRenderWindow(meshSeq.ToArray());
        }
    }
}