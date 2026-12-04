using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using CustomParts.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CustomParts
{
    // A new part with a PCBS2 part's model and new textures: the named template materials are copied with
    // replaced textures, or with an overlay drawn over the template's own texture.
    public class RetexturedPart : CustomPart
    {
        readonly Dictionary<string, Material> _retextured = new();
        readonly Dictionary<string, Texture2D> _composited = new();   // texture property -> the new texture
        readonly Dictionary<(IntPtr, string), Texture2D> _compositeCache = new();
        bool _templateTried;

        public static RetexturedPart FromPartData(PartData r, List<Table> gameTables)
        {
            var (table, row) = PartDataRow.Build(r, gameTables);
            var spec = new PortSpec
            {
                part_id = r.id, template_part_id = r.template, columns = table.Columns, row = row,
                part_type_table = row.GetValueOrDefault("Part Type", table.Name),
                icon = r.icon, icon_crop = r.icon_crop, availability = r.availability,
                retexture = (r.retexture ?? new()).Select(x => new RetextureSpec
                {
                    material = x.material, linear = x.linear, textures = x.textures, overlays = x.overlays, masks = x.masks,
                }).ToList(),
            };
            return new RetexturedPart { Dir = r.Dir, Spec = spec };
        }

        static string BaseName(string n) => n == null ? "" : n.Replace(" (Instance)", "").Trim();

        // Prepares a material that can be applied to the template object
        void PrepareMaterials(GameObject template)
        {
            int seen = 0;
            foreach (var ms in template.GetComponentsInChildren<MaterialSwap>(true))
                if (ms.m_dest != null) foreach (var m in ms.m_dest) { Swap(m); seen++; }
            foreach (var r in template.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials) { Swap(m); seen++; }
            if (_retextured.Count == 0 && Spec.retexture.Count > 0)
                Plugin.L.LogWarning($"  {Id}: none of the materials to retexture were found on template '{template.name}' ({seen} material(s) looked at)");
        }

        // Helper function that performs the material swap
        public override int AfterCreated(GameObject go)
        {
            if (go == null || Spec.retexture.Count == 0) return 0;
            int n = 0;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials.ToArray();
                var nm = mats.Select(Swap).ToArray();
                if (!mats.SequenceEqual(nm)) { r.sharedMaterials = new Il2CppReferenceArray<Material>(nm); n++; }
            }
            return n;
        }

        // The textured copy of a template material (or the material itself if it is not one to retexture).
        Material Swap(Material m)
        {
            if (m == null) return m;
            var key = BaseName(m.name);
            if (_retextured.TryGetValue(key, out var done)) return done;
            if (_retextured.Values.Any(x => x == m)) return m;
            var spec = Spec.retexture.FirstOrDefault(r => r.material == key);
            if (spec == null) return m;
            var nm = new Material(m) { name = key + "_" + Id };
            bool Linear(string prop) => spec.linear != null && spec.linear.Contains(prop);
            if (spec.textures != null)
                foreach (var kv in spec.textures) nm.SetTexture(kv.Key, _composited[kv.Key] = LoadTexture(kv.Value, Linear(kv.Key)));
            if (spec.overlays != null)
                foreach (var kv in spec.overlays)
                {
                    try { nm.SetTexture(kv.Key, _composited[kv.Key] = Composite(m.GetTexture(kv.Key), kv.Value, Linear(kv.Key), kv.Key, spec.masks?.GetValueOrDefault(kv.Key))); }
                    catch (Exception e) { Plugin.L.LogError($"  {Id}: overlay for {kv.Key} failed: {e.Message}"); }
                }
            nm.hideFlags = HideFlags.DontUnloadUnusedAsset;
            var props = (spec.textures?.Keys ?? Enumerable.Empty<string>()).Concat(spec.overlays?.Keys ?? Enumerable.Empty<string>());
            Plugin.L.LogInfo($"  material {key}: new copy with {string.Join(", ", props)}");
            return _retextured[key] = nm;
        }

        // Returns a new texture which is just the overlay file alpha blended onto the given texture
        Texture2D Composite(Texture src, string overlayFile, bool linear, string prop, string maskFile = null)
        {
            if (src == null) { Plugin.L.LogWarning($"  {Id}: template has no {prop}; using the overlay alone"); return LoadTexture(overlayFile, linear); }
            var ck = (src.Pointer, overlayFile + "|" + maskFile);
            if (_compositeCache.TryGetValue(ck, out var hit)) return hit;
            int w = src.width, h = src.height;
            var basePx = ReadBack(src, linear);
            var ov = LoadTexture(overlayFile, linear);
            var ovPx = ov.GetPixels32();
            int ow = ov.width, oh = ov.height;
            Il2CppStructArray<Color32> mPx = null; int mw = 0, mh = 0;
            if (maskFile != null) { var mt = LoadTexture(maskFile, true); mPx = mt.GetPixels32(); mw = mt.width; mh = mt.height; }
            var img = new Image(w, h);
            for (int y = 0; y < h; y++)
            {
                int oy = y * oh / h;
                for (int x = 0; x < w; x++)
                {
                    var b = basePx[y * w + x]; var o = ovPx[oy * ow + x * ow / w];
                    int a = o.a, o4 = ((h - 1 - y) * w + x) * 4;
                    if (mPx != null)
                    {
                        int k = mPx[(y * mh / h) * mw + x * mw / w].r;
                        img.Px[o4] = (byte)((o.r * k + b.r * (255 - k) + 127) / 255);
                        img.Px[o4 + 1] = (byte)((o.g * k + b.g * (255 - k) + 127) / 255);
                        img.Px[o4 + 2] = (byte)((o.b * k + b.b * (255 - k) + 127) / 255);
                        img.Px[o4 + 3] = (byte)((o.a * k + b.a * (255 - k) + 127) / 255);
                        continue;
                    }
                    img.Px[o4] = (byte)((o.r * a + b.r * (255 - a) + 127) / 255);
                    img.Px[o4 + 1] = (byte)((o.g * a + b.g * (255 - a) + 127) / 255);
                    img.Px[o4 + 2] = (byte)((o.b * a + b.b * (255 - a) + 127) / 255);
                    img.Px[o4 + 3] = b.a;
                }
            }
            var png = img.PngBytes();
            // don't need to log this anymore
            //try { Directory.CreateDirectory(Registry.DebugDir); File.WriteAllBytes(Path.Combine(Registry.DebugDir, Id + prop + ".png"), png); } catch { } 
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { name = Path.GetFileNameWithoutExtension(overlayFile) + "_on_" + src.name };
            ImageConversion.LoadImage(t, png, false);
            t.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return _compositeCache[ck] = t;
        }

        static Il2CppStructArray<Color32> ReadBack(Texture src, bool linear)
        {
            int w = src.width, h = src.height;
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            Graphics.Blit(src, rt);
            RenderTexture.active = rt;
            var read = new Texture2D(w, h, TextureFormat.RGBA32, false, linear);
            read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            read.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            var px = read.GetPixels32();
            Object.Destroy(read);
            return px;
        }

        // ---------- icon: an image file, or cut from a new texture ----------
        protected override Texture2D IconTexture()
        {
            var file = base.IconTexture();
            if (file != null || Spec.icon_crop == null) return file;
            if (!_composited.ContainsKey(Spec.icon_crop.property)) LoadTemplateNow();
            return _composited.TryGetValue(Spec.icon_crop.property, out var full) ? Crop(full, Spec.icon_crop.box, Spec.icon_crop.background) : null;
        }

        // box: x, y, width, height from the top left, as in an image editor; bg: RGB to lay a see-through crop over
        static Texture2D Crop(Texture2D t, int[] box, int[] bg = null)
        {
            int x = box[0], y = box[1], w = box[2], h = box[3];
            var px = t.GetPixels32(); int tw = t.width, th = t.height;
            var img = new Image(w, h);
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    var c = px[(th - 1 - (y + j)) * tw + x + i]; int o = (j * w + i) * 4;
                    if (bg != null && bg.Length >= 3)
                    {
                        img.Px[o] = (byte)((c.r * c.a + bg[0] * (255 - c.a) + 127) / 255);
                        img.Px[o + 1] = (byte)((c.g * c.a + bg[1] * (255 - c.a) + 127) / 255);
                        img.Px[o + 2] = (byte)((c.b * c.a + bg[2] * (255 - c.a) + 127) / 255);
                        img.Px[o + 3] = 255;
                    }
                    else { img.Px[o] = c.r; img.Px[o + 1] = c.g; img.Px[o + 2] = c.b; img.Px[o + 3] = c.a; }
                }
            var r = new Texture2D(2, 2, TextureFormat.RGBA32, false, false) { name = t.name + "_icon" };
            ImageConversion.LoadImage(r, img.PngBytes(), false);
            r.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return r;
        }

        // The new textures are made from the template's. When the icon is wanted before the game has loaded the
        // template, load it here (synchronously) and build the part from it.
        void LoadTemplateNow()
        {
            if (_retextured.Count > 0 || _templateTried || Desc == null || string.IsNullOrEmpty(Desc.m_address)) return;
            _templateTried = true;
            try
            {
                var key = new Il2CppSystem.Object(Il2CppInterop.Runtime.IL2CPP.ManagedStringToIl2Cpp(Desc.m_address));
                var handle = UnityEngine.AddressableAssets.Addressables.LoadAssetAsync<GameObject>(key);
                var prefab = handle.WaitForCompletion();
                if (prefab != null) PrepareMaterials(prefab);
                // not released: the new materials share the template's other textures, which must stay loaded
            }
            catch (Exception e) { Plugin.L.LogError($"{Id}: loading template '{Desc.m_address}' for the icon failed: {e.Message}"); }
        }
    }
}
