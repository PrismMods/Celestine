using System;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using NUnit.Framework;

namespace Celestine.Tests;

[TestFixture]
public class LegacyJsonTests
{
    // Stands in for DataSetConverter on ADOFAI 1.8.0, whose CanConvert can't compile without System.Data.
    sealed class Unloadable : JsonConverter
    {
        public override bool CanConvert(Type objectType) => throw new System.IO.FileNotFoundException("System.Data");
        public override object? ReadJson(JsonReader r, Type t, object? v, JsonSerializer s) => null;
        public override void WriteJson(JsonWriter w, object? v, JsonSerializer s) { }
    }

    [Test]
    public void A_converter_that_cannot_load_is_swapped_and_Json_works()
    {
        var list = (JsonConverter[])typeof(DefaultContractResolver)
            .GetField("BuiltInConverters", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null);
        var kept = list[0];
        list[0] = new Unloadable();
        try
        {
            Assert.That(LegacyJson.DisarmBrokenConverters(), Is.EqualTo(1));
            Assert.That(list[0].CanConvert(typeof(object)), Is.False);
            Assert.That(JsonConvert.SerializeObject(new { a = 1 }), Is.EqualTo("{\"a\":1}"));
        }
        finally { list[0] = kept; }
    }
}
