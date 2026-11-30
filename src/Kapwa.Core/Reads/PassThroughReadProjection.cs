namespace Kapwa.Core.Reads;

public class PassThroughReadProjection : IReadProjection
{
    public T Project<T>(Actor actor, T value) => value;
}