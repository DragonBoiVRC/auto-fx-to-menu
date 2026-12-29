using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.ScriptableObjects;
using Control = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control;

// Tools > Auto FX To Menu
// Scans an FX controller for "Category/Item" float parameters and builds the
// VRC Expression Parameters + Menus (paged at 8 controls per menu).
public class AutoFXToMenu : EditorWindow
{
    const int MaxControls = 8;

    enum Kind { Bool, Int, Float }

    class Entry
    {
        public string param;     // full FX parameter name, e.g. "Tops/Hoodie"
        public string category;  // editable
        public string label;     // shown in the menu
        public bool include = true;
        public Kind kind;
        public bool isInt => kind == Kind.Int;
        public int values = 2;   // Int only: number of states (0..values-1)
    }

    AnimatorController fx;
    DefaultAsset togglesFolder; // <Category>/<Item>On.anim + <Item>Off.anim, as MACS makes them
    DefaultAsset swapsFolder;   // <Category>/<Item>1.anim, <Item>2.anim ... (Int: value N = clip N)
    DefaultAsset hueFolder;     // <Category>/<Item>.anim, one clip sweeping the hue over time (Float 0-1)
    bool makeIcons;
    GameObject avatar; // needed when makeIcons is on
    GameObject iconRoot; // throwaway clone of avatar the icons are shot from
    VRCExpressionsMenu mainMenu;
    VRCExpressionParameters vrcParams;
    List<Entry> entries = new List<Entry>();
    Vector2 scroll;

    bool showHelp = true;
    int[] clipCounts = new int[3]; // toggles, swaps, hue; -1 = no folder set
    void OnProjectChange() => RefreshCounts();
    void OnEnable() => RefreshCounts();
    void RefreshCounts()
    {
        clipCounts = new[] { togglesFolder, swapsFolder, hueFolder }.Select(f => f == null ? -1 : ClipPaths(f).Count()).ToArray();
        Repaint();
    }

    const string Expects =
        "1. Put your FX controller in 'FX Controller', and your Main Menu / Parameters assets lower down.\n" +
        "2. The FX controller needs a top-level state holding a Direct blend tree named 'Main'.\n" +
        "3. Organise animation clips in folders, one subfolder per menu category:\n" +
        "     Toggles:  <Folder>/<Category>/<Item>On.anim  +  <Item>Off.anim\n" +
        "     Swaps:    <Folder>/<Category>/<Item>1.anim, <Item>2.anim ...  (2 or more, numbered)\n" +
        "     Hue:      <Folder>/<Category>/<Item>.anim  (one clip sweeping the hue)\n" +
        "   Clips must be standalone .anim files.\n" +
        "4. Fill in the folders you use (leave the others empty), press 'Sync Clips To FX', review the list, then 'Generate'.\n" +
        "Anything skipped is explained as a yellow warning in the Console.";

    void FolderStatus(int i, string what)
    {
        if (clipCounts.Length != 3 || clipCounts[i] < 0) return;
        if (clipCounts[i] == 0) EditorGUILayout.HelpBox($"No clips found in this folder. {what}", MessageType.Warning);
        else EditorGUILayout.LabelField($"   {clipCounts[i]} clips found", EditorStyles.miniLabel);
    }

    [MenuItem("Tools/Auto FX To Menu")]
    static void Open() => GetWindow<AutoFXToMenu>("Auto FX To Menu");

    // Entry points for other tools (no window, no review step: everything found is included).
    public static void SyncFolders(AnimatorController fx, string togglesFolder)
    {
        var w = CreateInstance<AutoFXToMenu>();
        try { w.fx = fx; w.togglesFolder = AssetDatabase.LoadAssetAtPath<DefaultAsset>(togglesFolder); w.Sync(); }
        finally { DestroyImmediate(w); }
    }

    public static void GenerateMenus(AnimatorController fx, VRCExpressionsMenu menu, VRCExpressionParameters parameters)
    {
        var w = CreateInstance<AutoFXToMenu>();
        try { w.fx = fx; w.mainMenu = menu; w.vrcParams = parameters; w.Scan(); w.Generate(); }
        finally { DestroyImmediate(w); }
    }

    void OnGUI()
    {
        showHelp = EditorGUILayout.Foldout(showHelp, "What this tool expects", true);
        if (showHelp) EditorGUILayout.HelpBox(Expects, MessageType.Info);

        fx = (AnimatorController)EditorGUILayout.ObjectField("FX Controller", fx, typeof(AnimatorController), false);
        mainMenu = (VRCExpressionsMenu)EditorGUILayout.ObjectField("Main Menu", mainMenu, typeof(VRCExpressionsMenu), false);
        vrcParams = (VRCExpressionParameters)EditorGUILayout.ObjectField("Parameters", vrcParams, typeof(VRCExpressionParameters), false);

        makeIcons = EditorGUILayout.Toggle(new GUIContent("Generate icons", "Photograph an icon for each Bool toggle from its animation clip."), makeIcons);
        if (makeIcons)
            avatar = (GameObject)EditorGUILayout.ObjectField("Avatar (scene object)", avatar, typeof(GameObject), true);

        togglesFolder = (DefaultAsset)EditorGUILayout.ObjectField(new GUIContent("Toggles Folder", "Root folder of <Category>/<Item>On.anim + Off.anim pairs."), togglesFolder, typeof(DefaultAsset), false);
        swapsFolder = (DefaultAsset)EditorGUILayout.ObjectField(new GUIContent("Texture Swaps Folder", "Root folder of <Category>/<Item>1.anim, <Item>2.anim ... clips."), swapsFolder, typeof(DefaultAsset), false);
        hueFolder = (DefaultAsset)EditorGUILayout.ObjectField(new GUIContent("Hue Shifts Folder", "Root folder of <Category>/<Item>.anim, one clip per item that sweeps the hue over its length."), hueFolder, typeof(DefaultAsset), false);
        if (GUI.changed) RefreshCounts();
        FolderStatus(0, "Expected <Category>/<Item>On.anim and <Item>Off.anim.");
        FolderStatus(1, "Expected <Category>/<Item>1.anim, <Item>2.anim ...");
        FolderStatus(2, "Expected <Category>/<Item>.anim.");
        if (fx == null) EditorGUILayout.HelpBox("Assign the FX Controller to begin.", MessageType.None);
        using (new EditorGUI.DisabledScope(fx == null || (togglesFolder == null && swapsFolder == null && hueFolder == null)))
            if (GUILayout.Button("Sync Clips To FX (then scan)")) Sync();

        using (new EditorGUI.DisabledScope(fx == null))
            if (GUILayout.Button("Scan FX Layer")) Scan();

        if (entries.Count == 0) return;

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Review what the scan found (fix the category or type; set Float for sliders like Hue Shifts if it guessed wrong):", EditorStyles.boldLabel);
        scroll = EditorGUILayout.BeginScrollView(scroll);
        foreach (var e in entries)
        {
            EditorGUILayout.BeginHorizontal();
            e.include = EditorGUILayout.Toggle(e.include, GUILayout.Width(16));
            e.category = EditorGUILayout.TextField(e.category, GUILayout.Width(110));
            EditorGUILayout.LabelField(e.label, GUILayout.MinWidth(80));
            e.kind = (Kind)EditorGUILayout.Popup((int)e.kind, new[] { "Bool", "Int", "Float" }, GUILayout.Width(55));
            if (e.isInt) e.values = Mathf.Clamp(EditorGUILayout.IntField(e.values, GUILayout.Width(40)), 2, 255);
            EditorGUILayout.EndHorizontal();
        }
        EditorGUILayout.EndScrollView();

        int cost = entries.Where(e => e.include).Sum(e => e.kind == Kind.Bool ? 1 : 8);
        EditorGUILayout.HelpBox($"New parameter memory: {cost} bits (avatar limit is 256 total).", MessageType.Info);

        if (makeIcons && avatar == null)
            EditorGUILayout.HelpBox("Icons are on but no avatar is set, so no icons will be made.", MessageType.Warning);

        using (new EditorGUI.DisabledScope(mainMenu == null || vrcParams == null))
            if (GUILayout.Button("Generate Menus + Parameters")) Generate();
    }

    static IEnumerable<string> ClipPaths(DefaultAsset folder) => folder == null ? Enumerable.Empty<string>()
        : AssetDatabase.FindAssets("t:AnimationClip", new[] { AssetDatabase.GetAssetPath(folder) }).Select(AssetDatabase.GUIDToAssetPath);

    static string CategoryOf(string path) => Path.GetFileName(Path.GetDirectoryName(path));

    // Min/Max clips holding the sweep clip's first and last values, so a plain 0-1 tree can drive it
    // (Motion Time is per state, not per blend tree child).
    // shortcut: linear between the endpoints, a sweep that isn't linear loses its shape; upgrade by sampling more thresholds.
    (Motion, float)[] HueEnds(string param, AnimationClip sweep)
    {
        var ends = new[] { new AnimationClip { name = param + "_Min" }, new AnimationClip { name = param + "_Max" } };
        foreach (var b in AnimationUtility.GetCurveBindings(sweep))
        {
            var curve = AnimationUtility.GetEditorCurve(sweep, b);
            AnimationUtility.SetEditorCurve(ends[0], b, new AnimationCurve(new Keyframe(0, curve.Evaluate(0))));
            AnimationUtility.SetEditorCurve(ends[1], b, new AnimationCurve(new Keyframe(0, curve.Evaluate(sweep.length))));
        }
        foreach (var c in ends) AssetDatabase.AddObjectToAsset(c, fx);
        return new (Motion, float)[] { (ends[0], 0), (ends[1], 1) };
    }

    // Makes the "Main" Direct blend tree match the clip folders under Main > <Category>:
    // toggles (On/Off pairs) get a 1D tree Off 0 / On 1, texture swaps (<Item>N clips) a tree with clip N at N,
    // hue shifts a 0-1 tree. Each item gets a "Category/Item" float. Flat parameters from before are
    // renamed to Category/Item. Never deletes; safe to re-run.
    void Sync()
    {
        var items = new List<(string param, string old, Func<(Motion, float)[]> kids)>(); // old: name from before a layout fix, renamed in place
        foreach (var path in ClipPaths(togglesFolder))
        {
            if (!path.EndsWith("On.anim", StringComparison.OrdinalIgnoreCase))
            {
                if (!path.EndsWith("Off.anim", StringComparison.OrdinalIgnoreCase)) Debug.LogWarning($"[AutoFXToMenu] Toggles: {path} skipped, name must end in On.anim or Off.anim.");
                continue;
            }
            string offWanted = path.Substring(0, path.Length - "On.anim".Length) + "Off.anim";
            var offPath = ClipPaths(togglesFolder).FirstOrDefault(q => string.Equals(q, offWanted, StringComparison.OrdinalIgnoreCase));
            var off = offPath == null ? null : AssetDatabase.LoadAssetAtPath<AnimationClip>(offPath);
            if (off == null) { Debug.LogWarning($"[AutoFXToMenu] {path}: no matching Off clip, skipped."); continue; }
            string name = Path.GetFileNameWithoutExtension(path);
            var on = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            // Trim: MACS keeps a trailing space from the object name ("Dream Sleeves On")
            items.Add((CategoryOf(path) + "/" + name.Substring(0, name.Length - 2).Trim(), null, () => new (Motion, float)[] { (off, 0), (on, 1) }));
        }

        var swapClips = ClipPaths(swapsFolder)
            .Select(p => (path: p, m: Regex.Match(Path.GetFileNameWithoutExtension(p), @"^(.*?)\s*(\d+)$"))).ToList();
        foreach (var x in swapClips.Where(x => !x.m.Success))
            Debug.LogWarning($"[AutoFXToMenu] Texture Swaps: {x.path} skipped, name must end in a number (e.g. Hair1.anim).");
        var swaps = swapClips
            .Where(x => x.m.Success)
            .GroupBy(x => Path.GetFileName(AssetDatabase.GetAssetPath(swapsFolder)) + "/" + x.m.Groups[1].Value); // folder per item, so the root folder is the category
        foreach (var g in swaps)
        {
            if (g.Count() < 2) { Debug.LogWarning($"[AutoFXToMenu] {g.Key}: only one numbered clip, skipped."); continue; }
            items.Add((g.Key, CategoryOf(g.First().path) + "/" + g.First().m.Groups[1].Value, () => g.OrderBy(x => int.Parse(x.m.Groups[2].Value))
                .Select(x => ((Motion)AssetDatabase.LoadAssetAtPath<AnimationClip>(x.path), (float)int.Parse(x.m.Groups[2].Value))).ToArray()));
        }

        foreach (var path in ClipPaths(hueFolder))
        {
            string param = CategoryOf(path) + "/" + Path.GetFileNameWithoutExtension(path).Trim();
            items.Add((param, null, () => HueEnds(param, AssetDatabase.LoadAssetAtPath<AnimationClip>(path))));
        }

        if (items.Count == 0)
        {
            string Count(string label, DefaultAsset f) => $"{label}: {(f == null ? "no folder set" : ClipPaths(f).Count() + " clips in " + AssetDatabase.GetAssetPath(f))}";
            Debug.LogWarning($"[AutoFXToMenu] No usable clips found. {Count("Toggles", togglesFolder)}; {Count("Swaps", swapsFolder)}; {Count("Hue", hueFolder)}. " +
                "Expected <Folder>/<Category>/<Item>On.anim + <Item>Off.anim (toggles), <Item>1.anim, <Item>2.anim (swaps), <Item>.anim (hue). See skipped-file warnings above.");
            return;
        }

        BlendTree main = null;
        foreach (var layer in fx.layers)
            foreach (var s in layer.stateMachine.states)
                if (s.state.motion is BlendTree bt && bt.blendType == BlendTreeType.Direct && bt.name == "Main") main = bt;
        if (main == null) { EditorUtility.DisplayDialog("No Main tree", "Couldn't find a Direct blend tree named 'Main' on a top-level state of the FX controller.", "OK"); return; }

        // flat "Item" -> "Category/Item", only when the item name is unambiguous across categories
        var renames = new Dictionary<string, string>();
        var ps = fx.parameters;
        foreach (var p in ps.Where(p => !p.name.Contains("/")))
        {
            var m = items.Where(i => i.param.Substring(i.param.IndexOf('/') + 1) == p.name.Trim()).ToList();
            if (m.Count == 1 && !ps.Any(q => q.name == m[0].param)) { renames[p.name] = m[0].param; p.name = m[0].param; }
        }
        foreach (var i in items.Where(i => i.old != null && i.old != i.param && !ps.Any(q => q.name == i.param)))
            foreach (var p in ps.Where(p => p.name == i.old)) { renames[p.name] = i.param; p.name = i.param; }
        fx.parameters = ps;
        foreach (var (_, t) in Descend(main).ToList())
            if (t.blendParameter != null && renames.TryGetValue(t.blendParameter, out var to))
            { t.name = to; t.blendParameter = to; EditorUtility.SetDirty(t); }

        void EnsureParam(string name, float def)
        {
            if (!fx.parameters.Any(p => p.name == name))
                fx.AddParameter(new AnimatorControllerParameter { name = name, type = AnimatorControllerParameterType.Float, defaultFloat = def });
        }
        EnsureParam("Blend", 0);
        EnsureParam("Always 1", 1);

        int added = 0, moved = 0;
        foreach (var i in items)
        {
            EnsureParam(i.param, 0);
            string cat = i.param.Substring(0, i.param.IndexOf('/'));

            // Main > <Category> (Direct) > item trees
            var catTree = Descend(main).Where(x => x.parent == main && x.tree.blendType == BlendTreeType.Direct && x.tree.name == cat).Select(x => x.tree).FirstOrDefault();
            if (catTree == null)
            {
                catTree = new BlendTree { name = cat, blendType = BlendTreeType.Direct, hideFlags = HideFlags.HideInHierarchy };
                AssetDatabase.AddObjectToAsset(catTree, fx);
                AddDirect(main, catTree);
            }

            var (parent, tree) = Descend(main).FirstOrDefault(x => x.tree.blendType == BlendTreeType.Simple1D && x.tree.blendParameter == i.param);
            if (tree != null)
            {
                if (parent == catTree) continue;
                parent.children = parent.children.Where(c => c.motion != tree).ToArray(); // was loose under Main
                AddDirect(catTree, tree);
                moved++;
                continue;
            }

            tree = new BlendTree { name = i.param, blendType = BlendTreeType.Simple1D, blendParameter = i.param, blendParameterY = "Blend", useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy };
            foreach (var (motion, threshold) in i.kids()) tree.AddChild(motion, threshold);
            var kids = tree.children;
            for (int k = 0; k < kids.Length; k++) kids[k].directBlendParameter = "Blend";
            tree.children = kids;
            AssetDatabase.AddObjectToAsset(tree, fx);
            AddDirect(catTree, tree);
            added++;
        }

        foreach (var (_, t) in Descend(main).ToList()) EditorUtility.SetDirty(t);
        EditorUtility.SetDirty(main);
        EditorUtility.SetDirty(fx);
        AssetDatabase.SaveAssets();
        Debug.Log($"[AutoFXToMenu] Sync: {items.Count} items, {renames.Count} parameters renamed, {moved} trees moved into categories, {added} trees added.");
        Scan();
    }

    // every blend tree below p, with the tree that holds it
    static IEnumerable<(BlendTree parent, BlendTree tree)> Descend(BlendTree p)
    {
        foreach (var c in p.children)
            if (c.motion is BlendTree t)
            {
                yield return (p, t);
                foreach (var x in Descend(t)) yield return x;
            }
    }

    static void AddDirect(BlendTree parent, Motion m)
    {
        parent.AddChild(m);
        var k = parent.children;
        k[k.Length - 1].directBlendParameter = "Always 1";
        parent.children = k;
    }

    void Scan()
    {
        var treeCounts = new Dictionary<string, int>();
        foreach (var layer in fx.layers) CollectTrees(layer.stateMachine, treeCounts);

        entries = fx.parameters
            .Where(p => p.type == AnimatorControllerParameterType.Float && p.name.Contains("/"))
            .Select(p =>
            {
                int i = p.name.IndexOf('/');
                treeCounts.TryGetValue(p.name, out int n);
                // Int values run 1..N, so max threshold = N. A toggle tops out at 1; 2+ means a swap, not an on/off toggle
                return new Entry { param = p.name, category = p.name.Substring(0, i), label = p.name.Substring(i + 1), kind = p.name.IndexOf("Hue", StringComparison.OrdinalIgnoreCase) >= 0 ? Kind.Float : n >= 2 ? Kind.Int : Kind.Bool, values = Mathf.Max(n, 2) };
            }).ToList();
    }

    static void CollectTrees(AnimatorStateMachine sm, Dictionary<string, int> counts)
    {
        foreach (var s in sm.states) if (s.state.motion is BlendTree bt) CollectTree(bt, counts);
        foreach (var sub in sm.stateMachines) CollectTrees(sub.stateMachine, counts);
    }

    static void CollectTree(BlendTree bt, Dictionary<string, int> counts)
    {
        if (bt.blendType == BlendTreeType.Simple1D)
            counts[bt.blendParameter] = Mathf.Max(counts.TryGetValue(bt.blendParameter, out int c) ? c : 0,
                bt.children.Length == 0 ? 0 : Mathf.RoundToInt(bt.children.Max(ch => ch.threshold)));
        foreach (var ch in bt.children) if (ch.motion is BlendTree sub) CollectTree(sub, counts);
    }

    void Generate()
    {
        var chosen = entries.Where(e => e.include).ToList();
        string dir = Path.GetDirectoryName(AssetDatabase.GetAssetPath(mainMenu)) + "/Generated";
        if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder(Path.GetDirectoryName(dir), "Generated");

        // Parameters: add missing, fix type on existing
        var list = vrcParams.parameters.ToList();
        foreach (var e in chosen)
        {
            var type = e.kind == Kind.Float ? VRCExpressionParameters.ValueType.Float : e.isInt ? VRCExpressionParameters.ValueType.Int : VRCExpressionParameters.ValueType.Bool;
            int idx = list.FindIndex(p => p.name == e.param);
            if (idx >= 0) list[idx].valueType = type;
            else list.Add(new VRCExpressionParameters.Parameter { name = e.param, valueType = type, saved = true, networkSynced = true });
        }
        // "Category/Item" parameters the FX no longer has are leftovers of an earlier run and still cost memory
        list.RemoveAll(p => p.name.Contains("/") && !fx.parameters.Any(q => q.name == p.name));
        vrcParams.parameters = list.ToArray();
        EditorUtility.SetDirty(vrcParams);

        var icons = new Dictionary<string, Texture2D>();
        if (makeIcons && avatar != null)
        {
            var onClips = new Dictionary<string, AnimationClip>();
            foreach (var layer in fx.layers) FindOnClips(layer.stateMachine, onClips);
            string iconDir = dir + "/Icons";
            if (!AssetDatabase.IsValidFolder(iconDir)) AssetDatabase.CreateFolder(dir, "Icons");
            var bools = chosen.Where(e => e.kind == Kind.Bool).ToList();
            Debug.Log($"[AutoFXToMenu] Icons: {bools.Count} Bool toggles, {onClips.Count} Direct blend tree clips found, {bools.Count(e => onClips.ContainsKey(e.param))} matched.");
            // work on a far-away clone with every toggleable thing off, so the real avatar is never touched
            iconRoot = Instantiate(avatar, avatar.transform.position + Vector3.right * 1000, avatar.transform.rotation);
            try
            {
                foreach (var clip in onClips.Values.Distinct()) AllOff(clip);
                foreach (var e in bools.Where(e => onClips.ContainsKey(e.param)))
                {
                    var icon = CaptureIcon(onClips[e.param], $"{iconDir}/{e.param.Replace("/", "_")}.png");
                    if (icon != null) icons[e.param] = icon;
                }
            }
            finally { DestroyImmediate(iconRoot); }
        }

        // One submenu per category, replacing any same-named control on the main menu
        // A Hue Shift whose name matches a Texture Swap ("Shoes Hue Shift" / "Shoes Texture Swap") goes into that swap's submenu
        Entry HueFor(Entry e) => e.kind != Kind.Int ? null : chosen.FirstOrDefault(h => h.kind == Kind.Float && string.Equals(Stem(h.label), Stem(e.label), StringComparison.OrdinalIgnoreCase));
        var paired = new HashSet<Entry>(chosen.Select(HueFor).Where(h => h != null));
        var categories = chosen.Where(e => !paired.Contains(e)).GroupBy(e => e.category).ToList();
        // also drops submenus an earlier run generated that are no longer a category
        mainMenu.controls.RemoveAll(c => c.type == Control.ControlType.SubMenu && (categories.Any(g => g.Key == c.name) || (c.subMenu != null && AssetDatabase.GetAssetPath(c.subMenu).StartsWith(dir + "/"))));
        foreach (var g in categories)
        {
            var controls = g.Select(e => e.kind == Kind.Int ? IntSubMenu(e, dir, HueFor(e)) : e.kind == Kind.Float ? Radial(e) : Toggle(e.label, e.param, 1, icons.TryGetValue(e.param, out var ic) ? ic : null)).ToList();
            mainMenu.controls.Add(new Control { name = g.Key, type = Control.ControlType.SubMenu, subMenu = BuildPaged(g.Key, controls, dir) });
        }
        EditorUtility.SetDirty(mainMenu);
        AssetDatabase.SaveAssets();

        if (mainMenu.controls.Count > MaxControls)
            EditorUtility.DisplayDialog("Main menu too big", $"Main menu now has {mainMenu.controls.Count} controls; VRChat shows only {MaxControls}. Move some by hand.", "OK");
    }

    // Direct blend tree children: the clip is the "on" state of its direct parameter
    static void FindOnClips(AnimatorStateMachine sm, Dictionary<string, AnimationClip> clips)
    {
        foreach (var st in sm.states) if (st.state.motion is BlendTree bt) FindOnClips(bt, clips);
        foreach (var sub in sm.stateMachines) FindOnClips(sub.stateMachine, clips);
    }

    static void FindOnClips(BlendTree bt, Dictionary<string, AnimationClip> clips)
    {
        // 1D tree on the item's own float: the clip at the highest threshold is "on"
        var onChild = bt.blendType == BlendTreeType.Simple1D
            ? bt.children.Where(ch => ch.motion is AnimationClip).OrderByDescending(ch => ch.threshold).FirstOrDefault()
            : default;
        if (onChild.motion is AnimationClip onClip) clips[bt.blendParameter] = onClip;

        foreach (var ch in bt.children)
        {
            if (ch.motion is AnimationClip c && bt.blendType == BlendTreeType.Direct && !string.IsNullOrEmpty(ch.directBlendParameter))
                clips[ch.directBlendParameter] = c;
            if (ch.motion is BlendTree sub) FindOnClips(sub, clips);
        }
    }

    static bool Visible(Renderer r) => r.gameObject.activeInHierarchy && r.enabled && r.bounds.size != Vector3.zero;

    // Switches off what the clip would switch on, on the clone.
    void AllOff(AnimationClip clip)
    {
        foreach (var b in AnimationUtility.GetCurveBindings(clip))
        {
            var t = b.path == "" ? null : iconRoot.transform.Find(b.path);
            if (t == null) continue;
            if (b.type == typeof(GameObject)) t.gameObject.SetActive(false);
            else if (b.type == typeof(Transform) && b.propertyName.StartsWith("m_LocalScale")) t.localScale = Vector3.zero;
            else if (typeof(Renderer).IsAssignableFrom(b.type) && b.propertyName == "m_Enabled" && t.GetComponent(b.type) is Renderer r) r.enabled = false;
        }
    }

    // Poses the avatar with the clip, shows only the renderers it touches, renders them front-on.
    // shortcut: front view, orthographic, scene lighting, clips that only swap materials give no icon; upgrade with a per-category camera angle.
    Texture2D CaptureIcon(AnimationClip clip, string path)
    {
        var targets = new HashSet<Renderer>();
        foreach (var b in AnimationUtility.GetCurveBindings(clip))
        {
            var t = b.path == "" ? null : iconRoot.transform.Find(b.path);
            if (t != null) targets.UnionWith(t.GetComponentsInChildren<Renderer>(true));
        }
        if (targets.Count == 0) { Debug.LogWarning($"[AutoFXToMenu] {clip.name}: no clip path matches a renderer under '{iconRoot.name}'."); return null; }

        var all = iconRoot.GetComponentsInChildren<Renderer>(true);
        var wasEnabled = all.ToDictionary(r => r, r => r.enabled);
        var rt = RenderTexture.GetTemporary(256, 256, 24, RenderTextureFormat.ARGB32);
        var cam = new GameObject("IconCam") { hideFlags = HideFlags.HideAndDontSave }.AddComponent<Camera>();
        var tex = new Texture2D(256, 256, TextureFormat.RGBA32, false);
        var bones = iconRoot.GetComponentsInChildren<Transform>(true);
        var rest = bones.ToDictionary(t => t, t => (t.localPosition, t.localRotation, t.localScale));
        var animated = new HashSet<string>(AnimationUtility.GetCurveBindings(clip).Where(b => b.type == typeof(Transform)).Select(b => b.path));
        var visibleBefore = new HashSet<Renderer>(targets.Where(Visible));
        bool asyncWas = ShaderUtil.allowAsyncCompilation;
        ShaderUtil.allowAsyncCompilation = false; // async compile shows cyan placeholder shaders
        AnimationMode.StartAnimationMode();
        try
        {
            AnimationMode.BeginSampling();
            AnimationMode.SampleAnimationClip(iconRoot, clip, 0);
            AnimationMode.EndSampling();

            // sampling re-poses every bone (bicycle pose); keep the ones the clip doesn't animate where they were
            foreach (var t in bones)
                if (!animated.Contains(AnimationUtility.CalculateTransformPath(t, iconRoot.transform)))
                    (t.localPosition, t.localRotation, t.localScale) = rest[t];

            // scale-0 and inactive renderers (hidden by the clip) have no useful bounds
            var shown = targets.Where(Visible).ToList();
            // only what this toggle turns on; shortcut: if it is already on in the scene, everything the clip touches shows
            var added = shown.Where(r => !visibleBefore.Contains(r)).ToList();
            if (added.Count > 0) shown = added;
            if (shown.Count == 0) { Debug.LogWarning($"[AutoFXToMenu] {clip.name}: {targets.Count} renderers, none visible after posing."); return null; }
            foreach (var r in all) r.enabled = shown.Contains(r);

            var bounds = shown[0].bounds;
            foreach (var r in shown) bounds.Encapsulate(r.bounds);

            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.clear;
            cam.orthographic = true;
            cam.orthographicSize = Mathf.Max(bounds.extents.x, bounds.extents.y) * 1.1f;
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 100;
            cam.transform.position = bounds.center + iconRoot.transform.forward * 50;
            cam.transform.rotation = Quaternion.LookRotation(-iconRoot.transform.forward, Vector3.up);
            cam.targetTexture = rt;
            cam.Render(); // warm-up
            cam.Render();

            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, 256, 256), 0, 0);
            RenderTexture.active = null;
            File.WriteAllBytes(path, tex.EncodeToPNG());
        }
        finally
        {
            foreach (var kv in wasEnabled) if (kv.Key) kv.Key.enabled = kv.Value;
            AnimationMode.StopAnimationMode();
            ShaderUtil.allowAsyncCompilation = asyncWas;
            RenderTexture.ReleaseTemporary(rt);
            DestroyImmediate(cam.gameObject);
            DestroyImmediate(tex);
        }

        AssetDatabase.ImportAsset(path);
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        imp.alphaIsTransparency = true;
        imp.mipmapEnabled = false;
        imp.maxTextureSize = 256;
        imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Control Toggle(string name, string param, float value, Texture2D icon = null) => new Control
    {
        name = name, icon = icon, type = Control.ControlType.Toggle, value = value,
        parameter = new Control.Parameter { name = param }
    };

    // Float (e.g. Hue Shift): radial puppet driving the parameter 0-1
    static Control Radial(Entry e, string name = null) => new Control
    {
        name = name ?? e.label, type = Control.ControlType.RadialPuppet,
        subParameters = new[] { new Control.Parameter { name = e.param } }
    };

    static string Stem(string label) => Regex.Replace(label, @"\s*(Texture\s*Swaps?|Hue\s*Shifts?)$", "", RegexOptions.IgnoreCase).Trim();

    Control IntSubMenu(Entry e, string dir, Entry hue = null)
    {
        var buttons = Enumerable.Range(0, e.values).Select(i => Toggle($"{e.label} {i + 1}", e.param, i + 1)).ToList();
        if (hue != null) buttons.Add(Radial(hue, "Hue Shift"));
        return new Control { name = e.label, type = Control.ControlType.SubMenu, subMenu = BuildPaged(e.category + "_" + e.label, buttons, dir) };
    }

    // <=8 controls: one menu. Otherwise 7 + a "Page N" link, chained.
    // Child pages are built first: creating an asset can reload unsaved ones, so each menu is filled in last.
    VRCExpressionsMenu BuildPaged(string name, List<Control> controls, string dir, int page = 1)
    {
        var shown = controls.Take(controls.Count <= MaxControls ? MaxControls : MaxControls - 1).ToList();
        if (controls.Count > MaxControls)
            shown.Add(new Control
            {
                name = $"Page {page + 1}", type = Control.ControlType.SubMenu,
                subMenu = BuildPaged(name, controls.Skip(MaxControls - 1).ToList(), dir, page + 1)
            });

        string path = $"{dir}/Menu_{name.Replace("/", "_")}{(page > 1 ? "_P" + page : "")}.asset";
        var menu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(path);
        if (menu == null) { menu = CreateInstance<VRCExpressionsMenu>(); AssetDatabase.CreateAsset(menu, path); }
        menu.controls = shown;
        menu.Parameters = vrcParams; // the inspector validates control parameters against this
        EditorUtility.SetDirty(menu);
        AssetDatabase.SaveAssetIfDirty(menu); // on disk before the next CreateAsset can discard it
        return menu;
    }
}
