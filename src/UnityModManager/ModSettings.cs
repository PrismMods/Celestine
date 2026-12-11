using System;
using System.IO;
using System.Text;
using System.Xml.Serialization;
using Celestine;

namespace UnityModManagerNet;

public partial class UnityModManager
{
    /// <summary>
    /// Base for a mod's settings: XmlSerializer XML at <see cref="GetPath"/>, &lt;mod folder&gt;/Settings.xml unless
    /// the mod overrides it, the same file and format UMM uses, so existing settings carry over.
    /// </summary>
    public class ModSettings
    {
        public virtual void Save(ModEntry modEntry) => Write(this, GetType(), modEntry, null);

        public virtual string GetPath(ModEntry modEntry) => System.IO.Path.Combine(modEntry.Path, "Settings.xml");

        public static void Save<T>(T data, ModEntry modEntry) where T : ModSettings, new() => Write(data, typeof(T), modEntry, null);

        public static void Save<T>(T data, ModEntry modEntry, XmlAttributeOverrides? attributes) where T : ModSettings, new()
            => Write(data, typeof(T), modEntry, attributes);

        public static T Load<T>(ModEntry modEntry) where T : ModSettings, new() => Load<T>(modEntry, null);

        /// <summary>The saved settings, or a new T when there is no file or it cannot be read (logged).</summary>
        public static T Load<T>(ModEntry modEntry, XmlAttributeOverrides? attributes) where T : ModSettings, new()
        {
            var t = new T();
            var path = t.GetPath(modEntry);
            if (!File.Exists(path)) return t;
            try
            {
                using var r = File.OpenRead(path);
                return (T)Serializer(typeof(T), attributes).Deserialize(r);
            }
            catch (Exception e)
            {
                modEntry.Logger.Error("can't read " + path);
                modEntry.Logger.LogException(e);
                return t;
            }
        }

        // XmlSerializer(type, overrides) skips the serializer cache: on Mono each call emits a new assembly, so only with overrides.
        static XmlSerializer Serializer(Type type, XmlAttributeOverrides? attributes) =>
            attributes == null ? new XmlSerializer(type) : new XmlSerializer(type, attributes);

        // Atomically: a crash mid-write must not lose the old settings.
        static void Write(ModSettings data, Type type, ModEntry modEntry, XmlAttributeOverrides? attributes)
        {
            var path = data.GetPath(modEntry);
            try
            {
                var utf8 = new UTF8Encoding(false);
                var ms = new MemoryStream();
                using (var w = new StreamWriter(ms, utf8)) Serializer(type, attributes).Serialize(w, data);
                AtomicFile.WriteAllText(path, utf8.GetString(ms.ToArray()));
            }
            catch (Exception e)
            {
                modEntry.Logger.Error("can't save " + path);
                modEntry.Logger.LogException(e);
            }
        }
    }
}
