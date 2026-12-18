using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Celestine;

/// <summary>
/// Mono looks for a [DllImport] library in the folder of the assembly that asks for it. A mod loaded from bytes has no
/// folder, so its libraries would not be found, or a copy elsewhere would be: Overlayer opens V8 from UserLibs itself and
/// also copies it beside the game, and V8 aborts the game when both copies are in the process. This gives Mono the paths
/// the folder would have given it.
/// </summary>
internal static class NativeLibraries
{
    delegate void InsertFn(IntPtr image, string dll, string? func, string target, string? targetFunc);
    delegate IntPtr ImageFn(IntPtr assembly);
    static InsertFn? _insert;
    static ImageFn? _image;

    internal static void Map(Assembly asm, string path)
    {
        var mac = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
        var windows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        var files = Directory.GetFiles(Path.GetDirectoryName(path)!)
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is var e && (mac ? e is ".dylib" or ".bundle" : e == (windows ? ".dll" : ".so")))
            .ToList();
        if (files.Count == 0) return;

        Bind(mac, windows);
        // The runtime's handle of an assembly, which has no public accessor: on Assembly or RuntimeAssembly, by Mono version.
        FieldInfo? field = null;
        for (var t = asm.GetType(); t != null && field == null; t = t.BaseType)
            field = t.GetField("_mono_assembly", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        if (field == null) throw new MissingFieldException("Assembly", "_mono_assembly");
        var image = _image!((IntPtr)field.GetValue(asm));
        foreach (var f in files)
        {
            // The spellings Mono tries for a library: the file's name, without its extension, and without "lib" too.
            var stem = Path.GetFileNameWithoutExtension(f);
            _insert!(image, Path.GetFileName(f), null, f, null);
            _insert(image, stem, null, f, null);
            if (!windows && stem.StartsWith("lib", StringComparison.Ordinal)) _insert(image, stem.Substring(3), null, f, null);
        }
    }

    static void Bind(bool mac, bool windows)
    {
        if (_insert != null) return;
        if (windows) { _image = mono_assembly_get_image; _insert = mono_dllmap_insert; return; }
        // "__Internal" finds only functions in libraries opened for everyone, and Unity's player opens its Mono
        // privately on macOS and Linux, so ask Mono's own file (Doorstop says where it is). Without Doorstop, null is
        // the process itself.
        var path = Environment.GetEnvironmentVariable("DOORSTOP_MONO_LIB_PATH");
        var mono = mac ? dlopen(path, 1 /* RTLD_LAZY */) : DlopenLinux(path, 1 /* RTLD_LAZY */);
        _image = Sym<ImageFn>(mono, "mono_assembly_get_image", mac);
        _insert = Sym<InsertFn>(mono, "mono_dllmap_insert", mac);
    }

    static T Sym<T>(IntPtr lib, string name, bool mac) where T : Delegate
    {
        var p = lib == IntPtr.Zero ? lib : mac ? dlsym(lib, name) : DlsymLinux(lib, name);
        return p != IntPtr.Zero ? Marshal.GetDelegateForFunctionPointer<T>(p) : throw new EntryPointNotFoundException(name);
    }

    [DllImport("__Internal")] static extern void mono_dllmap_insert(IntPtr image, string dll, string? func, string target, string? targetFunc);
    [DllImport("__Internal")] static extern IntPtr mono_assembly_get_image(IntPtr assembly);
    [DllImport("libSystem.B.dylib")] static extern IntPtr dlopen(string? path, int mode);
    [DllImport("libSystem.B.dylib")] static extern IntPtr dlsym(IntPtr handle, string name);
    // libdl.so.2, not libc: glibc before 2.34 has dlopen only there, and later ones keep it as a stub.
    [DllImport("libdl.so.2", EntryPoint = "dlopen")] static extern IntPtr DlopenLinux(string? path, int mode);
    [DllImport("libdl.so.2", EntryPoint = "dlsym")] static extern IntPtr DlsymLinux(IntPtr handle, string name);
}
