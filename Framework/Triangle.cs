using System;

namespace Framework
{
    /// <summary>
    /// Represents a triangular mesh face defined by three vertex indices.
    /// </summary>
    public struct Triangle
    {
        // --- FIELDS ---

        /// <summary>Index of the first vertex.</summary>
        public int V1;

        /// <summary>Index of the second vertex.</summary>
        public int V2;

        /// <summary>Index of the third vertex.</summary>
        public int V3;

        // --- CONSTRUCTORS ---

        /// <summary>
        /// Initializes a new <see cref="Triangle"/> from three vertex indices.
        /// </summary>
        /// <param name="v1">First vertex index.</param>
        /// <param name="v2">Second vertex index.</param>
        /// <param name="v3">Third vertex index.</param>
        public Triangle(int v1, int v2, int v3)
        {
            V1 = v1;
            V2 = v2;
            V3 = v3;
        }

        // --- PROPERTIES & INDEXER ---

        /// <summary>
        /// Returns a newly allocated 3-element array containing the triangle's vertex indices.
        /// </summary>
        public int[] Points
        {
            get { return new int[3] { V1, V2, V3 }; }
        }

        /// <summary>
        /// Gets or sets a vertex index by local corner slot (0..2).
        /// </summary>
        /// <param name="index">Corner slot index in range 0..2.</param>
        /// <returns>The vertex index at the specified corner.</returns>
        public int this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return V1;
                    case 1: return V2;
                    case 2: return V3;
                    default: throw new Exception("Index out of range. Triangle has only three vertices.");
                }
            }
            set
            {
                switch (index)
                {
                    case 0: V1 = value; break;
                    case 1: V2 = value; break;
                    case 2: V3 = value; break;
                    default: throw new Exception("Index out of range. Triangle has only three vertices.");
                }
            }
        }

        // --- OBJECT OVERRIDES ---

        /// <summary>
        /// Returns a formatted string listing the three vertex indices.
        /// </summary>
        public override string ToString()
        {
            return String.Format("Triangle: [{0}, {1}, {2}]", V1, V2, V3);
        }

        /// <summary>
        /// Determines whether the specified object is a <see cref="Triangle"/> containing the same vertex set.
        /// </summary>
        /// <param name="obj">Object to compare against.</param>
        /// <returns>True if both triangles reference the same three vertices; otherwise false.</returns>
        public override bool Equals(object obj)
        {
            if (obj is Triangle t)
            {
                if (((this.V1 == t.V1) || (this.V1 == t.V2) || (this.V1 == t.V3)) &&
                    ((this.V2 == t.V1) || (this.V2 == t.V2) || (this.V2 == t.V3)) &&
                    ((this.V3 == t.V1) || (this.V3 == t.V2) || (this.V3 == t.V3)))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Returns a hash code derived from the three vertex indices.
        /// </summary>
        public override int GetHashCode()
        {
            return (this.V1 * 1000 ^ this.V2 * 100 ^ this.V3);
        }
    }
}
