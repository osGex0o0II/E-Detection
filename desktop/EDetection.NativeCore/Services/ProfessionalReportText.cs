using System.Text;

namespace EDetection.NativeCore.Services;

/// <summary>
/// Text transformations shared by the writer and the archive validator.  The
/// report stores text exactly as composed; the workbook stores it XML-safe and
/// Excel-safe (formula prefixes and invalid XML characters).
/// </summary>
public static class ProfessionalReportText
{
    public static string PrepareCellText(string? value)
    {
        var cleaned = RemoveInvalidXmlCharacters(value ?? "");
        if (cleaned.Length == 0)
        {
            return cleaned;
        }

        var stripped = cleaned.TrimStart(' ');
        return cleaned[0] is '\t' or '\r' or '\n'
               || stripped.StartsWith("=", StringComparison.Ordinal)
               || stripped.StartsWith("+", StringComparison.Ordinal)
               || stripped.StartsWith("-", StringComparison.Ordinal)
               || stripped.StartsWith("@", StringComparison.Ordinal)
            ? $"'{cleaned}"
            : cleaned;
    }

    public static string RemoveInvalidXmlCharacters(string value)
    {
        var hasInvalid = false;
        foreach (var current in value)
        {
            if (!System.Xml.XmlConvert.IsXmlChar(current))
            {
                hasInvalid = true;
                break;
            }
        }

        if (!hasInvalid)
        {
            return value;
        }

        var builder = new StringBuilder(value.Length);
        for (var index = 0; index < value.Length; index++)
        {
            var current = value[index];
            if (index + 1 < value.Length
                && char.IsHighSurrogate(current)
                && char.IsLowSurrogate(value[index + 1])
                && System.Xml.XmlConvert.IsXmlSurrogatePair(value[index + 1], current))
            {
                builder.Append(current).Append(value[index + 1]);
                index++;
                continue;
            }

            if (System.Xml.XmlConvert.IsXmlChar(current))
            {
                builder.Append(current);
            }
        }

        return builder.ToString();
    }
}
