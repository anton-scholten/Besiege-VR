using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace BesiegeVR
{
    /// <summary>
    /// A "VR MOD" tab in Besiege's options window, right of CONTROLS. MainOptionsMenu builds its
    /// pages from data (OptionsCategory lists of Bool, Enum and Value options) and draws them with
    /// its own widgets, so the mod's settings get Besiege's sliders and arrows for free: the tab
    /// button is a copy of CONTROLS, and a fifth entry is added to the menu's private tab list.
    /// Options marked `mod` show their plain name instead of a translation.
    /// </summary>
    public class VrOptionsTab : MonoBehaviour
    {
        const string TabName = "BesiegeVR Tab";
        const int VrTab = 4;   // after General, Graphics, Sound, Controls

        static MainOptionsMenu extended;
        static FieldInfo tabDataField, initializedField, currentTabField;
        static MethodInfo openMenu;
        static bool dirty;
        static float savedAt;

        /// <summary>Every frame: adds the tab to an options window that has not got it yet.</summary>
        void Update()
        {
            if (dirty && Time.unscaledTime > savedAt + 0.5f)
            {
                dirty = false;
                VrSettings.Save();
            }
            if (!MainOptionsMenu.HasInstance) return;
            MainOptionsMenu menu = MainOptionsMenu.CurrentInstance;
            if (menu != null && menu == extended && menu.gameObject.activeInHierarchy)
            {
                StyleReset(menu);
                TestReset();
            }
            if (menu == null || menu == extended) return;
            extended = menu;
            try
            {
                Extend(menu);
            }
            catch (Exception e)
            {
                VrLog.Info("options: no VR tab (" + e.GetType().Name + ": " + e.Message + ")");
            }
        }

        static void Extend(MainOptionsMenu menu)
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            Type type = typeof(MainOptionsMenu);
            if (tabDataField == null)
            {
                tabDataField = type.GetField("tabData", any);
                initializedField = type.GetField("initialized", any);
                currentTabField = type.GetField("currentTab", any);
                openMenu = type.GetMethod("OpenMenu", any);
            }
            if (tabDataField == null || currentTabField == null || openMenu == null) throw new Exception("MainOptionsMenu changed");
            if (initializedField != null && !(bool)initializedField.GetValue(menu))
            {
                extended = null;   // try again once it has built its tabs
                return;
            }
            UIButton[] tabs = menu.tabs;
            Array data = (Array)tabDataField.GetValue(menu);
            if (tabs == null || tabs.Length != VrTab || data == null || data.Length != VrTab) return;

            // The tab: CONTROLS copied one step further right, its translation taken off before it wakes.
            UIButton controls = tabs[VrTab - 1];
            GameObject source = controls.gameObject;
            bool was = source.activeSelf;
            source.SetActive(false);
            GameObject copy = (GameObject)UnityEngine.Object.Instantiate(source, source.transform.parent);
            source.SetActive(was);
            copy.name = TabName;
            foreach (MonoBehaviour b in copy.GetComponents<MonoBehaviour>())
                if (b != null && b.GetType().FullName.Contains("Localisation")) UnityEngine.Object.DestroyImmediate(b);
            Vector3 step = controls.transform.localPosition - tabs[VrTab - 2].transform.localPosition;
            copy.transform.localPosition = controls.transform.localPosition + step;
            TextMesh text = copy.GetComponent<TextMesh>();
            if (text != null) text.text = "VR MOD";
            copy.SetActive(was);
            UIButton button = copy.GetComponent<UIButton>();
            StretchSeparator(controls.transform.parent, copy);

            // Its page, as a fifth entry of the menu's tab list.
            Type entryType = tabDataField.FieldType.GetElementType();
            object entry = Activator.CreateInstance(entryType, true);
            entryType.GetField("button", any).SetValue(entry, button);
            entryType.GetField("text", any).SetValue(entry, text);
            entryType.GetField("categories", any).SetValue(entry, Categories());
            Array longer = Array.CreateInstance(entryType, VrTab + 1);
            Array.Copy(data, longer, VrTab);
            longer.SetValue(entry, VrTab);
            tabDataField.SetValue(menu, longer);
            UIButton[] moreTabs = new UIButton[VrTab + 1];
            Array.Copy(tabs, moreTabs, VrTab);
            moreTabs[VrTab] = button;
            menu.tabs = moreTabs;

            object vrTab = Enum.ToObject(currentTabField.FieldType, VrTab);
            button.Click += () =>
            {
                resetDone = false;
                if ((int)currentTabField.GetValue(menu) != VrTab) openMenu.Invoke(menu, new object[] { vrTab });
            };
            VrLog.Info("options: VR MOD tab added");
        }

        // The line under the tabs ("MenuSeparator", beside them) ends under CONTROLS: stretched,
        // keeping its left end, to as far past the new tab's end as it reached past CONTROLS.
        static void StretchSeparator(Transform tabsParent, GameObject tab)
        {
            Transform line = tabsParent != null ? tabsParent.Find("MenuSeparator") : null;
            Renderer lr = line != null ? line.GetComponent<Renderer>() : null;
            Renderer tr = tab.GetComponent<Renderer>();
            if (lr == null || tr == null) return;
            Bounds lb = lr.bounds, tb = tr.bounds;
            float newRight = tb.max.x + tb.size.y * 0.5f;
            if (newRight <= lb.max.x) return;
            float factor = (newRight - lb.min.x) / Mathf.Max(0.0001f, lb.size.x);
            Vector3 s = line.localScale;
            line.localScale = new Vector3(s.x * factor, s.y, s.z);
            // Keep the left end where it was (whatever the mesh's pivot).
            float leftNow = lr.bounds.min.x;
            line.position += new Vector3(lb.min.x - leftNow, 0f, 0f);
        }

        static void Changed()
        {
            dirty = true;
            savedAt = Time.unscaledTime;
        }

        static MainOptionsMenu.OptionsCategory.BoolOption Toggle(string name, Func<bool> get, Action<bool> set, bool byDefault)
        {
            MainOptionsMenu.OptionsCategory.BoolOption o = new MainOptionsMenu.OptionsCategory.BoolOption();
            o.mod = true;
            o.name = name;
            o.getFunc = () => get() ? 1 : 0;
            o.setFunc = x =>
            {
                set(x == 1);
                Changed();
            };
            o.getDefault = () => byDefault ? 1 : 0;
            return o;
        }

        static bool resetDone;
        const string ResetText = "Click to reset", DoneText = "Done";
        static ActionOption resetOption;
        static EnumNormalWidget resetWidget;
        static string resetShown;
        static float nextSearch;
        static FieldInfo widgetOption, widgetText, widgetPrev, widgetNext;
        static MethodInfo setDynamicText;

        // The reset option's widget: no arrows, and its text as written (the widget puts options in
        // capitals). Besiege pools its option widgets and hands them to other rows as the page is
        // rebuilt, so the one holding the option is checked every frame: a widget that no longer
        // holds it gets its arrows back, and the new holder loses them. Looked for in the options
        // window only, at most four times a second, while none holds it.
        static void StyleReset(MainOptionsMenu menu)
        {
            if (resetOption == null) return;
            const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            if (widgetOption == null)
            {
                Type w = typeof(EnumNormalWidget);
                widgetOption = w.GetField("enumOption", any);
                widgetText = w.GetField("optionText", any);
                widgetPrev = w.GetField("prevBtn", any);
                widgetNext = w.GetField("nextBtn", any);
                widgetClick = w.GetMethod("OnClicked", any);
            }
            if (widgetOption == null || widgetText == null) return;
            if (resetWidget != null && (!resetWidget.gameObject.activeInHierarchy || widgetOption.GetValue(resetWidget) != resetOption))
            {
                Arrows(resetWidget, true);
                resetWidget = null;
            }
            if (resetWidget == null)
            {
                if (Time.unscaledTime < nextSearch) return;
                nextSearch = Time.unscaledTime + 0.25f;
                menu.GetComponentsInChildren<EnumNormalWidget>(false, widgets);
                foreach (EnumNormalWidget w in widgets)
                    if (widgetOption.GetValue(w) == resetOption)
                    {
                        resetWidget = w;
                        break;
                    }
                if (resetWidget == null) return;
                resetShown = null;
            }
            // Every frame: anything that switched them back on is undone at once.
            Arrows(resetWidget, false);
            string want = resetDone ? DoneText : ResetText;
            if (want == resetShown) return;
            resetShown = want;
            // DynamicText lives in an assembly the mod does not reference: through reflection.
            if (setDynamicText == null) setDynamicText = typeof(ReferenceMaster).GetMethod("SetDynamicText", BindingFlags.Public | BindingFlags.Static);
            if (setDynamicText != null) setDynamicText.Invoke(null, new object[] { widgetText.GetValue(resetWidget), want });
        }
        static readonly List<EnumNormalWidget> widgets = new List<EnumNormalWidget>();
        static MethodInfo widgetClick;

        static void Arrows(EnumNormalWidget w, bool on)
        {
            if (w == null) return;
            UIButton prev = widgetPrev != null ? widgetPrev.GetValue(w) as UIButton : null;
            UIButton next = widgetNext != null ? widgetNext.GetValue(w) as UIButton : null;
            if (prev != null && prev.gameObject.activeSelf != on) prev.gameObject.SetActive(on);
            if (next != null && next.gameObject.activeSelf != on) next.gameObject.SetActive(on);
        }

        // BESIEGEVR_TEST_RESET=<seconds>: that long after the reset option's widget is found, clicks
        // it as the mouse would (its label), for a screenshot of "Done".
        static float testResetAt = -1f;
        static void TestReset()
        {
            if (resetWidget == null || widgetClick == null) return;
            string v = System.Environment.GetEnvironmentVariable("BESIEGEVR_TEST_RESET");
            if (string.IsNullOrEmpty(v)) return;
            if (testResetAt < 0f) testResetAt = Time.unscaledTime + VrSettings.Parse(v, 3f);
            if (testResetAt == 0f || Time.unscaledTime < testResetAt) return;
            testResetAt = 0f;
            VrLog.Info("test: clicking \"" + ResetText + "\"");
            widgetClick.Invoke(resetWidget, null);
        }

        class ActionOption : MainOptionsMenu.OptionsCategory.StringEnumOption
        {
            public override bool ShowReset()
            {
                return false;
            }
        }

        static List<MainOptionsMenu.OptionsCategory> Categories()
        {
            List<MainOptionsMenu.OptionsCategory.MenuOption> options = new List<MainOptionsMenu.OptionsCategory.MenuOption>();

            MainOptionsMenu.OptionsCategory.ValueOption opacity = new MainOptionsMenu.OptionsCategory.ValueOption();
            opacity.mod = true;
            opacity.name = "Menu background opacity";
            opacity.Min = 0f;
            opacity.Max = 100f;
            opacity.getFunc = () => Mathf.Round(VrSettings.MenuOpacity * 100f);
            opacity.setFunc = x =>
            {
                VrSettings.MenuOpacity = Mathf.Clamp01(x / 100f);
                Changed();
            };
            opacity.getDefault = () => 72f;
            opacity.getIncrement = () => 5f;
            options.Add(opacity);

            // The eyes' size against the headset's recommended one (eyeScale): lower for frame rate.
            MainOptionsMenu.OptionsCategory.ValueOption resolution = new MainOptionsMenu.OptionsCategory.ValueOption();
            resolution.mod = true;
            resolution.name = "Render resolution %";
            resolution.Min = 30f;
            resolution.Max = 100f;
            resolution.getFunc = () => Mathf.Round(VrSettings.EyeScale * 100f);
            resolution.setFunc = x =>
            {
                VrSettings.EyeScale = Mathf.Clamp(x / 100f, 0.3f, 1f);
                Changed();
            };
            resolution.getDefault = () => 100f;
            resolution.getIncrement = () => 5f;
            options.Add(resolution);

            // The fanned toolbars' arc radius (fanRadius): larger is flatter.
            MainOptionsMenu.OptionsCategory.ValueOption fan = new MainOptionsMenu.OptionsCategory.ValueOption();
            fan.mod = true;
            fan.name = "Toolbar arc radius %";
            fan.Min = 50f;
            fan.Max = 300f;
            fan.getFunc = () => Mathf.Round(VrSettings.FanRadius * 100f);
            fan.setFunc = x =>
            {
                VrSettings.FanRadius = Mathf.Clamp(x / 100f, 0.5f, 3f);
                Changed();
            };
            fan.getDefault = () => 100f;
            fan.getIncrement = () => 10f;
            options.Add(fan);

            // 0 switches the controllers' vibrations off (VrHaptics).
            MainOptionsMenu.OptionsCategory.ValueOption vibration = new MainOptionsMenu.OptionsCategory.ValueOption();
            vibration.mod = true;
            vibration.name = "Controller vibration %";
            vibration.Min = 0f;
            vibration.Max = 100f;
            vibration.getFunc = () => Mathf.Round(VrSettings.Vibration * 100f);
            vibration.setFunc = x =>
            {
                VrSettings.Vibration = Mathf.Clamp01(x / 100f);
                Changed();
            };
            vibration.getDefault = () => 100f;
            vibration.getIncrement = () => 10f;
            options.Add(vibration);

            MainOptionsMenu.OptionsCategory.StringEnumOption rate = new MainOptionsMenu.OptionsCategory.StringEnumOption();
            string[] rates = { "auto", "full", "half", "off" };
            rate.mod = true;
            rate.name = "Frame rate";
            rate.options = new[] { "HEADSET (AUTO)", "HEADSET", "HALF HEADSET", "GAME'S OWN" };
            rate.optionLocIDs = new int[rates.Length];   // only its length is read for a string option
            rate.getFunc = () => Math.Max(0, Array.IndexOf(rates, VrSettings.FrameRate));
            rate.setFunc = x =>
            {
                VrSettings.FrameRate = rates[Mathf.Clamp(x, 0, rates.Length - 1)];
                Changed();
            };
            rate.getDefault = () => 0;
            options.Add(rate);

            options.Add(Toggle("Left-handed controls", () => VrSettings.LeftHanded, v => VrSettings.LeftHanded = v, false));
            options.Add(Toggle("Show bindings on controllers", () => VrSettings.ShowBindings, v => VrSettings.ShowBindings = v, true));
            options.Add(Toggle("Analogue machine keys", () => VrSettings.AnalogInput, v => VrSettings.AnalogInput = v, true));
            options.Add(Toggle("Blur behind menus", () => VrSettings.MenuBlur, v => VrSettings.MenuBlur = v, true));
            options.Add(Toggle("3D block previews", () => VrSettings.Preview3D, v => VrSettings.Preview3D = v, true));
            options.Add(Toggle("Draw controllers", () => VrSettings.DrawControllers, v => VrSettings.DrawControllers = v, true));
            options.Add(Toggle("Check for updates", () => VrSettings.CheckUpdates, v => VrSettings.CheckUpdates = v, true));

            // A button: "Click to reset", which reads "Done" once clicked (StyleReset takes its
            // arrows away and its capitals off). Every click resets. No reset arrow of its own, and
            // the page's own "reset all" leaves it alone.
            ActionOption reset = new ActionOption();
            reset.mod = true;
            reset.name = "Menu window positions";
            reset.options = new[] { ResetText, DoneText };
            reset.optionLocIDs = new int[2];
            resetDone = false;
            reset.getFunc = () => resetDone ? 1 : 0;
            reset.setFunc = x =>
            {
                VrRig.ResetPanes();
                VrLog.Info("options: menu window positions reset to their defaults");
                resetDone = true;
            };
            reset.getDefault = () => 0;
            options.Add(reset);
            resetOption = reset;

            MainOptionsMenu.OptionsCategory cat = new MainOptionsMenu.OptionsCategory();
            cat.NameLocID = -1;
            cat.options = options;
            List<MainOptionsMenu.OptionsCategory> list = new List<MainOptionsMenu.OptionsCategory>();
            list.Add(cat);
            return list;
        }
    }
}
