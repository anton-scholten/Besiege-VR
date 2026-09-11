using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Owns the VR frame. Each frame: poll the helper for eye poses, render both
    /// eyes through the game's own camera stack, and have the compositor draw eyes,
    /// pose stamp and UI panel into the window for the helper to capture (VrLayout).
    ///
    /// Eyes render at end of frame, after the game has placed its cameras, by posing
    /// each game camera at the eye and calling Render into a texture; the cameras
    /// are put back at once, so the game never sees the change. The compositor
    /// shows them during the next frame, stamped with the pose they were rendered at.
    /// </summary>
    public class VrRig : MonoBehaviour
    {
        public static VrRig Instance;

        public VrLink Link;
        public bool Active { get { return active; } }
        public Rect PanelRect { get { return layout.Panel; } }

        VrPanel panel;
        VrStamp stamp;
        VrLayout layout;
        VrArrange arrange;
        List<VrPane> panes = new List<VrPane>();
        Camera compositor;
        readonly RenderTexture[] eyeTextures = new RenderTexture[2];
        readonly Rect[] eyeRects = new Rect[2];
        uint renderedPoseId;
        bool haveEyes;
        readonly List<Camera> stack = new List<Camera>();
        readonly List<Vector3> savedPosition = new List<Vector3>();
        readonly List<Quaternion> savedRotation = new List<Quaternion>();
        readonly List<Rect> savedRect = new List<Rect>();
        bool active;
        bool loggedFirstFrame;
        bool warnedNoCamera;
        bool runInBackgroundBefore;
        Material opaque;
        bool warnedNoOpaque;

        // Tracking-space origin set by recentring: head position and heading.
        bool haveOrigin;
        Vector3 originPosition;
        float originYaw;

        // Table mode's heading, taken from the game camera when the mode starts.
        bool tableYawSet;
        float tableYaw;

        /// <summary>Cameras this mod adds, which must never be posed, nested or rendered as eyes.</summary>
        public static bool IsOwnCamera(Camera c)
        {
            return Instance != null && (c == Instance.compositor || Instance.panel.IsOwn(c));
        }

        /// <summary>
        /// A game camera that belongs in the eyes: perspective, drawing to the screen,
        /// and drawing something (mask 0 = only a screen effect, like the editor's blur).
        /// </summary>
        public static bool IsEyeCamera(Camera c)
        {
            return c.targetTexture == null && !c.orthographic && c.cullingMask != 0 && !IsOwnCamera(c)
                   && !VrSettings.IsExcluded(c.name);
        }

        void Awake()
        {
            Instance = this;
            Link = new VrLink();
            panel = new VrPanel();
            stamp = new VrStamp();
            layout = new VrLayout();
            arrange = new VrArrange();
            StartCoroutine(EndOfFrame());
        }

        void OnDestroy()
        {
            arrange.SetActive(false);
            panel.Restore();
            ReleaseEyes();
            stamp.Destroy();
            if (compositor != null) Destroy(compositor.gameObject);
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            HandleKeys();
            layout.Compute(Screen.width, Screen.height, Link.EyeAspect(), VrSettings.PanelFraction, VrSettings.EyeScale);
            if (active)
            {
                if (!haveOrigin) Recenter();
                panel.Reconcile(layout.PanelViewport(), !VrSettings.GameView);
                panes = VrPanes.Detect(layout.Panel, VrSettings.GameView);
                arrange.Update(panes, Pressed("vr-pin"), Pressed("vr-reset-panes"));
            }
            else
            {
                panes.Clear();
            }
            Link.Poll(BuildQuery);

            bool want = VrSettings.Enabled && Link.Connected && Link.TrackingValid;
            if (want != active) SetActive(want);
        }

        /// <summary>Only built when a request is actually sent, so arrange events go out exactly once.</summary>
        string BuildQuery()
        {
            return layout.Query(panes) + arrange.TakeQuery();
        }

        IEnumerator EndOfFrame()
        {
            WaitForEndOfFrame wait = new WaitForEndOfFrame();
            while (true)
            {
                yield return wait;
                if (!active) continue;
                try
                {
                    RenderEyes();
                }
                catch (System.Exception e)
                {
                    VrLog.Warn("rendering failed, VR switched off: " + e);
                    VrSettings.Enabled = false;
                    SetActive(false);
                }
            }
        }

        public void Recenter()
        {
            if (!Link.TrackingValid) return;
            originPosition = (Link.EyePos[0] + Link.EyePos[1]) * 0.5f;
            originYaw = VrMath.Yaw(Link.EyeRot[0]);
            haveOrigin = true;
            tableYawSet = false;
            VrLog.Info("recentred");
        }

        public void SetMode(int mode)
        {
            VrSettings.Mode = mode;
            tableYawSet = false;
            VrSettings.Save();
            VrLog.Info("mode " + (mode == VrSettings.ModeTable ? "table" : "follow") + ", scale " + CurrentScale());
        }

        public void SetScale(float scale)
        {
            scale = Mathf.Clamp(scale, 0.05f, 1000f);
            if (VrSettings.Mode == VrSettings.ModeTable) VrSettings.TableScale = scale;
            else VrSettings.FollowScale = scale;
            VrSettings.Save();
            VrLog.Info("scale " + scale);
        }

        public float CurrentScale()
        {
            return VrSettings.Mode == VrSettings.ModeTable ? VrSettings.TableScale : VrSettings.FollowScale;
        }

        void HandleKeys()
        {
            if (Pressed("vr-toggle"))
            {
                VrSettings.Enabled = !VrSettings.Enabled;
                VrSettings.Save();
                VrLog.Info(VrSettings.Enabled ? "enabled" : "disabled");
            }
            if (!active) return;
            if (Pressed("vr-arrange")) arrange.SetActive(!arrange.Active);
            if (Pressed("vr-recenter")) Recenter();
            if (Pressed("vr-mode")) SetMode(VrSettings.Mode == VrSettings.ModeTable ? VrSettings.ModeFollow : VrSettings.ModeTable);
            if (Pressed("vr-scale-up")) SetScale(CurrentScale() * 1.25f);
            if (Pressed("vr-scale-down")) SetScale(CurrentScale() / 1.25f);
            if (Pressed("vr-turn-left")) tableYaw -= 15f;
            if (Pressed("vr-turn-right")) tableYaw += 15f;
        }

        static bool Pressed(string name)
        {
            Modding.ModKey key = Modding.ModKeys.GetKey(name);
            return key != null && key.IsPressed;
        }

        void SetActive(bool on)
        {
            active = on;
            if (on)
            {
                VrLog.Info("rendering VR, " + Link.Describe());
                loggedFirstFrame = false;
                warnedNoCamera = false;
                if (compositor == null) compositor = VrCompositor.Create();
                compositor.enabled = true;
                // The player pauses when its window loses focus, and in a headset
                // it usually has: without this the game freezes and the link times out.
                runInBackgroundBefore = Application.runInBackground;
                Application.runInBackground = true;
                VrCommands.Dump();   // what the eyes and the panel have to work with, once per start
                return;
            }
            Application.runInBackground = runInBackgroundBefore;
            arrange.SetActive(false);
            if (compositor != null) compositor.enabled = false;
            panel.Restore();
            ReleaseEyes();
            VrLog.Info("VR stopped, game view restored");
        }

        void RenderEyes()
        {
            CollectStack();
            if (stack.Count == 0)
            {
                if (!warnedNoCamera) VrLog.Warn("no camera to render the eyes from in scene " + Application.loadedLevelName);
                warnedNoCamera = true;
                haveEyes = false;
                return;
            }
            Camera anchor = Camera.main;
            if (anchor == null) anchor = stack[stack.Count - 1];

            Vector3 anchorPosition;
            Quaternion anchorRotation;
            float scale;
            ComputeAnchor(anchor, out anchorPosition, out anchorRotation, out scale);

            Quaternion unturn = Quaternion.Euler(0f, -originYaw, 0f);
            for (int e = 0; e < 2; e++)
            {
                Rect r = e == 0 ? layout.LeftEye : layout.RightEye;
                Vector3 local = unturn * (Link.EyePos[e] - originPosition);
                Vector3 position = anchorPosition + anchorRotation * (local * scale);
                Quaternion rotation = anchorRotation * (unturn * Link.EyeRot[e]);
                RenderEye(EyeTexture(e, (int)r.width, (int)r.height), position, rotation, Link.EyeTan[e]);
                eyeRects[e] = r;
            }
            renderedPoseId = Link.PoseId;
            haveEyes = true;

            if (!loggedFirstFrame)
            {
                string names = "";
                foreach (Camera c in stack) names += " " + c.name + "(" + c.depth + ")";
                VrLog.Info("first eyes: window " + Screen.width + "x" + Screen.height
                           + ", eyes " + (int)eyeRects[0].width + "x" + (int)eyeRects[0].height
                           + ", stamp at " + (int)layout.Stamp.x + "," + (int)layout.Stamp.y
                           + ", cameras:" + names);
                loggedFirstFrame = true;
            }
        }

        /// <summary>Called from the compositor camera's OnPostRender.</summary>
        public void Composite()
        {
            if (!active || !haveEyes) return;
            GL.PushMatrix();
            GL.LoadPixelMatrix();
            ClearOutsidePanel();
            DrawOpaque(FromTop(eyeRects[0]), eyeTextures[0]);
            DrawOpaque(FromTop(eyeRects[1]), eyeTextures[1]);
            stamp.Draw(FromTop(layout.Stamp), renderedPoseId);
            GL.PopMatrix();
        }

        /// <summary>
        /// Nothing else draws outside the panel once the game's cameras are nested
        /// into it, so the window keeps whatever it last showed there -- the full-size
        /// HUD from before VR, old eye sizes. Black it out.
        /// </summary>
        void ClearOutsidePanel()
        {
            float w = Screen.width, h = Screen.height;
            Rect p = layout.Panel;
            Texture black = Texture2D.blackTexture;
            DrawOpaque(FromTop(new Rect(0f, 0f, w, p.y)), black);
            DrawOpaque(FromTop(new Rect(p.xMax, p.y, w - p.xMax, h - p.y)), black);
            DrawOpaque(FromTop(new Rect(0f, p.yMax, p.xMax, h - p.yMax)), black);
        }

        /// <summary>
        /// DrawTexture's default material alpha-blends, and an eye texture's alpha is
        /// whatever the cameras left there (deferred lighting leaves it partial), so
        /// stale window content shows through. Hidden/BlitCopy writes colour as is;
        /// it is on the player's always-included shader list. It samples the texture
        /// the other way up from DrawTexture's own material, hence the flipped rect.
        /// </summary>
        void DrawOpaque(Rect rect, Texture texture)
        {
            if (opaque == null && !warnedNoOpaque)
            {
                Shader shader = Shader.Find("Hidden/BlitCopy");
                if (shader != null) opaque = new Material(shader);
                else VrLog.Warn("Hidden/BlitCopy not found; eyes may show old window content through them");
                warnedNoOpaque = true;
            }
            if (opaque != null) Graphics.DrawTexture(new Rect(rect.x, rect.yMax, rect.width, -rect.height), texture, opaque);
            else Graphics.DrawTexture(rect, texture);
        }

        static Rect FromTop(Rect r)
        {
            return new Rect(r.x, Screen.height - r.y - r.height, r.width, r.height);
        }

        /// <summary>
        /// Maps tracking space into the world: world = position + rotation * (scale * local).
        /// Follow: head at the game camera, heading from it. Table: the orbit target
        /// sits in front of the player at table height, world shrunk by the scale.
        /// </summary>
        void ComputeAnchor(Camera anchor, out Vector3 position, out Quaternion rotation, out float scale)
        {
            Transform t = anchor.transform;
            scale = CurrentScale();
            if (VrSettings.Mode != VrSettings.ModeTable)
            {
                position = t.position;
                rotation = Quaternion.Euler(0f, VrMath.Yaw(t.rotation), 0f);
                return;
            }
            if (!tableYawSet)
            {
                tableYaw = VrMath.Yaw(t.rotation);
                tableYawSet = true;
            }
            rotation = Quaternion.Euler(0f, tableYaw, 0f);
            Vector3 offset = new Vector3(0f, VrSettings.TableHeight, VrSettings.TableDistance);
            position = TableTarget(anchor) - rotation * (offset * scale);
        }

        static Vector3 TableTarget(Camera anchor)
        {
            Transform t = anchor.transform;
            if (MouseOrbit.hasInstance())
            {
                MouseOrbit orbit = MouseOrbit.Instance;
                if (orbit.target != null) return orbit.target.position;
                return t.position + t.forward * orbit.distance;
            }
            return t.position + t.forward * 10f;
        }

        /// <summary>
        /// Perspective game cameras drawing to the screen, in depth order. A scene
        /// with none (the title screen is all orthographic) falls back to the main camera.
        /// </summary>
        void CollectStack()
        {
            stack.Clear();
            foreach (Camera c in Camera.allCameras)
                if (IsEyeCamera(c)) stack.Add(c);
            if (stack.Count == 0 && Camera.main != null && Camera.main.targetTexture == null) stack.Add(Camera.main);
            stack.Sort(CompareDepth);
        }

        static int CompareDepth(Camera a, Camera b)
        {
            return a.depth.CompareTo(b.depth);
        }

        void RenderEye(RenderTexture target, Vector3 position, Quaternion rotation, float[] tan)
        {
            savedPosition.Clear();
            savedRotation.Clear();
            savedRect.Clear();
            foreach (Camera c in stack)
            {
                savedPosition.Add(c.transform.localPosition);
                savedRotation.Add(c.transform.localRotation);
                savedRect.Add(c.rect);
            }

            // Pose the transform rather than overriding the view matrix, so fog,
            // image effects and LOD that read the camera's position agree with it.
            foreach (Camera c in stack)
            {
                c.transform.position = position;
                c.transform.rotation = rotation;
                c.targetTexture = target;
                c.rect = new Rect(0f, 0f, 1f, 1f);
                c.projectionMatrix = VrMath.Projection(tan[0], tan[1], tan[2], tan[3], c.nearClipPlane, c.farClipPlane);
                c.Render();
            }

            // Local poses restore correctly whatever the parenting between cameras.
            for (int i = 0; i < stack.Count; i++)
            {
                Camera c = stack[i];
                c.targetTexture = null;
                c.ResetProjectionMatrix();
                c.rect = savedRect[i];
                c.transform.localPosition = savedPosition[i];
                c.transform.localRotation = savedRotation[i];
            }
        }

        RenderTexture EyeTexture(int eye, int width, int height)
        {
            RenderTexture rt = eyeTextures[eye];
            if (rt != null && rt.width == width && rt.height == height) return rt;
            if (rt != null)
            {
                rt.Release();
                Destroy(rt);
            }
            rt = new RenderTexture(width, height, 24, RenderTextureFormat.Default);
            rt.antiAliasing = Mathf.Max(1, QualitySettings.antiAliasing);
            rt.name = "BesiegeVR eye " + eye;
            rt.Create();
            eyeTextures[eye] = rt;
            return rt;
        }

        void ReleaseEyes()
        {
            haveEyes = false;
            for (int e = 0; e < 2; e++)
            {
                if (eyeTextures[e] == null) continue;
                eyeTextures[e].Release();
                Destroy(eyeTextures[e]);
                eyeTextures[e] = null;
            }
        }
    }
}
