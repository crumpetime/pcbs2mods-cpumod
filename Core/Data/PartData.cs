using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace CustomParts.Core
{
    // partdata/<id>.json: one new part, made from a PCBS2 part (its model and table row) with new textures and stats.
    public class PartData
    {
        public string id;                         // new PCBS2 part ID
        public string template;                   // PCBS2 part whose model and row the new part is built on
        public List<ScaleRule> scale;
        public Dictionary<string, string> set;    // final overrides
        public List<PartDataRetexture> retexture;   // keep the template's model, change textures
        public string icon;                       // image file for the shop icon (relative to the part data folder)
        public IconCrop icon_crop;                // or: cut the icon from a retextured texture
        public Availability availability;         // where the part can be had (absent: as its table row says)
        public bool enabled = true;

        [System.Text.Json.Serialization.JsonIgnore] public string Dir, File;

        public static PartData Load(string path)
        {
            var r = JsonSerializer.Deserialize<PartData>(System.IO.File.ReadAllText(path), new JsonSerializerOptions { IncludeFields = true });
            r.Dir = Path.GetDirectoryName(path); r.File = path;
            if (string.IsNullOrEmpty(r.id) || string.IsNullOrEmpty(r.template)) throw new InvalidDataException("part data needs id and template");
            return r;
        }
    }
    // value = template value × factor
    public class ScaleRule { public double factor = 1; public List<string> columns; }
    // textures: shader property -> image replacing it; overlays: property -> image drawn over the template's own texture;
    // masks: property -> where that overlay replaces the template's pixels, transparency included (see RetextureSpec)
    public class PartDataRetexture { public string material; public Dictionary<string, string> textures; public Dictionary<string, string> overlays, masks; public List<string> linear; }

    public static class PartDataRow
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static double? Num(string v) => v != null && double.TryParse(v.Trim(), NumberStyles.Float, Inv, out var d) ? d : null;
        static string G6(double v) => v.ToString("G6", Inv).Replace("E", "e");

        // Builds the PCBS2 row (in the template table's column order) from the game's tables.
        public static (Table table, Dictionary<string, string> row) Build(PartData r, IEnumerable<Table> pcbs2)
        {
            var table = pcbs2.FirstOrDefault(t => t.ById.ContainsKey(r.template)) ?? throw new KeyNotFoundException($"template part {r.template} not found");
            var tpl = table.ById[r.template];
            var row = new Dictionary<string, string>(tpl);
            row["ID"] = r.id; row["Icon Path"] = "";
            foreach (var s in r.scale ?? new())
                foreach (var c in s.columns ?? new())
                {
                    var v = Num(tpl.GetValueOrDefault(c));
                    if (v != null) row[c] = G6(v.Value * s.factor);
                }
            foreach (var kv in r.set ?? new()) row[kv.Key] = kv.Value;
            return (table, row);
        }
    }
}
