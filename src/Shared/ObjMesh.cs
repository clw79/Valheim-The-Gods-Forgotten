using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace TheGodsForgotten
{
    // Loads the .obj models embedded in the DLL (src/Assets/*.obj). Only what our own exporter writes is
    // supported: v, vt, vn, usemtl and triangle faces "f v/vt/vn v/vt/vn v/vt/vn". Each usemtl starts
    // a submesh, and the material names come back in submesh order so the caller can assign materials.
    internal static class ObjMesh
    {
        internal static Mesh Load(string name, out List<string> materials)
        {
            materials = new List<string>();
            string text;
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("TheGodsForgotten.Assets." + name + ".obj"))
            {
                if (s == null) return null;
                using (var r = new StreamReader(s)) text = r.ReadToEnd();
            }

            var pos = new List<Vector3>();
            var uv = new List<Vector2>();
            var nrm = new List<Vector3>();
            var outPos = new List<Vector3>();
            var outUv = new List<Vector2>();
            var outNrm = new List<Vector3>();
            var lookup = new Dictionary<string, int>();
            var submeshes = new List<List<int>>();
            List<int> current = null;
            CultureInfo inv = CultureInfo.InvariantCulture;

            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                string[] p = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                switch (p[0])
                {
                    case "v":
                        pos.Add(new Vector3(float.Parse(p[1], inv), float.Parse(p[2], inv), float.Parse(p[3], inv)));
                        break;
                    case "vt":
                        uv.Add(new Vector2(float.Parse(p[1], inv), float.Parse(p[2], inv)));
                        break;
                    case "vn":
                        nrm.Add(new Vector3(float.Parse(p[1], inv), float.Parse(p[2], inv), float.Parse(p[3], inv)));
                        break;
                    case "usemtl":
                        materials.Add(p.Length > 1 ? p[1] : "");
                        current = new List<int>();
                        submeshes.Add(current);
                        break;
                    case "f":
                        if (current == null)
                        {
                            materials.Add("");
                            current = new List<int>();
                            submeshes.Add(current);
                        }
                        for (int i = 1; i < p.Length; i++)
                        {
                            int index;
                            if (!lookup.TryGetValue(p[i], out index))
                            {
                                string[] c = p[i].Split('/');
                                index = outPos.Count;
                                outPos.Add(pos[int.Parse(c[0], inv) - 1]);
                                outUv.Add(c.Length > 1 && c[1].Length > 0 ? uv[int.Parse(c[1], inv) - 1] : Vector2.zero);
                                outNrm.Add(c.Length > 2 && c[2].Length > 0 ? nrm[int.Parse(c[2], inv) - 1] : Vector3.up);
                                lookup[p[i]] = index;
                            }
                            current.Add(index);
                        }
                        break;
                }
            }

            var mesh = new Mesh();
            mesh.name = "RR_" + name;
            if (outPos.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(outPos);
            mesh.SetUVs(0, outUv);
            mesh.SetNormals(outNrm);
            var colors = new Color[outPos.Count];
            for (int i = 0; i < colors.Length; i++) colors[i] = Color.white;   // the piece shader reads vertex colours
            mesh.colors = colors;
            mesh.subMeshCount = submeshes.Count;
            for (int i = 0; i < submeshes.Count; i++) mesh.SetTriangles(submeshes[i], i);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }
    }
}
