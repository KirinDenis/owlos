using System.Globalization;
using System.Text;
using Owlos.Application;

namespace Owlos.FirmwareCatalog;

/// <summary>
/// The catalog's drivers as C (firmware/components/owl_proto/owl_catalog.c):
/// for each driver its pins' roles, its options' defaults and the values it
/// declares, in the catalog's order. The same catalog always makes the same
/// bytes, with "\n" line ends.
/// </summary>
public static class CatalogC
{
    /// <summary>Where the file goes, from the repository's root.</summary>
    public const string Target = "firmware/components/owl_proto/owl_catalog.c";

    public static string Generate(Catalog catalog)
    {
        StringBuilder c = new StringBuilder();
        c.Append("// Made by server/tools/FirmwareCatalog from catalog/drivers.json: never edit it by hand,\n");
        c.Append("// run the tool again (dotnet run --project server/tools/FirmwareCatalog). The server's unit\n");
        c.Append("// tests fail when this file is not the tool's output.\n");
        c.Append("#include \"owl_catalog.h\"\n");
        c.Append("#include \"owl_proto.h\"\n");
        foreach (CatalogDriver d in catalog.Drivers)
        {
            string name = Name(d.Id);
            c.Append('\n');
            if (d.Pins.Count > 0)
            {
                c.Append("static const owl_cat_pin ").Append(name).Append("_pins[] = {\n");
                foreach (CatalogPin p in d.Pins)
                {
                    c.Append("    { ").Append(Text(p.Role)).Append(", ").Append(p.Optional ? '1' : '0').Append(" },\n");
                }

                c.Append("};\n");
            }

            if (d.Options.Count > 0)
            {
                c.Append("static const owl_cat_option ").Append(name).Append("_options[] = {\n");
                foreach (CatalogOption o in d.Options)
                {
                    c.Append("    { ").Append(Text(o.Key)).Append(", ").Append(o.Default.ToString(CultureInfo.InvariantCulture)).Append(" },\n");
                }

                c.Append("};\n");
            }

            if (d.Values.Count > 0)
            {
                c.Append("static const owl_cat_value ").Append(name).Append("_values[] = {\n");
                foreach (CatalogValue v in d.Values)
                {
                    c.Append("    { ").Append(Text(v.Name)).Append(", ").Append(Type(v.Type)).Append(", ")
                     .Append(v.Access == "write" ? '1' : '0').Append(", ").Append(Text(v.Unit)).Append(" },\n");
                }

                c.Append("};\n");
            }
        }

        c.Append("\nconst owl_cat_driver owl_catalog[] = {\n");
        foreach (CatalogDriver d in catalog.Drivers)
        {
            string name = Name(d.Id);
            c.Append("    { ").Append(Text(d.Id)).Append(", ").Append(Kind(d.Kind)).Append(",\n");
            c.Append("      ").Append(d.Pins.Count > 0 ? name + "_pins" : "NULL").Append(", ").Append(Count(d.Pins.Count)).Append(", ");
            c.Append(d.Options.Count > 0 ? name + "_options" : "NULL").Append(", ").Append(Count(d.Options.Count)).Append(", ");
            c.Append(d.Values.Count > 0 ? name + "_values" : "NULL").Append(", ").Append(Count(d.Values.Count)).Append(",\n");
            CatalogSize? s = d.Size;
            c.Append("      ").Append(Count(s?.Width ?? 0)).Append(", ").Append(Count(s?.Height ?? 0)).Append(", ")
             .Append(s is { Round: true } ? '1' : '0').Append(", ").Append(s is { Mono: true } ? '1' : '0').Append(" },\n");
        }

        c.Append("};\n\n");
        c.Append("const int owl_catalog_count = ").Append(Count(catalog.Drivers.Count)).Append(";\n");
        return c.ToString();
    }

    private static string Name(string id) => "d_" + id;

    private static string Count(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static string Kind(string kind)
    {
        switch (kind)
        {
            case "sensor":
                return "OWL_CAT_SENSOR";
            case "actuator":
                return "OWL_CAT_ACTUATOR";
            case "display":
                return "OWL_CAT_DISPLAY";
            case "link":
                return "OWL_CAT_LINK";
            default:
                throw new InvalidDataException($"A driver of kind '{kind}'.");
        }
    }

    private static string Type(string type)
    {
        switch (type)
        {
            case "text":
                return "OWL_TEXT";
            case "int":
                return "OWL_INT";
            case "float":
                return "OWL_FLOAT";
            case "bool":
                return "OWL_BOOL";
            default:
                throw new InvalidDataException($"A value of type '{type}'.");
        }
    }

    /// <summary>A C string: printable ASCII as it is, every other byte of its UTF-8 in octal.</summary>
    private static string Text(string s)
    {
        StringBuilder t = new StringBuilder("\"");
        foreach (byte b in Encoding.UTF8.GetBytes(s))
        {
            if (b == (byte)'"' || b == (byte)'\\')
            {
                t.Append('\\').Append((char)b);
            }
            else if (b >= 0x20 && b < 0x7F)
            {
                t.Append((char)b);
            }
            else
            {
                t.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
            }
        }

        return t.Append('"').ToString();
    }
}
