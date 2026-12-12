using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ReHand.Core;
using UnityEngine;

namespace ReHand.UI
{
    /// <summary>
    /// Saves the best hand path of every task as a 3D model (Wavefront .obj + .mtl) in the same folder as the
    /// Excel export (Downloads/ReHand). Opens in Windows "3D Viewer", Blender, MeshLab, online OBJ viewers.
    /// - one tube per task, side by side (each next task 0.8 m to the right), named by task id (K1, G2 ...);
    /// - colour = speed: blue slow, green, yellow, red fast (materials speed_0 .. speed_3, also vertex colours);
    /// - metres, Y up, the patient's seat at (0, 0, 0) of each tube's own place, looking toward +Z.
    /// </summary>
    public static class MotionExporter
    {
        const float Spacing = 0.8f, Radius = 0.008f;
        static readonly CultureInfo k_Inv = CultureInfo.InvariantCulture;

        public static bool Export(List<MotionTrack> tracks, DateTime stamp, out string path)
        {
            path = null;
            if (tracks == null || tracks.Count == 0) return false;
            string baseName = $"ReHand_Motion_{stamp:yyyy-MM-dd_HH-mm}";
            BuildFiles(tracks, baseName, out string obj, out string mtl);

            foreach (var folder in ReportExporter.Folders())
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(Path.Combine(folder, baseName + ".mtl"), mtl, new UTF8Encoding(false));
                    path = Path.Combine(folder, baseName + ".obj");
                    File.WriteAllText(path, obj, new UTF8Encoding(false));
                    Debug.Log($"[MotionExporter] 3D hand paths saved: {path}");
                    return true;
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[MotionExporter] Could not write to {folder}: {e.Message}");
                }
            }
            path = null;
            return false;
        }

        static void BuildFiles(List<MotionTrack> tracks, string baseName, out string obj, out string mtl)
        {
            var m = new StringBuilder();
            m.AppendLine("# ReHand VR - speed colours of the hand paths");
            string[] names = { "slow", "calm", "quick", "fast" };
            for (int i = 0; i < MotionPathMesh.StopColors.Length; i++)
            {
                var c = MotionPathMesh.StopColors[i];
                m.AppendLine($"newmtl speed_{i}_{names[i]}");
                m.AppendLine($"Kd {F(c.r)} {F(c.g)} {F(c.b)}");
                m.AppendLine($"Ka {F(c.r * 0.3f)} {F(c.g * 0.3f)} {F(c.b * 0.3f)}");
                m.AppendLine("d 1");
                m.AppendLine("illum 1");
            }
            mtl = m.ToString();

            var o = new StringBuilder();
            o.AppendLine("# ReHand VR - best hand path of each task (metres, Y up).");
            o.AppendLine("# Colour = hand speed: blue slow ... red fast. Each task is 0.8 m to the right of the previous one.");
            o.AppendLine($"mtllib {baseName}.mtl");

            var times = new List<float>(); var pos = new List<Vector3>(); var elev = new List<float>();
            var pts = new List<Vector3>(); var speeds = new List<float>();
            int vertexBase = 0;
            for (int k = 0; k < tracks.Count; k++)
            {
                var t = tracks[k];
                t.Decode(times, pos, elev);
                MotionPathMesh.Prepare(times, pos, pts, speeds);
                if (pts.Count < 2) continue;
                var mesh = MotionPathMesh.BuildTube(pts, speeds, Radius);
                var verts = mesh.vertices; var cols = mesh.colors; var tris = mesh.triangles;
                UnityEngine.Object.Destroy(mesh);

                o.AppendLine($"o {Safe(t.taskId)}_{Safe(t.sceneName)}");
                o.AppendLine($"# {t.taskName} - attempt {t.attempt}, level {t.level}, {(t.success ? "success" : "not completed")}, " +
                             $"max shoulder {F(t.maxShoulderElevationDeg)} deg, path {F(t.pathLengthM)} m, {F(t.durationSeconds)} s");
                Vector3 offset = new Vector3(k * Spacing, 0f, 0f);
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 v = verts[i] + offset;
                    // Unity is left-handed, OBJ right-handed: mirror X (and flip the triangle order below).
                    o.AppendLine($"v {F(-v.x)} {F(v.y)} {F(v.z)} {F(cols[i].r)} {F(cols[i].g)} {F(cols[i].b)}");
                }
                int sides = verts.Length / pts.Count;
                int lastBand = -1;
                for (int f = 0; f < tris.Length; f += 3)
                {
                    int ring = (f / 6) / sides;                    // 6 indices per quad, 'sides' quads per ring
                    int band = MotionPathMesh.SpeedBand(speeds[Mathf.Min(ring, speeds.Count - 1)]);
                    if (band != lastBand)
                    {
                        o.AppendLine($"usemtl speed_{band}_{names[band]}");
                        lastBand = band;
                    }
                    o.AppendLine($"f {vertexBase + tris[f] + 1} {vertexBase + tris[f + 2] + 1} {vertexBase + tris[f + 1] + 1}");
                }
                vertexBase += verts.Length;
            }
            obj = o.ToString();
        }

        static string F(float v) => v.ToString("0.####", k_Inv);

        static string Safe(string s)
        {
            if (string.IsNullOrEmpty(s)) return "task";
            var sb = new StringBuilder();
            foreach (char c in s) sb.Append(c < 128 && (char.IsLetterOrDigit(c) || c == '_') ? c : '_');
            return sb.ToString();
        }
    }
}
