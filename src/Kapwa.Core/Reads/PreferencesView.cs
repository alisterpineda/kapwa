namespace Kapwa.Core.Reads;

// A user's own preferences, by area.
public sealed record PreferencesView(SelfPreferenceView Self);

// Who the user says they are: a person in the tree, or null while they have chosen none.
public sealed record SelfPreferenceView(RelatedPersonView? Person);
