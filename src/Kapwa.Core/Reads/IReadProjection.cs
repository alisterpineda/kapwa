namespace Kapwa.Core.Reads;

// Every read a service returns to a caller passes through Project, so one place can shape what each audience sees.
// A null answer withholds the whole view; the projection never withholds a whole list or lookup result, only items inside it.
public interface IReadProjection
{
    T? Project<T>(AudienceRules rules, T value);
}
