using Kapwa.Core.Conclusions;

namespace Kapwa.Core.Links;

// The person a citation name stands for: an existing person or a new one made in the same batch, exactly one of the two.
public record PersonChoice(Guid? PersonId = null, NewPerson? Person = null);