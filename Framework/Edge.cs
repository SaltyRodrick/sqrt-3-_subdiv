using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Framework
{
    public class Edge
    {
        public int firstVertexId;
        public int secondVertexId;



        public Edge(int firstVertexId, int secondVertexId)
        {
            this.firstVertexId = firstVertexId;
            this.secondVertexId = secondVertexId;
        }

        public override bool Equals(object other)
        {
            if (other is Edge edge)
            {
                return (this.firstVertexId == edge.firstVertexId && this.secondVertexId == edge.secondVertexId);
            }

            return false;
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 23 + firstVertexId.GetHashCode();
                hash = hash * 23 + secondVertexId.GetHashCode();
                return hash;
            }
        }
    }
}