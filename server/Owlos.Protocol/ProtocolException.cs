namespace Owlos.Protocol;

/// <summary>A body that is not what its type says: too short, a string that is not UTF-8, a value never declared.</summary>
public sealed class ProtocolException : Exception
{
    public ProtocolException(string message)
        : base(message)
    {
    }
}
