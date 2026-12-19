using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// Hides the title screen's click effects while VR is on. Both are drawn for a flat screen:
    /// ScreenSpaceParticleOnClick puts particles where the mouse is, a fixed distance in front of
    /// the camera, and SoundRipple grows a distortion ripple. In the headset they become a wavy
    /// plane floating in front of the buttons. Their renderers are switched off, and back on
    /// when VR stops or the title is left.
    ///
    /// Also gives the title's DynamicTexts ("Join the community") a camera of their own.
    /// DynamicText pixel-snaps its position through its camera (Camera.main, the title camera)
    /// whenever that camera moves, and sizes its font from that camera's view. The controller
    /// pointer holds the title camera in perspective, looking down the ray, for the game's
    /// picking; snapped through that, the line jumped to the middle of the screen at another
    /// size. The stand-in is a disabled camera kept to the title camera's own view.
    ///
    /// And puts the mod's credit under Besiege's own ("BY SPIDERLING"), a TextMesh in the same
    /// font, size and colour, part of the logo's menu; removed when VR stops or the title is left.
    ///
    /// And brings the ring orbiting the planet (Mover/MAIN/Orbit: the moon, the level editor,
    /// the other worlds) towards the player by titleOrbitCloser metres. Its colliders move with
    /// it, so the world pointer still picks what is seen; put back when the title is left.
    /// </summary>
    public class VrTitleFx
    {
        const float ScanInterval = 0.2f;   // ripples are made on a click and last about a second

        readonly List<Renderer> hidden = new List<Renderer>();
        readonly List<Component> texts = new List<Component>();
        readonly List<Camera> textCams = new List<Camera>();
        Camera textCam;
        GameObject credit;
        float nextScan;
        const string CreditText = "A VR MOD BY WIZZ6RD";
        // Its line's distance below "BY SPIDERLING", in that text's heights: at 1.3 either one, grown
        // 1.4 times under the pointer, covered the other.
        const float CreditDrop = 2.0f;
        static System.Type dynamicText;
        static System.Reflection.FieldInfo camField;

        /// <param name="title">The title camera, or null off the title.</param>
        /// <param name="ortho">Its own orthographic setting (the pointer clears the flag).</param>
        /// <param name="islandsCam">Off the title, an expansion's islands' camera (perspective): their
        /// hit boxes, sea and haze as the other worlds' islands have.</param>
        public void Update(Camera title, bool ortho, Camera islandsCam)
        {
            if (title == null && islandsCam != null)
            {
                if (VrRig.SceneLoads != scanScene)
                {
                    scanScene = VrRig.SceneLoads;
                    nextSlowScan = 0f;
                }
                if (Time.unscaledTime < nextSlowScan) return;
                nextSlowScan = Time.unscaledTime + 2f;
                LevelHitBoxes();
                ExtendSea();
                HorizonHaze(islandsCam);
                return;
            }
            if (title == null)
            {
                Restore();
                return;
            }
            KeepTextCam(title, ortho);
            MoveOrbit(title);
            VrProf.Mark("t.textcam");
            // A world's islands (LevelSelect*) keep their own sky: the star field round the player
            // floated over their sea.
            bool islands = VrRig.Leveled(title.transform);
            stars.Update(islands ? null : title);
            sheep.Prepare();
            VrProf.Mark("t.stars");
            float now = Time.unscaledTime;
            // A new scene (the title to a world's islands keeps the title camera): look at once.
            if (VrRig.SceneLoads != scanScene)
            {
                scanScene = VrRig.SceneLoads;
                nextSlowScan = 0f;
            }
            if (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)) lastClick = now;
            if (now < nextScan) return;
            nextScan = now + ScanInterval;
            // Click effects are made on a click: searched for (FindObjectsOfType, milliseconds
            // each) only in the second and a half after one.
            if (now - lastClick < 1.5f)
            {
                foreach (ScreenSpaceParticleOnClick s in Object.FindObjectsOfType<ScreenSpaceParticleOnClick>())
                    if (s.particleSys != null) Hide(s.particleSys.GetComponent<Renderer>());
                foreach (SoundRipple r in Object.FindObjectsOfType<SoundRipple>())
                    Hide(r.GetComponent<Renderer>());
            }
            if (now >= nextBackdropScan) HideBackdrop();
            VrProf.Mark("t.scan");
            // The rest is there from the scene's start: looked for every two seconds.
            if (now < nextSlowScan) return;
            nextSlowScan = now + 2f;
            StandInTexts(title);
            if (credit == null) AddCredit();
            if (islands)
            {
                LevelHitBoxes();
                ExtendSea();
                HorizonHaze(title);
            }
            else TitleHitBoxes();
            VrProf.Mark("t.boxes");
        }
        float nextSlowScan, lastClick = -10f;
        int scanScene = -1;

        // --- the title's expansions and multiverse, pickable where they are drawn ---

        static readonly string[] boxedTitle = { "Mover/MAIN/DLCS/SPACE DLC", "Mover/MAIN/DLCS/WATER DLC", "black hole" };

        /// <summary>
        /// The two expansions (Mover/MAIN/DLCS: SPACE DLC, WATER DLC) take the mouse on a sphere
        /// at their origin, but the water planet is drawn metres off it, and the multiverse's black
        /// hole is a sphere much smaller than its swirl. Each gets a trigger box round what it
        /// draws (BoxAround), a child of its Rigidbody, so Unity's mouse events still reach it.
        /// </summary>
        void TitleHitBoxes()
        {
            titleBoxes.RemoveAll(IsGone);
            foreach (string path in boxedTitle)
            {
                GameObject g = path == "black hole" ? null : GameObject.Find(path);
                if (path == "black hole")
                {
                    Transform bh = FindBlackHole();
                    if (bh != null) g = bh.gameObject;
                }
                if (g == null || boxedRoots.Contains(g.transform)) continue;
                GameObject box;
                if (path == "black hole")
                {
                    // A cube on the hole as large as the sandboxes' statue takes clicks: round
                    // all its quads the box reached over the multiverse statue beside it.
                    BoxCollider statue = nudged[1] != null ? nudged[1].GetComponentInChildren<BoxCollider>() : null;
                    if (statue == null) continue;
                    Vector3 size = statue.bounds.size;
                    float side = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
                    boxedRoots.Add(g.transform);
                    box = BoxOf(g.transform, new Bounds(g.transform.position, Vector3.one * side));
                }
                else
                {
                    boxedRoots.Add(g.transform);
                    box = BoxAround(g.transform, null);
                }
                if (box != null) VrLog.Info("title: hit box round " + path + " " + box.GetComponent<BoxCollider>().bounds);
            }
        }
        readonly List<Transform> boxedRoots = new List<Transform>();

        /// <summary>A trigger box round a hierarchy's drawn meshes (not its sky glows, icons or
        /// padlocks), parented to it. `below`: leave out renderers under this height.</summary>
        GameObject BoxAround(Transform root, Bounds? start)
        {
            bool any = start.HasValue;
            Bounds b = any ? start.Value : new Bounds();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>())
            {
                if (!(r is MeshRenderer) || !r.enabled) continue;
                string n = r.gameObject.name;
                if (n.StartsWith("Bg GlowPlanet") || n.StartsWith("NotidIcon") || n.StartsWith("padlock") || n.StartsWith("BesiegeVR")) continue;
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            if (!any) return null;
            return BoxOf(root, b);
        }

        /// <summary>A trigger box filling `b` (world, axis-aligned as it is now), parented to root.</summary>
        GameObject BoxOf(Transform root, Bounds b)
        {
            GameObject box = new GameObject("BesiegeVR_HitBox");
            box.layer = root.gameObject.layer;
            box.transform.SetParent(root, false);
            box.transform.position = b.center;
            box.transform.rotation = Quaternion.identity;
            Vector3 ls = box.transform.lossyScale;
            BoxCollider bc = box.AddComponent<BoxCollider>();
            bc.isTrigger = true;
            bc.size = new Vector3(b.size.x / Mathf.Max(1e-4f, Mathf.Abs(ls.x)), b.size.y / Mathf.Max(1e-4f, Mathf.Abs(ls.y)),
                                  b.size.z / Mathf.Max(1e-4f, Mathf.Abs(ls.z)));
            hitBoxes.Add(box);
            titleBoxes.Add(bc);
            return box;
        }

        // The title's boxes (not the islands'): the controllers' rays end on them (VrRig.RayHit).
        static bool IsGone(Collider c) { return c == null; }
        static readonly List<Collider> titleBoxes = new List<Collider>();
        public static int TitleBoxCount { get { return titleBoxes.Count; } }
        public static bool IsTitleBox(Collider c)
        {
            for (int i = 0; i < titleBoxes.Count; i++)
                if (ReferenceEquals(titleBoxes[i], c)) return true;
            return false;
        }

        // --- the black hole, a few quads one behind the other, turned to the headset ---

        Transform blackHole;
        Quaternion blackHoleKept;
        bool blackHoleTurned;
        readonly List<Transform> flattened = new List<Transform>();
        readonly List<float> flatZ = new List<float>();
        const float FlatMiddle = -0.38f;

        /// <summary>
        /// The multiverse's black hole is quads at different depths that LookAtCamera keeps facing
        /// its camera; from the headset's side they came apart into three layers. For the eyes'
        /// render it faces the head instead (+Z at it, as LookAt does), and is put back after.
        /// </summary>
        /// <summary>"black hole 3" by name was not found (GameObject.Find gave null): the
        /// LookAtCamera whose object is named "black hole...".</summary>
        static Transform FindBlackHole()
        {
            foreach (LookAtCamera l in Object.FindObjectsOfType<LookAtCamera>())
                if (l.gameObject.name.StartsWith("black hole")) return l.transform;
            return null;
        }

        // The Broken Beyond's sun (SPACE DLC/Sun) has two LookAtCamera quads: its glow, 0.8 m
        // behind the sun along Besiege's flat camera, and a rim at its middle. Seen from the
        // headset the glow stood off the sun to one side and both were planes at a slant. For the
        // eyes' render each stands on the line from the head through the sun, as far behind it
        // as it was along the title camera, and faces the head; put back after.
        readonly List<Transform> sunQuads = new List<Transform>();
        readonly List<Vector3> sunQuadPos = new List<Vector3>();
        readonly List<Quaternion> sunQuadRot = new List<Quaternion>();
        Transform sun;
        int sunScene = -1;
        bool sunTurned;

        void FaceSun(Camera title, Vector3 head)
        {
            if (sunScene != VrRig.SceneLoads)
            {
                sunScene = VrRig.SceneLoads;
                GameObject g = GameObject.Find("Mover/MAIN/DLCS/SPACE DLC/Sun");
                sun = g != null ? g.transform : null;
                sunQuads.Clear();
                if (sun != null)
                    for (int i = 0; i < sun.childCount; i++)
                        if (sun.GetChild(i).GetComponent<LookAtCamera>() != null) sunQuads.Add(sun.GetChild(i));
            }
            if (sun == null || !sun.gameObject.activeInHierarchy || sunQuads.Count == 0) return;
            Vector3 c = sun.position, away = c - head;
            if (away.sqrMagnitude < 1e-6f) return;
            away.Normalize();
            sunQuadPos.Clear();
            sunQuadRot.Clear();
            Vector3 forward = title.transform.forward;
            foreach (Transform q in sunQuads)
            {
                if (q == null)
                {
                    sunQuadPos.Add(Vector3.zero);
                    sunQuadRot.Add(Quaternion.identity);
                    continue;
                }
                sunQuadPos.Add(q.position);
                sunQuadRot.Add(q.rotation);
                q.position = c + away * Vector3.Dot(q.position - c, forward);
                q.rotation = Quaternion.LookRotation(-away, title.transform.up);
            }
            sunTurned = true;
        }

        void UnfaceSun()
        {
            if (!sunTurned) return;
            sunTurned = false;
            for (int i = 0; i < sunQuads.Count && i < sunQuadPos.Count; i++)
                if (sunQuads[i] != null)
                {
                    sunQuads[i].position = sunQuadPos[i];
                    sunQuads[i].rotation = sunQuadRot[i];
                }
        }

        int blackHoleScene = -1;

        readonly VrBlackSheep sheep = new VrBlackSheep();

        public void FaceHead(Camera title, Vector3 head)
        {
            if (title == null) return;
            FaceSun(title, head);
            sheep.Update(VrRig.Leveled(title.transform) ? null : title, head, title.transform.forward);
            if (blackHole == null)
            {
                // Looked for once a scene: a search of every script, and with no black hole every frame.
                if (blackHoleScene == VrRig.SceneLoads) return;
                blackHoleScene = VrRig.SceneLoads;
                blackHole = FindBlackHole();
                if (blackHole == null) return;
            }
            Vector3 toHead = head - blackHole.position;
            if (toHead.sqrMagnitude < 1e-6f) return;
            blackHoleKept = blackHole.rotation;
            blackHoleTurned = true;
            // LookAtCamera points +Z at its own camera (Camera.main at its Start, not always the
            // title camera): the same here, at the head.
            blackHole.rotation = Quaternion.LookRotation(toHead, title.transform.up);
            // Its quads stand 0.17, 0.38 and 0.63 behind it: with the eyes off the camera's line
            // the black disc showed on a plane in front of the white ring. Pressed to within a
            // hundredth of that, they keep their drawing order and read as one picture.
            flattened.Clear();
            flatZ.Clear();
            foreach (Transform q in blackHole)
            {
                if (q.name.StartsWith("BesiegeVR") || q.GetComponent<Renderer>() == null) continue;
                Vector3 lp = q.localPosition;
                flattened.Add(q);
                flatZ.Add(lp.z);
                lp.z = FlatMiddle + (lp.z - FlatMiddle) * 0.02f;
                q.localPosition = lp;
            }
        }

        public void UnfaceHead()
        {
            UnfaceSun();
            if (!blackHoleTurned) return;
            blackHoleTurned = false;
            if (blackHole != null) blackHole.rotation = blackHoleKept;
            for (int i = 0; i < flattened.Count; i++)
                if (flattened[i] != null)
                {
                    Vector3 lp = flattened[i].localPosition;
                    lp.z = flatZ[i];
                    flattened[i].localPosition = lp;
                }
            flattened.Clear();
            flatZ.Clear();
        }

        // --- the islands' levels, pickable by what stands on them ---

        readonly List<GameObject> hitBoxes = new List<GameObject>();
        readonly List<LoadALevel> boxed = new List<LoadALevel>();

        /// <summary>
        /// A level on a world's islands takes the mouse only on its island's flat top (the
        /// "Green" MeshCollider under its Rigidbody); the castle, flags and figures on it have
        /// none. Besiege looks down on them, so the top is under everything drawn. From the
        /// headset's level view, rays through the buildings passed over that top and picked the
        /// island behind. Each level gets one trigger box, a child of its Rigidbody, so Unity's
        /// mouse events go to the level as before: as wide as its island's top, from a little
        /// below that top (the rim of the rock pillar) up to the highest of what stands on it.
        /// Boxes round each mesh on it, and before that one box round the island, its pillar and
        /// everything near it, reached over the levels behind (a long prop, a neighbour's tower)
        /// and took their clicks. Removed with the rest.
        /// </summary>
        void LevelHitBoxes()
        {
            foreach (LoadALevel level in Object.FindObjectsOfType<LoadALevel>())
            {
                if (boxed.Contains(level)) continue;
                boxed.Add(level);
                Rigidbody body = level.GetComponent<Rigidbody>();
                if (body == null) continue;
                Collider top = null;
                foreach (Collider c in level.GetComponentsInChildren<Collider>())
                    if (!c.isTrigger && (top == null || c.bounds.size.sqrMagnitude > top.bounds.size.sqrMagnitude)) top = c;
                if (top == null) continue;
                Bounds island = top.bounds;
                float reach = Mathf.Max(island.size.x, island.size.z);
                // The highest thing standing on the island: meshes whose middle is over its top,
                // not wider than it (sky and sea planes), not particles (glows, smoke).
                float highest = island.max.y;
                foreach (Renderer r in level.GetComponentsInChildren<Renderer>())
                {
                    if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer) || !r.enabled) continue;
                    Bounds rb = r.bounds;
                    if (rb.max.y <= island.max.y) continue;
                    if (Mathf.Max(rb.size.x, rb.size.z) > reach * 1.2f) continue;
                    Vector3 at = rb.center;
                    if (Mathf.Abs(at.x - island.center.x) > island.extents.x || Mathf.Abs(at.z - island.center.z) > island.extents.z) continue;
                    Material m = r.sharedMaterial;
                    if (m != null && m.shader != null && m.shader.name.StartsWith("Particles")) continue;
                    highest = Mathf.Max(highest, rb.max.y);
                }
                float bottom = island.min.y - 0.1f * reach;
                Bounds box = new Bounds(island.center, Vector3.zero);
                box.SetMinMax(new Vector3(island.min.x, bottom, island.min.z), new Vector3(island.max.x, highest, island.max.z));
                GameObject go = new GameObject("BesiegeVR_LevelHitBox");
                go.layer = top.gameObject.layer;
                go.transform.SetParent(level.transform, false);
                go.transform.position = box.center;
                go.transform.rotation = Quaternion.identity;
                Vector3 ls = go.transform.lossyScale;
                BoxCollider bc = go.AddComponent<BoxCollider>();
                bc.isTrigger = true;
                bc.size = new Vector3(box.size.x / Mathf.Max(1e-4f, Mathf.Abs(ls.x)), box.size.y / Mathf.Max(1e-4f, Mathf.Abs(ls.y)),
                                      box.size.z / Mathf.Max(1e-4f, Mathf.Abs(ls.z)));
                hitBoxes.Add(go);
                if (traceBoxes) VrLog.Info("islands: box for " + level.name + " (" + level.levelToLoad + ") " + box.center + " size " + box.size + " (top " + island.size + ")");
            }
            if (traceBoxes && boxesLogged && !picksTested && VrRig.TitleEye != Vector3.zero)
            {
                // From the eye at each level's middle, a little over its island's top: whose box
                // takes the ray (another level's only where that one stands in front).
                picksTested = true;
                int right = 0, wrong = 0;
                foreach (LoadALevel level in boxed)
                {
                    if (level == null) continue;
                    BoxCollider own = null;
                    foreach (BoxCollider bc in level.GetComponentsInChildren<BoxCollider>())
                        if (bc.name == "BesiegeVR_LevelHitBox") own = bc;
                    if (own == null) continue;
                    Bounds ob = own.bounds;
                    Vector3 eye = VrRig.TitleEye;
                    // A 5 x 5 grid over the box, as seen: the share of it whose ray reaches it.
                    int mine = 0, all = 0;
                    string blocker = "";
                    for (int i = 0; i < 5; i++)
                        for (int j = 0; j < 5; j++)
                        {
                            Vector3 aim = new Vector3(ob.center.x + ob.extents.x * (i - 2) * 0.4f,
                                                      ob.min.y + ob.size.y * (0.1f + 0.2f * j), ob.center.z);
                            RaycastHit hit;
                            all++;
                            if (!Physics.Raycast(eye, (aim - eye).normalized, out hit, 10000f)) continue;
                            LoadALevel got = hit.collider.GetComponentInParent<LoadALevel>();
                            if (got == level) mine++;
                            else if (blocker.Length == 0) blocker = got != null ? got.name : VrCommands.PathOf(hit.collider.transform) + (hit.collider.isTrigger ? " (trigger)" : "");
                        }
                    if (mine > 0) right++;
                    else wrong++;
                    VrLog.Info("islands: " + level.name + " takes " + mine + " of " + all + " rays" + (blocker.Length > 0 ? ", others to " + blocker : ""));
                }
                VrLog.Info("islands: picks from the eye: " + right + " right, " + wrong + " not");
            }
            if (hitBoxes.Count > 0 && !boxesLogged)
            {
                boxesLogged = true;
                VrLog.Info("islands: " + boxed.Count + " levels given " + hitBoxes.Count + " hit boxes (queriesHitTriggers "
                           + Physics.queriesHitTriggers + ")");
            }
        }
        bool boxesLogged, picksTested;

        // --- the islands' sea, out to the horizon ---

        GameObject sea;
        Renderer seaFor;
        const float SeaGrow = 12f;   // the copy is this many times the game's sea, about 12 km across
        /// <summary>Title units the eyes' far plane must reach on a world's islands for the sea.</summary>
        public static float SeaReach;

        /// <summary>
        /// A world's islands stand in a sea (the "Floor" plane, Water material, about a kilometre
        /// across). Besiege looks down on it; from the headset's level view its edge was a line
        /// well below the horizon with bare sky under it. A copy, SeaGrow times as wide, lies just
        /// under it, so the sea runs to the horizon; the eyes' far plane is pushed out to reach it
        /// (SeaReach, VrRig.TitleAnchor). Destroyed with the rest.
        /// </summary>
        void ExtendSea()
        {
            if (sea != null && seaFor != null) return;
            SeaReach = 0f;
            // Krolmar's camera carries a grey sphere 1.2 km round it (FOG SPHERE) and a fog volume
            // 900 m across (Hidden/FogVolume), both mostly beyond the game's far plane; with the
            // far plane out at the sea's edge the fog filled the sky bright cyan behind the name.
            foreach (Renderer r in Object.FindObjectsOfType<Renderer>())
            {
                if (!r.enabled) continue;
                Material fm = r.sharedMaterial;
                if (r.name == "FOG SPHERE" || (fm != null && fm.shader != null && fm.shader.name == "Hidden/FogVolume")) Hide(r);
            }
            Renderer best = null;
            foreach (Renderer r in Object.FindObjectsOfType<Renderer>())
            {
                if (!(r is MeshRenderer) || !r.enabled || r.gameObject.name.StartsWith("BesiegeVR")) continue;
                Material m = r.sharedMaterial;
                // Ipsilon's and Tolbrynd's sea is "Water 1"; Valfross's and Krolmar's have their
                // own materials, but every one is the scene's "Floor".
                if (m == null || !(m.name.StartsWith("Water") || r.name == "Floor")) continue;
                if (Mathf.Min(r.bounds.size.x, r.bounds.size.z) < 200f) continue;
                if (best == null || r.bounds.size.x > best.bounds.size.x) best = r;
            }
            if (best == null) return;
            MeshFilter f = best.GetComponent<MeshFilter>();
            if (f == null || f.sharedMesh == null) return;
            sea = new GameObject("BesiegeVR Sea");
            sea.layer = best.gameObject.layer;
            sea.transform.position = best.transform.position - Vector3.up * (0.02f * best.bounds.size.x / 1000f + 0.05f);
            sea.transform.rotation = best.transform.rotation;
            Vector3 ls = best.transform.lossyScale;
            sea.transform.localScale = new Vector3(ls.x * SeaGrow, ls.y, ls.z * SeaGrow);
            sea.AddComponent<MeshFilter>().sharedMesh = f.sharedMesh;
            MeshRenderer mr = sea.AddComponent<MeshRenderer>();
            mr.sharedMaterials = best.sharedMaterials;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            seaFor = best;
            seaTop = best;
            SeaReach = 0.5f * SeaGrow * Mathf.Max(best.bounds.size.x, best.bounds.size.z);
            VrLog.Info("islands: sea " + best.name + " " + best.bounds.size + " copied " + SeaGrow + " times as wide");
        }
        /// <summary>
        /// World units along a ray to the sea's surface on a world's islands, 0 if it does not meet
        /// it (or there is no sea). The sea has no collider of its own (the game's `Floor` is far
        /// smaller than the copy and has none to the horizon): rays ran on through it to their full
        /// length. A plane at the game sea's top, out to the copy's edge.
        /// </summary>
        public static float SeaHit(Vector3 from, Vector3 along)
        {
            if (seaTop == null || SeaReach <= 0f || along.y >= -1e-5f) return 0f;
            float y = seaTop.bounds.max.y;
            if (from.y <= y) return 0f;
            float t = (y - from.y) / along.y;
            Vector3 at = from + along * t;
            Vector3 c = seaTop.bounds.center;
            float dx = at.x - c.x, dz = at.z - c.z;
            return dx * dx + dz * dz <= SeaReach * SeaReach ? t : 0f;
        }
        static Renderer seaTop;

        // --- haze at the horizon ---

        GameObject haze;
        const float HazeFrom = 0.8f;
        const float HazeInner = 0.25f;   // the haze starts this many island-widths out (about 250 m)
        const float HazeWallAt = 0.95f;  // the wall of haze over the horizon: its radius as a share of SeaReach
        const float HazeWallUp = 0.16f;  // and its height as a share of its radius (about 9 degrees)

        /// <summary>
        /// The sea ends in a hard line against the sky, and the water's shader takes no Unity fog.
        /// A flat ring on the sea (vertex-coloured, Sprites/Default) fades from clear, beyond the
        /// islands, to the sky's colour at the sea's far edge, so the sea melts into the sky. Not
        /// fog: the islands are not touched. Destroyed with the rest (UnHaze).
        /// </summary>
        void HorizonHaze(Camera cam)
        {
            if (SeaReach <= 0f || seaFor == null || cam == null) return;
            Color sky = HazeSky;
            if (haze != null) return;
            Vector3 c = seaFor.bounds.center;
            // The sea lies within a few degrees of the horizon from the headset (50 m up, a sea 5 km
            // out is 0.6 degrees below it), so the fade is by angle, not distance: the share of
            // the way to the horizon, 1 - inner / r, which is 0 at `inner` and near 1 far out.
            float inner = Mathf.Max(seaFor.bounds.size.x, seaFor.bounds.size.z) * HazeInner;
            float full = SeaReach * HazeFrom;
            float outer = SeaReach * 1.3f;
            float top = 1f - inner / full;
            const int segs = 72;
            const int steps = 28;
            const int wallRows = 10;
            int ringVerts = (steps + 1) * segs;
            Vector3[] v = new Vector3[ringVerts + (wallRows + 1) * segs];
            Color[] col = new Color[v.Length];
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                float r = inner * Mathf.Pow(outer / inner, t);
                float k = Mathf.Clamp01((1f - inner / r) / top);
                float a = k * k * (3f - 2f * k);
                for (int j = 0; j < segs; j++)
                {
                    float ang = j * 2f * Mathf.PI / segs;
                    v[i * segs + j] = new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
                    col[i * segs + j] = new Color(sky.r, sky.g, sky.b, a);
                }
            }
            // A wall at the horizon fading upwards, so the haze reaches into the sky too.
            float wr = SeaReach * HazeWallAt, wh = wr * HazeWallUp;
            for (int i = 0; i <= wallRows; i++)
            {
                float k = i / (float)wallRows;
                float a = 1f - k * k * (3f - 2f * k);
                for (int j = 0; j < segs; j++)
                {
                    float ang = j * 2f * Mathf.PI / segs;
                    v[ringVerts + i * segs + j] = new Vector3(Mathf.Cos(ang) * wr, k * wh, Mathf.Sin(ang) * wr);
                    col[ringVerts + i * segs + j] = new Color(sky.r, sky.g, sky.b, a);
                }
            }
            int[] tri = new int[(steps + wallRows) * segs * 6];
            int n = 0;
            for (int i = 0; i < wallRows; i++)
                for (int j = 0; j < segs; j++)
                {
                    int a0 = ringVerts + i * segs + j, a1 = ringVerts + i * segs + (j + 1) % segs, b0 = a0 + segs, b1 = a1 + segs;
                    tri[n++] = a0; tri[n++] = b0; tri[n++] = a1;
                    tri[n++] = a1; tri[n++] = b0; tri[n++] = b1;
                }
            for (int i = 0; i < steps; i++)
                for (int j = 0; j < segs; j++)
                {
                    int a0 = i * segs + j, a1 = i * segs + (j + 1) % segs, b0 = a0 + segs, b1 = a1 + segs;
                    tri[n++] = a0; tri[n++] = b0; tri[n++] = a1;
                    tri[n++] = a1; tri[n++] = b0; tri[n++] = b1;
                    // Both faces: seen from below the water's plane never, but cheap.
                }
            Mesh m = new Mesh();
            m.vertices = v;
            m.colors = col;
            m.triangles = tri;
            m.RecalculateBounds();
            haze = new GameObject("BesiegeVR Haze");
            haze.layer = seaFor.gameObject.layer;
            // Just over the sea (the copy lies just under the game's own).
            haze.transform.position = new Vector3(c.x, seaFor.bounds.max.y + 8f, c.z);
            haze.AddComponent<MeshFilter>().sharedMesh = m;
            MeshRenderer mr = haze.AddComponent<MeshRenderer>();
            Material mat = new Material(Shader.Find("Sprites/Default"));
            mat.renderQueue = 3500;
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            VrLog.Info("islands: haze " + sky + " from " + inner + " to " + full + ", ring out to " + outer);
        }

        /// <summary>
        /// The sky's colour at the horizon as it shows in the eyes (measured in all four worlds: the
        /// same, and not the camera's background colour, which is 0.15, 0.18, 0.22 before the
        /// level's effects).
        /// </summary>
        static readonly Color HazeSky = new Color(0.172f, 0.169f, 0.294f, 1f);

        void UnHaze()
        {
            if (haze != null) Object.Destroy(haze);
            haze = null;
        }

        static readonly bool traceBoxes = (System.Environment.GetEnvironmentVariable("BESIEGEVR_TRACE_HOVER") ?? "").Length > 0;

        float nextBackdropScan;

        /// <summary>
        /// Besiege's sky is flat: a starfield picture and large additive glows ("Bg GlowPlanet",
        /// the haze behind the planet) on quads behind the planets, and a smoke of additive particles
        /// (MAIN/Smoke, material MenuSmoke) 9 m behind the main planet. In the headset they are a
        /// wall with a cloud painted on it, in front of the stars round the player (VrStars), so
        /// they are switched off while the title shows in VR, back on with the rest. The islands'
        /// own smoke (SMOKE, CloudParticleVolume) stays.
        /// </summary>
        void HideBackdrop()
        {
            nextBackdropScan = Time.unscaledTime + 2f;
            int before = hidden.Count;
            foreach (Renderer r in Object.FindObjectsOfType<Renderer>())
            {
                if (!r.enabled || r.gameObject.name.StartsWith("BesiegeVR")) continue;
                string n = r.gameObject.name;
                Material m = r.sharedMaterial;
                string tex = m != null && m.mainTexture != null ? m.mainTexture.name : "";
                string mat = m != null ? m.name : "";
                if (tex.StartsWith("Starfield") || n.StartsWith("STARS BG") || n.StartsWith("Bg GlowPlanet") ||
                    mat.StartsWith("MenuSmoke"))
                    Hide(r);
            }
            if (hidden.Count > before && !backdropLogged)
            {
                backdropLogged = true;
                string names = "";
                for (int i = before; i < hidden.Count; i++)
                    if (hidden[i] != null) names += (names.Length > 0 ? ", " : "") + hidden[i].gameObject.name;
                VrLog.Info("title: flat sky hidden (" + (hidden.Count - before) + " renderers: " + names + ")");
            }
        }
        bool backdropLogged;

        readonly VrStars stars = new VrStars();

        /// <summary>The planet's body whose centre of mass the stick spin moved
        /// (VrRig.TurnPlanets), and what it was; put back with the rest.</summary>
        Rigidbody comBody;
        Vector3 comRest;

        public void HoldCentre(Rigidbody rb, Vector3 localCentre)
        {
            if (rb != comBody)
            {
                if (comBody != null) comBody.centerOfMass = comRest;
                comBody = rb;
                comRest = rb.centerOfMass;
            }
            if ((rb.centerOfMass - localCentre).sqrMagnitude > 1e-8f) rb.centerOfMass = localCentre;
        }

        public void Restore()
        {
            if (comBody != null) comBody.centerOfMass = comRest;
            comBody = null;
            stars.Destroy();
            sheep.Destroy();
            foreach (Renderer r in hidden)
                if (r != null) r.enabled = true;
            hidden.Clear();
            nextBackdropScan = 0f;
            backdropLogged = false;
            for (int i = 0; i < texts.Count; i++)
                if (texts[i] != null && (Camera)camField.GetValue(texts[i]) == textCam)
                    camField.SetValue(texts[i], textCams[i]);
            texts.Clear();
            textCams.Clear();
            if (textCam != null) Object.Destroy(textCam.gameObject);
            textCam = null;
            if (credit != null) Object.Destroy(credit);
            credit = null;
            for (int i = 0; i < nudged.Length; i++)
            {
                if (nudged[i] != null && nudged[i].localPosition == nudgeSet[i]) nudged[i].localPosition = nudgeHome[i];
                nudged[i] = null;
            }
            worldRenderers = null;
            nearMetres = 0f;
            foreach (GameObject box in hitBoxes)
                if (box != null) Object.Destroy(box);
            hitBoxes.Clear();
            titleBoxes.Clear();
            if (sea != null) Object.Destroy(sea);
            sea = null;
            UnHaze();
            seaFor = null;
            seaTop = null;
            SeaReach = 0f;
            boxed.Clear();
            boxedRoots.Clear();
            UnfaceHead();
            blackHole = null;
            boxesLogged = false;
            picksTested = false;
            nextSlowScan = 0f;
            RestoreColumn();
        }

        // Title objects brought towards the player: the ring orbiting the planet (the moon, the
        // level editor, the other worlds) and the statue that opens the sandboxes and expansions.
        // Offsets in metres towards the camera, and a share of the way to the middle sideways.
        static readonly string[] nudgePaths = { "Mover/MAIN/Orbit", "Mover/MAIN/SANDBOXES", "Mover/SANDBOXES", "Mover/MAIN/DLCS" };
        readonly Transform[] nudged = new Transform[4];
        readonly Vector3[] nudgeHome = new Vector3[4], nudgeSet = new Vector3[4];

        void MoveOrbit(Camera title)
        {
            // TitleSize metres span the title camera's 2 x orthographicSize units.
            float perMetre = 2f * title.orthographicSize / Mathf.Max(0.1f, VrSettings.TitleSize);
            Nudge(0, title, VrSettings.TitleOrbitCloser * perMetre, 0f);
            Nudge(1, title, VrSettings.TitleExpansionsCloser * perMetre, 0.35f);
            Nudge(2, title, VrSettings.TitleSandboxesCloser * perMetre, 0f);   // the expansions' worlds
            PlaceExpansions(title);
        }

        // --- the other worlds on orbits round the planet ---

        class Placed
        {
            public Transform T;
            public Vector3 Home;           // localPosition as the game had it
            public Quaternion HomeRot;     // localRotation as the game had it
            public Vector3 Centre;         // its drawn middle, in its own space
            public float Size;             // its drawn radius, title units
            public float A;                // the orbit's semi-major axis, title units
            public float E;                // its eccentricity (the planet at a focus)
            public Quaternion Plane;       // turns the level plane (x right, z towards the eye) into the orbit's, periapsis along x
            public float Phase;            // degrees from periapsis
            public float Mean;             // degrees a second at mean motion
            public Placed Follow;          // moved with another (the multiverse's statue with its hole)
        }
        readonly List<Placed> placed = new List<Placed>();
        bool placedReady;
        Transform planet;                  // Mover/MAIN/Planet collider: its Rigidbody turns
        Quaternion planetRest;             // its world rotation when the orbits were set up
        Quaternion levelRest;              // the title camera's axes then: x right, y up, z forward
        const float InnerDegreesPerSecond = 6f;   // the innermost orbit's mean motion; further out slower (Kepler)
        const float OrbitGap = 0.05f;       // planet radii between neighbours' nearest and furthest reach, at least
        const float PlanetGap = 0.25f;      // planet radii between the drawn planet and the innermost world's nearest reach
        // A world's drawn radius against its bounding box's largest half-side: round worlds and
        // the hole's quads at angles fill much less than the box.
        const float SizeOfBox = 0.7f;
        // Each orbit in turn, innermost first: tilt from level (degrees), the line it tilts about
        // (degrees round the planet), eccentricity, and where its nearest point lies (degrees in
        // its plane). All near level, none alike.
        static readonly float[] Tilts = { 7f, -11f, 15f, -5f, 9f };
        static readonly float[] Nodes = { 20f, 115f, 205f, 290f, 60f };
        static readonly float[] Eccs = { 0.02f, 0.045f, 0.01f, 0.055f, 0.03f };
        static readonly float[] Periapses = { 0f, 100f, 40f, 220f, 160f };

        /// <summary>Title units from the planet's middle to the furthest any world reaches, for the
        /// title's eye to stand clear of the orbits (VrRig.TitleAnchor); 0 before they are set up.</summary>
        public float OrbitReach { get; private set; }
        /// <summary>The planet's radius, title units.</summary>
        public float PlanetRadius { get; private set; }
        /// <summary>The planet's middle; it never moves, only turns.</summary>
        public Vector3 PlanetCentreRest { get; private set; }

        static float MaxExtent(Bounds b)
        {
            return Mathf.Max(b.extents.x, Mathf.Max(b.extents.y, b.extents.z));
        }

        /// <summary>
        /// The sandboxes' statue, the multiverse's black hole (with its statue), the Broken Beyond
        /// (SPACE DLC) and the Splintered Sea (WATER DLC) circle the planet, each on an orbit of its
        /// own: near level, each tilted its own way, some a little elliptic, the planet at a focus
        /// and the worlds faster near it (Kepler). Their nearest and furthest reaches are kept
        /// apart by the worlds' sizes, so no two ever meet. Each starts on the side Besiege's flat
        /// title has it. The whole system turns with the planet (the right stick, a right-button
        /// drag): orbits are laid out in the planet's turn since they were set up. Placed from
        /// each one's home every frame: nothing creeps.
        /// </summary>
        void PlaceExpansions(Camera title)
        {
            Transform statue = nudged[1];
            if (statue == null) return;
            Transform main = statue.parent;
            if (main == null) return;
            if (!placedReady && !SetUpOrbits(main, statue, title)) return;
            Vector3 c = PlanetCentreRest;   // the planet turns about it (VrRig.TurnPlanets), never moves
            Quaternion turn = planet != null ? planet.rotation * Quaternion.Inverse(planetRest) : Quaternion.identity;
            Quaternion frame = turn * levelRest;
            float dt = Time.unscaledDeltaTime;
            foreach (Placed q in placed)
            {
                if (q.T == null) continue;
                q.T.localPosition = q.Home;
                q.T.localRotation = q.HomeRot;
                Placed o = q.Follow != null ? q.Follow : q;
                if (q.Follow == null)
                {
                    // Kepler's second law: faster near the planet.
                    float f = q.Phase * Mathf.Deg2Rad, k = 1f + q.E * Mathf.Cos(f);
                    float rate = q.Mean * k * k / Mathf.Pow(1f - q.E * q.E, 1.5f);
                    q.Phase = Mathf.Repeat(q.Phase + rate * dt, 360f);
                }
                Vector3 want = c + frame * (o.Plane * OrbitPoint(o));
                q.T.position += want - q.T.TransformPoint(q.Centre);
            }
            nudgeSet[1] = statue.localPosition;   // Nudge takes it for its own setting
            if (Time.unscaledTime >= nextOrbitTrace && System.Environment.GetEnvironmentVariable("BESIEGEVR_TRACE_HOVER") != null)
            {
                nextOrbitTrace = Time.unscaledTime + 2f;
                string line = "title: worlds at";
                foreach (Placed q in placed)
                {
                    if (q.T == null) continue;
                    Bounds b;
                    Vector3 sp = DrawnBounds(q.T, out b) ? title.transform.InverseTransformPoint(b.center) - title.transform.InverseTransformPoint(c) : Vector3.zero;
                    line += " " + VrName.Of(q.T) + " " + (sp / PlanetRadius).ToString("F1");
                }
                VrLog.Info(line + "; planet " + (planet != null ? planet.name + " turned " + Quaternion.Angle(planet.rotation, planetRest).ToString("F0") + " rot " + planet.rotation.eulerAngles.ToString("F0") : "none"));
            }
        }
        float nextOrbitTrace;

        /// <summary>A point of its orbit in its own plane: periapsis along +x, the orbit in x-z.</summary>
        static Vector3 OrbitPoint(Placed q)
        {
            float f = q.Phase * Mathf.Deg2Rad;
            float r = q.A * (1f - q.E * q.E) / (1f + q.E * Mathf.Cos(f));
            return new Vector3(Mathf.Cos(f), 0f, Mathf.Sin(f)) * r;
        }

        Vector3 PlanetCentre(Transform main)
        {
            Collider pc = planet != null ? planet.GetComponent<Collider>() : null;
            return pc != null ? pc.bounds.center : planet != null ? planet.position : main.position;
        }

        /// <summary>The planet's collider, for the title's depth: the one thing on the title that
        /// never moves (it only turns). Null where there is none (a world's islands).</summary>
        public Collider PlanetCollider()
        {
            return planet != null && placedReady ? planet.GetComponent<Collider>() : null;
        }

        /// <summary>What turns when the player turns the planet: the PlanetRotateMouse under MAIN
        /// with a Rigidbody that is not kinematic (a drag or the right stick spins it).</summary>
        static Transform FindPlanet(Transform main)
        {
            foreach (PlanetRotateMouse p in main.GetComponentsInChildren<PlanetRotateMouse>(true))
            {
                Rigidbody rb = p.GetComponent<Rigidbody>();
                if (rb != null && !rb.isKinematic) return p.transform;
            }
            return null;
        }

        bool SetUpOrbits(Transform main, Transform statue, Camera title)
        {
            Transform space = main.Find("DLCS/SPACE DLC"), water = main.Find("DLCS/WATER DLC");
            Transform hole = FindBlackHole();
            // Either expansion may be missing (not owned: Besiege destroys it, DestroyOnMissingDlc);
            // the others circle all the same. Requiring both left a player without them no orbits.
            if (System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_NODLC") != null)
            {
                // As if neither were installed, for a test.
                if (space != null) Object.DestroyImmediate(space.gameObject);
                if (water != null) Object.DestroyImmediate(water.gameObject);
                space = water = null;
            }
            planet = FindPlanet(main);
            VrLog.Info("title: the worlds circle " + (planet != null ? planet.name : "MAIN's origin"));
            placed.Clear();
            Add(statue);
            Add(space);
            Add(water);
            if (hole != null)
            {
                Placed h = Add(hole);
                if (h != null) h.Size *= 0.7f;   // three quads at depths, mostly glow at their edges
                // The multiverse's statue stands by the hole: moved with it, as far off it as now.
                Transform multi = hole.parent != null ? hole.parent.Find("MULTIVERSE") : null;
                Bounds mb, hb;
                if (h != null && multi != null && DrawnBounds(multi, out mb) && DrawnBounds(hole, out hb))
                {
                    Placed m = Add(multi);
                    if (m != null)
                    {
                        // The statue stands right beside the hole, on the side Besiege has it: at
                        // Besiege's distance the pair reached 1.5 planet radii and pushed every
                        // orbit outside it, and the planet far off.
                        Vector3 off = mb.center - hb.center;
                        float d = Mathf.Min(off.magnitude, h.Size);   // its middle at the hole's edge
                        m.Centre = multi.InverseTransformPoint(mb.center - (off.sqrMagnitude > 1e-8f ? off.normalized * d : Vector3.zero));
                        m.Follow = h;
                        h.Size = Mathf.Max(h.Size, d + m.Size);
                    }
                }
            }
            if (placed.Count == 0) return false;
            Collider pc = planet != null ? planet.GetComponent<Collider>() : null;
            float r = pc != null ? Mathf.Max(pc.bounds.extents.x, Mathf.Max(pc.bounds.extents.y, pc.bounds.extents.z)) : 1f;
            PlanetRadius = r;
            Vector3 c = PlanetCentre(main);
            PlanetCentreRest = c;
            // The planet as drawn (its towers stand above the collider: 1.66 radii for the box round
            // it, about 1.4 for what it draws), and a clear gap beyond: the innermost world grazed it.
            float inner = r;
            Bounds pb;
            if (planet != null && DrawnBounds(planet, out pb)) inner = Mathf.Max(inner, 0.85f * MaxExtent(pb));
            Transform ct = title.transform;
            planetRest = planet != null ? planet.rotation : Quaternion.identity;
            // The level plane: the title camera's right and towards the eye, its up the normal.
            levelRest = Quaternion.LookRotation(-ct.forward, ct.up);
            // Where Besiege has each, seen from above: its bearing round the planet; inner first as
            // Besiege has them, by distance.
            List<Placed> rings = new List<Placed>();
            List<float> bearing = new List<float>();
            foreach (Placed q in placed)
            {
                if (q.Follow != null) continue;
                Vector3 v = Quaternion.Inverse(levelRest) * (q.T.TransformPoint(q.Centre) - c);
                q.A = Mathf.Sqrt(v.x * v.x + v.z * v.z);
                int at = 0;
                while (at < rings.Count && rings[at].A <= q.A) at++;
                rings.Insert(at, q);
                bearing.Insert(at, Mathf.Atan2(v.z, v.x) * Mathf.Rad2Deg);
            }
            // The black hole and its statue never innermost: there they swept past the planet.
            if (rings.Count > 1 && hole != null && rings[0].T == hole)
            {
                Placed q0 = rings[0];
                rings[0] = rings[1];
                rings[1] = q0;
                float b0 = bearing[0];
                bearing[0] = bearing[1];
                bearing[1] = b0;
            }
            // Outwards, each one's nearest reach clear of the furthest of the one inside it, the
            // first PlanetGap clear of the drawn planet.
            float edge = inner + (PlanetGap - OrbitGap) * r;
            string log = "";
            for (int i = 0; i < rings.Count; i++)
            {
                Placed q = rings[i];
                int k = i % Tilts.Length;
                q.E = Eccs[k];
                // Packed from the planet out: Besiege's own distances (the expansions far behind)
                // would put the outer worlds behind the player.
                q.A = (edge + OrbitGap * r + q.Size) / (1f - q.E);
                edge = q.A * (1f + q.E) + q.Size;
                Quaternion node = Quaternion.AngleAxis(Nodes[k], Vector3.up);
                q.Plane = node * Quaternion.AngleAxis(Tilts[k], Vector3.right) * Quaternion.Inverse(node)
                          * Quaternion.AngleAxis(-Periapses[k], Vector3.up);
                // Start where Besiege has it: the phase whose bearing (seen from above) is its own.
                float best = 0f, bestOff = float.MaxValue;
                for (int d = 0; d < 360; d += 2)
                {
                    q.Phase = d;
                    Vector3 p = q.Plane * OrbitPoint(q);
                    float off = Mathf.Abs(Mathf.DeltaAngle(Mathf.Atan2(p.z, p.x) * Mathf.Rad2Deg, bearing[i]));
                    if (off < bestOff) { bestOff = off; best = d; }
                }
                q.Phase = best;
                q.Mean = InnerDegreesPerSecond * Mathf.Pow(rings[0].A / q.A, 1.5f);
                log += " " + VrName.Of(q.T) + " (" + (q.A / r).ToString("F2") + " radii, e " + q.E.ToString("F2") + ", tilt "
                       + Tilts[k].ToString("F0") + ", from " + q.Phase.ToString("F0") + " degrees, " + q.Mean.ToString("F1") + " a second)";
            }
            OrbitReach = edge;
            placedReady = true;
            VrLog.Info("title: orbits round a planet of " + r.ToString("F2") + " units (drawn " + (inner / r).ToString("F2") + " radii), reaching " + (edge / r).ToString("F2") + " radii:" + log);
            return true;
        }

        Placed Add(Transform t)
        {
            Bounds b;
            if (t == null || !DrawnBounds(t, out b)) return null;
            Placed q = new Placed();
            q.T = t;
            q.Home = t.localPosition;
            q.HomeRot = t.localRotation;
            q.Centre = t.InverseTransformPoint(b.center);
            q.Size = SizeOfBox * Mathf.Max(b.extents.x, Mathf.Max(b.extents.y, b.extents.z));
            placed.Add(q);
            return q;
        }

        void RestoreColumn()
        {
            foreach (Placed q in placed)
                if (q.T != null)
                {
                    q.T.localPosition = q.Home;
                    q.T.localRotation = q.HomeRot;
                }
            placed.Clear();
            placedReady = false;
            planet = null;
            OrbitReach = 0f;
        }

        /// <summary>What a hierarchy draws, as BoxAround measures it.</summary>
        static bool DrawnBounds(Transform root, out Bounds b)
        {
            bool any = false;
            b = new Bounds();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>())
            {
                if (!(r is MeshRenderer) || !r.enabled) continue;
                string n = r.gameObject.name;
                if (n.StartsWith("Bg GlowPlanet") || n.StartsWith("NotidIcon") || n.StartsWith("padlock") || n.StartsWith("BesiegeVR")) continue;
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            return any;
        }

        // In the parent's space: Mover, above them, moves (to the sandboxes and back), and
        // re-homing on the world position each time took the offset in with it, so the ring crept
        // towards the camera frame by frame until the level editor and sandbox were behind the player.
        void Nudge(int i, Camera title, float units, float inward)
        {
            if (nudged[i] == null)
            {
                GameObject o = GameObject.Find(nudgePaths[i]);
                if (o == null) return;
                nudged[i] = o.transform;
                nudgeHome[i] = nudged[i].localPosition;
            }
            else if (nudged[i].localPosition != nudgeSet[i])
            {
                nudgeHome[i] = nudged[i].localPosition;   // the game moved it since
            }
            Transform t = nudged[i], parent = t.parent;
            Vector3 towards = -title.transform.forward * units;
            if (inward > 0f && parent != null)
            {
                // Sideways towards the planet's middle (the parent's origin), on the screen's plane.
                Vector3 home = parent.TransformPoint(nudgeHome[i]);
                Vector3 side = Vector3.Project(parent.position - home, title.transform.right);
                towards += side * inward;
            }
            nudgeSet[i] = nudgeHome[i] + (parent != null ? parent.InverseTransformVector(towards) : towards);
            t.localPosition = nudgeSet[i];
        }

        Renderer[] worldRenderers;
        float nextNear, nearMetres, loggedNear;

        /// <summary>
        /// How far, in metres, the nearest of the expansions' worlds is in front of the title's
        /// eye, or 0 with none in view. They come nearer than the planet the title's focus is
        /// set by, and the windows opened over them have to stand in front of them.
        /// </summary>
        public float NearestWorldMetres(Camera title)
        {
            if (Time.unscaledTime < nextNear) return nearMetres;
            nextNear = Time.unscaledTime + 0.25f;
            nearMetres = 0f;
            Transform worlds = nudged[2];
            if (title == null || worlds == null || !worlds.gameObject.activeInHierarchy || VrRig.TitleEye == Vector3.zero) return 0f;
            if (worldRenderers == null) worldRenderers = worlds.GetComponentsInChildren<Renderer>(true);
            Vector3 eye = VrRig.TitleEye, forward = title.transform.forward;
            float best = float.MaxValue;
            foreach (Renderer r in worldRenderers)
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                Vector3 to = r.bounds.center - eye;
                if (Vector3.Dot(to.normalized, forward) < 0.6f) continue;   // out of view, roughly
                best = Mathf.Min(best, Mathf.Sqrt(r.bounds.SqrDistance(eye)));
            }
            if (best < float.MaxValue) nearMetres = best / Mathf.Max(0.01f, VrRig.TitleScale);
            if (Mathf.Abs(nearMetres - loggedNear) > 0.25f * Mathf.Max(loggedNear, 0.5f))
            {
                loggedNear = nearMetres;
                VrLog.Info("title: nearest world " + nearMetres.ToString("F2") + " m (" + worldRenderers.Length + " renderers)");
            }
            return nearMetres;
        }

        float nextFocus;
        bool haveFocus;
        Vector3 focusPoint;

        /// <summary>
        /// The middle of the world the title shows: an expansion's or the sandboxes' world when one
        /// has swung in (the one nearest the eye, whole), else the main planet. False when neither is
        /// in view. Looked up four times a second.
        /// </summary>
        public string FocusName = "";   // what FocusPoint found, for BESIEGEVR_TRACE_HOVER
        public bool FocusPoint(Camera title, out Vector3 point)
        {
            point = focusPoint;
            if (Time.unscaledTime < nextFocus) return haveFocus;
            nextFocus = Time.unscaledTime + 0.25f;
            haveFocus = false;
            if (title == null) return false;
            Vector3 eye = VrRig.TitleEye != Vector3.zero ? VrRig.TitleEye : title.transform.position;
            Vector3 forward = title.transform.forward;
            Transform worlds = nudged[2];
            if (worlds != null && worlds.gameObject.activeInHierarchy)
            {
                if (worldRenderers == null) worldRenderers = worlds.GetComponentsInChildren<Renderer>(true);
                Renderer nearest = null;
                float best = float.MaxValue;
                foreach (Renderer r in worldRenderers)
                {
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                    Vector3 to = r.bounds.center - eye;
                    if (Vector3.Dot(to.normalized, forward) < 0.6f) continue;
                    float d = r.bounds.SqrDistance(eye);
                    if (d < best)
                    {
                        best = d;
                        nearest = r;
                    }
                }
                if (nearest != null)
                {
                    Transform top = nearest.transform;
                    while (top.parent != null && top.parent != worlds) top = top.parent;
                    Bounds b;
                    if (DrawnBounds(top, out b))
                    {
                        focusPoint = b.center;
                        FocusName = top.name;
                        haveFocus = true;
                    }
                }
            }
            if (!haveFocus && planet != null)
            {
                Collider c = planet.GetComponent<Collider>();
                Vector3 centre = c != null ? c.bounds.center : planet.position;
                if (Vector3.Dot((centre - eye).normalized, forward) > 0.6f)
                {
                    focusPoint = centre;
                    FocusName = planet.name;
                    haveFocus = true;
                }
            }
            point = focusPoint;
            return haveFocus;
        }

        void AddCredit()
        {
            GameObject by = GameObject.Find("BY SPIDERLING GAMES");
            if (by == null || !by.activeInHierarchy) return;
            TextMesh source = by.GetComponent<TextMesh>();
            MeshRenderer sourceRenderer = by.GetComponent<MeshRenderer>();
            if (source == null || sourceRenderer == null) return;
            // Beside the button, not in it: CrediteButton's collider opens the credits.
            Transform parent = by.transform.parent != null && by.transform.parent.parent != null
                             ? by.transform.parent.parent : by.transform.parent;
            credit = new GameObject("BesiegeVR Credit");
            credit.layer = by.layer;
            credit.transform.SetParent(parent, false);
            credit.transform.position = by.transform.position
                                      - by.transform.up * (sourceRenderer.bounds.size.y * CreditDrop);
            credit.transform.rotation = by.transform.rotation;
            credit.transform.localScale = Vector3.one;
            Vector3 lossy = by.transform.lossyScale, own = credit.transform.lossyScale;
            credit.transform.localScale = new Vector3(lossy.x / own.x, lossy.y / own.y, lossy.z / own.z);
            TextMesh t = credit.AddComponent<TextMesh>();
            t.font = source.font;
            t.fontSize = source.fontSize;
            t.fontStyle = source.fontStyle;
            t.characterSize = source.characterSize;
            t.lineSpacing = source.lineSpacing;
            t.anchor = source.anchor;
            t.alignment = source.alignment;
            t.tabSize = source.tabSize;
            t.richText = source.richText;
            t.offsetZ = source.offsetZ;
            t.color = source.color;
            t.text = CreditText;
            credit.GetComponent<MeshRenderer>().sharedMaterial = sourceRenderer.sharedMaterial;
            // Grows under the mouse like "BY SPIDERLING" (its ScaleOnMouseOver), opens the mod's page.
            VrMeshButton.Make(credit, VrMeshButton.TitleHoverStyle(), VrVersion.RepositoryUrl);
            VrLog.Info("title: credit added under " + parent.name);
        }

        void KeepTextCam(Camera title, bool ortho)
        {
            if (textCam == null)
            {
                GameObject go = new GameObject("BesiegeVR Text Camera");
                go.hideFlags = HideFlags.HideAndDontSave;
                textCam = go.AddComponent<Camera>();
                textCam.enabled = false;
            }
            textCam.transform.position = title.transform.position;
            textCam.transform.rotation = title.transform.rotation;
            textCam.orthographic = ortho;
            textCam.orthographicSize = title.orthographicSize;
            textCam.fieldOfView = title.fieldOfView;
            textCam.nearClipPlane = title.nearClipPlane;
            textCam.farClipPlane = title.farClipPlane;
            textCam.rect = new Rect(0f, 0f, 1f, 1f);
        }

        void StandInTexts(Camera title)
        {
            if (dynamicText == null)
            {
                dynamicText = System.Type.GetType("DynamicText, DynamicText");
                if (dynamicText == null) return;
                camField = dynamicText.GetField("cam");
            }
            if (camField == null) return;
            foreach (Object o in Object.FindObjectsOfType(dynamicText))
            {
                Component c = (Component)o;
                Camera cam = (Camera)camField.GetValue(c);
                if (cam != title) continue;
                texts.Add(c);
                textCams.Add(cam);
                camField.SetValue(c, textCam);
            }
        }

        void Hide(Renderer r)
        {
            if (r == null || !r.enabled) return;
            r.enabled = false;
            hidden.Add(r);
        }
    }
}

namespace BesiegeVR
{
    /// <summary>
    /// Stars all round the player on the title screen. The title's sky is a picture behind the
    /// planets, which in the headset is a wall in front; this is a sphere of small stars about
    /// the eyes, with a few soft brighter clouds like the picture's, drawn by the title camera
    /// (additive, behind everything that writes depth). Made while the title shows in VR,
    /// destroyed when it is left or VR stops.
    /// </summary>
    public class VrStars
    {
        const int Count = 2600;
        const int Clouds = 14;
        const float RadiusMetres = 40f;

        GameObject root;
        bool logged;
        Material starMaterial, cloudMaterial;

        public void Update(Camera title)
        {
            if (title == null)
            {
                Destroy();
                return;
            }
            if (root == null)
            {
                Make(title);
                logged = false;
            }
            if (root == null) return;
            float radius = Mathf.Min(RadiusMetres * VrRig.TitleScale, VrRig.TitleFar * 0.85f);
            if (!logged && VrRig.TitleEye != Vector3.zero)
            {
                logged = true;
                VrLog.Info("title: stars at " + VrRig.TitleEye + ", radius " + radius + " (far " + VrRig.TitleFar + ", scale " + VrRig.TitleScale + ")");
            }
            root.transform.position = VrRig.TitleEye;
            root.transform.rotation = Quaternion.identity;
            root.transform.localScale = Vector3.one * radius;
            UpdateComets();
        }

        // --- comets: a few far away, crossing the sky now and then, a faint trail behind ---

        const int Comets = 3;
        Mesh cometMesh;
        Material cometMaterial;
        readonly Vector3[] cometAxis = new Vector3[Comets];
        readonly Vector3[] cometStart = new Vector3[Comets];
        readonly float[] cometT = new float[Comets];       // seconds since it set out; < 0: waiting
        readonly float[] cometSpeed = new float[Comets];   // radians a second
        readonly float[] cometArc = new float[Comets];     // how far it goes before it fades
        readonly System.Random cometRng = new System.Random(4242);
        Vector3[] cv;
        Color[] cc;

        void MakeComets(int layer)
        {
            Shader additive = Shader.Find("Particles/Additive");
            cometMaterial = new Material(additive);
            cometMaterial.mainTexture = TrailTexture();
            cometMaterial.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
            cometMesh = new Mesh();
            cometMesh.MarkDynamic();
            cv = new Vector3[Comets * 4];
            cc = new Color[Comets * 4];
            Vector2[] uv = new Vector2[Comets * 4];
            int[] tri = new int[Comets * 6];
            for (int i = 0; i < Comets; i++)
            {
                int o = i * 4;
                uv[o] = new Vector2(0f, 0f);       // tail
                uv[o + 1] = new Vector2(0f, 1f);
                uv[o + 2] = new Vector2(1f, 1f);   // head
                uv[o + 3] = new Vector2(1f, 0f);
                int t = i * 6;
                tri[t] = o; tri[t + 1] = o + 1; tri[t + 2] = o + 2;
                tri[t + 3] = o; tri[t + 4] = o + 2; tri[t + 5] = o + 3;
                cometT[i] = -(2f + 8f * i);   // staggered first appearances
            }
            cometMesh.vertices = cv;
            cometMesh.uv = uv;
            cometMesh.colors = cc;
            cometMesh.triangles = tri;
            cometMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2.2f);
            Part("Comets", cometMesh, cometMaterial, layer);
        }

        void UpdateComets()
        {
            if (cometMesh == null) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            for (int i = 0; i < Comets; i++)
            {
                int o = i * 4;
                cometT[i] += dt;
                if (cometT[i] < 0f)
                {
                    for (int k = 0; k < 4; k++) cc[o + k] = Color.clear;
                    continue;
                }
                if (cometSpeed[i] == 0f) Launch(i);
                float a = cometT[i] * cometSpeed[i];
                if (a > cometArc[i])
                {
                    cometT[i] = -(6f + 14f * (float)cometRng.NextDouble());
                    cometSpeed[i] = 0f;
                    for (int k = 0; k < 4; k++) cc[o + k] = Color.clear;
                    continue;
                }
                const float trail = 0.16f;   // radians of sky behind the head
                Vector3 head = Quaternion.AngleAxis(a * Mathf.Rad2Deg, cometAxis[i]) * cometStart[i] * 0.97f;
                Vector3 tail = Quaternion.AngleAxis(Mathf.Max(0f, a - trail) * Mathf.Rad2Deg, cometAxis[i]) * cometStart[i] * 0.97f;
                Vector3 side = Vector3.Cross(head, head - tail).normalized * 0.0035f;
                cv[o] = tail - side;
                cv[o + 1] = tail + side;
                cv[o + 2] = head + side;
                cv[o + 3] = head - side;
                // Fades in and out at the ends of its run.
                float f = Mathf.Clamp01(a / 0.15f) * Mathf.Clamp01((cometArc[i] - a) / 0.25f) * 0.85f;
                Color c = new Color(0.85f * f, 0.95f * f, f, 1f);
                for (int k = 0; k < 4; k++) cc[o + k] = c;
            }
            cometMesh.vertices = cv;
            cometMesh.colors = cc;
        }

        void Launch(int i)
        {
            Vector3 start = OnSphere(cometRng);
            start.y = Mathf.Abs(start.y) * 0.8f + 0.05f;   // above the horizon, where it is seen
            start.Normalize();
            Vector3 axis = Vector3.Cross(start, OnSphere(cometRng)).normalized;
            if (axis.sqrMagnitude < 0.5f) axis = Vector3.up;
            cometStart[i] = start;
            cometAxis[i] = axis;
            cometSpeed[i] = 0.05f + 0.06f * (float)cometRng.NextDouble();
            cometArc[i] = 0.9f + 0.8f * (float)cometRng.NextDouble();
        }

        // Bright at the head (u 1), fading to nothing at the tail; soft across.
        static Texture2D TrailTexture()
        {
            const int w = 128, h = 16;
            Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, true);
            t.wrapMode = TextureWrapMode.Clamp;
            Color[] px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w, across = (y + 0.5f) / h * 2f - 1f;
                    float along = u * u * u;
                    float head = Mathf.Exp(-Mathf.Pow((1f - u) * 14f, 2f)) * 1.5f;   // the bright nucleus
                    float a = Mathf.Clamp01((along + head) * Mathf.Exp(-across * across * 4f));
                    px[y * w + x] = new Color(a, a, a, a);
                }
            t.SetPixels(px);
            t.Apply(true);
            return t;
        }

        public void Destroy()
        {
            if (cometMaterial != null) Object.Destroy(cometMaterial);
            if (cometMesh != null) Object.Destroy(cometMesh);
            cometMaterial = null;
            cometMesh = null;
            if (root != null) Object.Destroy(root);
            root = null;
            if (starMaterial != null) Object.Destroy(starMaterial);
            if (cloudMaterial != null) Object.Destroy(cloudMaterial);
            starMaterial = cloudMaterial = null;
        }

        void Make(Camera title)
        {
            Shader additive = Shader.Find("Particles/Additive");
            if (additive == null)
            {
                VrLog.Info("title: no stars (no Particles/Additive)");
                return;
            }
            // On a layer the title camera draws: the planet's.
            GameObject planet = GameObject.Find("Mover/MAIN/Planet");
            int layer = planet != null ? planet.layer : 0;
            if ((title.cullingMask & (1 << layer)) == 0)
            {
                VrLog.Info("title: no stars (layer " + layer + " not drawn)");
                return;
            }

            root = new GameObject("BesiegeVR Stars");
            root.layer = layer;
            starMaterial = new Material(additive);
            starMaterial.mainTexture = SoftDot(32, 1.4f);
            starMaterial.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
            cloudMaterial = new Material(additive);
            cloudMaterial.mainTexture = SoftDot(64, 1f);
            cloudMaterial.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));

            System.Random rng = new System.Random(1607);
            // Clouds first: stars are a little denser inside them, as in the picture.
            Vector3[] cloudAt = new Vector3[Clouds];
            for (int i = 0; i < Clouds; i++) cloudAt[i] = OnSphere(rng);

            Mesh stars = new Mesh();
            Vector3[] v = new Vector3[Count * 4];
            Vector2[] uv = new Vector2[Count * 4];
            Color[] col = new Color[Count * 4];
            int[] tri = new int[Count * 6];
            for (int i = 0; i < Count; i++)
            {
                Vector3 d = OnSphere(rng);
                if (i % 3 == 0) d = (cloudAt[rng.Next(Clouds)] + d * 0.35f).normalized;   // clustered
                float r = (float)rng.NextDouble();
                float size = 0.0024f + 0.006f * r * r * r;          // mostly tiny, a few large
                float bright = 0.25f + 0.75f * (float)rng.NextDouble();
                Color c = Color.Lerp(new Color(0.65f, 0.8f, 1f), new Color(1f, 0.92f, 0.8f), (float)rng.NextDouble()) * bright;
                c.a = 1f;
                // At different depths (from about half the sphere out), the same size to the eye:
                // in stereo the near ones stand in front of the far ones.
                float depth = 0.45f + 0.55f * Mathf.Sqrt((float)rng.NextDouble());
                Quad(v, uv, col, tri, i, d * depth, size * depth, c);
            }
            stars.vertices = v;
            stars.uv = uv;
            stars.colors = col;
            stars.triangles = tri;
            stars.bounds = new Bounds(Vector3.zero, Vector3.one * 2.2f);
            Part("Stars", stars, starMaterial, layer);
            MakeComets(layer);

            Mesh clouds = new Mesh();
            v = new Vector3[Clouds * 4];
            uv = new Vector2[Clouds * 4];
            col = new Color[Clouds * 4];
            tri = new int[Clouds * 6];
            Color[] tints = { new Color(0.05f, 0.12f, 0.25f), new Color(0.03f, 0.18f, 0.2f), new Color(0.12f, 0.06f, 0.22f) };
            for (int i = 0; i < Clouds; i++)
            {
                Color c = tints[i % tints.Length] * (0.5f + 0.5f * (float)rng.NextDouble());
                c.a = 1f;
                Quad(v, uv, col, tri, i, cloudAt[i] * 0.98f, 0.25f + 0.3f * (float)rng.NextDouble(), c);
            }
            clouds.vertices = v;
            clouds.uv = uv;
            clouds.colors = col;
            clouds.triangles = tri;
            clouds.bounds = new Bounds(Vector3.zero, Vector3.one * 2.2f);
            Part("Clouds", clouds, cloudMaterial, layer);
        }

        void Part(string name, Mesh mesh, Material material, int layer)
        {
            GameObject go = new GameObject(name);
            go.layer = layer;
            go.transform.SetParent(root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        static Vector3 OnSphere(System.Random rng)
        {
            float z = 2f * (float)rng.NextDouble() - 1f;
            float a = 2f * Mathf.PI * (float)rng.NextDouble();
            float s = Mathf.Sqrt(1f - z * z);
            return new Vector3(s * Mathf.Cos(a), z, s * Mathf.Sin(a));
        }

        // A square facing the sphere's centre at direction d (unit sphere), half-size h.
        static void Quad(Vector3[] v, Vector2[] uv, Color[] col, int[] tri, int i, Vector3 d, float h, Color c)
        {
            Vector3 right = Vector3.Cross(Mathf.Abs(d.y) > 0.9f ? Vector3.right : Vector3.up, d).normalized * h;
            Vector3 up = Vector3.Cross(d, right).normalized * h;
            int o = i * 4;
            v[o] = d - right - up;
            v[o + 1] = d - right + up;
            v[o + 2] = d + right + up;
            v[o + 3] = d + right - up;
            uv[o] = new Vector2(0f, 0f);
            uv[o + 1] = new Vector2(0f, 1f);
            uv[o + 2] = new Vector2(1f, 1f);
            uv[o + 3] = new Vector2(1f, 0f);
            for (int k = 0; k < 4; k++) col[o + k] = c;
            int t = i * 6;
            tri[t] = o;
            tri[t + 1] = o + 1;
            tri[t + 2] = o + 2;
            tri[t + 3] = o;
            tri[t + 4] = o + 2;
            tri[t + 5] = o + 3;
        }

        // A round soft dot, white, alpha in colour too (additive): `sharp` above 1 for a star's
        // bright core, 1 for a cloud's gaussian.
        static Texture2D SoftDot(int n, float sharp)
        {
            Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, true);
            t.wrapMode = TextureWrapMode.Clamp;
            Color[] px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float r2 = dx * dx + dy * dy;
                    float a = Mathf.Exp(-r2 * 4f * sharp) * Mathf.Clamp01((1f - r2) * 4f);
                    px[y * n + x] = new Color(a, a, a, a);
                }
            t.SetPixels(px);
            t.Apply(true);
            return t;
        }
    }
}

namespace BesiegeVR
{
    /// <summary>
    /// A black sheep floating behind the player on the title: opposite the logo through the
    /// player, at eye height, looking towards the planets, bobbing, its head swaying slowly, so it
    /// is there when the player turns round. A copy of Besiege's own sheep (the level prefab
    /// SheepV2, in memory from the start: its sheep/Vis mesh and SheepBody material) with its
    /// texture's colours inverted, the wool black. The texture is not readable:
    /// it is copied through a RenderTexture. Drawn by the title camera on the planet's layer;
    /// destroyed when the title is left.
    /// </summary>
    public class VrBlackSheep
    {
        const float DistanceMetres = 3f;   // from the player, as the logo stands in front
        const float LengthMetres = 1.1f;   // nose to tail
        const float BobMetres = 0.08f, BobSeconds = 7f, SwayDegrees = 18f, SwaySeconds = 11f;

        GameObject root;
        Material material;
        Texture2D wool;
        bool failed;
        float size = 1f;   // the copy's length in its own units
        static readonly bool inFront = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_SHEEP") == "front";

        Texture pending;

        /// <summary>From Update, outside rendering: the texture's inverted copy.</summary>
        public void Prepare()
        {
            if (pending == null || material == null) return;
            Texture source = pending;
            pending = null;
            wool = Blacken(source);
            if (wool != null) material.mainTexture = wool;
            else material.color = new Color(0.12f, 0.12f, 0.13f, 1f);
        }

        public void Update(Camera title, Vector3 head, Vector3 forward)
        {
            if (title == null)
            {
                Destroy();
                return;
            }
            if (root == null && !failed) Make(title);
            if (root == null) return;
            Vector3 flat = new Vector3(forward.x, 0f, forward.z);
            if (flat.sqrMagnitude < 1e-6f) flat = Vector3.forward;
            flat.Normalize();
            float scale = VrRig.TitleScale, t = Time.unscaledTime;
            float bob = Mathf.Sin(t * 2f * Mathf.PI / BobSeconds) * BobMetres;
            root.transform.position = head + (inFront ? flat : -flat) * (DistanceMetres * scale) + Vector3.up * (bob * scale);
            // Nose to the planets (the prefab's +Z, as Besiege walks it), the head swaying gently
            // either way and the body rocking a little, so it never points the same way for long.
            // BESIEGEVR_TEST_SHEEP=front: in front, looking at the player, for a test with a still head.
            Vector3 toPlanets = inFront ? -flat : flat;
            root.transform.rotation = Quaternion.LookRotation(toPlanets, Vector3.up)
                                      * Quaternion.AngleAxis(Mathf.Sin(t * 2f * Mathf.PI / SwaySeconds) * SwayDegrees, Vector3.up)
                                      * Quaternion.AngleAxis(Mathf.Sin(t * 0.41f) * 6f, Vector3.right)
                                      * Quaternion.AngleAxis(Mathf.Sin(t * 0.29f) * 5f, Vector3.forward);
            root.transform.localScale = Vector3.one * (LengthMetres * scale / size);
        }

        void Make(Camera title)
        {
            failed = true;   // until it is made: one try a title
            GameObject prefab = null;
            foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>())
                if (go.name == "SheepV2" && !go.scene.IsValid()) { prefab = go; break; }
            Transform vis = prefab != null ? prefab.transform.Find("sheep/Vis") : null;
            MeshFilter mf = vis != null ? vis.GetComponent<MeshFilter>() : null;
            MeshRenderer mr = vis != null ? vis.GetComponent<MeshRenderer>() : null;
            if (mf == null || mr == null || mf.sharedMesh == null || mr.sharedMaterial == null)
            {
                VrLog.Info("title: no black sheep (SheepV2 not loaded)");
                return;
            }
            GameObject planet = GameObject.Find("Mover/MAIN/Planet");
            int layer = planet != null ? planet.layer : 0;
            if ((title.cullingMask & (1 << layer)) == 0)
            {
                VrLog.Info("title: no black sheep (layer " + layer + " not drawn)");
                return;
            }
            material = new Material(mr.sharedMaterial);
            Texture source = mr.sharedMaterial.mainTexture;
            // Inverted in Update (Prepare): copied here, during the end of frame's rendering, the
            // texture read back as a blank grey.
            pending = source;
            if (source == null) material.color = new Color(0.12f, 0.12f, 0.13f, 1f);

            root = new GameObject("BesiegeVR BlackSheep");
            root.layer = layer;
            GameObject body = new GameObject("Vis");
            body.layer = layer;
            body.transform.SetParent(root.transform, false);
            // As the prefab has it (lying on its side in the mesh's own axes), about the middle.
            body.transform.localRotation = vis.localRotation;
            body.transform.localScale = vis.lossyScale;
            Bounds b = mf.sharedMesh.bounds;
            body.transform.localPosition = -(body.transform.localRotation * Vector3.Scale(b.center, body.transform.localScale));
            body.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            MeshRenderer r = body.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            Vector3 extent = body.transform.localRotation * Vector3.Scale(b.size, body.transform.localScale);
            size = Mathf.Max(Mathf.Abs(extent.x), Mathf.Max(Mathf.Abs(extent.y), Mathf.Abs(extent.z)));
            if (size < 1e-4f) size = 1f;
            failed = false;
            VrLog.Info("title: black sheep made (mesh " + mf.sharedMesh.name + ", texture " + (source != null ? source.name : "none") + (source != null ? " to invert" : " tinted") + ")");
        }

        // The texture with its colours inverted: the white wool black, the dark face and feet light.
        static Texture2D Blacken(Texture source)
        {
            int w = source.width, h = source.height;
            if (w <= 0 || h <= 0) return null;
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            RenderTexture was = RenderTexture.active;
            Texture2D copy = new Texture2D(w, h, TextureFormat.ARGB32, true);   // ReadPixels refuses RGBA32 (Unity 5.4)
            try
            {
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            }
            finally
            {
                RenderTexture.active = was;
                RenderTexture.ReleaseTemporary(rt);
            }
            Color32[] px = copy.GetPixels32();
            string dump = System.Environment.GetEnvironmentVariable("BESIEGEVR_SHEEP_PNG");   // the texture as read, for a look
            if (dump != null) System.IO.File.WriteAllBytes(dump, copy.EncodeToPNG());
            for (int i = 0; i < px.Length; i++)
            {
                Color32 c = px[i];
                px[i] = new Color32((byte)(255 - c.r), (byte)(255 - c.g), (byte)(255 - c.b), c.a);
            }
            copy.SetPixels32(px);
            copy.Apply(true);
            copy.name = "BesiegeVR BlackWool";
            return copy;
        }

        public void Destroy()
        {
            if (root != null) Object.Destroy(root);
            root = null;
            pending = null;
            if (material != null) Object.Destroy(material);
            material = null;
            if (wool != null) Object.Destroy(wool);
            wool = null;
            failed = false;
        }
    }
}
