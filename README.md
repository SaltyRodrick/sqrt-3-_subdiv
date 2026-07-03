# $\sqrt{3}$ Subdivision of Triangle Meshes (C# / .NET)

A desktop application that implements Kobbelt's $\sqrt{3}$-subdivision scheme for 3D triangle meshes. Developed as a semester project for the KIV/ZPOS course, it provides a comprehensive tool for both uniform and adaptive mesh refinement, interactive visualization, and batch processing.

---

## ✨ Features

- Implementation of the $\sqrt{3}$-subdivision algorithm for triangular meshes.
- **Uniform Subdivision**: Global mesh refinement with precise visualization of topological steps (Split, Flip).
- **Adaptive Subdivision**: Localized refinement to optimize triangle count without losing detail.
- **Multiple Adaptive Criteria**:
  - Edge Length
  - Local Curvature (Discrete Laplacian)
  - Approximation Error (Distance to limit surface)
- **Boundary & Sharp Feature Handling**: Employs cubic B-spline masks to accurately subdivide open boundaries (holes) and sharp edges.
- **Interactive 3D Viewer**: Hardware-accelerated rendering utilizing the SlimDX library.
- **Batch Processing**: Automated testing suite for evaluating multiple models with detailed text reports.
- **I/O Support**: Reads and writes standard Wavefront `.obj` files.

---

## 📦 Installation

### Requirements
- **OS**: Windows 10
- **Framework**: .NET Framework (4.0 or newer)
- **Dependencies**: The provided `SlimDX.dll` must remain in the application directory.

### Setup
No installation is required. Simply extract the project archive:
1. Place your input 3D models (`.obj`) into the `Model/` folder located in the root directory.
2. Run `Client.exe` located inside the `Run/` directory.

---

## 🚀 Usage
Upon running the application, a console will initialize and load the `.obj` models, followed by the GUI window.

### Interactive Mode:
1. Select a loaded model from the **"Select Model"** dropdown.
2. Choose between **Uniform Subdivision** and **Adaptive Subdivision**.
3. Configure your parameters (Levels for Uniform, or Criteria & Threshold for Adaptive).
4. Click **Run Visualization** to open the 3D viewer.
   - *Viewer Controls*: Use `,` (comma) and `.` (dot) to navigate backward and forward through the subdivision steps.

### Batch Testing:
Click **Run Batch Test (All Experiments)** to automatically run subdivision experiments on all loaded models across various configurations.

---

## 🧠 Subdivision Parameters

### Uniform Mode
- **Levels (Double Steps)**: Number of iterations (1 level = 2 steps = triadic split).
- **Show Rotated Steps**: Visualizes the odd intermediate steps where the mesh grid is rotated by 30 degrees.
- **Show Split Step**: Visualizes the topology immediately after inserting centroids, before the Edge Flip.

### Adaptive Mode
- **Criteria 0 - Edge Length**: Subdivides triangles with edges exceeding the threshold.
- **Criteria 1 - Local Curvature**: Targets areas with high normal variation (sharp curves).
- **Criteria 2 - Approximation Error**: Targets areas where the discrete mesh deviates most from the smooth limit surface.
- **Threshold (%)**: Sensitivity of the criteria, calculated as a percentage of the model's bounding box diagonal.

---

## 📄 Output Format
All generated meshes and reports are saved automatically in the `output/` directory:
- `Uniform/` - Meshes generated manually via Uniform mode.
- `Adaptive/` - Meshes generated manually via Adaptive mode.
- `BatchExperiment/` - Contains the `Report.txt` summarizing triangle counts and geometric errors, along with the corresponding subdivided `.obj` models.

---

## ❗ Limitations
- **Memory Constraints**: Uniform subdivision grows the triangle count exponentially ($9^k$ per level). High levels may result in an `OutOfMemoryException`.
- **Boundary Artifacts**: Minor visual artifacts may appear on extreme boundary edges during deep adaptive subdivision due to constraints in B-spline evaluation.
- **Platform**: Currently limited to Windows due to SlimDX and .NET Framework dependencies.

---

## 👨‍💻 Author
**David Stuchl**

University of West Bohemia – Faculty of Applied Sciences (FAV), Department of Computer Science and Engineering (KIV)

Email: stuchld@students.zcu.cz  
Student ID: A25N0033P

---

## 📜 License
This project was created for educational purposes as part of the KIV/ZPOS (Zpracování polygonálních sítí) university course. Contact the author before redistributing or modifying for commercial use.
