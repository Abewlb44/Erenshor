using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AscendantRealms
{
    internal sealed class AtlasPointerRaycaster : BaseRaycaster, IPointerDownHandler
    {
        internal Func<Vector2, bool> CoversPointer;

        public override Camera eventCamera => null;
        public override int sortOrderPriority => int.MaxValue;
        public override int renderOrderPriority => int.MaxValue;

        // Give the EventSystem a foreground target without rendering a second window over IMGUI.
        public override void Raycast(PointerEventData pointer, List<RaycastResult> results)
        {
            if (CoversPointer?.Invoke(pointer.position) != true) return;
            results.Add(new RaycastResult
            {
                gameObject = gameObject,
                module = this,
                screenPosition = pointer.position,
                index = results.Count
            });
        }

        // Capture the press here so a release after dragging outside the window cannot click through.
        public void OnPointerDown(PointerEventData pointer) { }
    }
}
