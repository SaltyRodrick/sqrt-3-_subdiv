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
            ObjLoader loader = new ObjLoader();
            TriangleMesh mesh = loader.Execute(args[0]);
            List<TriangleMesh> meshSeq = new List<TriangleMesh>();

            meshSeq.Add(mesh);
            mesh.initDataStructureCT();
            meshSeq.Add(mesh.Sqrt3());
                       
            SlimDXRenderer renderer = new SlimDXRenderer();
            renderer.ShowRenderWindow(meshSeq.ToArray());
            //renderer.ShowRenderWindow(new TriangleMesh[] { mesh });
        }
    }
}
