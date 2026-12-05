using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Readies the game's cameras and canvases for VR, and puts them back after:
    ///
    /// - with the flat game view hidden, the eye cameras' viewport collapses to nothing
    ///   (they still render the eyes, see VrRig.RenderEye) -- or, while a controller points
    ///   into the world, to the pointer's square (VrPointer) -- and a camera of ours clears
    ///   the window under the interface;
    /// - every Screen Space - Overlay canvas becomes Screen Space - Camera on a full-screen
    ///   camera of ours, so the interface can also be rendered into a texture (an overlay
    ///   canvas draws straight to the window and nowhere else).
    ///
    /// Every other camera keeps its viewport: Unity sends legacy mouse events -- Besiege's
    /// mesh menus -- only through cameras rendering to the screen, over their viewport.
    ///
    /// Reconciled every frame, because cameras and canvases come and go with scenes.
    /// </summary>
    public class VrPanel
    {
        class CameraEntry
        {
            public Camera Camera;
            public Rect Original;
            public Rect Applied;
        }

        const int UiLayer = 5;
        static readonly Rect Nothing = new Rect(0f, 0f, 0f, 0f);
        static readonly Rect Whole = new Rect(0f, 0f, 1f, 1f);

        // Lookups plus plain lists to walk: Besiege's compiler dies with an internal
        // error on `foreach` over Dictionary.Values.
        readonly Dictionary<int, CameraEntry> cameras = new Dictionary<int, CameraEntry>();
        readonly List<CameraEntry> cameraList = new List<CameraEntry>();
        readonly HashSet<int> canvasIds = new HashSet<int>();
        readonly List<Canvas> canvasList = new List<Canvas>();
        Camera uiCamera;
        Camera clearCamera;
        float nextCanvasScan;

        public bool IsOwn(Camera camera)
        {
            return camera != null && (camera == uiCamera || camera == clearCamera);
        }

        /// <summary>The camera the Unity UI windows are drawn with (not the clearing one).</summary>
        public bool IsUiCamera(Camera camera)
        {
            return camera != null && camera == uiCamera;
        }

        /// <param name="pointing">A controller points into the world: with the world hidden, eye
        /// cameras take `pointerViewport` instead of nothing, for VrPointer.</param>
        public void Reconcile(bool hideWorld, bool pointing, Rect pointerViewport)
        {
            EnsureCameras();
            clearCamera.enabled = hideWorld;

            foreach (Camera c in Camera.allCameras)
            {
                if (c.targetTexture != null || VrRig.IsOwnCamera(c)) continue;
                bool eye = VrRig.IsWorldCamera(c);
                // A mask-0 camera only runs a screen effect over what is already there, and
                // everything on screen is painted over: collapse it rather than pay for it.
                bool effect = !eye && c.cullingMask == 0 && VrSettings.HideEffects;
                if (!eye && !effect) continue;
                int id = c.GetInstanceID();
                CameraEntry entry;
                if (!cameras.TryGetValue(id, out entry))
                {
                    entry = new CameraEntry();
                    entry.Camera = c;
                    entry.Original = c.rect;
                    cameras[id] = entry;
                    cameraList.Add(entry);
                }
                else if (!Same(c.rect, entry.Applied))
                {
                    entry.Original = c.rect;   // the game moved it since
                }
                if (effect) entry.Applied = Nothing;
                else entry.Applied = !hideWorld ? entry.Original : pointing ? pointerViewport : Nothing;
                if (!Same(c.rect, entry.Applied)) c.rect = entry.Applied;
            }

            if (Time.unscaledTime >= nextCanvasScan)
            {
                nextCanvasScan = Time.unscaledTime + 0.5f;
                ScanCanvases();
            }
        }

        public void Restore()
        {
            foreach (CameraEntry entry in cameraList)
                if (entry.Camera != null && Same(entry.Camera.rect, entry.Applied))
                    entry.Camera.rect = entry.Original;
            cameras.Clear();
            cameraList.Clear();

            foreach (Canvas canvas in canvasList)
            {
                if (canvas == null || canvas.worldCamera != uiCamera) continue;
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.worldCamera = null;
            }
            canvasIds.Clear();
            canvasList.Clear();
            for (int i = 0; i < credits.Count; i++)
                if (credits[i] != null) credits[i].scrollSpeed = creditSpeeds[i];
            credits.Clear();
            creditSpeeds.Clear();

            if (uiCamera != null) uiCamera.enabled = false;
            if (clearCamera != null) clearCamera.enabled = false;
        }

        void ScanCanvases()
        {
            int mask = 1 << UiLayer;
            foreach (Canvas canvas in VrPanes.Canvases)
            {
                if (canvas == null || !canvas.isRootCanvas) continue;   // destroyed since the search
                int id = canvas.GetInstanceID();
                if (canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                {
                    if (canvasIds.Add(id)) canvasList.Add(canvas);
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = uiCamera;
                    canvas.planeDistance = 10f;
                }
                if (canvasIds.Contains(id))
                {
                    mask |= 1 << canvas.gameObject.layer;
                    KeepScrollSpeed(canvas);
                }
            }
            uiCamera.cullingMask = mask;
        }

        // The credits scroll with Translate in Space.Self, which moves in world units: one a
        // pixel on an overlay canvas, about a hundredth of one on a camera canvas, where the
        // credits ran by in a second and the title came back. Their speed is scaled to the
        // canvas's world units per pixel while it is converted, and put back with it.
        readonly List<CreditsNewController> credits = new List<CreditsNewController>();
        readonly List<float> creditSpeeds = new List<float>();

        void KeepScrollSpeed(Canvas canvas)
        {
            CreditsNewController[] found = canvas.GetComponentsInChildren<CreditsNewController>(true);
            if (found.Length == 0) return;
            float perPixel = canvas.transform.lossyScale.y / Mathf.Max(0.0001f, canvas.scaleFactor);
            foreach (CreditsNewController c in found)
            {
                int i = credits.IndexOf(c);
                if (i < 0)
                {
                    credits.Add(c);
                    creditSpeeds.Add(c.scrollSpeed);
                    i = credits.Count - 1;
                }
                c.scrollSpeed = creditSpeeds[i] * perPixel;
            }
        }

        void EnsureCameras()
        {
            if (uiCamera == null)
            {
                GameObject go = new GameObject("BesiegeVR UI Camera");
                Object.DontDestroyOnLoad(go);
                go.transform.position = new Vector3(0f, -20000f, 0f);   // away from anything on the UI layer
                uiCamera = go.AddComponent<Camera>();
                uiCamera.clearFlags = CameraClearFlags.Depth;
                uiCamera.cullingMask = 1 << UiLayer;
                uiCamera.depth = 100f;
                uiCamera.nearClipPlane = 0.3f;
                uiCamera.farClipPlane = 1000f;
                uiCamera.useOcclusionCulling = false;
                uiCamera.rect = Whole;
            }
            if (clearCamera == null)
            {
                // Black under the interface when no world is drawn there.
                GameObject go = new GameObject("BesiegeVR Clear");
                Object.DontDestroyOnLoad(go);
                go.transform.position = new Vector3(0f, -25000f, 0f);
                clearCamera = go.AddComponent<Camera>();
                clearCamera.clearFlags = CameraClearFlags.SolidColor;
                clearCamera.backgroundColor = Color.black;
                clearCamera.cullingMask = 0;
                clearCamera.depth = -1000f;
                clearCamera.orthographic = true;
                clearCamera.useOcclusionCulling = false;
                clearCamera.rect = Whole;
            }
            uiCamera.enabled = true;
        }

        static bool Same(Rect a, Rect b)
        {
            return Mathf.Abs(a.x - b.x) < 1e-4f && Mathf.Abs(a.y - b.y) < 1e-4f
                   && Mathf.Abs(a.width - b.width) < 1e-4f && Mathf.Abs(a.height - b.height) < 1e-4f;
        }
    }
}
