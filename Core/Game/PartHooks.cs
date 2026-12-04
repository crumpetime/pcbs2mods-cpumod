using System;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace CustomParts.Core
{
    // The game hooks that swap in each part's model and icon. Every hook ignores parts that are not in Registry.
    internal static class PartHooks
    {
        // 1. Register the parts once the game has read its own part tables.
        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.Load)), HarmonyPostfix]
        static void AfterLoad(PartsDatabase __instance)
        {
            try { Registry.OnDatabaseLoaded?.Invoke(__instance); }
            catch (Exception e) { Registry.Log.LogError($"Preparing parts failed: {e}"); }
            foreach (var p in Registry.Parts.Values)
            {
                try { p.Register(__instance); }
                catch (Exception e) { Registry.Log.LogError($"Registering {p.Id} failed: {e}"); }
            }
        }

        // 2. Every async part load ends in LoadedPart.Init(desc, prefab, handle, placeholder).
        [HarmonyPatch(typeof(PartsDatabase.LoadedPart), nameof(PartsDatabase.LoadedPart.Init)), HarmonyPrefix]
        static void BeforeLoadedPartInit(PartDesc ThisPart, GameObject ThisPrefab, ref bool IsPlaceholder)
        {
            if (IsPlaceholder && Unplaceholder(Registry.Find(ThisPart), ThisPrefab, "LoadedPart.Init")) IsPlaceholder = false;
        }

        // 2b. Object creation with the part known, e.g. parts bought or taken from the inventory.
        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.InstantiatePart),
            new[] { typeof(PartInstance), typeof(GameObject), typeof(Transform), typeof(AsyncOperationHandle), typeof(bool) }), HarmonyPrefix]
        static void BeforeInstantiatePart(PartInstance Part, GameObject Prefab, ref bool Placeholder)
        {
            if (Placeholder && Part != null && Unplaceholder(Registry.Find(Part.m_partDesc), Prefab, "InstantiatePart")) Placeholder = false;
        }

        // 2d. The game asks for some parts as placeholders and then never asks for the real model, and a placeholder
        //     can't be installed (no slot highlights). Our parts' model is the template's, which loads fine, so when
        //     a placeholder request delivers the template's model, load the part as a full one instead.
        static readonly System.Collections.Generic.HashSet<string> _unplaceheld = new();
        static bool IsTemplateModel(CustomPart p, GameObject go)
        {
            if (p == null || go == null) return false;
            var n = go.name.Replace("(Clone)", "").Trim();
            return string.Equals(n, p.TemplatePrefabName, StringComparison.OrdinalIgnoreCase);
        }
        static bool Unplaceholder(CustomPart p, GameObject model, string route)
        {
            if (!IsTemplateModel(p, model)) return false;
            if (_unplaceheld.Add(p.Id + route)) Registry.Log.LogInfo($"{p.Id}: the game asked for a placeholder in {route}; loading it as a full part");
            return true;
        }

        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.AddRequest)), HarmonyPrefix]
        static void BeforeAddRequest(PartsDatabase.PartRequest Request, ref bool Placeholder)
        {
            try
            {
                if (!Placeholder || Request == null) return;
                var p = Registry.Find(Request.Desc);
                var h = Request.Handle;
                if (p != null && h != null && h.IsValid() && h.Status == AsyncOperationStatus.Succeeded && Unplaceholder(p, h.Result, "AddRequest"))
                    Placeholder = false;
            }
            catch (Exception e) { Registry.Log.LogError($"AddRequest hook failed: {e.Message}"); }
        }

        [HarmonyPatch(typeof(PartsDatabase.LoadedPart), nameof(PartsDatabase.LoadedPart.SetPlaceholder)), HarmonyPrefix]
        static void BeforeSetPlaceholder(PartsDatabase.LoadedPart __instance, ref bool IsPlaceholder)
        {
            if (IsPlaceholder && __instance != null && Unplaceholder(Registry.Find(__instance.Desc), __instance.Prefab, "SetPlaceholder")) IsPlaceholder = false;
        }

        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.InstantiatePart),
            new[] { typeof(PartsDatabase.LoadedPart), typeof(PartInstance), typeof(Transform), typeof(bool) }), HarmonyPrefix]
        static void BeforeInstantiateFromLoaded(PartsDatabase.LoadedPart LoadedPart, ref bool Placeholder)
        {
            if (Placeholder && LoadedPart != null && Unplaceholder(Registry.Find(LoadedPart.Desc), LoadedPart.Prefab, "InstantiatePart(LoadedPart)")) Placeholder = false;
        }

        // 2c. After creation (used by retextured parts): the game builds them from a shared base model and applies its own material swaps
        //     (MaterialSwap) on the created object, so retexture the finished object instead of the prefab.
        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.InstantiatePart),
            new[] { typeof(PartInstance), typeof(GameObject), typeof(Transform), typeof(AsyncOperationHandle), typeof(bool) }), HarmonyPostfix]
        static void AfterInstantiatePart(PartInstance Part, GameObject __result) => RetextureCreated(Part, __result, "InstantiatePart");

        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.InstantiatePart),
            new[] { typeof(PartsDatabase.LoadedPart), typeof(PartInstance), typeof(Transform), typeof(bool) }), HarmonyPostfix]
        static void AfterInstantiateLoadedPart(PartInstance part, GameObject __result) => RetextureCreated(part, __result, "InstantiatePart(LoadedPart)");

        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.InstantiateSubPart)), HarmonyPostfix]
        static void AfterInstantiateSubPart(PartInstance Part, GameObject __result) => RetextureCreated(Part, __result, "InstantiateSubPart");

        [HarmonyPatch(typeof(MaterialSwap), nameof(MaterialSwap.ApplyMaterialSwaps)), HarmonyPostfix]
        static void AfterMaterialSwaps(MaterialSwap __instance, GameObject obj)
        {
            try
            {
                var cpc = obj != null ? obj.GetComponentInParent<ComponentPC>(true) : null;
                if (cpc == null && __instance != null) cpc = __instance.GetComponentInParent<ComponentPC>(true);
                var part = cpc != null ? cpc.GetPartInstance() : null;
                RetextureCreated(part, obj, "MaterialSwap");
            }
            catch (Exception e) { Registry.Log.LogError($"Retexture after MaterialSwap failed: {e}"); }
        }

        static void RetextureCreated(PartInstance part, GameObject go, string route)
        {
            if (part == null || go == null) return;
            var p = Registry.Find(part.m_partDesc);
            if (p == null) return;
            try { int n = p.AfterCreated(go); if (n > 0) Registry.Log.LogInfo($"{p.Id}: retextured {n} renderer(s) after {route}"); }
            catch (Exception e) { Registry.Log.LogError($"Retexturing {p.Id} failed: {e}"); }
        }

        // 3b. Slot fit. Our parts are the template's model with other stats, so a slot that turns one away but takes
        //     its template gets the template's answer. The first time, both parts' slot-relevant fields are logged.
        [HarmonyPatch(typeof(Slot), nameof(Slot.FitsSlot), new[] { typeof(PartDesc) }), HarmonyPostfix]
        static void AfterFitsSlot(Slot __instance, PartDesc Part, ref bool __result)
        {
            if (__result) return;
            var p = Registry.Find(Part);
            if (p == null || p.TemplateDesc == null) return;
            try { __result = FitFallback(p, __instance, __instance.FitsSlot(p.TemplateDesc)); }
            catch (Exception e) { Registry.Log.LogError($"{p.Id}: template fit check failed: {e.Message}"); }
        }

        [HarmonyPatch(typeof(Slot), nameof(Slot.FitsSlot), new[] { typeof(PartDesc), typeof(GameObject) }), HarmonyPostfix]
        static void AfterFitsSlotPrefab(Slot __instance, PartDesc Part, GameObject Prefab, ref bool __result)
        {
            if (__result) return;
            var p = Registry.Find(Part);
            if (p == null || p.TemplateDesc == null) return;
            try { __result = FitFallback(p, __instance, __instance.FitsSlot(p.TemplateDesc, Prefab)); }
            catch (Exception e) { Registry.Log.LogError($"{p.Id}: template fit check failed: {e.Message}"); }
        }

        static readonly System.Collections.Generic.HashSet<string> _fitNoted = new();
        static bool FitFallback(CustomPart p, Slot slot, bool templateFits)
        {
            string type = null;
            try { type = slot.partType; } catch { }
            if (_fitNoted.Add(p.Id + "|" + type + "|" + templateFits))
            {
                var how = templateFits ? "accepts its template, so it is used" : "turns its template away too";
                Registry.Log.LogInfo($"{p.Id}: slot '{slot.name}' ({type}) turned it away but {how}");
                if (templateFits || type == p.Desc?.m_type.ToString())
                {
                    Registry.Log.LogInfo($"    part:     {Describe(p.Desc)}");
                    Registry.Log.LogInfo($"    template: {Describe(p.TemplateDesc)}");
                }
            }
            return templateFits;
        }

        static string Describe(PartDesc d)
        {
            if (d == null) return "null";
            var s = $"{d.m_id} type {d.m_type} generic {d.m_genericType} class {d.m_class} address '{d.m_address}' asset '{d.m_assetPath}' scaleV2 {d.m_isScaleV2} variantOf '{d.m_variantOf}'";
            var c = d.TryCast<PartDescCPU>();
            if (c != null)
            {
                string ram = "";
                try { ram = string.Join("/", c.m_supportedRamTypes); } catch { }
                s += $" socket {c.m_socket} series {c.m_series} die {c.m_dieType} dies {c.m_numberDies} ihs {c.m_ihsConnectionType} chipset '{c.m_chipSet}' ram {ram} target {c.m_targetRamType} canDelid {c.m_canDelid}";
            }
            return s;
        }

        // 4. Shop / inventory icon.
        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.GetProductIcon)), HarmonyPostfix]
        static void AfterGetProductIcon(PartDesc desc, ref Sprite __result)
        {
            var p = Registry.Find(desc);
            if (p == null) return;
            try { var s = p.GetIcon(); if (s != null) __result = s; }
            catch (Exception e) { Registry.Log.LogError($"Icon for {p.Id} failed: {e}"); }
        }
    }

    // Turned on by each plugin's Diagnostics config setting.
    internal static class DiagnosticPatches
    {
        // Diagnostics: why a ported part is (not) accepted by a slot. Each distinct answer is logged once.
        static readonly System.Collections.Generic.HashSet<string> _seenFit = new();
        static void LogFit(PartDesc desc, string what, object result, Slot slot)
        {
            if (desc == null || Registry.Find(desc) == null) return;
            string extra = "";
            try
            {
                if (slot != null)
                {
                    var only = slot.m_onlyAllowParts; var dis = slot.m_disallowParts;
                    extra = $" slot '{slot.name}' type '{slot.partType}' generic {slot.GenericType}" +
                            (only != null && only.Length > 0 ? $" onlyAllow[{only.Length}]: {string.Join(",", System.Linq.Enumerable.Take(only, 12))}" : "") +
                            (dis != null && dis.Length > 0 ? $" disallow[{dis.Length}]: {string.Join(",", System.Linq.Enumerable.Take(dis, 12))}" : "");
                }
            }
            catch (Exception e) { extra = " (" + e.Message + ")"; }
            var line = $"[fit] {desc.m_id} {what} = {result}{extra}";
            if (_seenFit.Add(line)) Registry.Log.LogInfo(line);
        }

        [HarmonyPatch(typeof(Slot), nameof(Slot.FitsSlot), new[] { typeof(PartDesc) }), HarmonyPostfix]
        static void AfterFitsSlot1(Slot __instance, PartDesc Part, bool __result) => LogFit(Part, "FitsSlot", __result, __instance);

        [HarmonyPatch(typeof(Slot), nameof(Slot.FitsSlot), new[] { typeof(PartDesc), typeof(GameObject) }), HarmonyPostfix]
        static void AfterFitsSlot2(Slot __instance, PartDesc Part, GameObject Prefab, bool __result) => LogFit(Part, $"FitsSlot(prefab '{(Prefab != null ? Prefab.name : "null")}')", __result, __instance);

        [HarmonyPatch(typeof(Slot), nameof(Slot.CanFillWithItem)), HarmonyPostfix]
        static void AfterCanFill(Slot __instance, PartInstance ItemToInstall, bool __result) => LogFit(ItemToInstall?.m_partDesc, "CanFillWithItem", __result, __instance);

        [HarmonyPatch(typeof(PartDesc), nameof(PartDesc.GetCompatiblity), new[] { typeof(ComputerSave), typeof(string) }, new[] { ArgumentType.Normal, ArgumentType.Ref }), HarmonyPostfix]
        static void AfterCompat(PartDesc __instance, string reason, Compatibility __result) => LogFit(__instance, $"GetCompatiblity (reason '{reason}')", __result, null);

        [HarmonyPatch(typeof(PartDescCPU), nameof(PartDescCPU.GetCompatiblity), new[] { typeof(ComputerSave), typeof(string) }, new[] { ArgumentType.Normal, ArgumentType.Ref }), HarmonyPostfix]
        static void AfterCompatCPU(PartDescCPU __instance, string reason, Compatibility __result) => LogFit(__instance, $"CPU.GetCompatiblity (reason '{reason}')", __result, null);

        // Diagnostics: report when a load handler receives a template model, to find routes that bypass the hooks above.
        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.LoadIndividualPartAsync)), HarmonyPrefix]
        static void SeenLoadIndividualPart(AsyncOperationHandle<GameObject> Handle) => Seen(Handle, "LoadIndividualPartAsync");
        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.LoadPrefabAsync)), HarmonyPrefix]
        static void SeenLoadPrefab(AsyncOperationHandle<GameObject> Handle) => Seen(Handle, "LoadPrefabAsync");
        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.OnPartLoadComplete)), HarmonyPrefix]
        static void SeenPartLoadComplete(AsyncOperationHandle<GameObject> Handle) => Seen(Handle, "OnPartLoadComplete");

        // Diagnostics: each step of the game's part loading pipeline, for our parts, to see where a load stops.
        static readonly System.Collections.Generic.HashSet<string> _seenLoad = new();
        static void LoadStep(PartDesc desc, string what)
        {
            try
            {
                if (desc == null || Registry.Find(desc) == null) return;
                var line = $"[load] {desc.m_id} {what}";
                if (_seenLoad.Add(line)) Registry.Log.LogInfo(line);
            }
            catch { }
        }
        static string HandleInfo(AsyncOperationHandle<GameObject> h)
        {
            try
            {
                if (h == null || !h.IsValid()) return "handle invalid";
                var r = h.Status == AsyncOperationStatus.Succeeded ? h.Result : null;
                return $"handle {h.Status} done {h.IsDone} result '{(r != null ? r.name : "null")}'" + (h.OperationException != null ? $" error {h.OperationException.Message}" : "");
            }
            catch (Exception e) { return "handle ? (" + e.Message + ")"; }
        }

        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.InitPartLoading)), HarmonyPrefix]
        static void TraceInitPartLoading(PartDesc Part) => LoadStep(Part, "InitPartLoading");

        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.GetNewRequestHandle)), HarmonyPostfix]
        static void TraceNewRequest(PartDesc Desc, bool Placeholder, PartsDatabase.PartRequest __result)
            => LoadStep(Desc, $"GetNewRequestHandle(placeholder {Placeholder}) -> {(__result == null ? "null" : HandleInfo(__result.Handle))}");

        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.AddRequest)), HarmonyPrefix]
        static void TraceAddRequest(PartsDatabase.PartRequest Request, bool Placeholder)
        {
            if (Request == null) return;
            LoadStep(Request.Desc, $"AddRequest(placeholder {Placeholder}) request placeholder {Request.Placeholder} complete {Request.Complete}, {HandleInfo(Request.Handle)}");
        }

        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.AddEmptyRequest)), HarmonyPrefix]
        static void TraceAddEmptyRequest(PartDesc Desc, bool Placeholder) => LoadStep(Desc, $"AddEmptyRequest(placeholder {Placeholder})");

        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.HasLoadedPart)), HarmonyPostfix]
        static void TraceHasLoaded(PartDesc Desc, PartsDatabase.LoadedPart Part, bool __result)
            => LoadStep(Desc, $"HasLoadedPart = {__result}" + (__result && Part != null ? $" (placeholder {Part.Placeholder}, prefab '{(Part.Prefab != null ? Part.Prefab.name : "null")}')" : ""));

        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.HasRequestedPart)), HarmonyPostfix]
        static void TraceHasRequested(PartDesc Desc, PartsDatabase.PartRequest Part, bool __result)
            => LoadStep(Desc, $"HasRequestedPart = {__result}" + (__result && Part != null ? $" (placeholder {Part.Placeholder}, complete {Part.Complete}, {HandleInfo(Part.Handle)})" : ""));

        [HarmonyPatch(typeof(PartsDatabase.LoadedPart), nameof(PartsDatabase.LoadedPart.SetPlaceholder)), HarmonyPrefix]
        static void TraceSetPlaceholder(PartsDatabase.LoadedPart __instance, bool IsPlaceholder)
            => LoadStep(__instance?.Desc, $"LoadedPart.SetPlaceholder({IsPlaceholder}), prefab '{(__instance?.Prefab != null ? __instance.Prefab.name : "null")}'");

        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.InstantiateLoadedPart)), HarmonyPrefix]
        static void TraceInstantiateLoaded(PartsDatabase.LoadedPart Part, bool ForLoad)
            => LoadStep(Part?.Desc, $"InstantiateLoadedPart(forLoad {ForLoad}) placeholder {Part?.Placeholder}");

        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.InstantiatePart),
            new[] { typeof(PartsDatabase.LoadedPart), typeof(PartInstance), typeof(Transform), typeof(bool) }), HarmonyPrefix]
        static void TraceInstantiateFromLoaded(PartsDatabase.LoadedPart LoadedPart, bool Placeholder)
            => LoadStep(LoadedPart?.Desc, $"InstantiatePart(LoadedPart, placeholder {Placeholder}) loaded placeholder {LoadedPart?.Placeholder}");

        [HarmonyPatch(typeof(PartsDatabase), nameof(PartsDatabase.LoadRequestedPart)), HarmonyPrefix]
        static void SeenLoadRequested(AsyncOperationHandle<GameObject> Handle) => Seen(Handle, "LoadRequestedPart");

        static void Seen(AsyncOperationHandle<GameObject> handle, string route)
        {
            try
            {
                var name = handle?.Result?.name;
                if (name == null) return;
                var ids = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(Registry.Parts.Values,
                    p => string.Equals(name, p.TemplatePrefabName, StringComparison.OrdinalIgnoreCase)), p => p.Id));
                if (ids.Count == 0) return;
                var line = $"[trace] {route} delivered template model '{name}' ({HandleInfo(handle)}), the model of {string.Join(", ", ids)}";
                if (_seenLoad.Add(line)) Registry.Log.LogInfo(line);
            }
            catch { }
        }
    }
}
