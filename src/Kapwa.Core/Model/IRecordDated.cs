namespace Kapwa.Core.Model;

// A dated row that also keeps its date in the record's own words: a source or a citation.
public interface IRecordDated : IDated
{
    string? DateAsWritten { get; set; }
}
