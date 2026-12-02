using System;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// DataTable 필드의 기본 자료형.
/// </summary>
public enum DataTableBaseType
{
    Byte,
    Short,
    Int,
    Long,
    Float,
    Double,
    Bool,
    String,
    Enum,
}

/// <summary>
/// Excel 2행(자료형) 문자열을 해석한 결과. 예) int, string[], ItemType[][]
/// 배열은 jagged 배열(int[][])이며 차원 수에 제한이 없다.
/// Enum은 기본 assembly(Assembly-CSharp) 안에서만 찾는다.
/// </summary>
public sealed class DataTableFieldType
{
    private const string RuntimeAssemblyName = "Assembly-CSharp";

    private static readonly Dictionary<string, DataTableBaseType> _baseTypes = new Dictionary<string, DataTableBaseType>
    {
        { "byte", DataTableBaseType.Byte },
        { "short", DataTableBaseType.Short },
        { "int", DataTableBaseType.Int },
        { "long", DataTableBaseType.Long },
        { "float", DataTableBaseType.Float },
        { "double", DataTableBaseType.Double },
        { "bool", DataTableBaseType.Bool },
        { "string", DataTableBaseType.String },
    };

    // Assembly-CSharp의 enum 목록. 도메인 리로드 때 다시 만들어진다.
    private static List<Type> _runtimeEnums;

    private DataTableFieldType(DataTableBaseType baseType, Type enumType, int rank)
    {
        BaseType = baseType;
        EnumType = enumType;
        Rank = rank;
    }

    /// <summary>
    /// 기본 자료형. 배열이면 원소의 자료형.
    /// </summary>
    public DataTableBaseType BaseType { get; }

    /// <summary>
    /// BaseType이 Enum일 때의 enum 타입. 아니면 null.
    /// </summary>
    public Type EnumType { get; }

    /// <summary>
    /// 배열 차원 수. 0이면 배열이 아니다.
    /// </summary>
    public int Rank { get; }

    /// <summary>
    /// 정규화된 자료형 이름. 스키마 해시와 Sheet 구조 비교에 쓴다. 예) int[][], MyNamespace.ItemType
    /// </summary>
    public string Signature => GetElementSignature() + RankSuffix(Rank);

    /// <summary>
    /// Key 필드로 쓸 수 있는 자료형인지. (정수형 byte, short, int, long, string, enum. 배열 불가)
    /// </summary>
    public bool CanBeKey
    {
        get
        {
            if (Rank != 0)
                return false;

            switch (BaseType)
            {
                case DataTableBaseType.Byte:
                case DataTableBaseType.Short:
                case DataTableBaseType.Int:
                case DataTableBaseType.Long:
                case DataTableBaseType.String:
                case DataTableBaseType.Enum:
                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// 자료형 문자열을 해석한다. 실패하면 error에 이유를 넣고 false.
    /// </summary>
    public static bool TryParse(string text, out DataTableFieldType type, out string error)
    {
        type = null;
        error = null;

        string trimmed = text.RemoveWhiteSpace();
        if (trimmed.Length == 0)
        {
            error = "자료형이 비어 있습니다.";
            return false;
        }

        int rank = 0;
        while (trimmed.EndsWith("[]", StringComparison.Ordinal))
        {
            rank++;
            trimmed = trimmed.Substring(0, trimmed.Length - 2);
        }

        if (trimmed.Length == 0 || trimmed.IndexOf('[') >= 0 || trimmed.IndexOf(']') >= 0)
        {
            error = string.Format("자료형을 해석할 수 없습니다. ({0})", text);
            return false;
        }

        if (_baseTypes.TryGetValue(trimmed, out DataTableBaseType baseType))
        {
            type = new DataTableFieldType(baseType, null, rank);
            return true;
        }

        List<Type> matches = FindRuntimeEnums(trimmed);
        if (matches.Count == 0)
        {
            error = string.Format("자료형을 찾을 수 없습니다. ({0}) 기본형이 아니라면 {1} 안의 enum이어야 합니다.", trimmed, RuntimeAssemblyName);
            return false;
        }

        if (matches.Count > 1)
        {
            StringBuilder names = new StringBuilder();
            foreach (Type match in matches)
            {
                if (names.Length > 0)
                    names.Append(", ");
                names.Append(GetTypeFullName(match));
            }

            error = string.Format("이름이 같은 Enum이 여러 개 있습니다. ({0} : {1})", trimmed, names);
            return false;
        }

        type = new DataTableFieldType(DataTableBaseType.Enum, matches[0], rank);
        return true;
    }

    /// <summary>
    /// 원소(배열이 아닌 값)의 C# 자료형 이름. enum은 네임스페이스를 포함한 전체 이름.
    /// </summary>
    public string GetElementCSharpType()
    {
        switch (BaseType)
        {
            case DataTableBaseType.Byte: return "byte";
            case DataTableBaseType.Short: return "short";
            case DataTableBaseType.Int: return "int";
            case DataTableBaseType.Long: return "long";
            case DataTableBaseType.Float: return "float";
            case DataTableBaseType.Double: return "double";
            case DataTableBaseType.Bool: return "bool";
            case DataTableBaseType.String: return "string";
            case DataTableBaseType.Enum: return GetTypeFullName(EnumType);
            default: throw new ArgumentOutOfRangeException();
        }
    }

    /// <summary>
    /// 생성 class 멤버의 C# 자료형 이름. 배열은 외부에서 바꾸지 못하도록 IReadOnlyList로 감싼다.
    /// 예) int[][] → IReadOnlyList&lt;IReadOnlyList&lt;int&gt;&gt;
    /// </summary>
    public string GetPropertyCSharpType()
    {
        string result = GetElementCSharpType();
        for (int i = 0; i < Rank; i++)
            result = "IReadOnlyList<" + result + ">";

        return result;
    }

    /// <summary>
    /// DataTableReader로 값을 읽는 C# 식. 예) reader.ReadArray(r1 => r1.ReadInt32())
    /// </summary>
    public string GetReadExpression(string readerName)
    {
        return BuildReadExpression(readerName, Rank, 1);
    }

    private string BuildReadExpression(string readerName, int rank, int depth)
    {
        if (rank == 0)
            return GetElementReadExpression(readerName);

        string lambdaName = "r" + depth;
        return string.Format("{0}.ReadArray({1} => {2})", readerName, lambdaName, BuildReadExpression(lambdaName, rank - 1, depth + 1));
    }

    private string GetElementReadExpression(string readerName)
    {
        switch (BaseType)
        {
            case DataTableBaseType.Byte: return readerName + ".ReadByte()";
            case DataTableBaseType.Short: return readerName + ".ReadInt16()";
            case DataTableBaseType.Int: return readerName + ".ReadInt32()";
            case DataTableBaseType.Long: return readerName + ".ReadInt64()";
            case DataTableBaseType.Float: return readerName + ".ReadSingle()";
            case DataTableBaseType.Double: return readerName + ".ReadDouble()";
            case DataTableBaseType.Bool: return readerName + ".ReadBoolean()";
            case DataTableBaseType.String: return readerName + ".ReadString()";
            case DataTableBaseType.Enum: return "(" + GetElementCSharpType() + ")" + readerName + ".ReadInt64()";
            default: throw new ArgumentOutOfRangeException();
        }
    }

    private string GetElementSignature()
    {
        if (BaseType == DataTableBaseType.Enum)
            return GetTypeFullName(EnumType);

        foreach (KeyValuePair<string, DataTableBaseType> pair in _baseTypes)
        {
            if (pair.Value == BaseType)
                return pair.Key;
        }

        throw new ArgumentOutOfRangeException();
    }

    private static string RankSuffix(int rank)
    {
        StringBuilder builder = new StringBuilder();
        for (int i = 0; i < rank; i++)
            builder.Append("[]");

        return builder.ToString();
    }

    /// <summary>
    /// 네임스페이스를 포함한 이름. 중첩 타입의 '+'는 '.'으로 바꾼다.
    /// </summary>
    private static string GetTypeFullName(Type type)
    {
        return type.FullName.Replace('+', '.');
    }

    /// <summary>
    /// Assembly-CSharp에서 이름(짧은 이름 또는 네임스페이스를 포함한 이름)이 name인 enum을 모두 찾는다.
    /// </summary>
    private static List<Type> FindRuntimeEnums(string name)
    {
        if (_runtimeEnums == null)
        {
            _runtimeEnums = new List<Type>();
            // DataTableReader가 들어 있는 어셈블리가 Assembly-CSharp이다.
            foreach (Type type in typeof(DataTableReader).Assembly.GetTypes())
            {
                if (type.IsEnum && !type.ContainsGenericParameters)
                    _runtimeEnums.Add(type);
            }
        }

        List<Type> result = new List<Type>();
        foreach (Type type in _runtimeEnums)
        {
            if (type.Name == name || GetTypeFullName(type) == name)
                result.Add(type);
        }

        return result;
    }
}
