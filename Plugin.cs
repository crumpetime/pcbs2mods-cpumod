using System;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using CustomParts.Core;

namespace CustomParts
{
    // Adds parts given a PCBS2 model but with new textures/stats
    //   partdata/*.json   one per part (see Core/Data/PartData.cs); partdata/art/ holds their images
    [BepInPlugin(Guid, "PCBS2 Extra CPUs", "0.1.0")]
    public class Plugin : BasePlugin
    {
        public const string Guid = "adsgf.pcbs2.extracpus";
        internal static ManualLogSource L;

        static bool SameFolder(string a, string b) => string.Equals(
            Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);

        public override void Load()
        {
            L = Log;
            // the folder this DLL is in, whatever it is called (mod managers name it after the mod); a DLL put
            // straight into plugins/ uses plugins/CustomParts
            var root = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
            if (string.IsNullOrEmpty(root) || SameFolder(root, Paths.PluginPath))
                root = Path.Combine(Paths.PluginPath, "CustomParts");
            Log.LogInfo($"Plugin folder: {root}");
            var diagnostics = Config.Bind("General", "Diagnostics", false, "Log why custom parts are or are not accepted by slots.");
            Registry.Init("CustomParts", root, Log, Guid, diagnostics.Value);

            var partData = Registry.LoadPartData(Path.Combine(root, "partdata"));

            if (partData.Count == 0) return;

            // rows are built from the game's own tables, so only once it has loaded them
            Registry.OnDatabaseLoaded = db =>
            {
                var tables = Registry.GameTables(db);
                foreach (var r in partData)
                {
                    try { Registry.Add(RetexturedPart.FromPartData(r, tables)); }
                    catch (Exception e) { L.LogError($"{r.id}: {e.Message}"); }
                }
            };
        }
    }
}
