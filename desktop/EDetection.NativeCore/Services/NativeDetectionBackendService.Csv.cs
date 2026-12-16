using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text;
using System.Text.Json;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

public sealed partial class NativeDetectionBackendService : IDetectionBackendService
{
    // A trailing annotation such as "(A)", "(°C)" or "（kW）" states the unit, not
    // the phase.  It is removed before any phase token is matched so the ampere
    // unit in "B相电流(A)" can never be read as evidence of phase A.
    private static string StripUnitAnnotation(string header)
    {
        var value = header.Trim();
        while (value.Length > 2)
        {
            var open = value[^1] switch
            {
                ')' => '(',
                ']' => '[',
                '）' => '（',
                '】' => '【',
                _ => '\0',
            };
            if (open == '\0')
            {
                return value;
            }

            var openIndex = value.LastIndexOf(open);
            if (openIndex <= 0)
            {
                // The whole header is one annotation - keep it rather than
                // reduce the column to an empty name.
                return value;
            }

            value = value[..openIndex].TrimEnd();
        }

        return value;
    }

    private static bool IsLatinAlphanumeric(char value) =>
        value is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9');

    // Matches <token> only where it is not glued to another latin letter or
    // digit, so "Uab" matches "Uab" and "Uab电压" but never "Ua"; and a bare
    // "A" is never treated as a phase marker on its own.  Bare Ua/Ub/Uc are
    // phase voltages (220 V), not the Uab/Ubc/Uca line voltages this tool
    // measures, so they are deliberately not aliases.
    private static bool ContainsLatinToken(string value, string token)
    {
        var start = 0;
        while (start <= value.Length - token.Length)
        {
            var index = value.IndexOf(token, start, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return false;
            }

            var after = index + token.Length;
            if ((index == 0 || !IsLatinAlphanumeric(value[index - 1]))
                && (after >= value.Length || !IsLatinAlphanumeric(value[after])))
            {
                return true;
            }

            start = index + 1;
        }

        return false;
    }

    private static string NormalizeColumnName(string header)
    {
        var normalized = StripUnitAnnotation(header);
        if (ContainsLatinToken(normalized, "Uab")
            || normalized.Contains("A相电压", StringComparison.Ordinal)
            || normalized.Contains("电压A相", StringComparison.Ordinal))
        {
            return "Uab";
        }

        if (ContainsLatinToken(normalized, "Ubc")
            || normalized.Contains("B相电压", StringComparison.Ordinal)
            || normalized.Contains("电压B相", StringComparison.Ordinal))
        {
            return "Ubc";
        }

        if (ContainsLatinToken(normalized, "Uca")
            || normalized.Contains("C相电压", StringComparison.Ordinal)
            || normalized.Contains("电压C相", StringComparison.Ordinal))
        {
            return "Uca";
        }

        if (ContainsLatinToken(normalized, "Ia")
            || normalized.Contains("A相电流", StringComparison.Ordinal)
            || normalized.Contains("电流A相", StringComparison.Ordinal))
        {
            return "Ia";
        }

        if (ContainsLatinToken(normalized, "Ib")
            || normalized.Contains("B相电流", StringComparison.Ordinal)
            || normalized.Contains("电流B相", StringComparison.Ordinal))
        {
            return "Ib";
        }

        if (ContainsLatinToken(normalized, "Ic")
            || normalized.Contains("C相电流", StringComparison.Ordinal)
            || normalized.Contains("电流C相", StringComparison.Ordinal))
        {
            return "Ic";
        }

        if (normalized.Contains("有功", StringComparison.Ordinal))
        {
            return "有功功率";
        }

        if (normalized.Contains("无功", StringComparison.Ordinal))
        {
            return "无功功率";
        }

        if (normalized.Contains("功率因数", StringComparison.Ordinal)
            || ContainsLatinToken(normalized, "PF"))
        {
            return "功率因数";
        }

        // A temperature column is rule-evaluated only when it names a phase.
        // Ambient, oil and cabinet temperatures are different physical
        // quantities with different limits, so they fall through to their own
        // name and are never averaged into a winding-temperature reading.
        if (ContainsLatinToken(normalized, "Ta")
            || normalized.Contains("A相温", StringComparison.Ordinal)
            || normalized.Contains("温度A相", StringComparison.Ordinal))
        {
            return "A相温度";
        }

        if (ContainsLatinToken(normalized, "Tb")
            || normalized.Contains("B相温", StringComparison.Ordinal)
            || normalized.Contains("温度B相", StringComparison.Ordinal))
        {
            return "B相温度";
        }

        if (ContainsLatinToken(normalized, "Tc")
            || normalized.Contains("C相温", StringComparison.Ordinal)
            || normalized.Contains("温度C相", StringComparison.Ordinal))
        {
            return "C相温度";
        }

        return normalized;
    }

    private static bool IsVoltageColumn(string normalizedHeader) =>
        normalizedHeader is "Uab" or "Ubc" or "Uca";

    // 数据恒定 scope 1/3 is defined on line-to-line voltages only.  Legacy
    // aliases such as Ua / Ub / Uc or A相电压 may denote 220 V phase voltage;
    // accepting them as 380 V line voltage would both misclassify the
    // measurement and produce false constant/freeze results.
    private static bool IsLineVoltageColumn(string normalizedHeader, string rawHeader) =>
        normalizedHeader is "Uab" or "Ubc" or "Uca"
        && ContainsLatinToken(StripUnitAnnotation(rawHeader), normalizedHeader);

    private static bool IsCurrentColumn(string normalizedHeader) =>
        normalizedHeader is "Ia" or "Ib" or "Ic";

    private static bool IsTemperatureColumn(string normalizedHeader) =>
        normalizedHeader is "A相温度" or "B相温度" or "C相温度";

    private static bool IsKeyParameterColumn(string normalizedHeader) =>
        normalizedHeader is "Uab" or "Ubc" or "Uca" or "Ia" or "Ib" or "Ic";

    // Every column the rule engine reads.  Only these need an unambiguous
    // header-to-measurement mapping; free-text columns are carried through.
    private static bool IsRuleEvaluatedColumn(string normalizedHeader) =>
        IsKeyParameterColumn(normalizedHeader)
        || IsTemperatureColumn(normalizedHeader)
        || normalizedHeader is "有功功率" or "无功功率" or "功率因数";

    private static double Median(IEnumerable<double> values)
    {
        var ordered = values.Order().ToList();
        if (ordered.Count == 0)
        {
            return 0;
        }

        var middle = ordered.Count / 2;
        return ordered.Count % 2 == 1
            ? ordered[middle]
            : (ordered[middle - 1] + ordered[middle]) / 2.0;
    }
}
