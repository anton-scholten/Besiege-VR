using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Squeezes the game's interface into the layout's panel, so the eyes get the rest of
    /// the window and the mouse still works on it:
    ///
    /// - every game camera's viewport is nested inside the panel -- except, with the game
    ///   view hidden, the eye cameras, whose viewport collapses to nothing (they still
    ///   render the eyes; see VrRig.RenderEye) while a camera of ours clears the panel;
    /// - every Screen Space - Overlay canvas becomes Screen Space - Camera on a camera of
    ///   ours with the panel as viewport (an overlay canvas always covers the whole
    ///   window and cannot be moved).
    ///
    /// Reconciled every frame, because cameras and canvases come and go with scenes,
    /// and all of it is put back when VR stops.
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

        public void Reconcile(Rect viewport, bool hideWorld)
        {
            EnsureCameras();
            uiCamera.rect = viewport;
            clearCamera.rect = viewport;
            clearCamera.enabled = hideWorld;

            foreach (Camera c in Camera.allCameras)
            {
                if (c.targetTexture != null || VrRig.IsOwnCamera(c)) continue;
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
                entry.Applied = hideWorld && VrRig.IsEyeCamera(c) ? Nothing : Nest(viewport, entry.Original);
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

            if (uiCamera != null) uiCamera.enabled = false;
            if (clearCamera != null) clearCamera.enabled = false;
        }

        void ScanCanvases()
        {
            int mask = 1 << UiLayer;
            foreach (Canvas canvas in Object.FindObjectsOfType<Canvas>())
            {
                if (!canvas.isRootCanvas) continue;
                int id = canvas.GetInstanceID();
                if (canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                {
                    if (canvasIds.Add(id)) canvasList.Add(canvas);
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = uiCamera;
                    canvas.planeDistance = 10f;
                }
                if (canvasIds.Contains(id)) mask |= 1 << canvas.gameObject.layer;
            }
            uiCamera.cullingMask = mask;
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
            }
            if (clearCamera == null)
            {
                // Paints the panel black before the interface, when no world is drawn under it.
                GameObject go = new GameObject("BesiegeVR Panel Clear");
                Object.DontDestroyOnLoad(go);
                go.transform.position = new Vector3(0f, -25000f, 0f);
                clearCamera = go.AddComponent<Camera>();
                clearCamera.clearFlags = CameraClearFlags.SolidColor;
                clearCamera.backgroundColor = Color.black;
                clearCamera.cullingMask = 0;
                clearCamera.depth = -1000f;
                clearCamera.orthographic = true;
                clearCamera.useOcclusionCulling = false;
            }
            uiCamera.enabled = true;
        }

        static Rect Nest(Rect outer, Rect inner)
        {
            return new Rect(outer.x + inner.x * outer.width, outer.y + inner.y * outer.height,
                            inner.width * outer.width, inner.height * outer.height);
        }

        static bool Same(Rect a, Rect b)
        {
            return Mathf.Abs(a.x - b.x) < 1e-4f && Mathf.Abs(a.y - b.y) < 1e-4f
                   && Mathf.Abs(a.width - b.width) < 1e-4f && Mathf.Abs(a.height - b.height) < 1e-4f;
        }
    }
}
