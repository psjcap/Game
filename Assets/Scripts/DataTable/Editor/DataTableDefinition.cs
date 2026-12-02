using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>
/// 코드와 데이터를 생성하는 대상.
/// </summary>
public enum DataTableTarget
{
    Client,
    Server,
}

/// <summary>
/// 검증과 생성 중에 나온 오류 목록.
/// </summary>
public sealed class DataTableErrors
{
    private readonly List<string> _messages = new List<string>();

    public IReadOnlyList<string> Messages => _messages;

    public int Count => _messages.Count;

    /// <summary>
    /// 오류를 추가한다. location은 "파일/Sheet 셀" 같은 위치 정보이며 없으면 null.
    /// </summary>
    public void Add(string tableName, string location, string message)
    {
        if (string.IsNullOrEmpty(location))
            _messages.Add(string.Format("[{0}] {1}", tableName, message));
        else
            _messages.Add(string.Format("[{0}] {1} : {2}", tableName, location, message));
    }
}

/// <summary>
/// 테이블의 필드 하나. (메모 필드는 만들지 않는다.)
/// </summary>
public sealed class DataTableField
{
    public DataTableField(string name, DataTableFieldType type, bool isKey, bool forServer, bool forClient)
    {
        Name = name;
        Type = type;
        IsKey = isKey;
        ForServer = forServer;
        ForClient = forClient;
    }

    /// <summary>
    /// 필드명. (# / * 접두사를 뺀 이름)
    /// </summary>
    public string Name { get; }

    public DataTableFieldType Type { get; }

    /// <summary>
    /// Key 필드인지. (필드명 앞에 *)
    /// </summary>
    public bool IsKey { get; }

    /// <summary>
    /// 조건 필드에 S가 들어 있는지.
    /// </summary>
    public bool ForServer { get; }

    /// <summary>
    /// 조건 필드에 C가 들어 있는지.
    /// </summary>
    public bool ForClient { get; }

    /// <summary>
    /// 조건 필드 문자열. (S, C, SC)
    /// </summary>
    public string Condition => ForServer ? (ForClient ? "SC" : "S") : "C";

    /// <summary>
    /// target용 코드와 데이터에 들어가는 필드인지.
    /// </summary>
    public bool IsIncluded(DataTableTarget target)
    {
        return target == DataTableTarget.Server ? ForServer : ForClient;
    }

    /// <summary>
    /// Sheet 구조 비교용 문자열.
    /// </summary>
    public string StructureSignature => (IsKey ? "*" : "") + Name + ":" + Type.Signature + ":" + Condition;
}

/// <summary>
/// Excel에서 읽은 테이블 하나. 여러 Sheet를 가질 수 있으며 모든 Sheet의 구조(메모 필드 제외)가 같아야 한다.
/// Excel 구성 : 1행 필드명, 2행 자료형, 3행 조건(S, C, SC), 4행부터 데이터.
/// </summary>
public sealed class DataTableDefinition
{
    /// <summary>
    /// 헤더 줄 수. (필드명, 자료형, 조건)
    /// </summary>
    public const int HeaderRowCount = 3;

    private const int NameRow = 0;
    private const int TypeRow = 1;
    private const int ConditionRow = 2;

    /// <summary>
    /// object의 멤버 이름. 생성 class의 필드명으로 쓸 수 없다.
    /// </summary>
    private static readonly HashSet<string> _reservedFieldNames = new HashSet<string>
    {
        "GetType", "ToString", "Equals", "GetHashCode", "MemberwiseClone", "Finalize",
    };

    private static readonly HashSet<string> _csharpKeywords = new HashSet<string>
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const",
        "continue", "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern",
        "false", "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface",
        "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override",
        "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
        "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof",
        "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
    };

    private readonly List<DataTableField> _fields;
    private readonly List<SheetSource> _sheets;

    private readonly string _errorLabel;

    private DataTableDefinition(string name, string errorLabel, List<DataTableField> fields, List<SheetSource> sheets)
    {
        Name = name;
        _errorLabel = errorLabel;
        _fields = fields;
        _sheets = sheets;
    }

    /// <summary>
    /// 테이블명.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// 메모 필드를 제외한 모든 필드. (Excel 열 순서)
    /// </summary>
    public IReadOnlyList<DataTableField> Fields => _fields;

    /// <summary>
    /// C# 식별자로 쓸 수 있는 이름인지. (영문자/_로 시작, 영문자/숫자/_, 키워드 제외)
    /// </summary>
    public static bool IsValidIdentifier(string name)
    {
        if (string.IsNullOrEmpty(name) || _csharpKeywords.Contains(name))
            return false;

        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            bool isLetter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_';
            bool isDigit = c >= '0' && c <= '9';
            if (!isLetter && !(isDigit && i > 0))
                return false;
        }

        return true;
    }

    /// <summary>
    /// 테이블 설정에 있는 모든 Sheet를 읽고 헤더(필드명, 자료형, 조건)를 검증한다.
    /// 오류가 있으면 errors에 추가하고 null을 반환한다.
    /// label은 오류 메시지에 쓰는 테이블 표시 이름이다. (이름이 비어 있으면 "#번호")
    /// </summary>
    public static DataTableDefinition Load(DataTableConfig.TableEntry entry, string label, DataTableErrors errors)
    {
        string tableName = entry.Name;
        int errorCount = errors.Count;

        if (entry.Sheets.Count == 0)
        {
            errors.Add(label, null, "Sheet가 지정되지 않았습니다.");
            return null;
        }

        List<DataTableField> fields = null;
        string firstSheetLocation = null;
        List<SheetSource> sheets = new List<SheetSource>();

        // 같은 Excel 파일의 Sheet를 여러 개 쓰는 경우 파일을 한 번만 연다.
        Dictionary<string, XlsxReader> readers = new Dictionary<string, XlsxReader>(StringComparer.OrdinalIgnoreCase);
        // 같은 Sheet를 두 번 지정하면 데이터를 두 번 읽어 모든 Key가 중복되므로 따로 검사한다.
        HashSet<string> usedSheets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (DataTableConfig.SheetEntry sheetEntry in entry.Sheets)
            {
                string sheetLocation = sheetEntry.ExcelFile + "/" + sheetEntry.SheetName;
                if (string.IsNullOrEmpty(sheetEntry.ExcelFile) || string.IsNullOrEmpty(sheetEntry.SheetName))
                {
                    errors.Add(label, sheetLocation, "Excel 파일 또는 Sheet가 지정되지 않았습니다.");
                    continue;
                }

                if (!usedSheets.Add(sheetLocation))
                {
                    errors.Add(label, sheetLocation, "같은 Sheet가 두 번 지정되었습니다. 중복된 Sheet를 목록에서 지우세요.");
                    continue;
                }

                List<List<string>> rows;
                try
                {
                    if (!readers.TryGetValue(sheetEntry.ExcelFile, out XlsxReader reader))
                    {
                        string path = DataTablePaths.GetExcelFullPath(sheetEntry.ExcelFile);
                        if (!File.Exists(path))
                        {
                            errors.Add(label, sheetLocation, "Excel 파일이 없습니다.");
                            continue;
                        }

                        reader = new XlsxReader(path);
                        readers.Add(sheetEntry.ExcelFile, reader);
                    }

                    rows = reader.ReadSheet(sheetEntry.SheetName);
                }
                catch (Exception e)
                {
                    errors.Add(label, sheetLocation, "Excel 파일을 읽지 못했습니다. " + e.Message);
                    continue;
                }

                SheetSource sheet = ParseHeader(tableName, label, sheetEntry, rows, errors, out List<DataTableField> sheetFields);
                if (sheet == null)
                    continue;

                sheets.Add(sheet);
                if (fields == null)
                {
                    fields = sheetFields;
                    firstSheetLocation = sheetLocation;
                }
                else if (!HasSameStructure(fields, sheetFields))
                {
                    errors.Add(label, sheetLocation, string.Format("Sheet 구조가 {0}와 다릅니다. (메모 필드를 제외한 필드명, 자료형, 조건, 순서가 같아야 합니다)", firstSheetLocation));
                }
            }
        }
        finally
        {
            foreach (XlsxReader reader in readers.Values)
                reader.Dispose();
        }

        if (errors.Count != errorCount || fields == null)
            return null;

        // GenEnum 항목은 코드 생성(enum 파일)과 데이터 생성(번호) 모두에 필요하므로 여기서 모은다.
        CollectGenEnumMembers(label, fields, sheets, errors);
        if (errors.Count != errorCount)
            return null;

        return new DataTableDefinition(tableName, label, fields, sheets);
    }

    /// <summary>
    /// GenEnum 필드의 데이터 값을 모아 항목 목록을 정한다. (모든 Sheet, 데이터에 처음 나온 순서, 중복 제거, None 제외)
    /// 배열 GenEnum은 원소를 모은다. (원소는 "..."로 감쌀 수 있다) 해석할 수 없는 셀은 건너뛴다. (데이터 해석 단계에서 오류로 나온다)
    /// 단일 값은 일반 enum처럼 셀 값을 그대로(앞뒤 공백만 제거) 쓴다. (데이터 해석과 같은 규칙)
    /// 항목 이름이 C# 식별자가 아니거나 enum 이름과 같으면 오류. (같은 이름은 한 번만 알린다)
    /// </summary>
    private static void CollectGenEnumMembers(string label, List<DataTableField> fields, List<SheetSource> sheets, DataTableErrors errors)
    {
        for (int i = 0; i < fields.Count; i++)
        {
            DataTableFieldType type = fields[i].Type;
            if (!type.IsGenEnumDefinition)
                continue;

            List<string> members = new List<string>();
            HashSet<string> added = new HashSet<string>();
            DataTableFieldType stringType = DataTableFieldType.CreateStringType(type.Rank);

            foreach (SheetSource sheet in sheets)
            {
                int column = sheet.Columns[i];
                for (int rowIndex = HeaderRowCount; rowIndex < sheet.Rows.Count; rowIndex++)
                {
                    List<string> row = sheet.Rows[rowIndex];
                    if (IsEmptyRow(row, sheet.Columns))
                        continue;

                    string text = GetCell(row, column);
                    List<string> names = new List<string>();
                    if (type.Rank == 0)
                    {
                        names.Add(text);
                    }
                    else
                    {
                        if (!DataTableValueParser.TryParse(stringType, text, out object value, out string _))
                            continue;

                        CollectStrings(value, names);
                    }

                    foreach (string rawName in names)
                    {
                        string name = rawName.Trim();
                        if (name.Length == 0 || name == DataTableFieldType.GenEnumNoneName || added.Contains(name))
                            continue;

                        added.Add(name);

                        if (!IsValidIdentifier(name))
                        {
                            errors.Add(label, sheet.GetLocation(rowIndex, column),
                                string.Format("GenEnum<{0}> 항목 이름({1})은 C# 식별자로 쓸 수 있어야 합니다. (영문자/_로 시작, 영문자/숫자/_만, 키워드 제외)", type.GenEnumName, name));
                            continue;
                        }

                        if (name == type.GenEnumName)
                        {
                            errors.Add(label, sheet.GetLocation(rowIndex, column),
                                string.Format("GenEnum<{0}> 항목 이름({1})은 enum 이름과 같을 수 없습니다.", type.GenEnumName, name));
                            continue;
                        }

                        members.Add(name);
                    }
                }
            }

            type.SetGenEnumMembers(members);
        }
    }

    /// <summary>
    /// 해석한 값(string 또는 중첩 object[])에서 문자열을 모두 모은다.
    /// </summary>
    private static void CollectStrings(object value, List<string> result)
    {
        if (value is string text)
        {
            result.Add(text);
            return;
        }

        if (value is object[] array)
        {
            foreach (object element in array)
                CollectStrings(element, result);
        }
    }

    /// <summary>
    /// target용 필드. (Excel 열 순서)
    /// </summary>
    public List<DataTableField> GetFields(DataTableTarget target)
    {
        List<DataTableField> result = new List<DataTableField>();
        foreach (DataTableField field in _fields)
        {
            if (field.IsIncluded(target))
                result.Add(field);
        }

        return result;
    }

    /// <summary>
    /// target용 필드가 하나라도 있는지. 없으면 그 대상으로는 코드와 데이터를 만들지 않는다.
    /// </summary>
    public bool HasFields(DataTableTarget target)
    {
        foreach (DataTableField field in _fields)
        {
            if (field.IsIncluded(target))
                return true;
        }

        return false;
    }

    /// <summary>
    /// target용 필드가 모두 GenEnum인지. 이 경우 enum 파일만 만들고 테이블 class, Manager 부분, 데이터는 만들지 않는다.
    /// </summary>
    public bool IsGenEnumOnly(DataTableTarget target)
    {
        List<DataTableField> fields = GetFields(target);
        if (fields.Count == 0)
            return false;

        foreach (DataTableField field in fields)
        {
            if (!field.Type.IsGenEnumDefinition)
                return false;
        }

        return true;
    }

    /// <summary>
    /// target용 GenEnum 정의 필드. (enum 파일을 만들 대상. 다른 테이블의 GenEnum을 쓰는 참조 필드는 제외)
    /// </summary>
    public List<DataTableField> GetGenEnumFields(DataTableTarget target)
    {
        List<DataTableField> result = new List<DataTableField>();
        foreach (DataTableField field in GetFields(target))
        {
            if (field.Type.IsGenEnumDefinition)
                result.Add(field);
        }

        return result;
    }

    /// <summary>
    /// target용 Key 필드. Key 필드가 없거나 target에서 제외되면 null. (그 경우 List로 생성)
    /// </summary>
    public DataTableField GetKeyField(DataTableTarget target)
    {
        foreach (DataTableField field in _fields)
        {
            if (field.IsKey && field.IsIncluded(target))
                return field;
        }

        return null;
    }

    /// <summary>
    /// target용 스키마 해시. 포함되는 필드의 필드명, 자료형, 순서와 Key 여부로 계산한다. (FNV-1a 32bit)
    /// </summary>
    public uint ComputeSchemaHash(DataTableTarget target)
    {
        StringBuilder builder = new StringBuilder();
        foreach (DataTableField field in GetFields(target))
        {
            if (field.IsKey)
                builder.Append('*');
            builder.Append(field.Name).Append(':').Append(field.Type.HashSignature).Append(';');
        }

        uint hash = 2166136261;
        foreach (byte b in Encoding.UTF8.GetBytes(builder.ToString()))
        {
            hash ^= b;
            hash *= 16777619;
        }

        return hash;
    }

    /// <summary>
    /// 모든 Sheet의 데이터를 순서대로 읽는다. 각 행의 값은 Fields 순서이다.
    /// 값을 해석할 수 없거나 Key가 비었거나 중복되면 errors에 추가하고 null을 반환한다.
    /// </summary>
    public List<object[]> ParseRows(DataTableErrors errors)
    {
        int errorCount = errors.Count;
        List<object[]> result = new List<object[]>();

        int keyIndex = _fields.FindIndex(field => field.IsKey);
        Dictionary<object, string> keyLocations = new Dictionary<object, string>();

        foreach (SheetSource sheet in _sheets)
        {
            for (int rowIndex = HeaderRowCount; rowIndex < sheet.Rows.Count; rowIndex++)
            {
                List<string> row = sheet.Rows[rowIndex];
                if (IsEmptyRow(row, sheet.Columns))
                    continue;

                object[] values = new object[_fields.Count];
                for (int i = 0; i < _fields.Count; i++)
                {
                    DataTableField field = _fields[i];
                    int column = sheet.Columns[i];
                    string text = GetCell(row, column);
                    string location = sheet.GetLocation(rowIndex, column);

                    if (field.IsKey && text.Trim().Length == 0)
                    {
                        errors.Add(_errorLabel, location, string.Format("Key 필드({0})가 비어 있습니다.", field.Name));
                        continue;
                    }

                    if (!DataTableValueParser.TryParse(field.Type, text, out object value, out string error))
                    {
                        errors.Add(_errorLabel, location, string.Format("{0}({1}) : {2}", field.Name, field.Type.Signature, error));
                        continue;
                    }

                    values[i] = value;

                    if (i == keyIndex)
                    {
                        if (keyLocations.TryGetValue(value, out string firstLocation))
                            errors.Add(_errorLabel, location, string.Format("Key 값이 중복됩니다. ({0}, 처음 위치 {1})", value, firstLocation));
                        else
                            keyLocations.Add(value, location);
                    }
                }

                result.Add(values);
            }
        }

        return errors.Count == errorCount ? result : null;
    }

    /// <summary>
    /// 헤더 3줄을 해석한다. 열은 1행 필드명이 처음 비는 곳에서 끝난다.
    /// </summary>
    private static SheetSource ParseHeader(string tableName, string label, DataTableConfig.SheetEntry sheetEntry, List<List<string>> rows,
        DataTableErrors errors, out List<DataTableField> fields)
    {
        fields = new List<DataTableField>();
        SheetSource sheet = new SheetSource(sheetEntry.ExcelFile, sheetEntry.SheetName, rows);
        string sheetLocation = sheetEntry.ExcelFile + "/" + sheetEntry.SheetName;

        if (rows.Count < HeaderRowCount)
        {
            errors.Add(label, sheetLocation, "헤더 3줄(필드명, 자료형, 조건)이 없습니다.");
            return null;
        }

        List<string> nameRow = rows[NameRow];
        int columnCount = 0;
        while (columnCount < nameRow.Count && nameRow[columnCount].Trim().Length > 0)
            columnCount++;


        int errorCount = errors.Count;
        HashSet<string> names = new HashSet<string>();
        string keyName = null;
        List<int> columns = new List<int>();

        // 같은 Sheet의 GenEnum 정의를 먼저 해석한다. (같은 테이블 안에서 자기 GenEnum을 일반 enum으로 참조할 수 있도록)
        // 정의 필드는 여기서 만든 자료형을 그대로 써서, 참조가 같은 항목 목록 객체를 공유하게 한다.
        DataTableFieldType[] genEnumDefinitions = new DataTableFieldType[columnCount];
        Dictionary<string, DataTableFieldType> localGenEnums = new Dictionary<string, DataTableFieldType>();
        for (int column = 0; column < columnCount; column++)
        {
            if (nameRow[column].Trim().StartsWith("#", StringComparison.Ordinal))
                continue;

            if (DataTableFieldType.TryParse(GetCell(rows[TypeRow], column), out DataTableFieldType genEnumType, out string _)
                && genEnumType.IsGenEnumDefinition)
            {
                genEnumDefinitions[column] = genEnumType;
                if (!localGenEnums.ContainsKey(genEnumType.GenEnumName))
                    localGenEnums.Add(genEnumType.GenEnumName, genEnumType);
            }
        }

        for (int column = 0; column < columnCount; column++)
        {
            string rawName = nameRow[column].Trim();
            if (rawName.StartsWith("#", StringComparison.Ordinal))
                continue;

            bool isKey = rawName.StartsWith("*", StringComparison.Ordinal);
            string name = isKey ? rawName.Substring(1).Trim() : rawName;
            string nameLocation = sheet.GetLocation(NameRow, column);
            bool valid = true;

            if (!IsValidIdentifier(name))
            {
                errors.Add(label, nameLocation, string.Format("필드명({0})은 C# 식별자로 쓸 수 없습니다. (영문자/_로 시작, 영문자/숫자/_만, 키워드 제외)", name));
                valid = false;
            }
            else if (_reservedFieldNames.Contains(name) || name == tableName)
            {
                errors.Add(label, nameLocation, string.Format("필드명({0})은 테이블명 또는 생성 class가 쓰는 이름이라 쓸 수 없습니다.", name));
                valid = false;
            }
            else if (!names.Add(name))
            {
                errors.Add(label, nameLocation, string.Format("필드명({0})이 중복됩니다.", name));
                valid = false;
            }

            string typeText = GetCell(rows[TypeRow], column);
            DataTableFieldType type = genEnumDefinitions[column];
            string typeError = null;
            if (type == null && !DataTableFieldType.TryParse(typeText, out type, out typeError, localGenEnums))
            {
                errors.Add(label, sheet.GetLocation(TypeRow, column), string.Format("{0} : {1}", name, typeError));
                valid = false;
            }

            string condition = GetCell(rows[ConditionRow], column).Trim().ToUpperInvariant();
            if (condition != "S" && condition != "C" && condition != "SC")
            {
                errors.Add(label, sheet.GetLocation(ConditionRow, column), string.Format("{0} : 조건은 S, C, SC 중 하나여야 합니다. ({1})", name, condition));
                valid = false;
            }

            if (isKey)
            {
                if (keyName != null)
                {
                    errors.Add(label, nameLocation, string.Format("Key 필드는 하나만 쓸 수 있습니다. ({0}, {1})", keyName, name));
                    valid = false;
                }
                else
                {
                    keyName = name;
                }

                if (type != null && !type.CanBeKey)
                {
                    errors.Add(label, nameLocation, string.Format("Key 필드({0})의 자료형은 byte, short, int, long, string, enum만 쓸 수 있습니다. ({1})", name, type.Signature));
                    valid = false;
                }
            }

            if (!valid)
                continue;

            fields.Add(new DataTableField(name, type, isKey, condition.Contains("S"), condition.Contains("C")));
            columns.Add(column);
        }

        if (errors.Count != errorCount)
            return null;

        if (fields.Count == 0)
        {
            errors.Add(label, sheetLocation, "메모 필드를 제외한 필드가 없습니다.");
            return null;
        }

        sheet.Columns = columns.ToArray();
        return sheet;
    }

    private static bool HasSameStructure(List<DataTableField> a, List<DataTableField> b)
    {
        if (a.Count != b.Count)
            return false;

        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].StructureSignature != b[i].StructureSignature)
                return false;
        }

        return true;
    }

    /// <summary>
    /// 메모 필드를 제외한 필드 열이 모두 비어 있으면 true. (메모 열에만 글이 있는 행도 빈 행으로 본다)
    /// </summary>
    private static bool IsEmptyRow(List<string> row, int[] columns)
    {
        foreach (int column in columns)
        {
            if (GetCell(row, column).Trim().Length > 0)
                return false;
        }

        return true;
    }

    private static string GetCell(List<string> row, int column)
    {
        return column < row.Count ? row[column] : string.Empty;
    }

    /// <summary>
    /// 읽은 Sheet 하나. Columns[i]는 Fields[i]의 열 인덱스. (Sheet마다 메모 필드 위치가 다를 수 있다)
    /// </summary>
    private sealed class SheetSource
    {
        public SheetSource(string excelFile, string sheetName, List<List<string>> rows)
        {
            ExcelFile = excelFile;
            SheetName = sheetName;
            Rows = rows;
        }

        public string ExcelFile { get; }

        public string SheetName { get; }

        public List<List<string>> Rows { get; }

        public int[] Columns { get; set; }

        public string GetLocation(int rowIndex, int columnIndex)
        {
            return ExcelFile + "/" + SheetName + " " + XlsxReader.GetCellAddress(rowIndex, columnIndex);
        }
    }
}
