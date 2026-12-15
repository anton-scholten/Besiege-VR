using System.Collections.Generic;
using System.IO;
using Selectors;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// What the value ruler (VrValueDrag) stops at for each number field, from three files in the
    /// mod's `Rulers` folder: `blocks.txt` (a block's fields in the block mapper), `level-objects.txt`
    /// (a level object's fields under the level editor's modify tool) and `fields.txt` (every other
    /// number box: the tools' steps, the level editor's transform and grid, level settings). A file
    /// of the same name in the config folder is read after the mod's and wins where both have a line.
    ///
    /// A line is `<object> / <field>: <marks> [| <min> <max>]` (fields.txt: `<path part>: ...`):
    /// the object as the mapper's title has it or `*`, the field's title or key, the marks the value
    /// stops at in rising order (the ruler shows them evenly spaced and the value catches on one it
    /// comes near), and optionally the range the drag keeps to. `#` starts a comment.
    /// </summary>
    public static class VrRulers
    {
        public class Rule
        {
            public string Object = "*", Field = "";
            public float[] Marks;
            public float Min = float.NegativeInfinity, Max = float.PositiveInfinity;
        }

        static readonly List<Rule> blocks = new List<Rule>();
        static readonly List<Rule> objects = new List<Rule>();
        static readonly List<Rule> fields = new List<Rule>();
        static bool loaded;
        static float loadedAt;

        public static string Folder
        {
            get { return Path.Combine(Path.Combine(Path.GetDirectoryName(Application.dataPath), "BesiegeVR"), "Rulers"); }
        }

        static void Load()
        {
            // Read again when a drag starts at least 5 s after the last read: editing a file while
            // the game runs takes effect at the next drag.
            if (loaded && Time.realtimeSinceStartup - loadedAt < 5f) return;
            loaded = true;
            loadedAt = Time.realtimeSinceStartup;
            Read("blocks.txt", blocks, true);
            Read("level-objects.txt", objects, true);
            Read("fields.txt", fields, false);
        }

        static void Read(string name, List<Rule> into, bool withObject)
        {
            into.Clear();
            ReadFile(Path.Combine(Folder, name), into, withObject);
            List<Rule> own = new List<Rule>();
            ReadFile(VrPaths.Config(name), own, withObject);
            into.InsertRange(0, own);   // the player's lines first: the first that matches wins
        }

        static void ReadFile(string file, List<Rule> into, bool withObject)
        {
            if (!File.Exists(file)) return;
            string[] lines;
            try { lines = File.ReadAllLines(file); }
            catch (System.Exception e) { VrLog.Warn("rulers: " + file + ": " + e.Message); return; }
            for (int n = 0; n < lines.Length; n++)
            {
                string line = lines[n];
                int hash = line.IndexOf('#');
                if (hash >= 0) line = line.Substring(0, hash);
                line = line.Trim();
                if (line.Length == 0) continue;
                int colon = line.LastIndexOf(':');
                if (colon <= 0) { VrLog.Warn("rulers: " + file + " line " + (n + 1) + ": no ':'"); continue; }
                Rule r = new Rule();
                string head = line.Substring(0, colon).Trim();
                if (withObject)
                {
                    int slash = head.IndexOf('/');
                    if (slash < 0) { r.Field = head; }
                    else
                    {
                        r.Object = head.Substring(0, slash).Trim();
                        r.Field = head.Substring(slash + 1).Trim();
                    }
                }
                else r.Field = head;
                string body = line.Substring(colon + 1);
                int bar = body.IndexOf('|');
                if (bar >= 0)
                {
                    string[] range = body.Substring(bar + 1).Split(new char[] { ' ', ',', '\t' }, System.StringSplitOptions.RemoveEmptyEntries);
                    if (range.Length >= 1) r.Min = Parse(range[0], r.Min);
                    if (range.Length >= 2) r.Max = Parse(range[1], r.Max);
                    body = body.Substring(0, bar);
                }
                List<float> marks = new List<float>();
                foreach (string s in body.Split(new char[] { ' ', ',', '\t' }, System.StringSplitOptions.RemoveEmptyEntries))
                {
                    float v = Parse(s, float.NaN);
                    if (!float.IsNaN(v) && (marks.Count == 0 || v > marks[marks.Count - 1])) marks.Add(v);
                }
                if (marks.Count < 2) { VrLog.Warn("rulers: " + file + " line " + (n + 1) + ": fewer than two rising marks"); continue; }
                r.Marks = marks.ToArray();
                into.Add(r);
            }
        }

        static float Parse(string s, float fallback)
        {
            float v;
            return float.TryParse(s.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        /// <summary>
        /// The rule for a value box, or null (then the ruler takes the box's own range, or round
        /// numbers). `where`: which file and names it was looked up by, for the log.
        /// </summary>
        public static Rule For(ValueHolder h, out string where)
        {
            Load();
            BlockMapper mapper = BlockMapper.IsOpen ? BlockMapper.CurrentInstance : null;
            bool inMapper = mapper != null && h.transform.IsChildOf(mapper.transform);
            Selector selector = h.GetComponentInParent<Selector>();
            if (selector == null && inMapper) selector = SelectorHolding(mapper, h);
            MapperType type = selector != null ? selector.MapperType : null;
            string field = type != null ? type.DisplayName : FieldName(h.transform);
            string key = type != null ? type.Key : "";
            if (inMapper && mapper.Block != null)
            {
                string obj = Clean(mapper.Block.name);
                where = "blocks.txt: " + obj + " / " + field + (key.Length > 0 ? " (key " + key + ")" : "");
                return Match(blocks, obj, field, key);
            }
            if (inMapper && mapper.Entity != null)
            {
                string obj = Clean(mapper.Entity.name);
                where = "level-objects.txt: " + obj + " / " + field + (key.Length > 0 ? " (key " + key + ")" : "");
                return Match(objects, obj, field, key);
            }
            string path = PathOf(h.transform);
            where = "fields.txt: " + path;
            string lower = path.ToLowerInvariant();
            for (int i = 0; i < fields.Count; i++)
                if (lower.Contains(fields[i].Field.ToLowerInvariant())) return fields[i];
            return null;
        }

        // The mapper's selector whose box this is. A slider's box is no child of its selector
        // (`Container<MSlider> #1/ValueHolder`); the selector keeps it in a private field
        // (SliderSelector.valueHolder), found by type. Searched only when a drag starts.
        static readonly Dictionary<System.Type, List<System.Reflection.FieldInfo>> holderFields = new Dictionary<System.Type, List<System.Reflection.FieldInfo>>();
        static Selector SelectorHolding(BlockMapper mapper, ValueHolder h)
        {
            foreach (Selector s in mapper.GetComponentsInChildren<Selector>(true))
            {
                System.Type t = s.GetType();
                List<System.Reflection.FieldInfo> fields;
                if (!holderFields.TryGetValue(t, out fields))
                {
                    fields = new List<System.Reflection.FieldInfo>();
                    for (System.Type u = t; u != null && u != typeof(MonoBehaviour); u = u.BaseType)
                        foreach (System.Reflection.FieldInfo f in u.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                                                                               | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                            if (typeof(ValueHolder).IsAssignableFrom(f.FieldType)) fields.Add(f);
                    holderFields[t] = fields;
                }
                for (int i = 0; i < fields.Count; i++)
                    if ((object)fields[i].GetValue(s) == (object)h) return s;
            }
            return null;
        }

        static Rule Match(List<Rule> rules, string obj, string field, string key)
        {
            Rule any = null;
            for (int i = 0; i < rules.Count; i++)
            {
                Rule r = rules[i];
                bool fieldOk = Same(r.Field, field) || (key.Length > 0 && Same(r.Field, key));
                if (!fieldOk) continue;
                if (Same(r.Object, obj)) return r;
                if (r.Object == "*" && any == null) any = r;
            }
            return any;
        }

        static bool Same(string a, string b)
        {
            return string.Equals(a.Trim(), b.Trim(), System.StringComparison.OrdinalIgnoreCase);
        }

        static string Clean(string name)
        {
            int clone = name.IndexOf("(Clone)");
            return (clone >= 0 ? name.Substring(0, clone) : name).Trim();
        }

        // A box outside any mapper field: its own name and its parent's ("X", "Rotation/X").
        static string FieldName(Transform t)
        {
            return t.parent != null ? t.parent.name + "/" + t.name : t.name;
        }

        static string PathOf(Transform t)
        {
            string p = t.name;
            for (Transform q = t.parent; q != null; q = q.parent) p = q.name + "/" + p;
            return p;
        }

        /// <summary>
        /// BESIEGEVR_DUMP_FIELDS: every block's and level object's number fields as Besiege has
        /// them on its prefabs (title, key, kind, range, default), to write the rulers' files from.
        /// </summary>
        public static void Dump()
        {
            // A block prefab's fields are made when it is placed: each is placed once, far above
            // the machine, read and removed again.
            int count = 0;
            Machine machine = Machine.Active();
            if (machine != null)
            {
                List<int> ids = new List<int>(PrefabMaster.BlockPrefabs.Keys);
                Vector3 far = machine.BuildingMachine.position + Vector3.up * 400f;
                for (int i = 0; i < ids.Count; i++)
                {
                    BlockBehaviour b;
                    try
                    {
                        if (!machine.AddBlock(far + Vector3.right * (4f * i), Quaternion.identity, (BlockType)ids[i], false, out b) || b == null) continue;
                    }
                    catch (System.Exception e) { VrLog.Info("fields dump: block " + ids[i] + ": " + e.Message); continue; }
                    count += DumpHolder("block " + Clean(b.name), b);
                    machine.RemoveBlock(b);
                }
            }
            // Level objects, in the level editor: each added once, read and left for the test's end.
            if (LevelEditor.Instance != null)
            {
                List<int> ids = new List<int>();
                // Through the non-generic interface: a foreach over Dictionary.Values stops Besiege's compiler.
                foreach (object pair in (System.Collections.IEnumerable)PrefabMaster.LevelPrefabs)
                {
                    object inner = pair.GetType().GetProperty("Value").GetValue(pair, null);
                    if (inner == null) continue;
                    System.Reflection.PropertyInfo values = inner.GetType().GetProperty("Values");
                    System.Collections.IEnumerable list = values != null ? values.GetValue(inner, null) as System.Collections.IEnumerable : null;
                    if (list == null) continue;
                    foreach (object o in list)
                    {
                        LevelPrefab lp = o as LevelPrefab;
                        if (lp != null && !ids.Contains(lp.ID)) ids.Add(lp.ID);
                    }
                }
                Vector3 far = (machine != null ? machine.BuildingMachine.position : Vector3.zero) + Vector3.up * 600f;
                for (int i = 0; i < ids.Count; i++)
                {
                    try { LevelEditor.Instance.AddEntity(ids[i], far + Vector3.right * (8f * i), Quaternion.identity, Vector3.one, false); }
                    catch (System.Exception e) { VrLog.Info("fields dump: object " + ids[i] + ": " + e.Message); }
                }
                HashSet<string> seen = new HashSet<string>();
                foreach (GenericEntity g in Object.FindObjectsOfType<GenericEntity>())
                    if (seen.Add(Clean(g.name))) count += DumpHolder("object " + Clean(g.name), g);
                VrLog.Info("fields dump: " + ids.Count + " level objects added");
            }
            VrLog.Info("fields dump: " + count + " number fields");
        }

        static int DumpHolder(string what, SaveableDataHolder holder)
        {
            List<MapperType> types;
            try { types = holder.MapperTypes; }
            catch (System.Exception) { return 0; }
            if (types == null) return 0;
            int count = 0;
            for (int i = 0; i < types.Count; i++)
            {
                MapperType m = types[i];
                MSlider s = m as MSlider;
                MValue v = m as MValue;
                if (s != null)
                    VrLog.Info("field " + what + " / " + m.DisplayName + " (key " + m.Key + "): slider " + s.Min + ".." + s.Max + " = " + s.Value
                               + (s.Unclamped ? " unclamped" : ""));
                else if (v != null)
                    VrLog.Info("field " + what + " / " + m.DisplayName + " (key " + m.Key + "): value " + v.Min + ".." + v.Max + " = " + v.Value);
                else continue;
                count++;
            }
            return count;
        }
    }
}
