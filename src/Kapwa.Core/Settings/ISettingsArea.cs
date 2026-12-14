namespace Kapwa.Core.Settings;

// An area of instance settings, stored as one row under its key. Each field's default is its initializer.
public interface ISettingsArea
{
    static abstract string Key { get; }
}
