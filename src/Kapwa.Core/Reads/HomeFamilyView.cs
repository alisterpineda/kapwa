namespace Kapwa.Core.Reads;

// The family a reader's home page shows. Kind is own (Own holds the reader's person with their parents and grandparents),
// starting (Starting holds the starting person with their spouses, children and grandchildren, and Surname the starting
// person's surname, or null when their name has none) or none. AsksWho is whether the page is to ask the reader who they
// are, which a shared password's session is told until it sends a person: its browser keeps whether the question was closed.
public sealed record HomeFamilyView(string Kind, string? Surname, bool AsksWho, PedigreeView? Own, DescendantsView? Starting);
