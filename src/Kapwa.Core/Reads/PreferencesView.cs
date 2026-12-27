namespace Kapwa.Core.Reads;

// A user's own preferences, by area.
public sealed record PreferencesView(SelfPreferenceView Self);

// Who the user says they are: a person in the tree, or null while they have chosen none. Suggestion is who they may be, or
// null when nobody is suggested. AsksOnHome is whether the home page is to ask the user who they are.
public sealed record SelfPreferenceView(RelatedPersonView? Person, SelfSuggestionView? Suggestion, bool AsksOnHome);

// The people whose names match the account's full name: how many there are, and the first of them, as a person search gives them.
public sealed record SelfSuggestionView(int Total, IReadOnlyList<SearchHit> People);
