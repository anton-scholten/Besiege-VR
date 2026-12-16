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
    /// parabola from far off to one side of the player, onto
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
        float nextMeteor, nextBurn;
        Object explode;
        GameObject beam;
        Light beamLight;
        int scene = -1;
        float batScale = -1f;
        bool loggedLayers;

        /// <param name="level">A level with a world (not the title or its islands).</param>
        /// <param name="handPos">Each grip in the world, `handOk` whether it is tracked.</param>
        /// <param name="firing">The pointing trigger held in the world.</param>
        public void Update(bool level, Vector3[] handPos, Quaternion[] handRot, bool[] handOk, float scale,
                           Vector3 aimOrigin, Vector3 aimDir, bool firing)
        {
            if (Application.loadedLevel != scene)
            {
                Restore();
                scene = Application.loadedLevel;
            }
            string tool = VrSettings.GodTool;
            if (!level || tool != "bats") DestroyBats();
            else Bats(handPos, handRot, handOk, scale);
            bool sim = level && StatMaster.levelSimulating;
            if (sim && tool == "wind" && firing) Wind(aimOrigin, aimDir, scale);
            if (sim && tool == "meteor" && firing && !wasFiring && Time.unscaledTime >= nextMeteor)
            {
                nextMeteor = Time.unscaledTime + 0.25f;
                Vector3 at;
                if (Aim(aimOrigin, aimDir, out at)) Meteor(at, aimOrigin);
            }
            wasFiring = firing;
            Vector3 sunAt;
            bool shining = sim && tool == "sun" && firing && Aim(aimOrigin, aimDir, out sunAt) && Sun(sunAt);
            if (!shining && beam != null && beam.activeSelf) beam.SetActive(false);
            if (!sim) DestroyMeteors();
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
        // It comes in de-orbiting: from far off to one side of the player's line to the target, high,
        // flying almost level, and falls along a parabola under a gravity of its own that brings it
        // onto the target in MeteorTime seconds, landing about 35 degrees steep.
        const float MeteorHeight = 100f;    // above the target it starts
        const float MeteorReach = 220f;     // and this far off, level
        const float MeteorTime = 4f;        // seconds in flight
        const float MeteorClimb = 4f;       // upwards speed at the start, world units a second

        void Meteor(Vector3 at, Vector3 from)
        {
            if (!rockLooked) FindRock();
            Vector3 back = from - at;
            back.y = 0f;
            back = back.sqrMagnitude > 1e-4f ? back.normalized : Vector3.forward;
            // From behind the player's shoulder, 45-75 degrees off the line, left or right: it
            // crosses the view on its way in, rather than coming straight at the head.
            float side = Random.Range(45f, 75f) * (Random.value < 0.5f ? -1f : 1f);
            Vector3 dir = Quaternion.AngleAxis(side, Vector3.up) * back;
            Vector3 start = at + Vector3.up * MeteorHeight + dir * MeteorReach;
            // at = start + v t + a t^2 / 2, with v's upward part MeteorClimb: a straight down.
            float t = MeteorTime;
            float fall = 2f * (MeteorHeight + MeteorClimb * t) / (t * t);
            Vector3 velocity = (at - start) / t;
            velocity.y = MeteorClimb;
            GameObject g = new GameObject("BesiegeVR_Meteor");
            g.transform.position = start;
            g.transform.rotation = Random.rotation;
            if (rockMesh != null)
            {
                GameObject look = new GameObject("Look");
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
                GameObject look = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Object.DestroyImmediate(look.GetComponent<Collider>());
                look.transform.SetParent(g.transform, false);
                look.transform.localScale = Vector3.one * MeteorSize;
                Renderer lr = look.GetComponent<Renderer>();
                if (lr != null) lr.material.color = new Color(0.35f, 0.3f, 0.28f);
            }
            SphereCollider col = g.AddComponent<SphereCollider>();
            col.radius = MeteorSize * 0.45f;
            Rigidbody body = g.AddComponent<Rigidbody>();
            body.mass = 400f;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.useGravity = false;
            body.velocity = velocity;
            body.angularVelocity = Random.insideUnitSphere * 2f;

            TrailRenderer trail = g.AddComponent<TrailRenderer>();
            trail.material = Glow();
            trail.time = 2.5f;
            trail.startWidth = MeteorSize * 1.1f;
            trail.endWidth = MeteorSize * 0.2f;
            Light light = g.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.55f, 0.2f);
            light.range = MeteorSize * 8f;
            light.intensity = 3f;

            VrMeteor m = g.AddComponent<VrMeteor>();
            m.Tools = this;
            m.Fall = fall;
            meteors.Add(g);
            VrLog.Info("god tool: meteor at " + at.ToString("F1") + " from " + start.ToString("F1") + (rockMesh != null ? " (" + rockMesh.name + ")" : " (sphere)"));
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

        /// <summary>A meteor hit something: Besiege's god explosion there, and fire round it.</summary>
        internal void Landed(GameObject meteor, Vector3 at)
        {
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
            Object.Destroy(meteor, 6f);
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

        /// <summary>The beam onto the point; false when nothing is under it.</summary>
        bool Sun(Vector3 at)
        {
            // Straight down from the sky: what it falls on first, which may be above the point.
            Vector3 top = at + Vector3.up * SunHeight;
            RaycastHit hit;
            if (Physics.Raycast(top, Vector3.down, out hit, SunHeight * 1.5f, AimMask, QueryTriggerInteraction.Ignore))
                at = hit.point;
            if (beam == null) MakeBeam();
            if (!beam.activeSelf) beam.SetActive(true);
            float length = top.y - at.y;
            beam.transform.position = (top + at) * 0.5f;
            beam.transform.rotation = Quaternion.identity;
            beam.transform.localScale = new Vector3(1f, length * 0.5f, 1f);
            beamLight.transform.position = at + Vector3.up * 0.6f;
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
                if (bats[h] == null) MakeBat(h, scale);
                bool on = handOk[h];
                if (bats[h].activeSelf != on) bats[h].SetActive(on);
                if (!on) continue;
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
                VrLog.Info("god tool: wind on " + pushed.Count + " bodies (" + touched + " colliders) from " + origin.ToString("F1") + " along " + dir.ToString("F2") + ", scale " + scale.ToString("F2"));
            }
        }
        float nextLog;
        int touched;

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
            pushed.Clear();
            if (beam != null) Object.Destroy(beam);
            beam = null;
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
            wasFiring = false;
        }
    }

    /// <summary>A falling meteor: on its first hit it hands over to VrGodTools.Landed.</summary>
    public class VrMeteor : MonoBehaviour
    {
        internal VrGodTools Tools;
        internal float Fall;   // its own gravity, world units a second squared, until it lands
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

        void Update()
        {
            if (!landed && Time.time - born > 15f) Destroy(gameObject);
        }

        void OnCollisionEnter(Collision c)
        {
            if (landed || Tools == null) return;
            landed = true;
            if (body != null) body.useGravity = true;
            Vector3 at = c.contacts.Length > 0 ? c.contacts[0].point : transform.position;
            Tools.Landed(gameObject, at);
        }
    }
}
