using System.Collections.Generic;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// God tools in a level (settings.txt `godTool`, the VR MOD tab's "God tool").
    /// Swords (the tool's id is still `bats`, which settings.txt keeps): each controller holds a
    /// sword along its grip (OpenXR's grip -Z runs through the fist), a kinematic Rigidbody moved by
    /// MovePosition so the physics gives what it hits the sword's speed. The sword is a copy of the
    /// level object `Props/Sword` (Tolbrynd's giant sword): its `SWORD/Mesh` and materials, and its
    /// own three box colliders (blade, crossguard, grip), scaled to SwordLength and held near the
    /// crossguard. Without that prefab it is a plain rod (a capsule and a cylinder). Its colliders
    /// are on Ignore Raycast (layer 2): it lies along the pointing ray, and Besiege's picking and
    /// the mod's own ray would stop on it.
    /// Wind: while the level simulates and the pointing hand's trigger is held in the world (the
    /// mouse on no menu), every Rigidbody within a sphere swept along the ray is pushed along it,
    /// as an acceleration (mass left out), weaker with distance.
    /// Meteor: each pull of the pointing trigger in the world brings a burning rock in from orbit, on a
    /// steep parabola from high up to one side of the player (side, height, time drawn at random), its
    /// way down shown as a see-through dashed line until it lands, onto
    /// where the ray meets something (VrMeteor). Its look is a level object's mesh, copied: the Space
    /// DLC's Asteroid, or without it the BoulderBall; the prefabs themselves carry level scripts that
    /// expect a level's setup. It lands with Besiege's own god explosion
    /// (`GodExplodeOnClick.Explodey`: force, the explosion effect, multiplayer message) and sets
    /// what is near on fire.
    /// Sun: while the trigger is held, a beam of sunlight comes straight down from the sky onto where
    /// the ray points, and sets on fire what it falls on, as the desert mirror levels' sun beam does
    /// (`DesertMirror1`: `FireTag.Ignite(1f)` on the hit body); it also sends `LaserHit` up the hit
    /// object, which melts the enemies of the laser orb levels (`LaserHitAI`).
    /// Everything is destroyed when the tool is switched off, the scene changes or VR stops.
    /// </summary>
    public class VrGodTools
    {
        const float BatLength = 1.5f, BatRadius = 0.035f;   // metres, times the world scale
        const float SwordLength = 1.6f;                     // tip to pommel, metres, times the world scale
        const float SwordHold = 0.3f;                       // the hand this far from crossguard to pommel
        const float WindAccel = 60f;                        // world units/s² at the hand, times the scale
        const float WindRadius = 1.5f, WindReach = 40f;     // metres, times the world scale

        readonly GameObject[] bats = new GameObject[2];
        readonly Rigidbody[] batBodies = new Rigidbody[2];
        readonly Collider[] cols = new Collider[512];
        readonly HashSet<Rigidbody> pushed = new HashSet<Rigidbody>();
        readonly List<GameObject> meteors = new List<GameObject>();
        Mesh rockMesh;
        Material[] rockMaterials;
        bool rockLooked, explodeLooked, wasFiring;
        Vector3 player;             // where the player stands, near enough (a hand), for how far a meteor landed
        float playerScale = 1f;
        float nextBurn;
        Object explode;
        GameObject beam;
        Light beamLight;
        int scene = -1;
        float batScale = -1f;
        bool loggedLayers;

        /// <param name="level">A level with a world (not the title or its islands).</param>
        /// <param name="handPos">Each grip in the world, `handOk` whether it is tracked.</param>
        /// <param name="firing">The pointing trigger held in the world.</param>
        /// <param name="aiming">The pointing ray is in the world (on no menu): the meteor's and the
        /// sun's target is marked on the ground.</param>
        public void Update(bool level, Vector3[] handPos, Quaternion[] handRot, bool[] handOk, float scale,
                           Vector3 aimOrigin, Vector3 aimDir, bool firing, bool aiming)
        {
            if (Application.loadedLevel != scene)
            {
                Restore();
                scene = Application.loadedLevel;
            }
            string tool = VrSettings.GodTool;
            player = aiming ? aimOrigin : handOk[0] ? handPos[0] : handOk[1] ? handPos[1] : player;
            playerScale = scale;
            if (!level || tool != "bats") DestroyBats();
            else Bats(handPos, handRot, handOk, scale);
            bool sim = level && StatMaster.levelSimulating;
            if (sim && tool == "wind" && firing)
            {
                Wind(aimOrigin, aimDir, scale);
                VrHaptics.Wind(pushed.Count);
            }
            WindLook(sim && tool == "wind" && firing, aimOrigin, aimDir, scale);
            // A meteor for every pull, as fast as the player pulls (a quarter second apart was too slow).
            if (sim && tool == "meteor" && firing && !wasFiring)
            {
                Vector3 at;
                if (Aim(aimOrigin, aimDir, out at))
                {
                    Meteor(at, aimOrigin);
                    VrHaptics.MeteorCalled();
                }
            }
            wasFiring = firing;
            Vector3 sunAt;
            bool shining = sim && tool == "sun" && firing && Aim(aimOrigin, aimDir, out sunAt) && Sun(sunAt);
            if (!shining && beam != null && beam.activeSelf) beam.SetActive(false);
            SunSound(shining);
            if (shining) VrHaptics.Sun();
            if (!sim) DestroyMeteors();
            if (meteors.Count > 0) PulseVeins();
            // Where the meteor or the sun would come down, before the trigger is pulled.
            Vector3 target;
            bool marked = sim && aiming && (tool == "meteor" || tool == "sun") && Aim(aimOrigin, aimDir, out target)
                          && Mark(tool == "sun" ? SunGround(target) : target, tool == "sun" ? SunRadius * 1.5f : MeteorSize * 1.5f,
                                  tool == "sun" ? new Color(1f, 0.88f, 0.35f, 0.9f) : new Color(1f, 0.4f, 0.15f, 0.9f));
            if (!marked && marker != null && marker.activeSelf) marker.SetActive(false);
        }

        // ---- Target marker -----------------------------------------------------------------------
        // A ring with a cross in it, laid on whatever is under it: each vertex is put on the first
        // surface straight below it (a ray from above), so it follows hills, blocks and buildings.

        const int MarkSegments = 48;        // round the ring
        const int MarkArmSamples = 6;       // along each arm of the cross
        const float MarkLift = 0.08f;       // off the surface, world units, against z-fighting
        GameObject marker;
        Mesh markerMesh;
        Material markerMaterial;
        Vector3[] markVerts;
        Color[] markColours;
        int[] markTris;

        bool Mark(Vector3 at, float radius, Color colour)
        {
            if (marker == null) MakeMarker();
            if (!marker.activeSelf) marker.SetActive(true);
            marker.transform.position = Vector3.zero;
            marker.transform.rotation = Quaternion.identity;
            marker.transform.localScale = Vector3.one;
            float probe = Mathf.Max(5f, radius * 3f);
            float band = radius * 0.12f;
            int v = 0;
            for (int i = 0; i < MarkSegments; i++)
            {
                float a = i * (Mathf.PI * 2f / MarkSegments);
                Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                markVerts[v++] = OnGround(at + d * (radius - band), at.y, probe);
                markVerts[v++] = OnGround(at + d * radius, at.y, probe);
            }
            float half = radius * 0.05f;
            for (int arm = 0; arm < 4; arm++)
            {
                Vector3 d = arm == 0 ? Vector3.right : arm == 1 ? Vector3.forward : arm == 2 ? Vector3.left : Vector3.back;
                Vector3 side = new Vector3(-d.z, 0f, d.x) * half;
                for (int s = 0; s < MarkArmSamples; s++)
                {
                    Vector3 c = at + d * Mathf.Lerp(radius * 0.18f, radius * 0.62f, s / (float)(MarkArmSamples - 1));
                    markVerts[v++] = OnGround(c - side, at.y, probe);
                    markVerts[v++] = OnGround(c + side, at.y, probe);
                }
            }
            // A slow pulse, so it reads as a sight rather than a decal.
            colour.a *= 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 5f);
            for (int i = 0; i < markColours.Length; i++) markColours[i] = colour;
            // A piece whose ends lie on very different heights (one on a block, one on the ground)
            // would stand up as a wall: left out.
            float step = radius * 0.25f;
            int t = 0;
            for (int i = 0; i < MarkSegments; i++)
                t = Quad(t, i * 2, ((i + 1) % MarkSegments) * 2, step);
            for (int arm = 0; arm < 4; arm++)
                for (int s = 0; s < MarkArmSamples - 1; s++)
                {
                    int a = MarkSegments * 2 + (arm * MarkArmSamples + s) * 2;
                    t = Quad(t, a, a + 2, step);
                }
            markerMesh.vertices = markVerts;
            markerMesh.colors = markColours;
            markerMesh.triangles = markTris;
            markerMesh.RecalculateBounds();
            return true;
        }

        int Quad(int t, int a, int b, float step)
        {
            float lo = Mathf.Min(Mathf.Min(markVerts[a].y, markVerts[a + 1].y), Mathf.Min(markVerts[b].y, markVerts[b + 1].y));
            float hi = Mathf.Max(Mathf.Max(markVerts[a].y, markVerts[a + 1].y), Mathf.Max(markVerts[b].y, markVerts[b + 1].y));
            bool keep = hi - lo <= step;
            markTris[t++] = a; markTris[t++] = keep ? b : a; markTris[t++] = keep ? a + 1 : a;
            markTris[t++] = keep ? a + 1 : a; markTris[t++] = keep ? b : a; markTris[t++] = keep ? b + 1 : a;
            return t;
        }

        Vector3 OnGround(Vector3 p, float y, float probe)
        {
            RaycastHit hit;
            Vector3 top = new Vector3(p.x, y + probe, p.z);
            if (Physics.Raycast(top, Vector3.down, out hit, probe * 2f, AimMask, QueryTriggerInteraction.Ignore))
                return hit.point + hit.normal * MarkLift;
            return new Vector3(p.x, y + MarkLift, p.z);
        }

        // Where the sun's beam lands: the first thing straight under the point, as Sun() finds it.
        static Vector3 SunGround(Vector3 at)
        {
            RaycastHit hit;
            if (Physics.Raycast(at + Vector3.up * SunHeight, Vector3.down, out hit, SunHeight * 1.5f, AimMask, QueryTriggerInteraction.Ignore))
                return hit.point;
            return at;
        }

        void MakeMarker()
        {
            marker = new GameObject("BesiegeVR_GodTarget");
            int count = MarkSegments * 2 + 4 * MarkArmSamples * 2;
            markVerts = new Vector3[count];
            markColours = new Color[count];
            markTris = new int[(MarkSegments + 4 * (MarkArmSamples - 1)) * 6];
            markerMesh = new Mesh();
            markerMesh.name = "BesiegeVR_GodTarget";
            markerMesh.MarkDynamic();
            markerMesh.vertices = markVerts;
            markerMesh.colors = markColours;
            markerMesh.triangles = markTris;
            marker.AddComponent<MeshFilter>().sharedMesh = markerMesh;
            MeshRenderer r = marker.AddComponent<MeshRenderer>();
            Shader sh = Shader.Find("Sprites/Default");
            markerMaterial = new Material(sh != null ? sh : Shader.Find("Unlit/Color"));
            markerMaterial.renderQueue = 3100;
            r.sharedMaterial = markerMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        const int AimMask = ~(1 << 2);   // Ignore Raycast left out: the bats lie along the ray

        static bool Aim(Vector3 origin, Vector3 dir, out Vector3 at)
        {
            RaycastHit hit;
            if (Physics.Raycast(origin, dir, out hit, 3000f, AimMask, QueryTriggerInteraction.Ignore))
            {
                at = hit.point;
                return true;
            }
            at = Vector3.zero;
            return false;
        }

        // ---- Meteor --------------------------------------------------------------------------

        const float MeteorSize = 2.5f;      // world units across
        // It comes in from high and to one side, falling along a parabola under a gravity of its own
        // that brings it onto the target in its flight time, landing about 70 degrees steep (at 35
        // degrees, from 220 units off, it was nearly level). Each one's side, height, reach, time and
        // first climb are drawn at random, so no two come in alike.
        const float MeteorHeightMin = 130f, MeteorHeightMax = 170f;   // above the target it starts
        const float MeteorReachMin = 70f, MeteorReachMax = 120f;      // and this far off, level
        const float MeteorTimeMin = 2.7f, MeteorTimeMax = 3.5f;       // seconds in flight
        const float MeteorClimbMin = -8f, MeteorClimbMax = 2f;        // upwards speed at the start
        const float PathDash = 4f, PathGap = 3f, PathWidth = 0.35f;    // its trajectory's dashes, world units

        static readonly float testNear = VrSettings.Parse(System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_METEOR_NEAR") ?? "", 1f);

        void Meteor(Vector3 at, Vector3 from)
        {
            if (!rockLooked) FindRock();
            Vector3 back = from - at;
            back.y = 0f;
            back = back.sqrMagnitude > 1e-4f ? back.normalized : Vector3.forward;
            // From 25-155 degrees off the line back to the player, left or right: it crosses the
            // view on its way in, never comes straight at the head or from straight behind it.
            float side = Random.Range(25f, 155f) * (Random.value < 0.5f ? -1f : 1f);
            Vector3 dir = Quaternion.AngleAxis(side, Vector3.up) * back;
            // BESIEGEVR_TEST_METEOR_NEAR=<k>: heights, reaches and climbs times k, so a test meteor
            // crosses the view near the target and its look can be seen in a picture.
            float near = testNear;
            float height = Random.Range(MeteorHeightMin, MeteorHeightMax) * near;
            float t = Random.Range(MeteorTimeMin, MeteorTimeMax);
            float climb = Random.Range(MeteorClimbMin, MeteorClimbMax) * near;
            Vector3 start = at + Vector3.up * height + dir * Random.Range(MeteorReachMin, MeteorReachMax) * near;
            // at = start + v t + a t^2 / 2, with v's upward part the climb: a straight down.
            float fall = 2f * (height + climb * t) / (t * t);
            Vector3 velocity = (at - start) / t;
            velocity.y = climb;
            GameObject g = new GameObject("BesiegeVR_Meteor");
            g.transform.position = start;
            g.transform.rotation = Random.rotation;
            GameObject look;
            if (rockMesh != null)
            {
                look = new GameObject("Look");
                look.transform.SetParent(g.transform, false);
                look.AddComponent<MeshFilter>().sharedMesh = rockMesh;
                look.AddComponent<MeshRenderer>().sharedMaterials = rockMaterials;
                Bounds b = rockMesh.bounds;
                float size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                float k = size > 1e-4f ? MeteorSize / size : 1f;
                look.transform.localScale = Vector3.one * k;
                look.transform.localPosition = -b.center * k;
            }
            else
            {
                look = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Object.DestroyImmediate(look.GetComponent<Collider>());
                look.transform.SetParent(g.transform, false);
                look.transform.localScale = Vector3.one * MeteorSize;
                Renderer lr = look.GetComponent<Renderer>();
                if (lr != null) lr.material.color = new Color(0.35f, 0.3f, 0.28f);
            }
            // Ignore Raycast, as the swords: the target marker's rays from above, and the next
            // meteor's aim, stopped on a rock still falling.
            g.layer = 2;
            SphereCollider col = g.AddComponent<SphereCollider>();
            col.radius = MeteorSize * 0.45f;
            Rigidbody body = g.AddComponent<Rigidbody>();
            body.mass = MeteorMass;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            // Drawn between physics steps: at a small time scale Besiege steps physics a few times a
            // second of real time, and the rock jumped along its way at that rate.
            body.interpolation = RigidbodyInterpolation.Interpolate;
            col.sharedMaterial = MeteorBounce();
            body.useGravity = false;
            body.velocity = velocity;
            body.angularVelocity = Random.insideUnitSphere * 2f;

            // A hot trail: white-yellow at the rock, through orange and deep red to nothing.
            TrailRenderer trail = g.AddComponent<TrailRenderer>();
            trail.material = TrailMaterial();
            trail.time = 1.6f;
            trail.startWidth = MeteorSize * 0.95f;
            trail.endWidth = MeteorSize * 0.15f;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.receiveShadows = false;
            Light light = g.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.5f, 0.15f);
            light.range = MeteorSize * 10f;
            light.intensity = 4f;
            MeteorFire(g, look);

            VrMeteor m = g.AddComponent<VrMeteor>();
            m.Tools = this;
            m.Fall = fall;
            m.Path = MeteorPath(start, velocity, fall, t);
            meteors.Add(g);
            VrLog.Info("god tool: meteor at " + at.ToString("F1") + " from " + start.ToString("F1") + (rockMesh != null ? " (" + rockMesh.name + ")" : " (sphere)"));
        }

        /// <summary>The meteor's way down to its target, a see-through dashed line: each dash two thin
        /// quads crossed along it, so it shows from any side.</summary>
        GameObject MeteorPath(Vector3 start, Vector3 velocity, float fall, float time)
        {
            pathVerts.Clear();
            pathTris.Clear();
            dashEnds.Clear();
            const int steps = 240;
            Vector3 prev = start, dashFrom = start;
            float along = 0f;           // into the current dash or gap
            bool inDash = true;
            for (int i = 1; i <= steps; i++)
            {
                float u = time * i / steps;
                Vector3 p = start + velocity * u + Vector3.down * (0.5f * fall * u * u);
                along += Vector3.Distance(prev, p);
                prev = p;
                if (inDash && (along >= PathDash || i == steps))
                {
                    Dash(dashFrom, p);
                    dashEnds.Add(u);
                    inDash = false;
                    along = 0f;
                }
                else if (!inDash && along >= PathGap)
                {
                    inDash = true;
                    along = 0f;
                    dashFrom = p;
                }
            }
            if (pathMaterial == null)
            {
                Shader sh = Shader.Find("Sprites/Default");
                pathMaterial = new Material(sh != null ? sh : Shader.Find("Unlit/Color"));
                pathMaterial.color = new Color(1f, 0.55f, 0.2f, 0.25f);
                pathMaterial.renderQueue = 3100;
            }
            GameObject g = new GameObject("BesiegeVR_MeteorPath");
            g.layer = 2;
            Mesh mesh = new Mesh();
            mesh.name = "BesiegeVR_MeteorPath";
            mesh.SetVertices(pathVerts);
            mesh.SetTriangles(pathTris, 0);
            mesh.RecalculateBounds();
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer r = g.AddComponent<MeshRenderer>();
            r.sharedMaterial = pathMaterial;
            // What the meteor trims as it goes (VrMeteor.TrimPath): each dash's eight vertices, its
            // ends' times along the way.
            VrMeteorPath trim = g.AddComponent<VrMeteorPath>();
            trim.Mesh = mesh;
            trim.Verts = pathVerts.ToArray();
            trim.Ends = dashEnds.ToArray();
            trim.Start = start;
            trim.Velocity = velocity;
            trim.Fall = fall;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return g;
        }

        // A little bounce: it hopped up off the ground instead of sliding on.
        static PhysicMaterial meteorBounce;
        static PhysicMaterial MeteorBounce()
        {
            if (meteorBounce == null)
            {
                meteorBounce = new PhysicMaterial("BesiegeVR_MeteorBounce");
                meteorBounce.bounciness = 0.4f;
                meteorBounce.bounceCombine = PhysicMaterialCombine.Maximum;
                meteorBounce.dynamicFriction = 0.6f;
                meteorBounce.staticFriction = 0.7f;
            }
            return meteorBounce;
        }

        static readonly List<Vector3> pathVerts = new List<Vector3>();
        static readonly List<int> pathTris = new List<int>();
        static readonly List<float> dashEnds = new List<float>();
        Material pathMaterial;

        static void Dash(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            if (d.sqrMagnitude < 1e-6f) return;
            d.Normalize();
            Vector3 s1 = Vector3.Cross(d, Vector3.up);
            if (s1.sqrMagnitude < 1e-6f) s1 = Vector3.right;
            s1 = s1.normalized * (PathWidth * 0.5f);
            Vector3 s2 = Vector3.Cross(d, s1).normalized * (PathWidth * 0.5f);
            for (int k = 0; k < 2; k++)
            {
                Vector3 side = k == 0 ? s1 : s2;
                int v = pathVerts.Count;
                pathVerts.Add(a - side);
                pathVerts.Add(a + side);
                pathVerts.Add(b + side);
                pathVerts.Add(b - side);
                pathTris.Add(v); pathTris.Add(v + 1); pathTris.Add(v + 2);
                pathTris.Add(v); pathTris.Add(v + 2); pathTris.Add(v + 3);
            }
        }

        /// <summary>The rock's look, once a scene: the Space DLC's Asteroid, else the BoulderBall.</summary>
        void FindRock()
        {
            rockLooked = true;
            PrefabMaster master = Object.FindObjectOfType<PrefabMaster>();
            Transform prefabs = master != null ? master.transform.Find("OBJECTS/Prefabs") : null;
            if (prefabs == null) return;
            string[] paths = { "Foliage & Environment/Asteroid", "Props/BoulderBall" };
            for (int i = 0; i < paths.Length; i++)
            {
                Transform t = prefabs.Find(paths[i]);
                if (t == null) continue;
                MeshFilter[] filters = t.GetComponentsInChildren<MeshFilter>(true);
                for (int f = 0; f < filters.Length; f++)
                {
                    MeshRenderer r = filters[f].GetComponent<MeshRenderer>();
                    if (filters[f].sharedMesh == null || r == null) continue;
                    rockMesh = filters[f].sharedMesh;
                    rockMaterials = r.sharedMaterials;
                    VrLog.Info("god tool: meteor looks like " + paths[i]);
                    return;
                }
            }
        }

        // ---- the meteor's look: fire, smoke, embers, magma veins ----------------------------------
        // Built from Besiege's own particle materials (found by name once a scene: the rocket's flame,
        // the Rocket's smoke trail, the rockets' sparks) on particle systems of the mod's own, in world
        // space so they stream out behind the rock. Without a material the part is left out.
        Material flameMat, smokeMat, sparkMat;
        bool fireLooked;
        static Texture2D veinTexture, trailTexture;
        static Material veinMaterial, trailMaterial;
        Mesh veinMesh;

        // Players wanted the old weight back: 400. Measured as a solid iron ball against Besiege's
        // wooden blocks (0.5 for a double block, iron 13 times wood) it came to 27 and hit weakly.
        const float MeteorMass = 400f;

        void FindFire()
        {
            fireLooked = true;
            foreach (Material m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (m == null) continue;
                string n = m.name;
                // Rocket/Explosion/Flame: alpha blended. The Beacon's additive flame washed out to white
                // against a bright sky.
                if (flameMat == null && n == "RocketFlame") flameMat = m;
                else if (smokeMat == null && n == "RocketTrail") smokeMat = m;      // Rocket/Trail/SmokeTrail
                else if (sparkMat == null && n == "Spark 3001") sparkMat = m;       // Rocket/Trail/SparksHemi
            }
            VrLog.Info("god tool: meteor fire " + (flameMat != null ? "flame" : "-") + " " + (smokeMat != null ? "smoke" : "-") + " " + (sparkMat != null ? "sparks" : "-"));
        }

        void MeteorFire(GameObject g, GameObject look)
        {
            if (!fireLooked) FindFire();
            float r = MeteorSize * 0.5f;
            // Flames licking off the rock: short-lived, white-yellow to red, shrinking.
            if (flameMat != null)
                Emitter(g, "Flames", flameMat, 170f, 0.6f, 0.9f, MeteorSize * 0.9f, MeteorSize * 1.4f, 2f, r * 0.8f, 0f, 320,
                        new Color[] { new Color(1f, 0.95f, 0.75f), new Color(1f, 0.55f, 0.12f), new Color(0.55f, 0.08f, 0.02f) },
                        new float[] { 1f, 0.9f, 0f }, 0.35f);
            // Smoke and hot gases left behind, growing and fading: the trail's body. It starts faint (at
            // full strength from the rock it hid the flames seen from the side).
            if (smokeMat != null)
                Emitter(g, "Smoke", smokeMat, 60f, 2.5f, 4f, MeteorSize * 0.8f, MeteorSize * 1.4f, 1f, r * 0.6f, 0f, 300,
                        new Color[] { new Color(0.45f, 0.32f, 0.25f), new Color(0.3f, 0.28f, 0.27f), new Color(0.25f, 0.25f, 0.25f) },
                        new float[] { 0.08f, 0.5f, 0f }, 3.5f);   // faint at the rock: there the fire shows
            // Embers thrown off, falling a little.
            if (sparkMat != null)
                Emitter(g, "Embers", sparkMat, 70f, 0.8f, 1.6f, 0.25f, 0.5f, 6f, r, 0.4f, 160,
                        new Color[] { new Color(1f, 0.9f, 0.5f), new Color(1f, 0.45f, 0.1f), new Color(0.6f, 0.1f, 0.02f) },
                        new float[] { 1f, 1f, 0f }, 0.6f);
            // Magma veins glowing through the rock: its mesh again, a little larger, additive.
            MeshFilter lf = look.GetComponent<MeshFilter>();
            if (lf != null && lf.sharedMesh != null)
            {
                if (veinMesh == null) veinMesh = SphereMapped(lf.sharedMesh);
                GameObject v = new GameObject("Veins");
                v.transform.SetParent(look.transform, false);
                v.transform.localScale = Vector3.one * 1.01f;
                v.AddComponent<MeshFilter>().sharedMesh = veinMesh;
                MeshRenderer vr = v.AddComponent<MeshRenderer>();
                vr.sharedMaterial = VeinMaterial();
                vr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                vr.receiveShadows = false;
            }
        }

        /// <param name="sizeGrow">size at the end of its life over its start</param>
        static void Emitter(GameObject parent, string name, Material mat, float rate, float lifeMin, float lifeMax,
                            float sizeMin, float sizeMax, float speed, float radius, float gravity, int max,
                            Color[] colours, float[] alphas, float sizeGrow)
        {
            GameObject e = new GameObject(name);
            e.transform.SetParent(parent.transform, false);
            ParticleSystem ps = e.AddComponent<ParticleSystem>();
            ps.Stop();
            ps.simulationSpace = ParticleSystemSimulationSpace.World;
            ps.startLifetime = Random.Range(lifeMin, lifeMax);
            ps.startSpeed = speed;
            ps.startSize = Random.Range(sizeMin, sizeMax);
            ps.startRotation = Random.Range(0f, Mathf.PI * 2f);
            ps.gravityModifier = gravity;
            ps.maxParticles = max;
            ParticleSystem.EmissionModule em = ps.emission;
            em.enabled = true;
            em.rate = new ParticleSystem.MinMaxCurve(rate);
            ParticleSystem.ShapeModule sh = ps.shape;
            sh.enabled = true;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = radius;
            ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
            col.enabled = true;
            Gradient grad = new Gradient();
            grad.SetKeys(
                new GradientColorKey[] { new GradientColorKey(colours[0], 0f), new GradientColorKey(colours[1], 0.35f), new GradientColorKey(colours[2], 1f) },
                new GradientAlphaKey[] { new GradientAlphaKey(alphas[0], 0f), new GradientAlphaKey(alphas[1], 0.4f), new GradientAlphaKey(alphas[2], 1f) });
            col.color = new ParticleSystem.MinMaxGradient(grad);
            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, sizeGrow));
            ParticleSystemRenderer pr = e.GetComponent<ParticleSystemRenderer>();
            if (pr != null)
            {
                pr.sharedMaterial = mat;
                pr.renderMode = ParticleSystemRenderMode.Billboard;
                pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                pr.receiveShadows = false;
            }
            ps.Play();
        }

        // The rock's mesh with UVs round it (longitude, latitude), so the veins wrap it whatever UVs
        // the level object's mesh has.
        static Mesh SphereMapped(Mesh source)
        {
            Mesh m = Object.Instantiate(source);
            Vector3[] v = m.vertices;
            Vector2[] uv = new Vector2[v.Length];
            Vector3 c = source.bounds.center;
            for (int i = 0; i < v.Length; i++)
            {
                Vector3 d = (v[i] - c).normalized;
                uv[i] = new Vector2(Mathf.Atan2(d.z, d.x) / (2f * Mathf.PI) + 0.5f, Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) / Mathf.PI + 0.5f);
            }
            m.uv = uv;
            m.name = "BesiegeVR_MeteorVeins";
            return m;
        }

        // Thin bright cracks (ridged noise: where two noise fields cross their middle), orange-yellow on
        // black; additive, so the black adds nothing and the rock shows through.
        static Material VeinMaterial()
        {
            if (veinMaterial != null) return veinMaterial;
            const int N = 256;
            veinTexture = new Texture2D(N, N, TextureFormat.RGB24, true);
            veinTexture.wrapMode = TextureWrapMode.Repeat;
            Color32[] px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float u = x / (float)N, w = y / (float)N;
                    // Tiling noise: sampled on a circle in each direction.
                    float a = u * Mathf.PI * 2f, b = w * Mathf.PI * 2f;
                    float n1 = Mathf.PerlinNoise(3f + Mathf.Cos(a) * 1.6f + Mathf.Cos(b) * 0.7f, 5f + Mathf.Sin(a) * 1.6f + Mathf.Sin(b) * 1.9f);
                    float n2 = Mathf.PerlinNoise(11f + Mathf.Cos(a) * 3.1f + Mathf.Sin(b) * 2.3f, 7f + Mathf.Sin(a) * 3.1f + Mathf.Cos(b) * 2.6f);
                    // Bold enough to read on a rock a few dozen pixels across.
                    float ridge = Mathf.Max(1f - Mathf.Abs(n1 - 0.5f) * 6f, 0.8f * (1f - Mathf.Abs(n2 - 0.5f) * 8f));
                    float k = Mathf.Clamp01(ridge);
                    k = k * k;
                    px[y * N + x] = new Color(1f * k, 0.42f * k * k + 0.12f * k, 0.03f * k);
                }
            veinTexture.SetPixels32(px);
            veinTexture.Apply(true);
            Shader sh = Shader.Find("Particles/Additive");
            veinMaterial = new Material(sh != null ? sh : Shader.Find("Sprites/Default"));
            veinMaterial.mainTexture = veinTexture;
            if (veinMaterial.HasProperty("_TintColor")) veinMaterial.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
            return veinMaterial;
        }

        /// <summary>The veins throb like heat (Update, while meteors fly).</summary>
        static void PulseVeins()
        {
            if (veinMaterial == null || !veinMaterial.HasProperty("_TintColor")) return;
            float k = 0.75f + 0.18f * Mathf.Sin(Time.time * 7f) + 0.07f * Mathf.Sin(Time.time * 17.3f);
            veinMaterial.SetColor("_TintColor", new Color(k, k, k, 1f));
        }

        // Along the trail (u, from the rock): white-yellow, orange, deep red, nothing; soft across.
        // Alpha blended: additive, it washed out to white against a bright sky.
        static Material TrailMaterial()
        {
            if (trailMaterial != null) return trailMaterial;
            const int W = 128, H = 16;
            trailTexture = new Texture2D(W, H, TextureFormat.RGBA32, false);
            trailTexture.wrapMode = TextureWrapMode.Clamp;
            Gradient g = new Gradient();
            g.SetKeys(new GradientColorKey[] { new GradientColorKey(new Color(1f, 0.97f, 0.8f), 0f), new GradientColorKey(new Color(1f, 0.62f, 0.15f), 0.18f),
                                               new GradientColorKey(new Color(0.85f, 0.22f, 0.04f), 0.5f), new GradientColorKey(new Color(0.3f, 0.05f, 0.02f), 1f) },
                      new GradientAlphaKey[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.85f, 0.3f), new GradientAlphaKey(0f, 1f) });
            Color[] px = new Color[W * H];
            for (int y = 0; y < H; y++)
            {
                float across = 1f - Mathf.Pow(Mathf.Abs((y + 0.5f) / H * 2f - 1f), 2f);
                for (int x = 0; x < W; x++)
                {
                    Color c = g.Evaluate(x / (float)(W - 1));
                    float a = c.a * across;
                    px[y * W + x] = new Color(c.r, c.g, c.b, a);
                }
            }
            trailTexture.SetPixels(px);
            trailTexture.Apply();
            Shader sh = Shader.Find("Particles/Alpha Blended");
            trailMaterial = new Material(sh != null ? sh : Shader.Find("Sprites/Default"));
            trailMaterial.mainTexture = trailTexture;
            if (trailMaterial.HasProperty("_TintColor")) trailMaterial.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
            return trailMaterial;
        }

        /// <summary>A meteor hit something: Besiege's god explosion there, and fire round it.</summary>
        internal void Landed(GameObject meteor, Vector3 at)
        {
            VrHaptics.MeteorLanded((at - player).magnitude / Mathf.Max(1e-3f, playerScale));
            if (!explodeLooked)
            {
                explodeLooked = true;
                // Besiege's explode-on-click god tool sits inactive until switched on: search them all.
                Object[] all = Resources.FindObjectsOfTypeAll(typeof(GodExplodeOnClick));
                explode = all.Length > 0 ? all[0] : null;
                VrLog.Info("god tool: Besiege's god explosion " + (explode != null ? "found" : "not in this scene, own blast"));
            }
            GodExplodeOnClick god = explode as GodExplodeOnClick;
            if (god != null) god.Explodey(at);
            else
            {
                int n = Physics.OverlapSphereNonAlloc(at, 7f, cols, AimMask, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    Rigidbody rb = cols[i].attachedRigidbody;
                    if (rb != null && !rb.isKinematic) rb.AddExplosionForce(6400f, at, 7f, 0.2f);
                }
            }
            Burn(at, MeteorSize * 1.5f);
            TrailRenderer trail = meteor.GetComponent<TrailRenderer>();
            if (trail != null) trail.autodestruct = false;
            Light light = meteor.GetComponent<Light>();
            if (light != null) light.intensity = 1f;
            // Flames and smoke stop coming; what is out dies away, and the rock cools (VrMeteor.Cool).
            // The rock stays in the level until the simulation stops (DestroyMeteors): gone after
            // 6 s, the craters' rocks vanished from under the machine.
            foreach (ParticleSystem ps in meteor.GetComponentsInChildren<ParticleSystem>())
            {
                ParticleSystem.EmissionModule em = ps.emission;
                em.enabled = false;
            }
        }

        /// <summary>Sets on fire every body with a FireTag near a point, as the desert mirror's beam does.</summary>
        void Burn(Vector3 at, float radius)
        {
            int n = Physics.OverlapSphereNonAlloc(at, radius, cols, AimMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Rigidbody rb = cols[i].attachedRigidbody;
                if (rb == null) continue;
                FireTag fire = rb.GetComponent<FireTag>();
                if (fire != null) fire.Ignite(1f);
            }
        }

        void DestroyMeteors()
        {
            for (int i = 0; i < meteors.Count; i++)
                if (meteors[i] != null) Object.Destroy(meteors[i]);
            meteors.Clear();
        }

        // ---- Sun -----------------------------------------------------------------------------

        const float SunHeight = 200f;   // world units above the ground the beam starts
        const float SunRadius = 0.9f;   // the beam's, world units
        // The beam is drawn from far higher, as if from space, fading out upwards: whole at the ground,
        // gone a few hundred units up (BeamMesh). 200 units up it showed its end against the sky.
        const float BeamHeight = 2500f;

        // ---- the sun's sound ----------------------------------------------------------------------
        // No laser in Besiege's loaded sounds (Krolmar's mirror beam is in its own level only): a deep
        // power hum (the starting block's SourceCubeStatue_Hum, pitched down) and a roar (the
        // flamethrower's Flamethrower_loop), started with the flamethrower's ignite, at where the
        // beam lands, fading in and out over a fifth of a second. Clips found by name once a scene.
        GameObject sunSound;
        AudioSource sunHum, sunRoar, sunIgnite;
        bool sunSoundLooked, wasShining;
        float sunLevel;
        const float SunSoundFade = 0.2f;   // seconds to full and to nothing

        void SunSound(bool shining)
        {
            if (shining && !sunSoundLooked) MakeSunSound();
            if (sunSound == null) return;
            sunLevel = Mathf.MoveTowards(sunLevel, shining ? 1f : 0f, Time.unscaledDeltaTime / SunSoundFade);
            if (shining) sunSound.transform.position = beamLight.transform.position;
            if (shining && !wasShining && sunIgnite != null) sunIgnite.Play();
            wasShining = shining;
            bool on = sunLevel > 0f;
            if (sunHum != null)
            {
                sunHum.volume = 0.7f * sunLevel;
                if (on && !sunHum.isPlaying) sunHum.Play();
                else if (!on && sunHum.isPlaying) sunHum.Stop();
            }
            if (sunRoar != null)
            {
                sunRoar.volume = 0.45f * sunLevel;
                if (on && !sunRoar.isPlaying) sunRoar.Play();
                else if (!on && sunRoar.isPlaying) sunRoar.Stop();
            }
        }

        void MakeSunSound()
        {
            sunSoundLooked = true;
            AudioClip hum = null, roar = null, ignite = null;
            UnityEngine.Audio.AudioMixerGroup group = null;
            foreach (AudioClip c in Resources.FindObjectsOfTypeAll<AudioClip>())
            {
                if (c == null) continue;
                string n = c.name;
                if (hum == null && n == "SourceCubeStatue_Hum") hum = c;
                else if (roar == null && n == "Flamethrower_loop") roar = c;
                else if (ignite == null && n == "Flamethrower_Ignite") ignite = c;
            }
            // The flamethrower's mixer group, so Besiege's sound options reach the beam's sound too.
            foreach (AudioSource a in Resources.FindObjectsOfTypeAll<AudioSource>())
                if (a != null && a.clip == roar && a.outputAudioMixerGroup != null) { group = a.outputAudioMixerGroup; break; }
            VrLog.Info("god tool: sun sound " + (hum != null ? "hum" : "-") + " " + (roar != null ? "roar" : "-") + " " + (ignite != null ? "ignite" : "-")
                       + (group != null ? ", group " + group.name : ""));
            if (hum == null && roar == null) return;
            sunSound = new GameObject("BesiegeVR_SunSound");
            sunHum = SunSource(hum, true, 0.55f, group);
            sunRoar = SunSource(roar, true, 0.8f, group);
            sunIgnite = SunSource(ignite, false, 0.9f, group);
            if (sunIgnite != null) sunIgnite.volume = 0.8f;
        }

        AudioSource SunSource(AudioClip clip, bool loop, float pitch, UnityEngine.Audio.AudioMixerGroup group)
        {
            if (clip == null) return null;
            AudioSource a = sunSound.AddComponent<AudioSource>();
            a.clip = clip;
            a.loop = loop;
            a.pitch = pitch;
            a.playOnAwake = false;
            a.volume = 0f;
            a.spatialBlend = 1f;
            a.rolloffMode = AudioRolloffMode.Logarithmic;
            a.minDistance = 12f;   // a powerful thing: loud from well off
            a.maxDistance = 600f;
            a.dopplerLevel = 0f;
            if (group != null) a.outputAudioMixerGroup = group;
            return a;
        }

        /// <summary>The beam onto the point; false when nothing is under it.</summary>
        bool Sun(Vector3 at)
        {
            // Straight down from the sky: what it falls on first, which may be above the point. From one
            // point in space instead (tried), the beam leant as it was aimed about; players wanted it upright.
            Vector3 down = Vector3.down;
            Vector3 top = at - down * SunHeight;
            RaycastHit hit;
            if (Physics.Raycast(top, down, out hit, SunHeight * 1.5f, AimMask, QueryTriggerInteraction.Ignore))
                at = hit.point;
            if (beam == null) MakeBeam();
            if (!beam.activeSelf) beam.SetActive(true);
            Vector3 source = at + Vector3.up * BeamHeight;
            beam.transform.position = (source + at) * 0.5f;
            beam.transform.rotation = Quaternion.identity;
            beam.transform.localScale = new Vector3(1f, BeamHeight * 0.5f, 1f);
            beamLight.transform.position = at - down * 0.6f;
            // Pulse the light a little, like heat.
            beamLight.intensity = 5f + Mathf.Sin(Time.time * 23f) * 0.6f;
            if (Time.time >= nextBurn)
            {
                nextBurn = Time.time + 0.1f;
                Burn(at, SunRadius * 1.5f);
                int n = Physics.OverlapSphereNonAlloc(at, SunRadius * 1.5f, cols, AimMask, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                    cols[i].SendMessageUpwards("LaserHit", SendMessageOptions.DontRequireReceiver);
            }
            return true;
        }

        void MakeBeam()
        {
            beam = new GameObject("BesiegeVR_SunBeam");
            Material glow = Glow();
            // A soft outer shaft and a bright core, both cylinders without colliders.
            float[] radii = { SunRadius * 2f, SunRadius * 0.8f };
            Color[] colours = { new Color(1f, 0.92f, 0.6f, 0.22f), new Color(1f, 0.98f, 0.85f, 0.75f) };
            for (int i = 0; i < 2; i++)
            {
                GameObject c = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                Object.DestroyImmediate(c.GetComponent<Collider>());
                c.name = i == 0 ? "Shaft" : "Core";
                c.transform.SetParent(beam.transform, false);
                c.transform.localScale = new Vector3(radii[i], 1f, radii[i]);
                MeshFilter mf = c.GetComponent<MeshFilter>();
                mf.sharedMesh = BeamMesh();
                beamMeshes.Add(mf.sharedMesh);
                Renderer r = c.GetComponent<Renderer>();
                r.sharedMaterial = new Material(glow);
                r.sharedMaterial.color = colours[i];
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            GameObject l = new GameObject("Light");
            l.transform.SetParent(beam.transform, false);
            beamLight = l.AddComponent<Light>();
            beamLight.type = LightType.Point;
            beamLight.color = new Color(1f, 0.85f, 0.5f);
            beamLight.range = 12f;
            beamLight.intensity = 5f;
        }

        readonly List<Mesh> beamMeshes = new List<Mesh>();

        // The beam's mesh: an open tube of radius 0.5, y from -1 (the ground) to 1 (BeamHeight up), as
        // Unity's cylinder is, but with rings spaced further apart going up and a vertex alpha per ring:
        // whole at the ground, half at 20 units, a quarter at 40, a fourteenth at 100, nothing at the top
        // (a long tail, so from afar it reaches up out of sight). Whole up to 15 units and then an
        // exponential fade, it looked solid from the machine to the top of the view. Unity's cylinder has vertices only at its ends, and its alpha ran in a straight line
        // over the 2500 units: no fade in view at all. Sprites/Default multiplies by vertex colour.
        static Mesh BeamMesh()
        {
            const int Sides = 20;
            List<float> heights = new List<float>();
            for (float h = 0f; h < BeamHeight; h = h < 10f ? h + 5f : h * 1.35f) heights.Add(h);
            heights.Add(BeamHeight);
            int rings = heights.Count;
            Vector3[] v = new Vector3[rings * (Sides + 1)];
            Color[] c = new Color[v.Length];
            Vector2[] uv = new Vector2[v.Length];
            for (int r = 0; r < rings; r++)
            {
                float h = heights[r];
                float a = r == rings - 1 ? 0f : 1f / (1f + Mathf.Pow(h / 20f, 1.6f));
                for (int k = 0; k <= Sides; k++)
                {
                    float ang = k * Mathf.PI * 2f / Sides;
                    int i = r * (Sides + 1) + k;
                    v[i] = new Vector3(Mathf.Cos(ang) * 0.5f, h / BeamHeight * 2f - 1f, Mathf.Sin(ang) * 0.5f);
                    c[i] = new Color(1f, 1f, 1f, a);
                    uv[i] = new Vector2(k / (float)Sides, h / BeamHeight);
                }
            }
            int[] t = new int[(rings - 1) * Sides * 6];
            int n = 0;
            for (int r = 0; r < rings - 1; r++)
                for (int k = 0; k < Sides; k++)
                {
                    int a0 = r * (Sides + 1) + k, a1 = a0 + 1, b0 = a0 + Sides + 1, b1 = b0 + 1;
                    t[n++] = a0; t[n++] = b0; t[n++] = a1;
                    t[n++] = a1; t[n++] = b0; t[n++] = b1;
                }
            Mesh m = new Mesh();
            m.name = "BesiegeVR_SunBeam";
            m.vertices = v;
            m.colors = c;
            m.uv = uv;
            m.triangles = t;
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        static Material glow;

        /// <summary>An unlit see-through material (Sprites/Default, as the confetti's).</summary>
        static Material Glow()
        {
            if (glow == null)
            {
                Shader sh = Shader.Find("Sprites/Default");
                glow = new Material(sh != null ? sh : Shader.Find("Unlit/Color"));
                glow.color = new Color(1f, 0.6f, 0.25f, 0.8f);
            }
            return glow;
        }

        void Bats(Vector3[] handPos, Quaternion[] handRot, bool[] handOk, float scale)
        {
            if (scale != batScale) DestroyBats();
            batScale = scale;
            for (int h = 0; h < 2; h++)
            {
                bool made = bats[h] == null;
                if (made)
                {
                    MakeBat(h, scale);
                    VrSwordFeel feel = bats[h].AddComponent<VrSwordFeel>();
                    feel.Hand = h;
                    feel.Scale = scale;
                }
                bool on = handOk[h];
                bool shown = on && !bats[h].activeSelf;
                if (!on)
                {
                    if (bats[h].activeSelf) bats[h].SetActive(false);
                    continue;
                }
                // A new sword is made at the world's origin, where the machine's starting block
                // stands, and one shown again is where it was hidden: moved by MovePosition from
                // there, the kinematic body swept through whatever lay between at that speed, and
                // the starting block flew up. It is put in the hand at once instead, as after any
                // jump no swing makes in a frame (a recentre, a new walk).
                if (made || shown || (batBodies[h].position - handPos[h]).sqrMagnitude > 4f * scale * scale)
                {
                    bats[h].transform.position = handPos[h];
                    bats[h].transform.rotation = handRot[h];
                    batBodies[h].position = handPos[h];
                    batBodies[h].rotation = handRot[h];
                    if (shown) bats[h].SetActive(true);
                    continue;
                }
                batBodies[h].MovePosition(handPos[h]);
                batBodies[h].MoveRotation(handRot[h]);
            }
        }

        // Props/Sword, read once a scene: its mesh, materials and box colliders in SWORD's frame.
        bool swordLooked;
        Mesh swordMesh;
        Material[] swordMaterials;
        Vector3 swordMeshPos, swordMeshScale;
        Quaternion swordMeshRot;
        readonly List<Vector3> swordBoxPos = new List<Vector3>(), swordBoxScale = new List<Vector3>(),
                               swordBoxCentre = new List<Vector3>(), swordBoxSize = new List<Vector3>();
        readonly List<Quaternion> swordBoxRot = new List<Quaternion>();
        float swordMin, swordMax, swordGuard;   // along SWORD's y: tip, pommel, crossguard

        void FindSword()
        {
            swordLooked = true;
            PrefabMaster master = Object.FindObjectOfType<PrefabMaster>();
            Transform prefabs = master != null ? master.transform.Find("OBJECTS/Prefabs") : null;
            Transform sword = prefabs != null ? prefabs.Find("Props/Sword/SWORD") : null;
            Transform look = sword != null ? sword.Find("Mesh") : null;
            MeshFilter mf = look != null ? look.GetComponent<MeshFilter>() : null;
            MeshRenderer mr = look != null ? look.GetComponent<MeshRenderer>() : null;
            if (mf == null || mf.sharedMesh == null || mr == null)
            {
                VrLog.Info("god tool: no Props/Sword here, swords are rods");
                return;
            }
            swordMesh = mf.sharedMesh;
            swordMaterials = mr.sharedMaterials;
            InFrame(sword, look, out swordMeshPos, out swordMeshRot, out swordMeshScale);
            // Its length along SWORD's y, from the mesh's bounds.
            swordMin = float.MaxValue;
            swordMax = float.MinValue;
            Bounds b = swordMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 c = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                float y = (swordMeshPos + swordMeshRot * Vector3.Scale(swordMeshScale, c)).y;
                swordMin = Mathf.Min(swordMin, y);
                swordMax = Mathf.Max(swordMax, y);
            }
            // Its box colliders (not the one with a renderer: a stray copy of the blade's).
            swordGuard = 0.5f * (swordMin + swordMax);
            float widest = 0f;
            foreach (BoxCollider box in sword.GetComponentsInChildren<BoxCollider>(true))
            {
                if (box.GetComponent<Renderer>() != null) continue;
                Vector3 pos, sc;
                Quaternion rot;
                InFrame(sword, box.transform, out pos, out rot, out sc);
                swordBoxPos.Add(pos);
                swordBoxRot.Add(rot);
                swordBoxScale.Add(sc);
                swordBoxCentre.Add(box.center);
                swordBoxSize.Add(box.size);
                float width = Mathf.Abs(sc.x * box.size.x);
                if (width > widest)
                {
                    widest = width;
                    swordGuard = pos.y + (rot * Vector3.Scale(sc, box.center)).y;   // the crossguard: the widest box
                }
            }
            if (swordMax <= swordMin) swordMesh = null;
            VrLog.Info("god tool: swords look like Props/Sword: " + (swordMax - swordMin).ToString("F1") + " units, tip "
                       + swordMin.ToString("F1") + ", crossguard " + swordGuard.ToString("F1") + ", pommel " + swordMax.ToString("F1")
                       + ", " + swordBoxPos.Count + " boxes");
        }

        // `t`'s pose relative to `frame` (scale divided per axis; small turns between them are kept).
        static void InFrame(Transform frame, Transform t, out Vector3 pos, out Quaternion rot, out Vector3 scale)
        {
            pos = frame.InverseTransformPoint(t.position);
            rot = Quaternion.Inverse(frame.rotation) * t.rotation;
            Vector3 a = t.lossyScale, f = frame.lossyScale;
            scale = new Vector3(a.x / f.x, a.y / f.y, a.z / f.z);
        }

        void MakeBat(int h, float scale)
        {
            if (!swordLooked) FindSword();
            if (swordMesh != null)
            {
                MakeSword(h, scale);
                return;
            }
            float length = BatLength * scale, radius = BatRadius * scale;
            GameObject bat = new GameObject("BesiegeVR_Bat" + h);
            bat.layer = 2;   // Ignore Raycast: picking passes through it
            CapsuleCollider col = bat.AddComponent<CapsuleCollider>();
            col.direction = 2;
            col.radius = radius;
            col.height = length;
            col.center = new Vector3(0f, 0f, length * 0.5f);
            Rigidbody body = bat.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            body.mass = 50f;
            GameObject look = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.DestroyImmediate(look.GetComponent<Collider>());
            look.name = "Look";
            look.transform.SetParent(bat.transform, false);
            look.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            look.transform.localPosition = new Vector3(0f, 0f, length * 0.5f);
            look.transform.localScale = new Vector3(radius * 2f, length * 0.5f, radius * 2f);
            Renderer r = look.GetComponent<Renderer>();
            if (r != null) r.material.color = new Color(0.75f, 0.62f, 0.45f);
            bats[h] = bat;
            batBodies[h] = body;
            if (!loggedLayers)
            {
                loggedLayers = true;
                string ignored = "";
                for (int l = 0; l < 32; l++)
                    if (Physics.GetIgnoreLayerCollision(2, l)) ignored += " " + l + "(" + LayerMask.LayerToName(l) + ")";
                VrLog.Info("god tool: bats made, length " + length.ToString("F2") + "; layer 2 does not hit:" + (ignored.Length > 0 ? ignored : " none"));
            }
        }

        void MakeSword(int h, float scale)
        {
            GameObject root = new GameObject("BesiegeVR_Sword" + h);
            root.layer = 2;   // Ignore Raycast: picking passes through it
            Rigidbody body = root.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            body.mass = 50f;
            // SWORD's frame in the hand: its tip (-y) along the grip's +z (OpenXR's -z, out of the
            // top of the fist, after the handedness flip: where the hand points), its crossguard's
            // width (x) along the hand's up, so the flat of the blade faces sideways, as a sword is held.
            float s = SwordLength * scale / (swordMax - swordMin);
            float hold = swordGuard + SwordHold * (swordMax - swordGuard);
            GameObject frame = new GameObject("Frame");
            frame.layer = 2;
            frame.transform.SetParent(root.transform, false);
            Quaternion turn = Quaternion.LookRotation(Vector3.left, Vector3.back);
            frame.transform.localRotation = turn;
            frame.transform.localScale = Vector3.one * s;
            frame.transform.localPosition = -(turn * new Vector3(0f, hold * s, 0f));
            GameObject look = new GameObject("Look");
            look.transform.SetParent(frame.transform, false);
            look.transform.localPosition = swordMeshPos;
            look.transform.localRotation = swordMeshRot;
            look.transform.localScale = swordMeshScale;
            look.AddComponent<MeshFilter>().sharedMesh = swordMesh;
            look.AddComponent<MeshRenderer>().sharedMaterials = swordMaterials;
            for (int i = 0; i < swordBoxPos.Count; i++)
            {
                GameObject g = new GameObject("Box" + i);
                g.layer = 2;
                g.transform.SetParent(frame.transform, false);
                g.transform.localPosition = swordBoxPos[i];
                g.transform.localRotation = swordBoxRot[i];
                g.transform.localScale = swordBoxScale[i];
                BoxCollider box = g.AddComponent<BoxCollider>();
                box.center = swordBoxCentre[i];
                box.size = swordBoxSize[i];
            }
            bats[h] = root;
            batBodies[h] = body;
            if (!loggedLayers)
            {
                loggedLayers = true;
                VrLog.Info("god tool: swords made, " + (SwordLength * scale).ToString("F2") + " m, blade "
                           + ((hold - swordMin) * s).ToString("F2") + " m ahead of the hand");
            }
        }

        void Wind(Vector3 origin, Vector3 dir, float scale)
        {
            // Spheres along the ray (a sphere cast misses what it starts inside), every Rigidbody once.
            pushed.Clear();
            touched = 0;
            float radius = WindRadius * scale, reach = WindReach * scale, dt = Time.deltaTime;
            int mask = ~(1 << 2);
            for (float t = radius; t < reach; t += radius * 1.5f)
            {
                int n = Physics.OverlapSphereNonAlloc(origin + dir * t, radius, cols, mask, QueryTriggerInteraction.Ignore);
                touched += n;
                for (int i = 0; i < n; i++)
                {
                    Rigidbody rb = cols[i].attachedRigidbody;
                    if (rb == null || rb.isKinematic || !pushed.Add(rb)) continue;
                    float strength = Mathf.Clamp01(1.2f - t / reach);
                    rb.AddForce(dir * (WindAccel * scale * strength * dt), ForceMode.VelocityChange);
                }
            }
            if (Time.unscaledTime >= nextLog)
            {
                nextLog = Time.unscaledTime + 2f;
                VrLog.Info("god tool: wind on " + pushed.Count + " bodies (" + touched + " colliders) from " + origin.ToString("F1") + " along " + dir.ToString("F2") + ", scale " + scale.ToString("F2")
                           + (windDust != null ? ", dust " + windDust.particleCount + (windDust.isPlaying ? " playing" : " stopped") : ", no dust"));
            }
        }
        float nextLog;
        int touched;

        // ---- Wind's look -------------------------------------------------------------------------
        // The level editor's Wind object (`Virtual/Wind`) draws its wind with a particle system of
        // dust (`Obj/Particle System`, material windparticle) and a few twirls (`WindTwirl` meshes,
        // scrolled by Besiege's TextureScroll). Copies of both blow along the ray while the wind does.

        GameObject windHolder;
        ParticleSystem windDust;
        bool windLooked, windOn;
        Material windMaterial;
        float windScale = -1f;

        // The twirls are stretched from the hand to where the wind ends and shown up to a front that
        // travels out at the dust's speed while the wind blows (windHead), then hidden from the hand
        // outwards at the same speed when it stops (windTail): the wind is seen to go out and to stop.
        float windHead, windTail;
        bool ribbonsShown;
        const float WindSpeed = 18f;      // metres a second, times the world scale: the dust's and the fronts'
        const float WindFade = 4f;        // metres over which a front fades, times the world scale

        void WindLook(bool blowing, Vector3 origin, Vector3 dir, float scale)
        {
            if (!blowing && windHolder == null) return;
            if (blowing)
            {
                if (scale != windScale) DestroyWindLook();
                windScale = scale;
                if (!windLooked) MakeWindLook(scale);
                if (windHolder == null) return;
            }
            float speed = WindSpeed * windScale, dt = Time.deltaTime;
            float reach = WindEnd(origin, dir, windScale);
            if (blowing)
            {
                if (!windOn) windHead = 0f;   // a new gust starts at the hand
                windHead = Mathf.Min(windHead + speed * dt, reach + WindFade * windScale);
                windTail = -WindFade * windScale;   // the tail front waits a fade behind the hand
            }
            else
            {
                if (windOn) windTail = -WindFade * windScale;
                windTail += speed * dt;
            }
            bool show = blowing || windTail < windHead;
            if (show)
            {
                windHolder.transform.position = origin;
                windHolder.transform.rotation = Quaternion.LookRotation(dir);
            }
            if (windDust != null)
            {
                if (blowing)
                {
                    // Dust that dies where the wind ends; set for each new speck.
                    windDust.startLifetime = Mathf.Max(0.05f, (reach - WindDustAt * windScale) / speed);
                    if (!windOn) windDust.Play();
                }
                else if (windOn) windDust.Stop();
            }
            if (blowing != windOn) VrLog.Info("god tool: wind " + (blowing ? "starts" : "stops") + ", ends " + reach.ToString("F1") + " m out, fronts at " + speed.ToString("F1") + " m/s");
            windOn = blowing;
            ShowRibbons(show, reach);
            // BESIEGEVR_TRACE_WIND: the fronts ten times a second.
            if (traceWind && Time.unscaledTime >= windTrace)
            {
                windTrace = Time.unscaledTime + 0.1f;
                VrLog.Info("wind trace: head " + windHead.ToString("F1") + " tail " + windTail.ToString("F1") + " reach " + reach.ToString("F1") + " shown " + ribbonsShown + " dt " + dt.ToString("F3"));
            }
        }
        float windTrace;
        static readonly bool traceWind = System.Environment.GetEnvironmentVariable("BESIEGEVR_TRACE_WIND") != null;

        // Where the wind stops: the first thing the ray meets within its reach, else its reach.
        static float WindEnd(Vector3 origin, Vector3 dir, float scale)
        {
            RaycastHit hit;
            float reach = WindReach * scale;
            if (Physics.Raycast(origin, dir, out hit, reach, ~(1 << 2), QueryTriggerInteraction.Ignore))
                return Mathf.Max(hit.distance, 0.5f * scale);
            return reach;
        }

        // ---- the stretched twirls --------------------------------------------------------------
        GameObject ribbonGroup;
        float ribbonMinZ, ribbonLength = 1f;                 // in the group's own units
        readonly List<Mesh> ribbonMeshes = new List<Mesh>();
        readonly List<float[]> ribbonU = new List<float[]>();     // each vertex's place along the group, 0..1
        readonly List<Color[]> ribbonBase = new List<Color[]>(), ribbonColors = new List<Color[]>();

        void ShowRibbons(bool show, float reach)
        {
            if (ribbonGroup == null) return;
            if (!show)
            {
                if (ribbonsShown) ribbonGroup.SetActive(false);
                ribbonsShown = false;
                return;
            }
            if (!ribbonsShown) ribbonGroup.SetActive(true);
            ribbonsShown = true;
            float width = WindTwirlSize * windScale;
            float stretch = reach / ribbonLength;
            Transform g = ribbonGroup.transform;
            g.localScale = new Vector3(width, width, stretch);
            g.localPosition = new Vector3(0f, 0f, -ribbonMinZ * stretch);
            // Alpha along the length: rising over a fade behind the head front, and over a fade past the
            // tail front.
            float fade = WindFade * windScale;
            for (int m = 0; m < ribbonMeshes.Count; m++)
            {
                float[] u = ribbonU[m];
                Color[] from = ribbonBase[m], to = ribbonColors[m];
                for (int v = 0; v < u.Length; v++)
                {
                    float d = u[v] * reach;
                    float a = Mathf.Clamp01((windHead - d) / fade) * Mathf.Clamp01((d - windTail) / fade);
                    to[v] = from[v] * (a * WindRibbonBright);
                }
                ribbonMeshes[m].colors = to;
            }
        }

        void MakeWindLook(float scale)
        {
            windLooked = true;
            PrefabMaster master = Object.FindObjectOfType<PrefabMaster>();
            Transform wind = master != null ? master.transform.Find("OBJECTS/Prefabs/Virtual/Wind/Obj") : null;
            if (wind == null)
            {
                VrLog.Info("god tool: no Virtual/Wind here, wind is unseen");
                return;
            }
            windHolder = new GameObject("BesiegeVR_Wind");
            windHolder.layer = 2;
            Transform dust = wind.Find("Particle System");
            ParticleSystem src = dust != null ? dust.GetComponent<ParticleSystem>() : null;
            if (src != null)
            {
                VrLog.Info("god tool: wind dust as Virtual/Wind's: speed " + src.startSpeed + ", life " + src.startLifetime + ", size "
                           + src.startSize + ", rate " + src.emission.rate.constantMax + ", shape " + src.shape.shapeType + " r "
                           + src.shape.radius + " box " + src.shape.box + ", space " + src.simulationSpace + ", max " + src.maxParticles + ", colour " + src.startColor
                           + ", render " + dust.GetComponent<ParticleSystemRenderer>().renderMode + " layer " + dust.gameObject.layer
                           + ", tint " + (dust.GetComponent<Renderer>().sharedMaterial.HasProperty("_TintColor") ? dust.GetComponent<Renderer>().sharedMaterial.GetColor("_TintColor").ToString() : "-")
                           + ", colour over life " + src.colorOverLifetime.enabled + ", size over life " + src.sizeOverLifetime.enabled
                           + ", velocity over life " + src.velocityOverLifetime.enabled + ", force " + src.forceOverLifetime.enabled);
                // A particle system of the mod's own with the object's look (material, colour, size), not
                // a copy: the copy came with the object's settings (prewarm, which Unity 5.4 cannot
                // switch off from code), and its specks filled the whole wind the moment it started.
                GameObject g = new GameObject("Dust");
                g.transform.SetParent(windHolder.transform, false);
                g.transform.localPosition = new Vector3(0f, 0f, WindDustAt * scale);   // from the hand
                g.transform.localRotation = Quaternion.identity;
                g.transform.localScale = Vector3.one;
                windDust = g.AddComponent<ParticleSystem>();
                windDust.Stop();
                windDust.loop = true;
                windDust.playOnAwake = false;
                windDust.startColor = src.startColor;
                windDust.startRotation = src.startRotation;
                ParticleSystemRenderer srcR = dust.GetComponent<ParticleSystemRenderer>();
                ParticleSystemRenderer dustR = g.GetComponent<ParticleSystemRenderer>();
                dustR.renderMode = ParticleSystemRenderMode.Billboard;
                dustR.sharedMaterial = srcR != null ? srcR.sharedMaterial : null;
                dustR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                dustR.receiveShadows = false;
                // Along the ray to its reach, from a disc round the hand widening to the wind's width.
                float speed = WindSpeed * scale, reach = WindReach * scale;
                windDust.startSpeed = speed;
                windDust.startLifetime = reach / speed;
                windDust.startSize = src.startSize * 0.2f * scale;   // at 0.8 blobs before the eye, at 0.35 still too big beside the object's
                // Besiege's tint is a faint grey (alpha 0.29), lost against a bright sky in the headset.
                Renderer dr = g.GetComponent<Renderer>();
                if (dr != null && dr.sharedMaterial != null)
                {
                    windMaterial = new Material(dr.sharedMaterial);
                    if (windMaterial.HasProperty("_TintColor")) windMaterial.SetColor("_TintColor", new Color(0.7f, 0.7f, 0.68f, 0.32f));   // 0.55 was too solid
                    dr.sharedMaterial = windMaterial;
                }
                windDust.simulationSpace = ParticleSystemSimulationSpace.World;
                windDust.maxParticles = 600;
                ParticleSystem.ShapeModule shape = windDust.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.radius = 0.25f * scale;
                shape.angle = Mathf.Atan2(WindRadius - 0.25f, WindReach) * Mathf.Rad2Deg;
                ParticleSystem.EmissionModule em = windDust.emission;
                em.enabled = true;
                // As sparse as the level object's while it blows (10 a second in its zone); 140 a
                // second was a stream.
                em.rate = new ParticleSystem.MinMaxCurve(WindDustRate);
                // Each speck fades in and out over its flight, as the twirls fade at the wind's fronts:
                // at full strength from birth to death they popped in at the hand and out at the end.
                ParticleSystem.ColorOverLifetimeModule fade = windDust.colorOverLifetime;
                fade.enabled = true;
                Gradient fg = new Gradient();
                fg.SetKeys(new GradientColorKey[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                           new GradientAlphaKey[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.3f), new GradientAlphaKey(1f, 0.6f), new GradientAlphaKey(0f, 1f) });
                fade.color = new ParticleSystem.MinMaxGradient(fg);
                windDust.Stop();
            }
            // The level object's three twirls (one group, `HideOnPlay/Upright/Wind`), as one copy in
            // the same proportion to the wind as on the object: there the group spans about 0.4 of
            // the 18-unit zone, here about 0.4 of the cone's width a few metres out, unturned (the
            // group faces the object's wind along +Z, as the holder faces the ray). Four groups,
            // small and rolled, were not seen as Besiege's swirl.
            Transform twirls = wind.Find("HideOnPlay/Upright/Wind");
            if (twirls != null) MakeRibbons(twirls);
        }

        // One copy of the level object's twirl group, its meshes copied so their vertex colours can
        // fade them along the wind (the twirls' shader, Particles/Additive + Fog, multiplies by them).
        void MakeRibbons(Transform twirls)
        {
            GameObject g = (GameObject)Object.Instantiate(twirls.gameObject);
            g.name = "Twirls";
            g.transform.SetParent(windHolder.transform, false);
            g.transform.localRotation = Quaternion.identity;
            g.transform.localScale = Vector3.one;
            g.transform.localPosition = Vector3.zero;
            ribbonGroup = g;
            Matrix4x4 toGroup = g.transform.worldToLocalMatrix;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            Vector3 lo = Vector3.one * float.MaxValue, hi = Vector3.one * float.MinValue;
            List<float[]> zs = new List<float[]>();
            foreach (MeshFilter f in g.GetComponentsInChildren<MeshFilter>(true))
            {
                if (f.sharedMesh == null) continue;
                Mesh mesh = Object.Instantiate(f.sharedMesh);
                f.sharedMesh = mesh;
                Matrix4x4 m = toGroup * f.transform.localToWorldMatrix;
                Vector3[] verts = mesh.vertices;
                float[] z = new float[verts.Length];
                for (int v = 0; v < verts.Length; v++)
                {
                    Vector3 p = m.MultiplyPoint3x4(verts[v]);
                    z[v] = p.z;
                    minZ = Mathf.Min(minZ, p.z);
                    maxZ = Mathf.Max(maxZ, p.z);
                    lo = Vector3.Min(lo, p);
                    hi = Vector3.Max(hi, p);
                }
                Color[] baseColors = mesh.colors;
                if (baseColors == null || baseColors.Length != verts.Length)
                {
                    baseColors = new Color[verts.Length];
                    for (int v = 0; v < verts.Length; v++) baseColors[v] = Color.white;
                }
                ribbonMeshes.Add(mesh);
                zs.Add(z);
                ribbonBase.Add(baseColors);
                ribbonColors.Add(new Color[verts.Length]);
            }
            if (ribbonMeshes.Count == 0 || maxZ <= minZ)
            {
                Object.Destroy(g);
                ribbonGroup = null;
                return;
            }
            ribbonMinZ = minZ;
            ribbonLength = maxZ - minZ;
            foreach (float[] z in zs)
            {
                for (int v = 0; v < z.Length; v++) z[v] = (z[v] - minZ) / ribbonLength;
                ribbonU.Add(z);
            }
            g.SetActive(false);
            ribbonsShown = false;
            VrLog.Info("god tool: wind twirls " + ribbonMeshes.Count + " meshes, group extent " + (hi - lo).ToString("F2") + ", stretched along z from the hand");
        }

        // Stretched over the whole wind, at the object's brightness they were solid bright bands.
        const float WindRibbonBright = 0.5f;
        const float WindDustAt = 0.4f;      // metres from the hand, times the world scale
        const float WindDustRate = 22f;     // specks a second

        // The group's meshes span about 0.7 of its own units across: 1.7 times that is about 1.2 m,
        // 0.4 of the wind's 3 m width. Along the wind it is stretched to the wind's length.
        const float WindTwirlSize = 1.7f;

        void DestroyWindLook()
        {
            if (windHolder != null) Object.Destroy(windHolder);
            windHolder = null;
            if (windMaterial != null) Object.Destroy(windMaterial);
            windMaterial = null;
            windDust = null;
            foreach (Mesh m in ribbonMeshes) if (m != null) Object.Destroy(m);
            ribbonMeshes.Clear();
            ribbonU.Clear();
            ribbonBase.Clear();
            ribbonColors.Clear();
            ribbonGroup = null;
            ribbonsShown = false;
            windLooked = false;
            windOn = false;
        }

        void DestroyBats()
        {
            for (int h = 0; h < 2; h++)
            {
                if (bats[h] != null) Object.Destroy(bats[h]);
                bats[h] = null;
                batBodies[h] = null;
            }
        }

        public void Restore()
        {
            DestroyBats();
            DestroyMeteors();
            DestroyWindLook();
            pushed.Clear();
            if (beam != null) Object.Destroy(beam);
            beam = null;
            if (sunSound != null) Object.Destroy(sunSound);
            sunSound = null;
            sunHum = sunRoar = sunIgnite = null;
            sunSoundLooked = wasShining = false;
            sunLevel = 0f;
            foreach (Mesh m in beamMeshes) if (m != null) Object.Destroy(m);
            beamMeshes.Clear();
            if (marker != null) Object.Destroy(marker);
            if (markerMesh != null) Object.Destroy(markerMesh);
            if (markerMaterial != null) Object.Destroy(markerMaterial);
            marker = null;
            markerMesh = null;
            markerMaterial = null;
            if (pathMaterial != null) Object.Destroy(pathMaterial);
            pathMaterial = null;
            beamLight = null;
            rockMesh = null;
            rockMaterials = null;
            rockLooked = false;
            swordLooked = false;
            swordMesh = null;
            swordBoxPos.Clear();
            swordBoxRot.Clear();
            swordBoxScale.Clear();
            swordBoxCentre.Clear();
            swordBoxSize.Clear();
            explodeLooked = false;
            explode = null;
            fireLooked = false;
            flameMat = smokeMat = sparkMat = null;
            if (veinMesh != null) Object.Destroy(veinMesh);
            veinMesh = null;
            wasFiring = false;
        }
    }

    /// <summary>A meteor's dashed way down, shown only ahead of the rock: the dashes it has passed
    /// fold to nothing and the one it is in starts at the rock. Left whole, the line ran on behind the
    /// rock up through its smoke trail.</summary>
    public class VrMeteorPath : MonoBehaviour
    {
        internal Mesh Mesh;
        internal Vector3[] Verts;    // as built, eight a dash: two quads, (a-, a+, b+, b-) each
        internal float[] Ends;       // each dash's end, seconds along the way
        internal Vector3 Start, Velocity;
        internal float Fall;
        Vector3[] shown;
        int folded;                  // dashes already folded away

        /// <summary>Time along the way where the rock is: its level travel over the level speed
        /// (no drag, so that part of its speed never changes; the rock is drawn interpolated).</summary>
        internal void TrimTo(Vector3 rock)
        {
            if (Mesh == null || Verts == null) return;
            Vector3 v = Velocity;
            v.y = 0f;
            float level = v.sqrMagnitude;
            if (level < 1e-6f) return;
            Vector3 d = rock - Start;
            d.y = 0f;
            float u = Vector3.Dot(d, v) / level;
            if (shown == null) shown = (Vector3[])Verts.Clone();
            int dashes = Verts.Length / 8;
            while (folded < dashes && Ends[folded] <= u)
            {
                for (int k = 0; k < 8; k++) shown[folded * 8 + k] = Verts[folded * 8];
                folded++;
            }
            if (folded < dashes)
            {
                int b = folded * 8;
                // The dash the rock is in begins at the rock's point on the way, if it is past its start.
                Vector3 p = Start + Velocity * u + Vector3.down * (0.5f * Fall * u * u);
                Vector3 a = (Verts[b] + Verts[b + 1]) * 0.5f, e = (Verts[b + 2] + Verts[b + 3]) * 0.5f;
                Vector3 dir = e - a;
                float len2 = dir.sqrMagnitude;
                if (len2 > 1e-6f && Vector3.Dot(p - a, dir) > 0f)
                    for (int q = 0; q < 2; q++)
                    {
                        int o = b + q * 4;
                        Vector3 mid = (Verts[o] + Verts[o + 1]) * 0.5f;
                        shown[o] = p + (Verts[o] - mid);
                        shown[o + 1] = p + (Verts[o + 1] - mid);
                    }
            }
            Mesh.vertices = shown;
        }
    }

    /// <summary>A falling meteor: on its first hit it hands over to VrGodTools.Landed.</summary>
    public class VrMeteor : MonoBehaviour
    {
        internal VrGodTools Tools;
        internal float Fall;   // its own gravity, world units a second squared, until it lands
        internal GameObject Path;   // its dashed way down, gone when it lands
        bool landed;
        Rigidbody body;
        float born;

        void Start()
        {
            born = Time.time;
            body = GetComponent<Rigidbody>();
        }

        void FixedUpdate()
        {
            if (!landed && body != null) body.AddForce(Vector3.down * Fall, ForceMode.Acceleration);
        }

        float landedAt;
        bool cooled;

        void Update()
        {
            if (!landed && Time.time - born > 15f) Destroy(gameObject);
            if (landed && !cooled && Time.time - landedAt > 6f) Cool();
            if (!landed && Path != null)
            {
                VrMeteorPath trim = Path.GetComponent<VrMeteorPath>();
                if (trim != null) trim.TrimTo(transform.position);
            }
        }

        void OnDestroy()
        {
            DropPath();
        }

        /// <summary>Six seconds after landing: a plain rock. Its light, trail, emitters and glowing
        /// veins go, so a level full of fallen meteors costs no more than rocks.</summary>
        void Cool()
        {
            cooled = true;
            Light l = GetComponent<Light>();
            if (l != null) Destroy(l);
            TrailRenderer t = GetComponent<TrailRenderer>();
            if (t != null) Destroy(t);
            foreach (ParticleSystem ps in GetComponentsInChildren<ParticleSystem>()) Destroy(ps.gameObject);
            Transform veins = transform.Find("Look/Veins");
            if (veins == null) veins = transform.Find("Veins");
            if (veins != null) Destroy(veins.gameObject);
        }

        void DropPath()
        {
            if (Path == null) return;
            MeshFilter f = Path.GetComponent<MeshFilter>();
            if (f != null && f.sharedMesh != null) Destroy(f.sharedMesh);
            Destroy(Path);
            Path = null;
        }

        void OnCollisionEnter(Collision c)
        {
            if (landed || Tools == null) return;
            landed = true;
            landedAt = Time.time;
            DropPath();
            if (body != null) body.useGravity = true;
            Vector3 at = c.contacts.Length > 0 ? c.contacts[0].point : transform.position;
            Tools.Landed(gameObject, at);
        }
    }
}
