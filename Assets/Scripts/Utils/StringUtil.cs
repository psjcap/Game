using System.Text;
using UnityEngine;

public static class StringUtil
{
    private static StringBuilder _stringBuilder = new StringBuilder(256);

    /// <summary>
    /// 문자열이 null이거나 빈 문자열("")이면 true.
    /// </summary>
    public static bool IsNullOrEmpty(this string str)
    {
        return string.IsNullOrEmpty(str);
    }

    /// <summary>
    /// 문자열이 null이거나 빈 문자열("")이거나 공백 문자로만 이루어져 있으면 true.
    /// </summary>
    public static bool IsNullOrWhiteSpace(this string str)
    {
        return string.IsNullOrWhiteSpace(str);
    }

    /// <summary>
    /// 모든 공백 문자(스페이스, 탭, 줄바꿈 등)를 제거한 문자열을 반환한다. null이면 빈 문자열("").
    /// </summary>
    public static string RemoveWhiteSpace(this string str)
    {
        if (str.IsNullOrEmpty())
            return string.Empty;

        StringBuilder builder = new StringBuilder(str.Length);
        foreach (char c in str)
        {
            if (!char.IsWhiteSpace(c))
                builder.Append(c);
        }

        return builder.ToString();
    }

    /// <summary>
    /// 공용 StringBuilder로 서식 문자열을 만들어 반환한다. (인자 1개)
    /// </summary>
    public static string AppendFormat(string format, object arg0)
    {
        _stringBuilder.Clear();
        _stringBuilder.AppendFormat(format, arg0);
        return _stringBuilder.ToString();
    }

    /// <summary>
    /// 공용 StringBuilder로 서식 문자열을 만들어 반환한다. (인자 2개)
    /// </summary>
    public static string AppendFormat(string format, object arg0, object arg1)
    {
        _stringBuilder.Clear();
        _stringBuilder.AppendFormat(format, arg0, arg1);
        return _stringBuilder.ToString();
    }

    /// <summary>
    /// 공용 StringBuilder로 서식 문자열을 만들어 반환한다. (인자 3개)
    /// </summary>
    public static string AppendFormat(string format, object arg0, object arg1, object arg2)
    {
        _stringBuilder.Clear();
        _stringBuilder.AppendFormat(format, arg0, arg1, arg2);
        return _stringBuilder.ToString();
    }

    /// <summary>
    /// 공용 StringBuilder로 서식 문자열을 만들어 반환한다. (인자 4개)
    /// </summary>
    public static string AppendFormat(string format, object arg0, object arg1, object arg2, object arg3)
    {
        _stringBuilder.Clear();
        // StringBuilder.AppendFormat은 object 인자 3개까지만 오버로드가 있어 4개부터는 배열 버전을 사용한다.
        _stringBuilder.AppendFormat(format, arg0, arg1, arg2, arg3);
        return _stringBuilder.ToString();
    }

    /// <summary>
    /// 공용 StringBuilder로 서식 문자열을 만들어 반환한다. (인자 5개 이상, 가변 인수)
    /// </summary>
    public static string AppendFormat(string format, params object[] args)
    {
        _stringBuilder.Clear();
        _stringBuilder.AppendFormat(format, args);
        return _stringBuilder.ToString();
    }
}