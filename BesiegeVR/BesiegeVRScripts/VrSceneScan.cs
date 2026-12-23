using System.Collections.Generic;
using Selectors;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// One search of the scene's active scripts, shared by everything that looks for some when a
    /// window opens or closes or every few seconds (key caps, close crosses, slider lines, window
    /// dragging, scroll lists, the handles). `FindObjectsOfType` of a script type walks every script in the scene, 5-10 ms in a
    /// level, whatever it finds: ten of them, one for each type, stopped the game for 50-75 ms at
    /// every window, and two of them met in one frame every 4 s. The scripts are asked for once and sorted by type here.
    /// </summary>
    public static class VrSceneScan
    {
        public static readonly List<KeySelectorExtender> Caps = new List<KeySelectorExtender>();
        public static readonly List<UnityEngine.UI.Button> Buttons = new List<UnityEngine.UI.Button>();
        public static readonly List<SliderSelector> Sliders = new List<SliderSelector>();
        /// <summary>Besiege's own window dragging (UIDragExt is a UIDrag).</summary>
        public static readonly List<Behaviour> Drags = new List<Behaviour>();
        /// <summary>Its scroll lists: UIScrollbar and Scrollbar.</summary>
        public static readonly List<Behaviour> Lists = new List<Behaviour>();
        /// <summary>Besiege's move, turn and scale handles.</summary>
        public static readonly List<ScaleRelativeToCamera> Gizmos = new List<ScaleRelativeToCamera>();
        public static PlayerLabelManager Labels;
        /// <summary>Counts the searches, for a part that keeps its list from the last one.</summary>
        public static int Serial;
        static int frame = -1;

        /// <summary>Searches the scene, once a frame however many ask.</summary>
        public static void Refresh()
        {
            if (Time.frameCount == frame) return;
            frame = Time.frameCount;
            Serial++;
            Caps.Clear();
            Buttons.Clear();
            Sliders.Clear();
            Drags.Clear();
            Lists.Clear();
            Gizmos.Clear();
            Labels = null;
            int uiLists = 0;
            MonoBehaviour[] all = Object.FindObjectsOfType<MonoBehaviour>();
            for (int i = 0; i < all.Length; i++)
            {
                MonoBehaviour b = all[i];
                if (b is KeySelectorExtender) Caps.Add((KeySelectorExtender)b);
                else if (b is UnityEngine.UI.Button) Buttons.Add((UnityEngine.UI.Button)b);
                else if (b is SliderSelector) Sliders.Add((SliderSelector)b);
                else if (b is UIScrollbar) Lists.Insert(uiLists++, b);   // first, as they were looked through before
                else if (b is Scrollbar) Lists.Add(b);
                else if (b is ScaleRelativeToCamera) Gizmos.Add((ScaleRelativeToCamera)b);
                else if (b is PlayerLabelManager) Labels = (PlayerLabelManager)b;
                else if (b is UIDrag || b is DragWindow || b is DragableUI || b is DragableUIAlternative || b is PanelDragBehavior) Drags.Add(b);
            }
        }
    }
}
