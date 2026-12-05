namespace Kapwa.Core.Model;

// A row that carries a date as written, a normalised date and what the server parsed from it.
public interface IDated
{
    string? DateAsWritten { get; set; }

    string? Date { get; set; }

    DateOnly? SortDate { get; set; }

    DateOnly? SortDateEnd { get; set; }

    string? DateQualifier { get; set; }

    string Calendar { get; set; }
}