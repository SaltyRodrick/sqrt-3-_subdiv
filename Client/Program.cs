using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Framework;
using MeshBrowser.SlimDXRenderer;

namespace Client
{
    class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length == 0) return;

            ObjLoader loader = new ObjLoader();
            TriangleMesh mesh = loader.Execute(args[0]);
            List<TriangleMesh> meshSeq = new List<TriangleMesh>();

            // 1. Original Mesh
            // Poznámka: ColorizeByLaplacian je extension metoda z MeshAnalysis
            mesh.ColorizeByLaplacian();
            meshSeq.Add(mesh);

            // 2. Perform Uniform Subdivision (Multi-step wrapper)
            // ZMĚNA: Vytvoření instance "new UniformSubdivider()", metody již nejsou statické.
            UniformSubdivider uniformSubdivider = new UniformSubdivider();

            // Voláme pro 1 "dvojkrok" (iterace 1-to-9)
            TriangleMesh currDiv = uniformSubdivider.SubdivideMultiStep(mesh, 1);

            currDiv.ColorizeByLaplacian();
            meshSeq.Add(currDiv);

            // 3. Snap to Limit Surface (Smooth position)
            TriangleMesh snapped = currDiv.DeepCopy();

            // SnapSqrt3 je metoda přímo na TriangleMesh, to zůstává beze změny
            snapped.Points = snapped.SnapSqrt3();

            snapped.ColorizeByLaplacian();
            meshSeq.Add(snapped);

            // 4. Render
            Console.WriteLine($"Original Vertices: {mesh.Points.Length}");
            Console.WriteLine($"Final Vertices:    {currDiv.Points.Length}");

            SlimDXRenderer renderer = new SlimDXRenderer();
            renderer.ShowColorAttribute = true;
            renderer.ShowRenderWindow(meshSeq.ToArray());
        }
    }
}