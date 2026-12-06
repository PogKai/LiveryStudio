using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LiveryStudio
{
    // Whole surfaces kept out of the paint: their rules, clicks and highlight.
    public sealed partial class Paint3D
    {
        Material excludedMaterial;

        // The surfaces a rule keeps bare are tinted like the painted mask.
        void ShowExcluded(Clone info, List<int> triangles)
        {
            if (info.excluded != null) { Destroy(info.excluded.GetComponent<MeshFilter>().sharedMesh); Destroy(info.excluded.gameObject); info.excluded = null; }
            if (triangles.Count == 0) return;
            if (excludedMaterial == null)
            {
                var shader = Shader.Find("Sprites/Default"); if (shader == null) return;
                excludedMaterial = new Material(shader) { color = new Color(.92f, .2f, .31f, .5f), renderQueue = 3100 };
            }
            var verts = info.mesh.vertices; var normals = LiftDirections.For(verts, info.mesh.normals); var all = info.mesh.triangles;
            var scale = info.tf.localScale;
            float push = .004f / Mathf.Max(.01f, (scale.x + scale.y + scale.z) / 3f);
            var lifted = new Vector3[triangles.Count * 3]; var indices = new int[lifted.Length];
            for (int i = 0; i < lifted.Length; i++)
            {
                int vi = all[triangles[i / 3] * 3 + i % 3];
                lifted[i] = verts[vi] + (normals.Length == verts.Length ? normals[vi] * push : Vector3.zero); indices[i] = i;
            }
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, vertices = lifted, triangles = indices };
            var go = new GameObject("excluded"); go.layer = CloneLayer; go.transform.SetParent(info.tf, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            info.excluded = go.AddComponent<MeshRenderer>(); info.excluded.sharedMaterial = excludedMaterial;
            info.excluded.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; info.excluded.receiveShadows = false;
            info.excluded.enabled = MaskShown;
        }

        // The rule that keeps this triangle bare, or null.
        string RuleAt(Clone info, int triangle)
        {
            var mesh = info.mesh; var tris = mesh.triangles; var verts = mesh.vertices;
            var centre = (verts[tris[triangle * 3]] + verts[tris[triangle * 3 + 1]] + verts[tris[triangle * 3 + 2]]) / 3;
            string instance = PaintKit.InstanceKey(info.part, info.meshName);
            foreach (var rule in LiveryPainter.Instance.ProtectedParts)
            {
                if (rule == info.key) return rule;
                var covers = PaintKit.HideRule(new[] { rule }, info.key, instance, mesh);
                if (covers != null && covers(triangle, centre)) return rule;
            }
            return null;
        }

        // A click on an open surface excludes it; a click on a highlighted one brings it back. Symmetry copies follow.
        void ProtectClick(Vector2 normalised)
        {
            Pick p; pickAnySurface = true;
            try
            {
                if (!Raycast(ViewRay(normalised), out p)) return;
                var set = LiveryPainter.Instance.ProtectedParts;
                var before = new HashSet<string>(set, set.Comparer);
                bool remove = RuleAt(p.clone, p.triangle) != null;
                var targets = new List<Pick>(SymmetryCopies(p)); targets.Insert(0, p);
                foreach (var target in targets)
                {
                    var info = target.clone; string rule = RuleAt(info, target.triangle);
                    if (remove) { if (rule != null) set.Remove(rule); }
                    else if (rule == null) KeepOffData.ToggleGeometry(set, maskMode == MaskMode.Mesh ? info.key : info.key + "#" + info.island[target.triangle], maskMode == MaskMode.Mesh);
                }
                SurfacesChanged(before, remove ? "Surface unmasked." : "Surface masked. Its paint is kept.");
            }
            finally { pickAnySurface = false; }
        }

        void ClearSurfaceMasks()
        {
            var set = LiveryPainter.Instance.ProtectedParts;
            if (set.Count == 0) return;
            var before = new HashSet<string>(set, set.Comparer);
            set.Clear();
            SurfacesChanged(before, "All excluded surfaces take paint again.");
        }

        void SurfacesChanged(HashSet<string> before, string message)
        {
            if (before.SetEquals(LiveryPainter.Instance.ProtectedParts)) return;
            undo.Add(new Step { protection = before });
            redo.Clear();
            TrimUndo();
            chainActive = false;
            objectStatus = message;
            rebuildPending = true;
            Touch();
        }
    }
}
