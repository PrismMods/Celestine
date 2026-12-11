namespace MelonLoader.Preferences;

public abstract class ValueValidator
{
    protected ValueValidator() { }

    public abstract bool IsValid(object value);
    public abstract object EnsureValid(object value);
}
