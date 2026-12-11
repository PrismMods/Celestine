namespace MelonLoader;

/// <summary>The loaded Melon of type <typeparamref name="T"/>.</summary>
public static class Melon<T> where T : MelonBase
{
    public static T Instance
    {
        get
        {
            foreach (var m in MelonBase.Registered)
                if (m is T t) return t;
            return null!;
        }
    }

    public static MelonLogger.Instance Logger => Instance?.LoggerInstance!;
}
