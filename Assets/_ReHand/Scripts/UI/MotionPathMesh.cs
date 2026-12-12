using System.Collections.Generic;
using UnityEngine;

namespace ReHand.UI
{
    /// <summary>
    /// Shared helpers for showing a recorded hand path (MotionTrack): speed per sample, the speed colours
    /// (blue = slow and calm ... red = fast) and a thin tube mesh with those colours per vertex.
    /// Used by MotionReplayView (in the headset) and MotionExporter (3D file).
    /// </summary>
    public static class MotionPathMesh
    {
        /// <summary>Speed (m/s) where each colour is reached.</summary>
        public static readonly float[] SpeedStops = { 0f, 0.10f, 0.25f, 0.45f };

        public static readonly Color[] StopColors =
        {
            new Color(0.25f, 0.55f, 1.00f), // slow
            new Color(0.30f, 0.85f, 0.45f),
            new Color(1.00f, 0.82f, 0.25f),
            new Color(1.00f, 0.32f, 0.25f), // fast
        };

        public static Color SpeedColor(float speed)
        {
            for (int i = 1; i < SpeedStops.Length; i++)
                if (speed < SpeedStops[i])
                    return Color.Lerp(StopColors[i - 1], StopColors[i], Mathf.InverseLerp(SpeedStops[i - 1], SpeedStops[i], speed));
            return StopColors[StopColors.Length - 1];
        }

        /// <summary>0 = slow ... 3 = fast (for the 3D file's materials).</summary>
        public static int SpeedBand(float speed)
        {
            int band = 0;
            for (int i = 1; i < SpeedStops.Length; i++) if (speed >= (SpeedStops[i - 1] + SpeedStops[i]) * 0.5f) band = i;
            return band;
        }

        /// <summary>
        /// Drops samples that did not move (hand resting) and returns points + smoothed speeds (m/s).
        /// </summary>
        public static void Prepare(List<float> times, List<Vector3> positions, List<Vector3> points, List<float> speeds, List<float> pointTimes = null)
        {
            points.Clear(); speeds.Clear(); pointTimes?.Clear();
            int n = positions.Count;
            if (n == 0) return;
            var raw = new float[n];
            for (int i = 0; i < n; i++)
            {
                int a = Mathf.Max(0, i - 1), b = Mathf.Min(n - 1, i + 1);
                float dt = times[b] - times[a];
                raw[i] = dt > 0.0001f ? Vector3.Distance(positions[a], positions[b]) / dt : 0f;
            }
            for (int i = 0; i < n; i++)
            {
                // Small moving average, so tracking jitter does not paint red spots.
                float s = 0f; int c = 0;
                for (int k = Mathf.Max(0, i - 2); k <= Mathf.Min(n - 1, i + 2); k++) { s += raw[k]; c++; }
                if (points.Count > 0 && i < n - 1 && Vector3.Distance(points[points.Count - 1], positions[i]) < 0.002f) continue;
                points.Add(positions[i]);
                speeds.Add(s / c);
                pointTimes?.Add(times[i]);
            }
        }

        /// <summary>Tube along the points (parallel-transport frames), vertex colours from the speeds.</summary>
        public static Mesh BuildTube(List<Vector3> points, List<float> speeds, float radius, int sides = 8)
        {
            var mesh = new Mesh { name = "MotionPath" };
            int n = points.Count;
            if (n < 2) return mesh;
            var verts = new List<Vector3>(n * sides);
            var cols = new List<Color>(n * sides);
            var tris = new List<int>((n - 1) * sides * 6);

            Vector3 prevNormal = Vector3.zero;
            for (int i = 0; i < n; i++)
            {
                Vector3 t = points[Mathf.Min(n - 1, i + 1)] - points[Mathf.Max(0, i - 1)];
                t = t.sqrMagnitude > 1e-10f ? t.normalized : Vector3.forward;
                Vector3 normal = i == 0
                    ? Vector3.Cross(t, Mathf.Abs(Vector3.Dot(t, Vector3.up)) > 0.9f ? Vector3.right : Vector3.up).normalized
                    : Vector3.ProjectOnPlane(prevNormal, t).normalized;
                if (normal.sqrMagnitude < 0.5f) normal = Vector3.Cross(t, Vector3.right).normalized;
                prevNormal = normal;
                Vector3 bi = Vector3.Cross(t, normal);
                Color c = SpeedColor(speeds[i]);
                for (int s = 0; s < sides; s++)
                {
                    float a = s * Mathf.PI * 2f / sides;
                    verts.Add(points[i] + (normal * Mathf.Cos(a) + bi * Mathf.Sin(a)) * radius);
                    cols.Add(c);
                }
            }
            for (int i = 0; i < n - 1; i++)
                for (int s = 0; s < sides; s++)
                {
                    int a = i * sides + s, b = i * sides + (s + 1) % sides;
                    int c = a + sides, d = b + sides;
                    tris.Add(a); tris.Add(c); tris.Add(b);
                    tris.Add(b); tris.Add(c); tris.Add(d);
                }
            if (verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Unlit see-through material that shows vertex colours (works in URP).</summary>
        public static Material VertexColorMaterial(Color tint)
        {
            var shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
            var m = new Material(shader) { color = tint };
            return m;
        }
    }
}
