using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>
/// Excel 셀 문자열을 필드 자료형의 값으로 바꾼다.
/// - 빈 셀 : 숫자 0, bool false, enum 0, string은 빈 문자열(""), 배열은 빈 배열
///   string이 아닌 자료형(배열 포함)은 공백만 있는 셀도 빈 셀로 본다. (string은 공백도 값이다)
/// - bool : true / false (대소문자 구분 없음)
/// - enum : 값의 이름 (대소문자 구분)
/// - GenEnum : 항목 이름 (대소문자 구분). 값은 번호(long). None은 0
/// - string : "..."로 감쌀 수 있다. 감싼 경우 따옴표를 제거하고 ""는 "로 바꾼다.
/// - 배열 : [1,2,3], [[1,2],[3]] 형태. 원소 앞뒤 공백은 제거한다. string 원소는 "..."로 감싸면 , [ ] 도 넣을 수 있다.
/// 결과 값은 byte, short, int, long, float, double, bool, string, enum 값이며 배열은 object[]이다.
/// </summary>
public static class DataTableValueParser
{
    /// <summary>
    /// 셀 문자열을 값으로 바꾼다. 실패하면 error에 이유를 넣고 false.
    /// </summary>
    public static bool TryParse(DataTableFieldType type, string text, out object value, out string error)
    {
        value = null;
        error = null;

        bool isString = type.Rank == 0 && type.BaseType == DataTableBaseType.String;
        if (string.IsNullOrEmpty(text) || (!isString && text.Trim().Length == 0))
        {
            value = GetDefaultValue(type);
            return true;
        }

        if (type.Rank == 0)
            return TryParseElement(type, text, false, out value, out error);

        int position = 0;
        if (!TryParseArray(type, text, type.Rank, ref position, out value, out error))
            return false;

        SkipWhiteSpace(text, ref position);
        if (position < text.Length)
        {
            error = string.Format("배열 뒤에 해석할 수 없는 문자가 있습니다. ({0}번째 문자 '{1}')", position + 1, text[position]);
            return false;
        }

        return true;
    }

    /// <summary>
    /// 빈 셀의 값. 숫자/bool/enum은 자료형의 기본값, string은 빈 문자열, 배열은 빈 배열. (null은 만들지 않는다)
    /// </summary>
    public static object GetDefaultValue(DataTableFieldType type)
    {
        if (type.Rank > 0)
            return new object[0];

        switch (type.BaseType)
        {
            case DataTableBaseType.Byte: return (byte)0;
            case DataTableBaseType.Short: return (short)0;
            case DataTableBaseType.Int: return 0;
            case DataTableBaseType.Long: return 0L;
            case DataTableBaseType.Float: return 0f;
            case DataTableBaseType.Double: return 0d;
            case DataTableBaseType.Bool: return false;
            case DataTableBaseType.String: return string.Empty;
            case DataTableBaseType.Enum: return Enum.ToObject(type.EnumType, 0);
            case DataTableBaseType.GenEnum: return 0L;
            default: throw new ArgumentOutOfRangeException();
        }
    }

    private static bool TryParseArray(DataTableFieldType type, string text, int rank, ref int position, out object value, out string error)
    {
        value = null;
        error = null;

        SkipWhiteSpace(text, ref position);
        if (position >= text.Length || text[position] != '[')
        {
            error = string.Format("배열은 [ ]로 감싸야 합니다. ({0}차원 배열)", rank);
            return false;
        }

        position++;
        List<object> items = new List<object>();

        SkipWhiteSpace(text, ref position);
        if (position < text.Length && text[position] == ']')
        {
            position++;
            value = items.ToArray();
            return true;
        }

        while (true)
        {
            object item;
            if (rank > 1)
            {
                if (!TryParseArray(type, text, rank - 1, ref position, out item, out error))
                    return false;
            }
            else if (!TryParseArrayElement(type, text, ref position, out item, out error))
            {
                return false;
            }

            items.Add(item);

            SkipWhiteSpace(text, ref position);
            if (position >= text.Length)
            {
                error = "배열이 ]로 닫히지 않았습니다.";
                return false;
            }

            char c = text[position];
            position++;
            if (c == ']')
                break;

            if (c != ',')
            {
                error = string.Format("배열 원소 사이에는 ,가 필요합니다. ({0}번째 문자 '{1}')", position, c);
                return false;
            }
        }

        value = items.ToArray();
        return true;
    }

    private static bool TryParseArrayElement(DataTableFieldType type, string text, ref int position, out object value, out string error)
    {
        value = null;
        error = null;

        SkipWhiteSpace(text, ref position);
        if (position < text.Length && text[position] == '"')
        {
            if (!TryReadQuoted(text, ref position, out string quoted, out error))
                return false;

            return TryParseElement(type, quoted, true, out value, out error);
        }

        int start = position;
        while (position < text.Length)
        {
            char c = text[position];
            if (c == ',' || c == ']')
                break;

            if (c == '[' || c == '"')
            {
                error = string.Format("배열 원소에 '{0}'를 쓰려면 \"...\"로 감싸야 합니다.", c);
                return false;
            }

            position++;
        }

        string token = text.Substring(start, position - start).Trim();
        if (token.Length == 0)
        {
            error = "배열에 빈 원소가 있습니다.";
            return false;
        }

        return TryParseElement(type, token, true, out value, out error);
    }

    /// <summary>
    /// "..."로 감싼 문자열을 읽는다. position은 여는 따옴표 위치에서 시작해 닫는 따옴표 다음으로 이동한다.
    /// </summary>
    private static bool TryReadQuoted(string text, ref int position, out string value, out string error)
    {
        value = null;
        error = null;

        StringBuilder builder = new StringBuilder();
        position++;
        while (position < text.Length)
        {
            char c = text[position];
            if (c == '"')
            {
                if (position + 1 < text.Length && text[position + 1] == '"')
                {
                    builder.Append('"');
                    position += 2;
                    continue;
                }

                position++;
                value = builder.ToString();
                return true;
            }

            builder.Append(c);
            position++;
        }

        error = "문자열이 \"로 닫히지 않았습니다.";
        return false;
    }

    /// <summary>
    /// 배열이 아닌 값 하나를 해석한다. inArray가 true면 배열 원소이며, string은 이미 따옴표가 처리된 상태다.
    /// </summary>
    private static bool TryParseElement(DataTableFieldType type, string text, bool inArray, out object value, out string error)
    {
        value = null;
        error = null;

        if (type.BaseType == DataTableBaseType.String)
        {
            value = inArray ? text : UnquoteCellString(text);
            return true;
        }

        string trimmed = text.Trim();
        switch (type.BaseType)
        {
            case DataTableBaseType.Byte:
                return TryParseInteger(trimmed, byte.MinValue, byte.MaxValue, v => (byte)v, out value, out error);

            case DataTableBaseType.Short:
                return TryParseInteger(trimmed, short.MinValue, short.MaxValue, v => (short)v, out value, out error);

            case DataTableBaseType.Int:
                return TryParseInteger(trimmed, int.MinValue, int.MaxValue, v => (int)v, out value, out error);

            case DataTableBaseType.Long:
                return TryParseInteger(trimmed, long.MinValue, long.MaxValue, v => v, out value, out error);

            case DataTableBaseType.Float:
                if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double floatValue)
                    && floatValue >= float.MinValue && floatValue <= float.MaxValue)
                {
                    value = (float)floatValue;
                    return true;
                }

                error = string.Format("float 값이 아닙니다. ({0})", trimmed);
                return false;

            case DataTableBaseType.Double:
                if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double doubleValue))
                {
                    value = doubleValue;
                    return true;
                }

                error = string.Format("double 값이 아닙니다. ({0})", trimmed);
                return false;

            case DataTableBaseType.Bool:
                if (string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase))
                {
                    value = true;
                    return true;
                }

                if (string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase))
                {
                    value = false;
                    return true;
                }

                error = string.Format("bool 값은 true 또는 false여야 합니다. ({0})", trimmed);
                return false;

            case DataTableBaseType.Enum:
                // Enum.TryParse는 숫자 문자열도 받으므로 정의된 이름인지 직접 확인한다.
                if (Array.IndexOf(Enum.GetNames(type.EnumType), trimmed) >= 0)
                {
                    value = Enum.Parse(type.EnumType, trimmed);
                    return true;
                }

                error = string.Format("{0}에 정의되지 않은 이름입니다. ({1})", type.EnumType.Name, trimmed);
                return false;

            case DataTableBaseType.GenEnum:
                if (type.TryGetGenEnumValue(trimmed, out long genEnumValue))
                {
                    value = genEnumValue;
                    return true;
                }

                error = string.Format("GenEnum<{0}>에 없는 항목입니다. ({1})", type.GenEnumName, trimmed);
                return false;

            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    /// <summary>
    /// 정수를 해석한다. Excel이 정수를 소수 형태(3.0, 1E+3)로 저장한 경우도 정수 값이면 허용한다.
    /// </summary>
    private static bool TryParseInteger(string text, long min, long max, Func<long, object> convert, out object value, out string error)
    {
        value = null;
        error = null;

        if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long result))
        {
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                || Math.Floor(number) != number || number < long.MinValue || number >= -(double)long.MinValue)
            {
                error = string.Format("정수 값이 아닙니다. ({0})", text);
                return false;
            }

            result = (long)number;
        }

        if (result < min || result > max)
        {
            error = string.Format("값이 범위를 벗어났습니다. ({0}, 범위 {1} ~ {2})", text, min, max);
            return false;
        }

        value = convert(result);
        return true;
    }

    /// <summary>
    /// 셀 전체가 "..."로 감싸져 있으면 따옴표를 제거하고 ""를 "로 바꾼다. 아니면 그대로 반환한다.
    /// </summary>
    private static string UnquoteCellString(string text)
    {
        if (text.Length < 2 || text[0] != '"' || text[text.Length - 1] != '"')
            return text;

        return text.Substring(1, text.Length - 2).Replace("\"\"", "\"");
    }

    private static void SkipWhiteSpace(string text, ref int position)
    {
        while (position < text.Length && char.IsWhiteSpace(text[position]))
            position++;
    }
}
