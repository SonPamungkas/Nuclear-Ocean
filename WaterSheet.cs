using UnityEngine;
namespace NuclearOcean
{
    internal readonly struct WaterSheet
    {
        private const float SamePlaneM = 0.5f;
        private const float SameNormalDot = 0.99999f; 
        internal readonly Vector3 Point, Normal;
        internal WaterSheet(Vector3 point, Vector3 normal)
        {
            Point = point;
            Normal = normal;
        }
        internal float HeightAt(float x, float z) => Point.y - (Normal.x * (x - Point.x) + Normal.z * (z - Point.z)) / Normal.y;
        internal float Above(Vector3 p) => Vector3.Dot(p - Point, Normal);
        internal bool Matches(in WaterSheet other) =>
            Vector3.Dot(Normal, other.Normal) >= SameNormalDot && Mathf.Abs(Above(other.Point)) <= SamePlaneM;
    }
}