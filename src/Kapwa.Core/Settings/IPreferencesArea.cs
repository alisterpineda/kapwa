namespace Kapwa.Core.Settings;

// An area of a user's preferences, stored as one row per user under its key. Each field's default is its initializer.
public interface IPreferencesArea
{
    static abstract string Key { get; }
}
