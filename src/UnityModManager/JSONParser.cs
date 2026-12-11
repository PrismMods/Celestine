using Newtonsoft.Json;

namespace TinyJson;

/// <summary>UMM bundles TinyJson; JALib reads Info.json with it.</summary>
public static class JSONParser
{
    public static T FromJson<T>(this string json) => JsonConvert.DeserializeObject<T>(json)!;
}
