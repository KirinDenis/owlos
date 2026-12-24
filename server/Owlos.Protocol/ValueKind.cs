namespace Owlos.Protocol;

/// <summary>A value's type on the wire (DECLARE): what its bytes are in a REPORT and a SET.</summary>
public enum ValueKind : byte
{
    Text = 0,
    Int = 1,
    Float = 2,
    Bool = 3,
}
