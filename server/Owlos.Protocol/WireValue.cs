using System.Globalization;

namespace Owlos.Protocol;

/// <summary>
/// One value as it travels: text a str8, int an i32, float an f32, bool a u8.
/// To and from the server's one written form (invariant digits, a float's
/// shortest form - "21.3", never 21.2999992).
/// </summary>
public readonly record struct WireValue(ValueKind Kind, string Text, int Int, float Float, bool Bool)
{
    public static WireValue OfText(string text) => new(ValueKind.Text, text, 0, 0, false);

    public static WireValue OfInt(int value) => new(ValueKind.Int, "", value, 0, false);

    public static WireValue OfFloat(float value) => new(ValueKind.Float, "", 0, value, false);

    public static WireValue OfBool(bool value) => new(ValueKind.Bool, "", 0, 0, value);

    public void Write(WireWriter w)
    {
        switch (Kind)
        {
            case ValueKind.Int:
                w.I32(Int);
                break;
            case ValueKind.Float:
                w.F32(Float);
                break;
            case ValueKind.Bool:
                w.U8(Bool ? (byte)1 : (byte)0);
                break;
            default:
                w.Str8(Text);
                break;
        }
    }

    public static WireValue Read(WireReader r, ValueKind kind)
    {
        switch (kind)
        {
            case ValueKind.Int:
                return OfInt(r.I32());
            case ValueKind.Float:
                return OfFloat(r.F32());
            case ValueKind.Bool:
                return OfBool(r.U8() != 0);
            case ValueKind.Text:
                return OfText(r.Str8());
            default:
                throw new ProtocolException($"No value kind {(byte)kind}.");
        }
    }

    /// <summary>The value as the server writes it; null for a float that is no number (a sensor's NaN).</summary>
    public string? ToInvariant()
    {
        switch (Kind)
        {
            case ValueKind.Int:
                return Int.ToString(CultureInfo.InvariantCulture);
            case ValueKind.Float:
                if (!float.IsFinite(Float))
                {
                    return null;
                }

                return Float.ToString(CultureInfo.InvariantCulture);
            case ValueKind.Bool:
                return Bool ? "true" : "false";
            default:
                return Text;
        }
    }

    /// <summary>A value the server has (already in its one written form) for the wire; null when it does not fit the kind's bytes.</summary>
    public static WireValue? FromInvariant(ValueKind kind, string text)
    {
        switch (kind)
        {
            case ValueKind.Int:
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i))
                {
                    return OfInt(i);
                }

                return null;
            case ValueKind.Float:
                if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && float.IsFinite(f))
                {
                    return OfFloat(f);
                }

                return null;
            case ValueKind.Bool:
                if (text == "true")
                {
                    return OfBool(true);
                }

                if (text == "false")
                {
                    return OfBool(false);
                }

                return null;
            default:
                if (!WireWriter.Str8Fits(text))
                {
                    return null;
                }

                return OfText(text);
        }
    }
}
