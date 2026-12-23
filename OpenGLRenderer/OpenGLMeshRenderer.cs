using System;
using System.Drawing;
using Framework;

namespace OpenGLRenderer
{
    /// <summary>
    /// Entry point for displaying a <see cref="TriangleMesh"/> sequence in the OpenGL viewer window.
    /// </summary>
    public sealed class OpenGLMeshRenderer : IDisposable
    {
        // --- PROPERTIES ---

        public Color BackgroundColor { get; set; } = Color.FromArgb(36, 41, 51);
        public string WindowTitle { get; set; } = "Sqrt(3) Subdivision — OpenGL Viewer";

        // --- PUBLIC API ---

        /// <summary>Opens the modal viewer window for the provided mesh sequence.</summary>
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

        /// <summary>Opens the modal side-by-side comparison viewer window with synchronized cameras.</summary>
        public void ShowComparisonWindow(
            TriangleMesh[] leftMeshes,
            string[] leftLabels,
            string leftTitle,
            TriangleMesh[] rightMeshes,
            string[] rightLabels,
            string rightTitle,
            string comparisonSummary = null,
            int initialStepIndex = 0)
        {
            if (leftMeshes == null || leftMeshes.Length == 0)
                throw new ArgumentException("At least one left mesh must be provided for comparison.", nameof(leftMeshes));
            if (rightMeshes == null || rightMeshes.Length == 0)
                throw new ArgumentException("At least one right mesh must be provided for comparison.", nameof(rightMeshes));

            using (var viewer = new ComparisonViewerForm(
                leftMeshes,
                leftLabels,
                leftTitle,
                rightMeshes,
                rightLabels,
                rightTitle,
                comparisonSummary,
                initialStepIndex,
                BackgroundColor,
                WindowTitle))
            {
                viewer.ShowDialog();
            }
        }

        public void Dispose()
        {
        }
    }
}
