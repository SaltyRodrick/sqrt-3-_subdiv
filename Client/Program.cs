using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using Framework;

namespace Client
{
    /// <summary>
    /// The main entry point for the subdivision application.
    /// It handles the initial console allocation, directory scanning, and model loading 
    /// before launching the main configuration GUI.
    /// </summary>
    static class Program
    {
        /// <summary>
        /// The main method.
        /// </summary>
        /// <param name="args">Command line arguments (optional list of .obj file paths).</param>
        [STAThread]
        static void Main(string[] args)
        {
            AllocConsole(); // Allocate a console window to display experiment results and logs

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Dictionary<string, TriangleMesh> loadedMeshes = new Dictionary<string, TriangleMesh>();
            ObjLoader loader = new ObjLoader();
            List<string> filesToLoad = new List<string>();

            string exeDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string modelsPath = Path.GetFullPath(Path.Combine(exeDirectory, @"..\Models"));

            if (!Directory.Exists(modelsPath))
            {
                string devPath = Path.GetFullPath(Path.Combine(exeDirectory, @"..\..\..\Models"));
                if (Directory.Exists(devPath))
                {
                    modelsPath = devPath;
                }
            }

            Console.WriteLine("=== Mesh Processing Client ===");
            Console.WriteLine($"Scanning directory: {modelsPath}");

            if (Directory.Exists(modelsPath))
            {
                string[] modelFiles = Directory.GetFiles(modelsPath, "*.obj");
                filesToLoad.AddRange(modelFiles);
                Console.WriteLine($"Found {modelFiles.Length} models in directory.");
            }
            else
            {
                Console.WriteLine($"[Warning] Models directory not found at: {modelsPath}");
            }

            // Add files from command line arguments (Drag & Drop support)
            if (args.Length > 0)
            {
                Console.WriteLine($"Adding {args.Length} files from command line arguments.");
                filesToLoad.AddRange(args);
            }

            if (filesToLoad.Count == 0)
            {
                Console.WriteLine("No input files found. Please ensure the 'Models' directory exists or drag & drop .obj files onto the exe.");
            }

            Console.WriteLine("Loading models...");
            foreach (var path in filesToLoad) // Model loading
            {
                try
                {
                    TriangleMesh mesh = loader.Execute(path);
                    string name = Path.GetFileName(path);

                    // Handle duplicate file names by appending a unique identifier
                    if (loadedMeshes.ContainsKey(name))
                        name = $"{name}_{Guid.NewGuid().ToString().Substring(0, 4)}";

                    loadedMeshes.Add(name, mesh);
                    Console.WriteLine($"Loaded: {name} (Tris: {mesh.triangles.Length})");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error loading {path}: {ex.Message}");
                }
            }

            if (loadedMeshes.Count == 0 && filesToLoad.Count > 0) // Stop if nothing loaded to prevent launching empty GUI
            {
                Console.WriteLine("Failed to load any valid meshes. Press Enter to exit.");
                Console.ReadLine();
                return;
            }

            // --- LAUNCH GUI ---
            Application.Run(new ConfigForm(loadedMeshes));
        }

        /// <summary>
        /// Allocates a standard console window for the calling process.
        /// </summary>
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool AllocConsole();
    }
}