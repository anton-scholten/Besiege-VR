using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Draws the eyes and stamp into the window from the last camera to render.
    ///
    /// Drawing to the back buffer after WaitForEndOfFrame does nothing on Besiege's
    /// Linux OpenGL player; a camera's OnPostRender is where immediate-mode drawing
    /// lands. So this camera renders nothing itself (no clear, empty mask) and only
    /// hosts that callback.
    /// </summary>
    public class VrCompositor : MonoBehaviour
    {
        public const float Depth = 1000f;   // after every game camera and the panel's UI camera

        public static Camera Create()
        {
            GameObject go = new GameObject("BesiegeVR Compositor");
            Object.DontDestroyOnLoad(go);
            Camera camera = go.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.Nothing;
            camera.cullingMask = 0;
            camera.depth = Depth;
            camera.useOcclusionCulling = false;
            camera.orthographic = true;
            go.AddComponent<VrCompositor>();
            go.transform.position = new Vector3(0f, -30000f, 0f);
            return camera;
        }

        void OnPostRender()
        {
            if (VrRig.Instance != null) VrRig.Instance.Composite();
        }
    }
}
