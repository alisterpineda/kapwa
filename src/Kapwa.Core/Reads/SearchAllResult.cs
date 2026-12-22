namespace Kapwa.Core.Reads;

// What one text finds in every kind, each kind's group as its own search or list answers it.
public sealed record SearchAllResult(SearchResult Persons, CitationListResult Citations, SearchResult ResearchNotes, SearchResult Places, SearchResult Sources, SearchResult Repositories, SearchResult Files);
