using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Logging;
using HarmonyLib;

namespace CustomParts.Core
{
    // The parts one plugin adds. Each plugin has its own copy of this code (its Core folder), so it is self-contained.
    public static class Registry
    {
        public static ManualLogSource Log;
        public static string Name;      // plugin folder name, used for object names and paths
        public static string Root;      // the plugin's folder
        public static readonly Dictionary<string, CustomPart> Parts = new();
        // Called when the game has imported its own part tables, before this plugin's parts are registered.
        public static Action<PartsDatabase> OnDatabaseLoaded;

        public static string DebugDir => Path.Combine(Root, "cache", "debug");

        public static void Init(string name, string root, ManualLogSource log, string harmonyId, bool diagnostics)
        {
            Name = name; Root = root; Log = log;
            var h = new Harmony(harmonyId);
            h.PatchAll(typeof(PartHooks));
            if (diagnostics) h.PatchAll(typeof(DiagnosticPatches));
        }

        public static CustomPart Find(PartDesc desc)
        {
            var id = desc?.m_id;
            return id != null && Parts.TryGetValue(id, out var p) ? p : null;
        }

        public static void Add(CustomPart p)
        {
            if (Parts.ContainsKey(p.Id)) { Log.LogWarning($"{p.Id}: defined twice; keeping the first"); return; }
            Parts[p.Id] = p;
        }

        // partdata/*.json in a folder, in name order; broken or disabled ones are logged and left out
        public static List<PartData> LoadPartData(string dir)
        {
            var list = new List<PartData>();
            if (Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    try { var r = PartData.Load(f); if (r.enabled) list.Add(r); }
                    catch (Exception e) { Log.LogError($"Part data {Path.GetFileName(f)}: {e.Message}"); }
                }
            Log.LogInfo($"{list.Count} part data file(s) in {dir}");
            return list;
        }

        // The game's own part tables, as it imported them.
        public static List<Table> GameTables(PartsDatabase db)
        {
            var tables = new List<Table>();
            foreach (var ta in db.m_html)
                if (ta != null) tables.Add(Table.FromHtml(ta.name, ta.text));
            return tables;
        }
    }
}
