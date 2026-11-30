using Kapwa.Core;

namespace Kapwa.Core.Reads;

// Every read a service returns to a caller passes through Project, so one place can shape what each actor sees.
public interface IReadProjection
{
    T Project<T>(Actor actor, T value);
}