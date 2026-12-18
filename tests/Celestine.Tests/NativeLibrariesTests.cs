using System;
using System.IO;
using System.Runtime.InteropServices;
using Celestine;
using Mono.Cecil;
using NUnit.Framework;

namespace Celestine.Tests;

[TestFixture]
public class NativeLibrariesTests
{
    // build.sh puts a library exporting celestine_region_prot beside the tests: the macOS JIT helper, or on Linux a
    // stand-in (tests/native/twin.c).
    static readonly bool Mac = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
    static string Ext => Mac ? ".dylib" : ".so";

    // A mod is loaded from bytes, so Mono has no folder to look for its library in.
    [TestCase("twin")]
    [TestCase("libtwin")]
    [TestCase("libtwin+ext")]
    public void A_mods_library_is_found_beside_its_dll(string import)
    {
        import = import.Replace("+ext", Ext);
        var helper = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Mac ? "libcelestine_jit.dylib" : "libcelestine_twin.so");
        if (!File.Exists(helper) || Environment.OSVersion.Platform != PlatformID.Unix) Assert.Ignore("needs the helper library build.sh makes");
        var dir = Path.Combine(Path.GetTempPath(), "cel-native-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.Copy(helper, Path.Combine(dir, "libtwin" + Ext));
            var dll = Path.Combine(dir, "Importer.dll");
            WriteImporter(dll, import);
            ModAssemblies.Init(Path.Combine(dir, "Cache"), new ListLog());
            var method = ModAssemblies.Load(dll).GetType("Importer").GetMethod("celestine_region_prot");
            Assert.That(method.Invoke(null, new object[] { IntPtr.Zero }), Is.EqualTo(-1)); // no memory at address 0
        }
        finally { Directory.Delete(dir, true); }
    }

    static void WriteImporter(string path, string import)
    {
        using var asm = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("Importer" + Guid.NewGuid().ToString("N"), new Version(1, 0)), "Importer", ModuleKind.Dll);
        var m = asm.MainModule;
        var type = new TypeDefinition("", "Importer", TypeAttributes.Public | TypeAttributes.Class, m.TypeSystem.Object);
        m.Types.Add(type);
        var lib = new ModuleReference(import);
        m.ModuleReferences.Add(lib);
        var f = new MethodDefinition("celestine_region_prot", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.PInvokeImpl, m.TypeSystem.Int32)
        {
            IsPreserveSig = true,
            PInvokeInfo = new PInvokeInfo(PInvokeAttributes.CallConvCdecl, "celestine_region_prot", lib),
        };
        f.Parameters.Add(new ParameterDefinition(m.TypeSystem.IntPtr));
        type.Methods.Add(f);
        asm.Write(path);
    }
}
