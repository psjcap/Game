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

    /// <summary>
    /// GenEnum&lt;이름&gt; : 데이터의 값으로 enum을 생성한다. (Generated 폴더에 이름.cs)
    /// </summary>
    GenEnum,
}

/// <summary>
/// Excel 2행(자료형) 문자열을 해석한 결과. 예) int, string[], ItemType[][]
/// 배열은 jagged 배열(int[][])이며 차원 수에 제한이 없다.
/// Enum은 기본 assembly(Assembly-CSharp) 안에서만 찾는다.
/// GenEnum&lt;이름&gt;은 그 필드의 데이터 값으로 enum을 생성한다. 항목은 None = 0을 자동으로 넣고, 나머지는 데이터에 처음 나온 순서대로 1부터.
/// GenEnum 항목 목록은 DataTableDefinition이 데이터를 읽어 SetGenEnumMembers로 넣는다.
/// 다른 테이블은 GenEnum으로 생성한 enum을 일반 enum 자료형(이름만)으로 쓴다. 이때는 GenEnumRegistry(설정의 GenEnum 정의)에서
/// 먼저 찾아 GenEnum 참조(IsGenEnumReference)가 된다. 정의의 항목 목록을 같이 쓰므로 enum이 컴파일되기 전에도 코드와 데이터를 만들 수 있다.
/// </summary>
public sealed class DataTableFieldType
{
    private const string RuntimeAssemblyName = "Assembly-CSharp";
    private const string GenEnumPrefix = "GenEnum<";
    private const string GenEnumSuffix = ">";

    /// <summary>
    /// GenEnum에 자동으로 들어가는 0번 항목 이름. 빈 셀은 이 값이 된다.
    /// </summary>
    public const string GenEnumNoneName = "None";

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

    private List<string> _genEnumMembers;

    /// <summary>
    /// 설정의 GenEnum 정의. (GenEnum 이름 → 정의한 필드) DataTableBuilder가 모든 테이블을 읽어 채운다.
    /// 일반 enum 자료형 이름이 여기 있으면 Assembly-CSharp보다 먼저 이 정의를 쓴다. (컴파일된 enum이 오래되었을 수 있으므로)
    /// </summary>
    public static Dictionary<string, DataTableField> GenEnumRegistry { get; set; }

    private DataTableFieldType(DataTableBaseType baseType, Type enumType, int rank, string genEnumName = null)
    {
        BaseType = baseType;
        EnumType = enumType;
        Rank = rank;
        GenEnumName = genEnumName;
    }

    /// <summary>
    /// BaseType이 GenEnum일 때 생성할 enum 이름. 아니면 null.
    /// </summary>
    public string GenEnumName { get; }

    /// <summary>
    /// 다른 테이블의 GenEnum을 일반 enum 자료형으로 쓰는 경우 true. (enum 파일을 만들지 않고, 항목 목록은 정의의 것을 쓴다)
    /// </summary>
    public bool IsGenEnumReference { get; private set; }

    /// <summary>
    /// GenEnum&lt;이름&gt;으로 enum을 정의하는 필드인지. (enum 파일을 만드는 대상)
    /// </summary>
    public bool IsGenEnumDefinition => BaseType == DataTableBaseType.GenEnum && !IsGenEnumReference;

    /// <summary>
    /// GenEnum 항목 목록. (None 제외, 데이터에 처음 나온 순서) 아직 데이터를 읽지 않았으면 null.
    /// </summary>
    public IReadOnlyList<string> GenEnumMembers => _genEnumMembers;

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
    /// 스키마 해시용 문자열. GenEnum은 항목 목록까지 넣는다. (데이터가 바뀌어 항목이나 번호가 바뀌면 코드와 데이터를 다시 생성하도록)
    /// </summary>
    public string HashSignature
    {
        get
        {
            if (BaseType != DataTableBaseType.GenEnum || _genEnumMembers == null)
                return Signature;

            return Signature + "{" + string.Join(",", _genEnumMembers) + "}";
        }
    }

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
                case DataTableBaseType.GenEnum:
                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// 자료형 문자열을 해석한다. 실패하면 error에 이유를 넣고 false.
    /// localGenEnums는 같은 테이블(Sheet)의 GenEnum 정의다. 같은 테이블 안에서 자기 GenEnum을 일반 enum으로 참조할 때 쓴다.
    /// 일반 enum 이름은 localGenEnums → GenEnumRegistry → Assembly-CSharp 순서로 찾는다.
    /// </summary>
    public static bool TryParse(string text, out DataTableFieldType type, out string error, IReadOnlyDictionary<string, DataTableFieldType> localGenEnums = null)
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

        if (trimmed.StartsWith(GenEnumPrefix, StringComparison.Ordinal) && trimmed.EndsWith(GenEnumSuffix, StringComparison.Ordinal))
        {
            string genEnumName = trimmed.Substring(GenEnumPrefix.Length, trimmed.Length - GenEnumPrefix.Length - GenEnumSuffix.Length);
            if (!DataTableDefinition.IsValidIdentifier(genEnumName))
            {
                error = string.Format("GenEnum 이름({0})은 C# 식별자로 쓸 수 있어야 합니다. (영문자/_로 시작, 영문자/숫자/_만, 키워드 제외)", genEnumName);
                return false;
            }

            // 자동으로 들어가는 None 항목과 enum 이름이 같으면 컴파일 에러가 난다.
            if (genEnumName == GenEnumNoneName)
            {
                error = string.Format("GenEnum 이름으로 {0}은 쓸 수 없습니다. (자동으로 들어가는 0번 항목 이름과 같음)", GenEnumNoneName);
                return false;
            }

            // 항목 목록은 나중에 SetGenEnumMembers가 이 목록을 채운다. (참조가 같은 목록 객체를 공유하도록 미리 만든다)
            type = new DataTableFieldType(DataTableBaseType.GenEnum, null, rank, genEnumName)
            {
                _genEnumMembers = new List<string>(),
            };
            return true;
        }

        // 같은 테이블의 GenEnum을 일반 enum 자료형으로 쓰는 경우
        if (localGenEnums != null && localGenEnums.TryGetValue(trimmed, out DataTableFieldType localDefinition))
        {
            type = CreateGenEnumReference(localDefinition, rank);
            return true;
        }

        // 다른 테이블에서 GenEnum으로 정의한 enum을 일반 enum 자료형으로 쓰는 경우
        if (GenEnumRegistry != null && GenEnumRegistry.TryGetValue(trimmed, out DataTableField definition))
        {
            type = CreateGenEnumReference(definition.Type, rank);
            return true;
        }

        List<Type> matches = FindRuntimeEnums(trimmed);
        if (matches.Count == 0)
        {
            error = string.Format("자료형을 찾을 수 없습니다. ({0}) 기본형이 아니라면 {1} 안의 enum이거나 GenEnum으로 정의한 enum이어야 합니다.", trimmed, RuntimeAssemblyName);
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
    /// GenEnum 정의를 일반 enum 자료형으로 쓰는 참조를 만든다. 항목 목록은 정의와 같은 목록 객체를 공유한다.
    /// </summary>
    private static DataTableFieldType CreateGenEnumReference(DataTableFieldType definition, int rank)
    {
        return new DataTableFieldType(DataTableBaseType.GenEnum, null, rank, definition.GenEnumName)
        {
            IsGenEnumReference = true,
            _genEnumMembers = definition._genEnumMembers,
        };
    }

    /// <summary>
    /// 같은 차원의 string 자료형. GenEnum 항목을 모을 때 셀을 문자열(배열)로 해석하는 데 쓴다.
    /// </summary>
    public static DataTableFieldType CreateStringType(int rank)
    {
        return new DataTableFieldType(DataTableBaseType.String, null, rank);
    }

    /// <summary>
    /// GenEnum 항목 목록을 정한다. (None 제외, 순서대로 1부터 번호)
    /// 목록 객체를 바꾸지 않고 내용을 채운다. (이 정의를 참조하는 자료형이 같은 목록을 공유하므로)
    /// </summary>
    public void SetGenEnumMembers(List<string> members)
    {
        if (_genEnumMembers == null)
            _genEnumMembers = new List<string>();

        _genEnumMembers.Clear();
        _genEnumMembers.AddRange(members);
    }

    /// <summary>
    /// GenEnum 항목 이름을 번호로 바꾼다. None은 0, 나머지는 항목 순서 + 1. 없는 이름이면 false.
    /// </summary>
    public bool TryGetGenEnumValue(string name, out long value)
    {
        value = 0;
        if (name == GenEnumNoneName)
            return true;

        int index = _genEnumMembers != null ? _genEnumMembers.IndexOf(name) : -1;
        if (index < 0)
            return false;

        value = index + 1;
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
            case DataTableBaseType.GenEnum: return GenEnumName;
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
            case DataTableBaseType.Enum:
            case DataTableBaseType.GenEnum:
                return "(" + GetElementCSharpType() + ")" + readerName + ".ReadInt64()";
            default: throw new ArgumentOutOfRangeException();
        }
    }

    private string GetElementSignature()
    {
        if (BaseType == DataTableBaseType.Enum)
            return GetTypeFullName(EnumType);

        if (BaseType == DataTableBaseType.GenEnum)
            return IsGenEnumReference ? GenEnumName : GenEnumPrefix + GenEnumName + GenEnumSuffix;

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
