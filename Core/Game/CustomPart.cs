using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using Object = UnityEngine.Object;

namespace CustomParts.Core
{
    // A part added to the game: a table row registered through the game's own importer. Its model is the template
    // part's own, handed to the game untouched (a copy can't be installed); subclasses change the objects created from it.
    public abstract class CustomPart
    {
        public string Dir;      // folder that relative file names in Spec are read from
        public PortSpec Spec;
        public PartDesc Desc;   // the game's description of the part, once registered
        public PartDesc TemplateDesc;   // the game's description of the template part
        public string Id => Spec.part_id;
        public string TemplatePrefabName => Spec.row != null && Spec.row.TryGetValue("Asset Path", out var a) ? Path.GetFileName(a) : null;

        Sprite _icon;
        readonly Dictionary<string, Texture2D> _textures = new();

        // ---------- part data: fed through the game's own table importer ----------
        public void Register(PartsDatabase db)
        {
            var log = Registry.Log;
            if (db.IsKnownPart(Id)) { Desc ??= db.GetPartFromID(Id); TemplateDesc ??= db.GetPartFromID(Spec.template_part_id); log.LogInfo($"{Id} already registered"); return; }
            var sb = new StringBuilder();
            sb.Append(Spec.part_type_table).Append("\r\n<table>\r\n\t<tr>\r\n");
            foreach (var c in Spec.columns) sb.Append("\t\t<td>").Append(WebUtility.HtmlEncode(c)).Append("</td>\r\n");
            sb.Append("\t</tr>\r\n\t<tr>\r\n");
            foreach (var c in Spec.columns)
            {
                Spec.row.TryGetValue(c, out var v);
                sb.Append("\t\t<td div=\"").Append(WebUtility.HtmlEncode(c)).Append("\">")
                  .Append(WebUtility.HtmlEncode(v ?? "")).Append("</td>\r\n");
            }
            sb.Append("\t</tr>\r\n</table>\r\n");

            // Preferred: the game's own importer, exactly as it reads its built-in tables.
            try
            {
                var asset = MakeTextAsset(sb.ToString());
                asset.name = Spec.part_type_table;
                db.ImportFromHTML(asset);
            }
            catch (Exception e) { log.LogWarning($"{Id}: ImportFromHTML route failed ({e.Message}); using ImportProp"); }

            // Fallback: create the PartDesc and feed it each column, then add it.
            if (!db.IsKnownPart(Id))
            {
                var d = PartDesc.Create(Spec.row["Part Type"], null);
                foreach (var c in Spec.columns)
                    if (!string.IsNullOrEmpty(c) && Spec.row.TryGetValue(c, out var v) && !string.IsNullOrEmpty(v))
                        d.ImportProp(c, v, null);
                db.AddNewPart(Id, d);
            }

            var desc = db.GetPartFromID(Id);
            if (desc == null) { log.LogError($"{Id}: the game did not accept the part"); return; }
            Desc = desc;
            var tpl = TemplateDesc = db.GetPartFromID(Spec.template_part_id);
            var av = Spec.availability;
            if (av != null)
            {
                if (av.shop.HasValue) desc.m_inShop = av.shop.Value;
                if (av.freebuild.HasValue) desc.m_inFreebuildInventory = av.freebuild.Value;
                if (av.career.HasValue) desc.m_inCareerInventory = av.career.Value;
                if (av.random_jobs.HasValue) desc.m_useInRandomJob = av.random_jobs.Value;
            }
            log.LogInfo($"Registered {Id} ({desc.m_manufacturer} {desc.m_partName}, price {desc.m_price}, " +
                        $"level {desc.m_levelUnlock}, shop {desc.m_inShop}, freebuild {desc.m_inFreebuildInventory}, " +
                        $"career {desc.m_inCareerInventory}, random jobs {desc.m_useInRandomJob}); address '{desc.m_address}', " +
                        $"template address '{(tpl == null ? "MISSING" : tpl.m_address)}'");
        }

        // Called on every object the game creates for this part, after its own setup. Returns renderers changed.
        public virtual int AfterCreated(GameObject go) => 0;

        // ---------- icon ----------
        public Sprite GetIcon()
        {
            if (_icon != null) return _icon;
            var tex = IconTexture();
            if (tex == null) return null;
            _icon = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            _icon.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return _icon;
        }

        protected virtual Texture2D IconTexture() =>
            Spec.icon != null && File.Exists(Path.Combine(Dir, Spec.icon)) ? LoadTexture(Spec.icon, linear: false) : null;

        // ---------- helpers ----------
        protected Texture2D LoadTexture(string rel, bool linear)
        {
            var key = rel + (linear ? "|lin" : "|srgb");
            if (_textures.TryGetValue(key, out var t)) return t;
            t = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { name = Path.GetFileNameWithoutExtension(rel) };
            ImageConversion.LoadImage(t, File.ReadAllBytes(Path.Combine(Dir, rel)), false);
            t.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return _textures[key] = t;
        }

        // Unity 6's TextAsset(string) constructor isn't exposed to plugins; do what it does internally.
        static TextAsset MakeTextAsset(string text)
        {
            var ptr = Il2CppInterop.Runtime.IL2CPP.il2cpp_object_new(Il2CppInterop.Runtime.Il2CppClassPointerStore<TextAsset>.NativeClassPtr);
            var ta = new TextAsset(ptr);
            var create = typeof(TextAsset).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                .FirstOrDefault(m => m.Name.StartsWith("Internal_CreateInstance") && !m.Name.Contains("Bytes") && !m.Name.Contains("Injected")
                                     && m.GetParameters().Length == 2 && m.GetParameters()[1].ParameterType == typeof(string));
            if (create == null) throw new MissingMethodException("TextAsset.Internal_CreateInstance(TextAsset, string)");
            create.Invoke(null, new object[] { ta, text });
            return ta;
        }

    }
}
