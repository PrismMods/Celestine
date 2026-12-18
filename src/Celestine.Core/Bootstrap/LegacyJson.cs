using System;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace Celestine;

/// <summary>
/// Json.NET tries its built-in converters on every type it reads or writes. Three of them (DataSet, DataTable,
/// SqlBinary) name System.Data, which ADOFAI 1.8.0 doesn't ship: their CanConvert can't compile there, so every
/// object Json.NET handles throws FileNotFoundException, for Celestine and for mods. Each such converter is
/// swapped for one that converts nothing.
/// </summary>
internal static class LegacyJson
{
    /// <returns>How many converters were swapped.</returns>
    internal static int DisarmBrokenConverters()
    {
        var field = typeof(DefaultContractResolver).GetField("BuiltInConverters", BindingFlags.NonPublic | BindingFlags.Static);
        if (field?.GetValue(null) is not JsonConverter[] list) return 0;
        int n = 0;
        for (int i = 0; i < list.Length; i++)
        {
            try { list[i].CanConvert(typeof(object)); }
            catch (Exception) { list[i] = new Nothing(); n++; }
        }
        return n;
    }

    sealed class Nothing : JsonConverter
    {
        public override bool CanConvert(Type objectType) => false;
        public override object? ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer) => throw new NotSupportedException();
        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer) => throw new NotSupportedException();
    }
}
