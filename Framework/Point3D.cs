using System;

namespace Framework
{
    /// <summary>
    /// Represents a 3D point or vector in double precision with standard vector algebra operators.
    /// </summary>
    public struct Point3D
    {
        // --- CONSTANTS & FIELDS ---

        /// <summary>Tolerance threshold used for floating-point coordinate comparisons.</summary>
        public const double EPSILON = double.Epsilon * 3;

        /// <summary>X coordinate.</summary>
        public double X;

        /// <summary>Y coordinate.</summary>
        public double Y;

        /// <summary>Z coordinate.</summary>
        public double Z;

        // --- INDEXER ---

        /// <summary>
        /// Gets or sets a coordinate component by dimension index (0 = X, 1 = Y, 2 = Z).
        /// </summary>
        /// <param name="index">Coordinate index in range 0..2.</param>
        /// <returns>The coordinate value at the specified index.</returns>
        public double this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return X;
                    case 1: return Y;
                    case 2: return Z;
                    default: throw new IndexOutOfRangeException(this.GetType().FullName + ": Dimension exceeded.");
                }
            }
            set
            {
                switch (index)
                {
                    case 0: X = value; break;
                    case 1: Y = value; break;
                    case 2: Z = value; break;
                    default: throw new IndexOutOfRangeException(this.GetType().FullName + ": Dimension exceeded.");
                }
            }
        }

        // --- CONSTRUCTORS ---

        /// <summary>
        /// Initializes a new <see cref="Point3D"/> from explicit coordinates.
        /// </summary>
        /// <param name="x">X coordinate.</param>
        /// <param name="y">Y coordinate.</param>
        /// <param name="z">Z coordinate.</param>
        public Point3D(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary>
        /// Initializes a new <see cref="Point3D"/> from an array of at least three coordinates.
        /// </summary>
        /// <param name="position">Coordinate array containing at least X, Y, and Z.</param>
        public Point3D(params double[] position)
        {
            if (position.Length < 3)
            {
                throw new Exception("Less than three parameters passed to Point3D constructor");
            }
            else
            {
                X = position[0];
                Y = position[1];
                Z = position[2];
            }
        }

        // --- OBJECT OVERRIDES ---

        /// <summary>
        /// Returns a formatted string representation of the point coordinates.
        /// </summary>
        public override string ToString()
        {
            return "Point3D: [" + X + "; " + Y + "; " + Z + "]";
        }

        /// <summary>
        /// Compares two objects for approximate coordinate equality within <see cref="EPSILON"/>.
        /// </summary>
        /// <param name="a">First object.</param>
        /// <param name="b">Second object.</param>
        /// <returns>True if both objects are <see cref="Point3D"/> instances with matching coordinates.</returns>
        public static new bool Equals(object a, object b)
        {
            if (a.GetType() != typeof(Point3D) || b.GetType() != typeof(Point3D))
                return false;

            return Math.Abs(((Point3D)a).X - ((Point3D)b).X) <= Point3D.EPSILON
                && Math.Abs(((Point3D)a).Y - ((Point3D)b).Y) <= Point3D.EPSILON
                && Math.Abs(((Point3D)a).Z - ((Point3D)b).Z) <= Point3D.EPSILON;
        }

        /// <summary>
        /// Determines whether the specified object is equal to this point.
        /// </summary>
        /// <param name="obj">Object to compare against.</param>
        /// <returns>True if equal within <see cref="EPSILON"/>; otherwise false.</returns>
        public override bool Equals(object obj)
        {
            return Point3D.Equals(this, obj);
        }

        /// <summary>
        /// Returns a hash code combining all three coordinates.
        /// </summary>
        public override int GetHashCode()
        {
            return this.X.GetHashCode() ^ this.Y.GetHashCode() ^ this.Z.GetHashCode();
        }

        // --- OPERATORS ---

        /// <summary>
        /// Equality operator comparing two points within <see cref="EPSILON"/>.
        /// </summary>
        public static bool operator ==(Point3D a, Point3D b)
        {
            return Point3D.Equals(a, b);
        }

        /// <summary>
        /// Inequality operator comparing two points.
        /// </summary>
        public static bool operator !=(Point3D a, Point3D b)
        {
            return !(a == b);
        }

        /// <summary>
        /// Component-wise addition of two points/vectors.
        /// </summary>
        public static Point3D operator +(Point3D a, Point3D b)
        {
            return new Point3D(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        }

        /// <summary>
        /// Component-wise subtraction of two points/vectors.
        /// </summary>
        public static Point3D operator -(Point3D a, Point3D b)
        {
            return new Point3D(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        }

        /// <summary>
        /// Unary negation of a vector.
        /// </summary>
        public static Point3D operator -(Point3D p)
        {
            return new Point3D(-p.X, -p.Y, -p.Z);
        }

        /// <summary>
        /// Multiplies a vector by a scalar.
        /// </summary>
        public static Point3D operator *(Point3D p, double m)
        {
            return new Point3D(p.X * m, p.Y * m, p.Z * m);
        }

        /// <summary>
        /// Multiplies a scalar by a vector.
        /// </summary>
        public static Point3D operator *(double m, Point3D p)
        {
            return new Point3D(p.X * m, p.Y * m, p.Z * m);
        }

        /// <summary>
        /// Divides a vector by a scalar.
        /// </summary>
        public static Point3D operator /(Point3D p, double m)
        {
            return new Point3D(p.X / m, p.Y / m, p.Z / m);
        }

        // --- VECTOR OPERATIONS ---

        /// <summary>
        /// Computes the Euclidean norm (length) of this vector.
        /// </summary>
        /// <returns>The vector magnitude.</returns>
        public double Abs()
        {
            return Math.Sqrt(X * X + Y * Y + Z * Z);
        }

        /// <summary>
        /// Returns the Euclidean distance between this point and another point.
        /// </summary>
        /// <param name="p">Target point.</param>
        /// <returns>Euclidean distance between the two points.</returns>
        public double DistanceTo(Point3D p)
        {
            return Math.Sqrt((p.X - this.X) * (p.X - this.X) + (p.Y - this.Y) * (p.Y - this.Y) + (p.Z - this.Z) * (p.Z - this.Z));
        }

        /// <summary>
        /// Returns the squared Euclidean distance between this point and another point.
        /// </summary>
        /// <param name="p">Target point.</param>
        /// <returns>Squared Euclidean distance.</returns>
        public double SquareDistanceTo(Point3D p)
        {
            return (p.X - this.X) * (p.X - this.X) + (p.Y - this.Y) * (p.Y - this.Y) + (p.Z - this.Z) * (p.Z - this.Z);
        }

        /// <summary>
        /// Computes the dot product of this vector and another vector.
        /// </summary>
        /// <param name="arg">Second operand vector.</param>
        /// <returns>Scalar dot product.</returns>
        public double DotProduct(Point3D arg)
        {
            return this.X * arg.X + this.Y * arg.Y + this.Z * arg.Z;
        }

        /// <summary>
        /// Computes the cross product of this vector and another vector.
        /// </summary>
        /// <param name="arg">Second operand vector.</param>
        /// <returns>Vector perpendicular to both operands.</returns>
        public Point3D CrossProduct(Point3D arg)
        {
            return new Point3D(
                this.Y * arg.Z - this.Z * arg.Y,
                this.Z * arg.X - this.X * arg.Z,
                this.X * arg.Y - this.Y * arg.X);
        }

        /// <summary>
        /// Legacy alias for <see cref="DotProduct(Point3D)"/>.
        /// </summary>
        /// <param name="arg">Second operand vector.</param>
        /// <returns>Scalar dot product.</returns>
        public double dotProduct(Point3D arg)
        {
            return this.X * arg.X + this.Y * arg.Y + this.Z * arg.Z;
        }
    }
}
