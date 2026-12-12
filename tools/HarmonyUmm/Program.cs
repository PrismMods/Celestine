// HarmonyUmm.exe --harmonyx <in 0Harmony.dll> <folder of its dependencies> <out>
// Writes HarmonyX as 0HarmonyX, so that 0Harmony, the name UMM mods reference, is free for the build below.
// HarmonyUmm.exe <in 0Harmony.dll> <Celestine.Core.dll> <out>
// Writes Lib.Harmony 2.3.6 (what UMM 0.32.4 ships) as 0Harmony, the Harmony that UMM mods bind to under Celestine. Its native
// detours and patch records go to Celestine.UmmBridge, so one MonoMod/HarmonyX runtime owns every method entry.
// Everything else is left as it was. Ported from UMMBridge's AssemblyInterceptor (MIT, Copyright (c) 2026
// HitMargin: LoadUmmHarmonyAs_UMM, InjectPatchInfoSync, RedirectNativeDetours), run at build time instead of in game.
using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

if (args.Length == 4 && args[0] == "--harmonyx")
{
    using var resolver = new DefaultAssemblyResolver();
    resolver.AddSearchDirectory(args[2]);
    using var hx = AssemblyDefinition.ReadAssembly(args[1], new ReaderParameters { AssemblyResolver = resolver });
    hx.Name.Name = "0HarmonyX";
    hx.MainModule.Name = "0HarmonyX.dll";
    hx.Write(args[3]);
    Console.WriteLine($"{args[3]}: 0HarmonyX {hx.Name.Version}");
    return 0;
}
if (args.Length != 3)
{
    Console.Error.WriteLine("usage: HarmonyUmm.exe <in 0Harmony.dll> <Celestine.Core.dll> <out>");
    return 2;
}

using var core = ModuleDefinition.ReadModule(args[1]);
var bridgeDef = core.GetType("Celestine.UmmBridge") ?? throw new Exception("Celestine.UmmBridge not found in " + args[1]);

using var asm = AssemblyDefinition.ReadAssembly(args[0]);
var module = asm.MainModule;
asm.Name = new AssemblyNameDefinition("0Harmony", asm.Name.Version); // no public key: modified, so no longer Harmony's signed identity
module.Name = "0Harmony.dll";
var coreRef = new AssemblyNameReference(core.Assembly.Name.Name, core.Assembly.Name.Version);
module.AssemblyReferences.Add(coreRef);
var bridge = new TypeReference("Celestine", "UmmBridge", module, coreRef);

// PatchTools.DetourMethod and AccessTools.Identifiable are the only places HarmonyLib reaches the MonoMod.Core
// merged into 0Harmony (no Arm64 backend). Their bodies become a call to Celestine's engine.
ReplaceBody(Site("HarmonyLib.PatchTools", "DetourMethod", "System.Void", "System.Reflection.MethodBase", "System.Reflection.MethodBase").Single(), "DetourNative");
ReplaceBody(Site("HarmonyLib.AccessTools", "Identifiable", "System.Reflection.MethodInfo", "System.Reflection.MethodInfo").Single(), "Identifiable");

// Patch, Unpatch, PatchAll and unpatch jobs all reach UpdateWrapper. Prologue:
//   var r = UmmBridge.RouteConflictUpdateWrapper(original, patchInfo); if (r != null) return r;
var wrappers = Site("HarmonyLib.PatchFunctions", "UpdateWrapper", "System.Reflection.MethodInfo", "System.Reflection.MethodBase", "HarmonyLib.PatchInfo");
var route = Hook("RouteConflictUpdateWrapper");
foreach (var m in wrappers)
{
    var il = m.Body.GetILProcessor();
    var first = m.Body.Instructions[0];
    var pop = il.Create(OpCodes.Pop);
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_1));
    il.InsertBefore(first, il.Create(OpCodes.Call, route));
    il.InsertBefore(first, il.Create(OpCodes.Dup));
    il.InsertBefore(first, il.Create(OpCodes.Brfalse, pop));
    il.InsertBefore(first, il.Create(OpCodes.Ret));
    il.InsertBefore(first, pop);
}

// Every change to Harmony's registry is stored here. The call goes first, not last, and uses short-form ldargs:
// JALib reverse-patches this method into (original, patchInfo) and (original, replacement) copies. The first keeps
// the instructions before the `originals` field with ldarg.2 turned into ldarg.1, so it keeps this call; the
// second keeps the instructions from `originals` on, where an ldarg.2 would read past its two arguments.
var update = Site("HarmonyLib.HarmonySharedState", "UpdatePatchInfo", "System.Void", "System.Reflection.MethodBase", "System.Reflection.MethodInfo", "HarmonyLib.PatchInfo").Single();
{
    var il = update.Body.GetILProcessor();
    var first = update.Body.Instructions[0];
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_2));
    il.InsertBefore(first, il.Create(OpCodes.Call, Hook("OnPatchInfoUpdated")));
}

// Harmony.Patch(original, ...) starts with: original = UmmBridge.CorrectTarget(original);
{
    var patch = module.GetType("HarmonyLib.Harmony").Methods.Single(m => m.Name == "Patch" && !m.IsStatic
        && m.Parameters.Count == 5 && m.Parameters[0].ParameterType.FullName == "System.Reflection.MethodBase");
    var il = patch.Body.GetILProcessor();
    var first = patch.Body.Instructions[0];
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_1));
    il.InsertBefore(first, il.Create(OpCodes.Call, Hook("CorrectTarget")));
    il.InsertBefore(first, il.Create(OpCodes.Starg_S, patch.Parameters[0]));
}

asm.Write(args[2]);
Console.WriteLine($"{args[2]}: 0Harmony {asm.Name.Version}, {wrappers.Count} UpdateWrapper overload(s) routed");
return 0;

// Every method of that name, each of which must have exactly that shape: a changed one fails the build here
// instead of emitting IL that only breaks in game.
System.Collections.Generic.List<MethodDefinition> Site(string type, string name, string returns, params string[] parameters)
{
    var found = module.GetType(type)?.Methods.Where(m => m.Name == name).ToList() ?? new();
    if (found.Count == 0) throw new Exception($"{type}.{name} not found");
    foreach (var m in found)
        if (!m.IsStatic || !m.HasBody || m.ReturnType.FullName != returns
            || !m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(parameters))
            throw new Exception($"{m.FullName}: expected static {returns} {name}({string.Join(", ", parameters)})");
    return found;
}

// A reference to UmmBridge.<name>, its signature taken from Celestine.Core and its corlib types bound to
// 0Harmony's own mscorlib (Celestine.Core's are netstandard's, which 0Harmony does not reference).
MethodReference Hook(string name)
{
    var def = bridgeDef.Methods.Single(m => m.Name == name && m.IsStatic && m.IsPublic);
    var r = new MethodReference(name, Corlib(def.ReturnType), bridge);
    foreach (var p in def.Parameters) r.Parameters.Add(new ParameterDefinition(p.Name, ParameterAttributes.None, Corlib(p.ParameterType)));
    return r;
}

TypeReference Corlib(TypeReference t) => t.MetadataType switch
{
    MetadataType.Void => module.TypeSystem.Void,
    MetadataType.Object => module.TypeSystem.Object,
    _ when t.Namespace.StartsWith("System") => new TypeReference(t.Namespace, t.Name, module, module.TypeSystem.CoreLibrary),
    _ => throw new Exception($"UmmBridge hook type {t.FullName} is not a corlib type"),
};

// Body becomes: load every argument, call UmmBridge.<hook>, ret.
void ReplaceBody(MethodDefinition method, string hook)
{
    var body = method.Body;
    body.Instructions.Clear();
    body.ExceptionHandlers.Clear();
    body.Variables.Clear();
    var il = body.GetILProcessor();
    foreach (var p in method.Parameters) il.Emit(OpCodes.Ldarg, p);
    il.Emit(OpCodes.Call, Hook(hook));
    il.Emit(OpCodes.Ret);
}
