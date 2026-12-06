using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // Which way each vertex moves when paint is lifted off a surface.
    public static class LiftDirections
    {
        const float Weld = 100000, Opposed = -.5f;

        public static Vector3[] For(Vector3[] vertices, Vector3[] normals)
        {
            var result = (Vector3[])normals.Clone();
            if (normals.Length != vertices.Length) return result;
            var places = new Dictionary<Vector3Int, List<int>>();
            for (int i = 0; i < vertices.Length; i++)
            {
                var key = Vector3Int.RoundToInt(vertices[i] * Weld);
                if (!places.TryGetValue(key, out var at)) places[key] = at = new List<int>(2);
                at.Add(i);
            }
            var groups = new List<List<Vector3>>(); var of = new List<int>();
            foreach (var at in places.Values)
            {
                if (at.Count < 2) continue;
                groups.Clear(); of.Clear();
                foreach (int i in at)
                {
                    Vector3 n = normals[i].normalized; int home = -1; bool known = false;
                    for (int g = 0; g < groups.Count && home < 0; g++)
                    {
                        bool fits = true; known = false;
                        foreach (var other in groups[g]) { float dot = Vector3.Dot(n, other); fits &= dot > Opposed; known |= dot > .99999f; }
                        if (fits) home = g;
                    }
                    if (home < 0) { home = groups.Count; groups.Add(new List<Vector3>()); known = false; }
                    if (!known) groups[home].Add(n);
                    of.Add(home);
                }
                for (int k = 0; k < at.Count; k++)
                {
                    var sum = Vector3.zero; foreach (var n in groups[of[k]]) sum += n;
                    if (sum.sqrMagnitude > 1e-6f) result[at[k]] = sum.normalized;
                }
            }
            return result;
        }
    }
}
