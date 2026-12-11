namespace MelonLoader;

public class MelonEvent<T1, T2> : MelonEventBase<LemonAction<T1, T2>>
{
    public void Invoke(T1 arg1, T2 arg2) => Invoke(a => a(arg1, arg2));
}
