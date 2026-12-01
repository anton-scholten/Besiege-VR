using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Owns the VR frame. Each frame: poll the helper for poses, render both eyes through the
    /// game's own camera stack, render the game's interface into a full-size texture, and have
    /// the compositor paint the window with the eyes, the pose stamp and each menu packed into
    /// the space left over (VrLayout, VrAtlas), for the helper to capture.
    ///
    /// Eyes and interface render at end of frame, after the game has placed its cameras, by
    /// pointing each camera at a texture and calling Render; the cameras are put back at once,
    /// so the game never sees the change. The compositor shows them during the next frame, the
    /// eyes stamped with the pose they were rendered at.
    ///
    /// The interface keeps rendering to the whole window as well, underneath: Unity sends
    /// legacy mouse events (Besiege's mesh menus) only through cameras rendering to the screen.
    /// </summary>
    public class VrRig : MonoBehaviour
    {
        public static VrRig Instance;

        public VrLink Link;
        public bool Active { get { return active; } }

        VrPanel panel;
        VrStamp stamp;
        VrLayout layout;
        VrArrange arrange;
        readonly VrPointer pointer = new VrPointer();
        readonly VrHands hands = new VrHands();
        List<VrPane> panes = new List<VrPane>();
        Camera compositor;
        readonly RenderTexture[] eyeTextures = new RenderTexture[2];
        readonly Rect[] eyeRects = new Rect[2];
        RenderTexture uiTexture;
        bool haveUi;
        int uiFrame;

        // `vr stats`: CPU milliseconds per part, averaged since the last call.
        readonly System.Diagnostics.Stopwatch timer = new System.Diagnostics.Stopwatch();
        double eyesMs, uiMs, detectMs, frameSeconds;
        int statFrames, uiRenders;
        readonly Dictionary<string, int> paneFrames = new Dictionary<string, int>();
        readonly List<string> paneNames = new List<string>();
        uint renderedPoseId;
        bool haveEyes;
        readonly List<Camera> stack = new List<Camera>();
        readonly List<Camera> uiStack = new List<Camera>();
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

        // The world pointer's ray as last applied, for `vr pick`.
        Vector3 aimOrigin;
        Quaternion aimRotation = Quaternion.identity;

        static readonly Rect Whole = new Rect(0f, 0f, 1f, 1f);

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
            // A camera the world pointer holds has mask 0 between frames but is still an eye camera.
            bool draws = c.cullingMask != 0 || (Instance != null && Instance.pointer.Holds(c));
            return c.targetTexture == null && !c.orthographic && draws && !IsOwnCamera(c)
                   && !VrSettings.IsExcluded(c.name);
        }

        /// <summary>Picking follows a controller: only with the flat game view hidden, which it replaces.</summary>
        bool Pointing()
        {
            return active && !VrSettings.GameView && Link.PointerActive;
        }

        void Awake()
        {
            Instance = this;
            Link = new VrLink();
            panel = new VrPanel();
            stamp = new VrStamp();
            layout = new VrLayout();
            arrange = new VrArrange();
            Camera.onPreCull += QuietPreCull;
            Camera.onPostRender += QuietPostRender;
            StartCoroutine(EndOfFrame());
        }

        // Interface cameras drawing to the window: everything they draw there is painted over
        // by the compositor. Unity's legacy mouse events need them enabled, on the screen, with
        // their own culling mask -- but only outside rendering. So cull nothing for the render
        // itself and put the mask straight back. Renders into the interface texture are untouched.
        readonly List<Camera> quieted = new List<Camera>();
        readonly List<int> quietedMasks = new List<int>();

        void QuietPreCull(Camera c)
        {
            if (!active || VrSettings.ScreenInterface || c.targetTexture != null || c.cullingMask == 0) return;
            if (c == compositor || IsEyeCamera(c)) return;
            if (VrSettings.GameView && !panel.IsOwn(c)) return;
            quieted.Add(c);
            quietedMasks.Add(c.cullingMask);
            c.cullingMask = 0;
        }

        void QuietPostRender(Camera c)
        {
            int i = quieted.IndexOf(c);
            if (i < 0) return;
            c.cullingMask = quietedMasks[i];
            quieted.RemoveAt(i);
            quietedMasks.RemoveAt(i);
        }

        void OnDestroy()
        {
            Camera.onPreCull -= QuietPreCull;
            Camera.onPostRender -= QuietPostRender;
            pointer.Release();
            hands.Destroy();
            arrange.SetActive(false);
            panel.Restore();
            ReleaseTextures();
            stamp.Destroy();
            if (compositor != null) Destroy(compositor.gameObject);
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            HandleKeys();
            int recommended = Mathf.RoundToInt(Mathf.Max(Link.RecommendedWidth, Link.RecommendedHeight) * VrSettings.Supersample);
            layout.Compute(Screen.width, Screen.height, Link.EyeAspect(), VrSettings.UiReserve, VrSettings.EyeScale, recommended);
            if (active)
            {
                if (!haveOrigin) Recenter();
                timer.Reset();
                timer.Start();
                panes = VrPanes.Detect(new Rect(0f, 0f, Screen.width, Screen.height), VrSettings.GameView);
                layout.PlacePointer(panes);
                VrAtlas.Pack(panes, layout);
                detectMs += timer.Elapsed.TotalMilliseconds;
                frameSeconds += Time.unscaledDeltaTime;
                statFrames++;
                foreach (VrPane p in panes)
                {
                    int seen;
                    paneFrames.TryGetValue(p.Name, out seen);
                    if (seen == 0) paneNames.Add(p.Name);
                    paneFrames[p.Name] = seen + 1;
                }
                panel.Reconcile(!VrSettings.GameView, Pointing(), layout.PointerViewport());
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
                    // The helper takes menus about 30 times a second; drawing the whole
                    // interface again at full size costs the GPU every time.
                    timer.Reset();
                    timer.Start();
                    RenderEyes();
                    eyesMs += timer.Elapsed.TotalMilliseconds;
                    if (!haveUi || (VrSettings.UiRate > 0 && ++uiFrame % VrSettings.UiRate == 0))
                    {
                        timer.Reset();
                        timer.Start();
                        RenderUi();
                        uiMs += timer.Elapsed.TotalMilliseconds;
                        uiRenders++;
                    }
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
                VrCommands.Dump();   // what the eyes and the menus have to work with, once per start
                return;
            }
            Application.runInBackground = runInBackgroundBefore;
            pointer.Release();
            hands.Destroy();
            arrange.SetActive(false);
            if (compositor != null) compositor.enabled = false;
            panel.Restore();
            ReleaseTextures();
            VrLog.Info("VR stopped, game view restored");
        }

        void RenderEyes()
        {
            pointer.Release();   // the eyes need the cameras' own masks and matrices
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
            hands.Show(Link, anchorPosition, anchorRotation, scale, originPosition, unturn);
            for (int e = 0; e < 2; e++)
            {
                Rect r = e == 0 ? layout.LeftEye : layout.RightEye;
                Vector3 local = unturn * (Link.EyePos[e] - originPosition);
                Vector3 position = anchorPosition + anchorRotation * (local * scale);
                Quaternion rotation = anchorRotation * (unturn * Link.EyeRot[e]);
                RenderEye(EyeTexture(e, (int)r.width, (int)r.height), position, rotation, Link.EyeTan[e]);
                eyeRects[e] = r;
            }
            hands.Hide();
            renderedPoseId = Link.PoseId;
            haveEyes = true;

            // For the next frame's picking: the controller ray, mapped into the world the
            // same way the eyes were.
            if (Pointing())
            {
                Vector3 aimLocal = unturn * (Link.AimPos - originPosition);
                aimOrigin = anchorPosition + anchorRotation * (aimLocal * scale);
                aimRotation = anchorRotation * (unturn * Link.AimRot);
                pointer.Apply(stack, aimOrigin, aimRotation);
            }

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

        /// <summary>
        /// The interface, again, into a texture the size of the window: every camera that draws
        /// it -- not the eyes, not screen effects, not cameras painting a backdrop -- in depth
        /// order. With the game view shown, the world goes in as well.
        /// </summary>
        void RenderUi()
        {
            if (uiTexture == null || uiTexture.width != Screen.width || uiTexture.height != Screen.height)
            {
                if (uiTexture != null)
                {
                    uiTexture.Release();
                    Destroy(uiTexture);
                }
                uiTexture = new RenderTexture(Screen.width, Screen.height, 24, RenderTextureFormat.ARGB32);
                uiTexture.name = "BesiegeVR interface";
                uiTexture.Create();
            }

            uiStack.Clear();
            foreach (Camera c in Camera.allCameras)
            {
                if (c.targetTexture != null || c == compositor) continue;
                if (IsEyeCamera(c))
                {
                    if (VrSettings.GameView) uiStack.Add(c);
                    continue;
                }
                bool backdrop = c.clearFlags == CameraClearFlags.SolidColor || c.clearFlags == CameraClearFlags.Skybox;
                if (!panel.IsOwn(c) && (c.cullingMask == 0 || (backdrop && !VrSettings.GameView))) continue;
                uiStack.Add(c);
            }
            uiStack.Sort(CompareDepth);
            foreach (Camera c in uiStack)
            {
                c.targetTexture = uiTexture;
                c.Render();
                c.targetTexture = null;
            }
            haveUi = true;
        }

        /// <summary>Called from the compositor camera's OnPostRender: paints the whole window.</summary>
        public void Composite()
        {
            if (!active || !haveEyes) return;
            GL.PushMatrix();
            GL.LoadPixelMatrix();
            DrawOpaque(FromTop(new Rect(0f, 0f, Screen.width, Screen.height)), Texture2D.blackTexture, Whole);
            DrawOpaque(FromTop(eyeRects[0]), eyeTextures[0], Whole);
            DrawOpaque(FromTop(eyeRects[1]), eyeTextures[1], Whole);
            if (haveUi)
            {
                foreach (VrPane p in panes)
                    if (p.Atlas.width > 0f) DrawOpaque(FromTop(p.Atlas), uiTexture, TextureRect(p.Rect));
            }
            stamp.Draw(FromTop(layout.Stamp), renderedPoseId);
            GL.PopMatrix();
        }

        /// <summary>
        /// DrawTexture's default material alpha-blends, and a camera texture's alpha is whatever
        /// the cameras left there (deferred lighting leaves it partial), so stale window content
        /// shows through. Hidden/BlitCopy writes colour as is; it is on the player's always-included
        /// shader list. It samples the texture the other way up from DrawTexture's own material,
        /// hence the flipped rect.
        /// </summary>
        void DrawOpaque(Rect rect, Texture texture, Rect source)
        {
            if (opaque == null && !warnedNoOpaque)
            {
                Shader shader = Shader.Find("Hidden/BlitCopy");
                if (shader != null) opaque = new Material(shader);
                else VrLog.Warn("Hidden/BlitCopy not found; eyes may show old window content through them");
                warnedNoOpaque = true;
            }
            if (opaque != null)
                Graphics.DrawTexture(new Rect(rect.x, rect.yMax, rect.width, -rect.height), texture, source, 0, 0, 0, 0, opaque);
            else
                Graphics.DrawTexture(rect, texture, source, 0, 0, 0, 0);
        }

        static Rect FromTop(Rect r)
        {
            return new Rect(r.x, Screen.height - r.y - r.height, r.width, r.height);
        }

        /// <summary>A window rectangle (top-left) as texture coordinates of a window-sized texture.</summary>
        static Rect TextureRect(Rect r)
        {
            return new Rect(r.x / Screen.width, (Screen.height - r.y - r.height) / Screen.height,
                            r.width / Screen.width, r.height / Screen.height);
        }

        /// <summary>
        /// `vr pick`: the ray the game itself would pick with right now, beside the ray the
        /// pointer meant, and what it hits. Proves ScreenPointToRay follows the controller.
        /// </summary>
        public void LogPick()
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                VrLog.Info("pick: no main camera");
                return;
            }
            Ray ray = cam.ScreenPointToRay(Input.mousePosition);
            RaycastHit hit;
            string hits = Physics.Raycast(ray, out hit) ? hit.collider.name + " at " + hit.distance.ToString("F2") : "nothing";
            Vector3 aimDirection = aimRotation * Vector3.forward;
            VrLog.Info("pick: pointer " + (Pointing() ? "on" : "off") + ", mouse " + V(Input.mousePosition)
                       + ", game ray " + V(ray.origin) + " -> " + V(ray.direction)
                       + ", aim " + V(aimOrigin) + " -> " + V(aimDirection)
                       + ", angle " + Vector3.Angle(ray.direction, aimDirection).ToString("F2") + " deg, hits " + hits
                       + ", menus at " + VrAtlas.Scale.ToString("F2") + " of full size");
        }

        /// <summary>`vr stats`: where the frame goes, since the last call.</summary>
        public void LogStats()
        {
            int n = Mathf.Max(statFrames, 1);
            VrLog.Info("stats over " + statFrames + " frames: " + (n / Mathf.Max((float)frameSeconds, 1e-3f)).ToString("F0") + " fps"
                       + ", menus " + (detectMs / n).ToString("F2") + " ms, eyes " + (eyesMs / n).ToString("F2") + " ms"
                       + ", interface " + (uiMs / Mathf.Max(uiRenders, 1)).ToString("F2") + " ms x " + uiRenders
                       + ", eyes " + (int)layout.LeftEye.width + " px, " + panes.Count + " menus at "
                       + VrAtlas.Scale.ToString("F2") + ", uirate " + VrSettings.UiRate + ", effects "
                       + (VrSettings.HideEffects ? "hidden" : "shown") + ", screen interface "
                       + (VrSettings.ScreenInterface ? "on" : "off"));
            string seen = "";
            foreach (string name in paneNames) seen += " " + name + "=" + paneFrames[name];
            VrLog.Info("stats menus seen (frames):" + (seen.Length > 0 ? seen : " none"));
            eyesMs = uiMs = detectMs = frameSeconds = 0;
            statFrames = uiRenders = 0;
            paneFrames.Clear();
            paneNames.Clear();
        }

        static string V(Vector3 v)
        {
            return "(" + v.x.ToString("F3") + ", " + v.y.ToString("F3") + ", " + v.z.ToString("F3") + ")";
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
                c.rect = Whole;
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

        void ReleaseTextures()
        {
            haveEyes = false;
            haveUi = false;
            for (int e = 0; e < 2; e++)
            {
                if (eyeTextures[e] == null) continue;
                eyeTextures[e].Release();
                Destroy(eyeTextures[e]);
                eyeTextures[e] = null;
            }
            if (uiTexture != null)
            {
                uiTexture.Release();
                Destroy(uiTexture);
                uiTexture = null;
            }
        }
    }
}
