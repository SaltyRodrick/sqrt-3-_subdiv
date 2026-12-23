using System;
using System.Drawing;
using Framework;

namespace OpenGLRenderer
{
    /// <summary>
    /// Facade for displaying a sequence of <see cref="TriangleMesh"/> instances
    /// in the custom OpenGL 3.3 Core viewer window.
    /// </summary>
    public sealed class OpenGLMeshRenderer : IDisposable
    {
        public Color BackgroundColor { get; set; } = Color.FromArgb(36, 41, 51);
        public string WindowTitle { get; set; } = "Sqrt(3) Subdivision — OpenGL Viewer";

        public void ShowRenderWindow(TriangleMesh[] meshes, string[] stepLabels = null)
        {
            if (meshes == null || meshes.Length == 0)
                throw new ArgumentException("At least one mesh must be provided for visualization.", nameof(meshes));

            using (var viewer = new OpenGLViewerForm(
                meshes,
                stepLabels,
                BackgroundColor,
                WindowTitle))
            {
                viewer.ShowDialog();
            }
        }

        public void Dispose()
        {
            // All GPU resources are scoped to and disposed by OpenGLViewerForm.
        }
    }
}
