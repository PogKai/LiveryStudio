using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // Keeps the studio view from showing paint where Apply makes none.
    public sealed partial class Paint3D
    {
        // Canvas pixels a part needs in a view before Apply's coarser scan can be expected to find it.
        const int SeenPixels = 12;

        // Apply cuts decals from what each view can see, so a part with nothing showing in a view gets none for it.
        void HideUnseenSides()
        {
            var seen = new int[partIndex.Count + 1, 4];
            for (int v = 0; v < 4; v++) foreach (int id in owner[v]) if (id != 0) seen[id, v]++;
            int sides = 0;
            foreach (var clone in byCollider.Values)
            {
                if (!clone.paintable || clone.overlay == null || LiveryPainter.Instance.PaintsWholeSide(clone.part)) continue;
                for (int v = 0; v < 4; v++)
                {
                    if (!separateStacked && LiveryPainter.SharesOccludedFinPaint(clone.part, v)) continue;
                    if (seen[clone.partId, v] >= SeenPixels || clone.overlay.GetIndexCount(v) == 0) continue;
                    clone.overlay.SetTriangles(new int[0], v); sides++;
                    for (int t = 0; t < clone.triView.Length; t++) if (clone.triView[t] == v) { clone.triView[t] = -1; (clone.hidden ?? (clone.hidden = new HashSet<int>())).Add(t); }
                }
            }
            Debug.Log("[Paint3D] " + sides + " mesh sides are hidden from their view and take no paint");
        }

        bool RawHit(Vector2 normalised, out Clone clone, out int triangle)
        {
            clone = null; triangle = -1; RaycastHit hit;
            if (!Physics.Raycast(ViewRay(normalised), out hit, 500, 1 << CloneLayer, QueryTriggerInteraction.Ignore) || !byCollider.TryGetValue(hit.collider, out clone)) return false;
            triangle = hit.triangleIndex; return true;
        }

        // A click where no paint can go: part recolour still works there, anything else says why nothing happened.
        void ClickedUnpainted(Vector2 normalised)
        {
            Clone clone; int triangle; if (!RawHit(normalised, out clone, out triangle)) return;
            if (tool == Tool.FillPart && turdFill && clone.refused) { TurdFill(new List<Part> { clone.part }); Touch(); return; }
            string title = clone.part.partInfo.title;
            if (clone.refused) status = title + (LiveryPainter.NeverPainted(clone.part) ? " takes no paint: Apply never paints landing gear, weapons, rails or flight computers." : " is not one of the parts this livery paints.");
            else if (clone.hidden != null && clone.hidden.Contains(triangle)) status = "This face of " + title + " is hidden behind other parts in its view, so Apply cannot paint it.";
            else if (StrokeTool && triangle >= 0 && clone.stacked != null &&
                System.Array.Exists(clone.stacked, view => view != null && triangle < view.Length && view[triangle]))
                status = "Surfaces under others are painted on their own, and no paint view reaches this face.";
        }
    }
}
