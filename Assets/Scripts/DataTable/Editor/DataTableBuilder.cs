using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;

/// <summary>
/// DataTable 검증, 코드 생성, 데이터 생성. DataTableWindow에서 호출한다.
/// 오류가 하나라도 있으면 파일을 하나도 쓰지 않는다.
/// 생성은 파일을 지우지 않는다. 설정에서 삭제한 테이블의 파일은 Cleanup(미사용 코드, 데이터 삭제 버튼)으로 지운다.
/// </summary>
public static class DataTableBuilder
{
    /// <summary>
    /// 생성 대상. 서버용은 추후 구현.
    /// </summary>
    public const DataTableTarget Target = DataTableTarget.Client;

    private const string RuntimeAssemblyName = "Assembly-CSharp";
    private const string ProgressTitle = "DataTable";

    /// <summary>
    /// 테이블명으로 쓸 수 없는 이름. (DataTable 관련 class 이름, DataTableManager의 공통 멤버 이름)
    /// </summary>
    private static readonly HashSet<string> _reservedNames = new HashSet<string>
    {
        DataTablePaths.ManagerClassName, nameof(DataTableReader), "Init", "LoadBytes", "BinaryFolder",
    };

    /// <summary>
    /// 테이블명과 겹치면 안 되는 타입의 네임스페이스. 생성 코드, DataTableReader, 프로젝트 코드가 using으로 가져오는 네임스페이스이다.
    /// 전역 네임스페이스에 같은 이름의 class가 생기면 using으로 가져온 타입을 가려서 컴파일 에러가 난다. (예: Exception, TextAsset, Array)
    /// </summary>
    private static readonly HashSet<string> _importedNamespaces = new HashSet<string>
    {
        "System", "System.Collections.Generic", "System.IO", "System.Text", "System.Linq", "UnityEngine",
    };

    // _importedNamespaces의 타입 이름 → 전체 이름. 도메인 리로드 때 다시 만들어진다.
    private static Dictionary<string, string> _importedTypeNames;

    private static readonly UTF8Encoding _utf8NoBom = new UTF8Encoding(false);

    /// <summary>
    /// 모든 테이블의 구조와 데이터를 검증한다. 파일은 쓰지 않는다.
    /// </summary>
    public static bool Validate(DataTableConfig config, DataTableErrors errors)
    {
        ValidateTableNames(config, errors);
        ValidateGenEnumNames(config, LoadAllTables(config), errors);

        try
        {
            for (int i = 0; i < config.Tables.Count; i++)
            {
                DataTableConfig.TableEntry entry = config.Tables[i];
                ShowProgress("검증", entry.Name, i, config.Tables.Count);

                DataTableDefinition definition = DataTableDefinition.Load(entry, GetTableLabel(entry, i), errors);
                definition?.ParseRows(errors);
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        return errors.Count == 0;
    }

    /// <summary>
    /// 코드 생성이 켜진 테이블의 코드, 모든 GenEnum enum, DataTableManager를 만든다.
    /// GenEnum enum은 코드 생성 토글과 관계없이 모두 최신 데이터로 다시 만든다. (참조하는 테이블은 최신 항목 목록으로 코드와 데이터를 만들기 때문)
    /// 설정에 없는 테이블의 이전 생성 파일은 지우지 않는다. (참조하는 코드가 깨지지 않도록. 정리는 Cleanup)
    /// 대상(Target)용 필드가 없는 테이블은 건너뛴다. 대상용 필드가 모두 GenEnum인 테이블은 enum 파일만 만든다.
    /// 건너뛰거나 enum만 만든 테이블은 notices에 안내 메시지를 넣는다.
    /// </summary>
    public static bool GenerateCode(DataTableConfig config, DataTableErrors errors, out int tableCount, out int genEnumCount, List<string> notices)
    {
        tableCount = 0;
        genEnumCount = 0;
        ValidateTableNames(config, errors);
        TableSet allTables = LoadAllTables(config);
        ValidateGenEnumNames(config, allTables, errors);

        List<DataTableDefinition> definitions = new List<DataTableDefinition>();
        try
        {
            for (int i = 0; i < config.Tables.Count; i++)
            {
                DataTableConfig.TableEntry entry = config.Tables[i];
                if (!entry.GenerateCode)
                    continue;

                ShowProgress("코드 생성", entry.Name, i, config.Tables.Count);
                DataTableDefinition definition = DataTableDefinition.Load(entry, GetTableLabel(entry, i), errors);
                if (definition == null)
                    continue;

                if (definition.HasFields(Target))
                    definitions.Add(definition);
                else
                    notices.Add(GetNoFieldsNotice(definition.Name));
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        if (errors.Count > 0)
            return false;

        string folder = DataTablePaths.GetProjectFullPath(DataTablePaths.GeneratedCodeFolder);
        Directory.CreateDirectory(folder);

        // GenEnum enum을 먼저 만든다. (테이블 class가 이 enum을 쓴다. 같이 컴파일된다)
        // 정의한 테이블의 코드 생성 토글이 꺼져 있어도 만든다. 참조하는 테이블은 최신 항목 목록으로 번호를 매기므로
        // enum 파일이 오래되면 런타임에 번호와 이름이 어긋난다. (내용이 같으면 쓰지 않으므로 다시 컴파일하지 않는다)
        foreach (DataTableDefinition definition in allTables.Definitions)
        {
            foreach (DataTableField field in definition.GetGenEnumFields(Target))
            {
                WriteTextIfChanged(Path.Combine(folder, DataTableCodeGenerator.GetGenEnumFileName(field.Type.GenEnumName)),
                    DataTableCodeGenerator.GenerateGenEnum(definition.Name, field));
                genEnumCount++;
            }
        }

        foreach (DataTableDefinition definition in definitions)
        {
            if (definition.IsGenEnumOnly(Target))
            {
                notices.Add(string.Format("[{0}] GenEnum 필드만 있어 enum 코드만 만들었습니다.", definition.Name));
                continue;
            }

            WriteTextIfChanged(Path.Combine(folder, DataTableCodeGenerator.GetTableFileName(definition.Name)),
                DataTableCodeGenerator.GenerateTable(definition, Target));
            WriteTextIfChanged(Path.Combine(folder, DataTableCodeGenerator.GetManagerPartFileName(definition.Name)),
                DataTableCodeGenerator.GenerateManagerPart(definition, Target));
            tableCount++;
        }

        WriteManager(config, folder, GetTablesWithoutClass(allTables));

        AssetDatabase.Refresh();
        return true;
    }

    /// <summary>
    /// 데이터 생성이 켜진 테이블의 Binary 파일을 만든다.
    /// 설정에 없는 테이블의 이전 Binary 파일은 지우지 않는다. (정리는 Cleanup)
    /// 대상(Target)용 필드가 없거나 모두 GenEnum인 테이블은 데이터를 만들지 않고 notices에 안내 메시지를 넣는다.
    /// </summary>
    public static bool GenerateData(DataTableConfig config, DataTableErrors errors, out int generatedCount, List<string> notices)
    {
        generatedCount = 0;
        ValidateTableNames(config, errors);
        ValidateGenEnumNames(config, LoadAllTables(config), errors);

        List<KeyValuePair<string, byte[]>> outputs = new List<KeyValuePair<string, byte[]>>();
        try
        {
            for (int i = 0; i < config.Tables.Count; i++)
            {
                DataTableConfig.TableEntry entry = config.Tables[i];
                if (!entry.GenerateData)
                    continue;

                ShowProgress("데이터 생성", entry.Name, i, config.Tables.Count);
                DataTableDefinition definition = DataTableDefinition.Load(entry, GetTableLabel(entry, i), errors);
                if (definition != null && !definition.HasFields(Target))
                {
                    notices.Add(GetNoFieldsNotice(definition.Name));
                    continue;
                }

                if (definition != null && definition.IsGenEnumOnly(Target))
                {
                    notices.Add(string.Format("[{0}] GenEnum 필드만 있어 데이터를 만들지 않았습니다.", definition.Name));
                    continue;
                }

                List<object[]> rows = definition?.ParseRows(errors);
                if (rows != null)
                    outputs.Add(new KeyValuePair<string, byte[]>(entry.Name, DataTableBinaryWriter.Write(definition, Target, rows)));
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        if (errors.Count > 0)
            return false;

        string folder = DataTablePaths.GetProjectFullPath(DataTablePaths.BinaryFolder);
        Directory.CreateDirectory(folder);

        foreach (KeyValuePair<string, byte[]> output in outputs)
            WriteBytesIfChanged(Path.Combine(folder, output.Key + DataTablePaths.BinaryExtension), output.Value);

        AssetDatabase.Refresh();
        generatedCount = outputs.Count;
        return true;
    }

    /// <summary>
    /// 테이블명을 검증한다. C# 식별자, 중복(대소문자 무시), 예약된 이름, DataTableManager 멤버 충돌, 기존 class 이름 충돌,
    /// using으로 가져오는 네임스페이스(System, UnityEngine 등)의 타입 이름 충돌.
    /// </summary>
    private static void ValidateTableNames(DataTableConfig config, DataTableErrors errors)
    {
        HashSet<string> globalTypeNames = GetRuntimeGlobalTypeNames();
        Dictionary<string, string> importedTypeNames = GetImportedTypeNames();
        string generatedFolder = DataTablePaths.GetProjectFullPath(DataTablePaths.GeneratedCodeFolder);

        Dictionary<string, string> tableNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> memberOwners = new Dictionary<string, string>();

        for (int i = 0; i < config.Tables.Count; i++)
        {
            string name = config.Tables[i].Name;
            string label = GetTableLabel(config.Tables[i], i);

            if (!DataTableDefinition.IsValidIdentifier(name))
            {
                errors.Add(label, null, "테이블명은 C# 식별자로 쓸 수 있어야 합니다. (영문자/_로 시작, 영문자/숫자/_만, 키워드 제외)");
                continue;
            }

            if (tableNames.TryGetValue(name, out string other))
            {
                errors.Add(label, null, string.Format("테이블명이 중복됩니다. ({0}, 대소문자 무시)", other));
                continue;
            }

            tableNames.Add(name, name);

            if (_reservedNames.Contains(name))
            {
                errors.Add(label, null, "DataTable 툴이 쓰는 이름이라 테이블명으로 쓸 수 없습니다.");
                continue;
            }

            // 기존 class와 이름이 겹치는지. 이전에 생성한 테이블 class는 제외한다.
            if (globalTypeNames.Contains(name) && !IsGeneratedFile(Path.Combine(generatedFolder, DataTableCodeGenerator.GetTableFileName(name))))
            {
                errors.Add(label, null, string.Format("기존 class와 이름이 겹칩니다. ({0}에 같은 이름의 타입이 있습니다)", RuntimeAssemblyName));
                continue;
            }

            // using으로 가져오는 타입과 이름이 겹치는지. (전역 class가 그 타입을 가려서 컴파일 에러가 난다)
            if (importedTypeNames.TryGetValue(name, out string importedType))
            {
                errors.Add(label, null, string.Format("{0}와 이름이 겹칩니다. 같은 이름의 class를 만들면 이 타입을 쓰는 코드가 컴파일되지 않습니다.", importedType));
                continue;
            }

            // DataTableManager 안에서 멤버 이름이 겹치는지. (예: 테이블 A의 LoadA와 테이블 LoadA)
            string[] members = { name, "Load" + name, "_" + char.ToLowerInvariant(name[0]) + name.Substring(1) };
            foreach (string member in members)
            {
                if (memberOwners.TryGetValue(member, out string owner))
                    errors.Add(label, null, string.Format("DataTableManager 멤버 이름({0})이 테이블 {1}과 겹칩니다.", member, owner));
                else
                    memberOwners.Add(member, name);
            }
        }
    }

    /// <summary>
    /// 오류 메시지에 쓰는 테이블 표시 이름. 이름이 비어 있으면 "#번호"(1부터).
    /// </summary>
    private static string GetTableLabel(DataTableConfig.TableEntry entry, int index)
    {
        return string.IsNullOrEmpty(entry.Name) ? string.Format("#{0}", index + 1) : entry.Name;
    }

    /// <summary>
    /// Assembly-CSharp의 전역 네임스페이스 타입 이름. (제네릭 타입은 이름에 `가 붙어 겹치지 않는다)
    /// </summary>
    private static HashSet<string> GetRuntimeGlobalTypeNames()
    {
        HashSet<string> result = new HashSet<string>();
        // DataTableReader가 들어 있는 어셈블리가 Assembly-CSharp이다.
        foreach (Type type in typeof(DataTableReader).Assembly.GetTypes())
        {
            if (string.IsNullOrEmpty(type.Namespace) && !type.IsNested)
                result.Add(type.Name);
        }

        return result;
    }

    /// <summary>
    /// Assembly-CSharp가 참조하는 어셈블리에서 _importedNamespaces에 속한 public 타입 이름을 모은다. (이름 → 전체 이름)
    /// 제네릭 타입은 이름에 `가 붙어 테이블명과 겹치지 않으므로 제외한다.
    /// </summary>
    private static Dictionary<string, string> GetImportedTypeNames()
    {
        if (_importedTypeNames != null)
            return _importedTypeNames;

        _importedTypeNames = new Dictionary<string, string>();
        foreach (System.Reflection.AssemblyName assemblyName in typeof(DataTableReader).Assembly.GetReferencedAssemblies())
        {
            Type[] types;
            try
            {
                types = System.Reflection.Assembly.Load(assemblyName).GetExportedTypes();
            }
            catch (Exception)
            {
                // 읽을 수 없는 어셈블리는 건너뛴다.
                continue;
            }

            foreach (Type type in types)
            {
                if (type.IsNested || type.IsGenericTypeDefinition || type.Namespace == null || !_importedNamespaces.Contains(type.Namespace))
                    continue;

                if (!_importedTypeNames.ContainsKey(type.Name))
                    _importedTypeNames.Add(type.Name, type.FullName);
            }
        }

        return _importedTypeNames;
    }

    /// <summary>
    /// 지울 생성 파일(코드, Binary)을 찾는다. 결과는 프로젝트 기준 경로(Assets/...).
    /// - 설정에 없는 테이블, 대상(Target)용 필드가 없거나 모두 GenEnum인 테이블의 테이블 class, Manager 부분, Binary
    /// - 어느 테이블에서도 정의하지 않는 GenEnum 파일 (Excel을 읽지 못한 테이블이 있으면 판단할 수 없으므로 GenEnum 파일은 지우지 않는다)
    /// 코드는 생성 표시가 있는 파일만 찾는다. (사람이 넣은 파일은 건드리지 않는다)
    /// </summary>
    public static List<string> FindStaleFiles(DataTableConfig config)
    {
        TableSet allTables = LoadAllTables(config);
        HashSet<string> noClassTables = GetTablesWithoutClass(allTables);

        List<string> result = new List<string>();

        HashSet<string> keepCode = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DataTableCodeGenerator.ManagerFileName };
        HashSet<string> keepBinary = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string genEnumName in GetGenEnumNames(allTables))
            keepCode.Add(DataTableCodeGenerator.GetGenEnumFileName(genEnumName));

        foreach (DataTableConfig.TableEntry entry in config.Tables)
        {
            if (noClassTables.Contains(entry.Name))
                continue;

            keepCode.Add(DataTableCodeGenerator.GetTableFileName(entry.Name));
            keepCode.Add(DataTableCodeGenerator.GetManagerPartFileName(entry.Name));
            keepBinary.Add(entry.Name + DataTablePaths.BinaryExtension);
        }

        string codeFolder = DataTablePaths.GetProjectFullPath(DataTablePaths.GeneratedCodeFolder);
        if (Directory.Exists(codeFolder))
        {
            foreach (string path in Directory.GetFiles(codeFolder, "*.cs"))
            {
                string fileName = Path.GetFileName(path);
                if (keepCode.Contains(fileName) || !IsGeneratedFile(path))
                    continue;

                if (!allTables.AllLoaded && IsGenEnumFile(path))
                    continue;

                result.Add(DataTablePaths.GeneratedCodeFolder + "/" + fileName);
            }
        }

        string binaryFolder = DataTablePaths.GetProjectFullPath(DataTablePaths.BinaryFolder);
        if (Directory.Exists(binaryFolder))
        {
            foreach (string path in Directory.GetFiles(binaryFolder, "*" + DataTablePaths.BinaryExtension))
            {
                string fileName = Path.GetFileName(path);
                if (!keepBinary.Contains(fileName))
                    result.Add(DataTablePaths.BinaryFolder + "/" + fileName);
            }
        }

        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }

    /// <summary>
    /// FindStaleFiles로 찾아 사용자가 확인한 파일(filesToDelete)을 지운다. 지운 파일 경로를 반환한다.
    /// 확인 후 다시 계산하지 않고 받은 목록만 지운다. (확인하지 않은 파일이 지워지지 않도록)
    /// DataTableManager.cs가 있으면 지운 테이블을 빼고 다시 만든다. (Init에서 지운 테이블을 부르지 않도록)
    /// </summary>
    public static List<string> Cleanup(DataTableConfig config, IReadOnlyList<string> filesToDelete)
    {
        List<string> deletedFiles = new List<string>();
        foreach (string assetPath in filesToDelete)
        {
            if (AssetDatabase.DeleteAsset(assetPath))
                deletedFiles.Add(assetPath);
        }

        string codeFolder = DataTablePaths.GetProjectFullPath(DataTablePaths.GeneratedCodeFolder);
        if (IsGeneratedFile(Path.Combine(codeFolder, DataTableCodeGenerator.ManagerFileName)))
            WriteManager(config, codeFolder, GetTablesWithoutClass(LoadAllTables(config)));

        AssetDatabase.Refresh();
        return deletedFiles;
    }

    /// <summary>
    /// DataTableManager.cs를 만든다. Init에는 설정에 있고 코드가 생성되어 있는 모든 테이블을 넣는다. (이번에 생성하지 않은 테이블 포함)
    /// 테이블 class를 만들지 않는 테이블(noClassTables : 대상용 필드가 없거나 모두 GenEnum)은 이전 생성 파일이 남아 있어도 넣지 않는다.
    /// </summary>
    private static void WriteManager(DataTableConfig config, string codeFolder, HashSet<string> noClassTables)
    {
        List<string> tableNames = new List<string>();
        foreach (DataTableConfig.TableEntry entry in config.Tables)
        {
            if (noClassTables.Contains(entry.Name))
                continue;

            if (IsGeneratedFile(Path.Combine(codeFolder, DataTableCodeGenerator.GetTableFileName(entry.Name)))
                && IsGeneratedFile(Path.Combine(codeFolder, DataTableCodeGenerator.GetManagerPartFileName(entry.Name))))
                tableNames.Add(entry.Name);
        }

        WriteTextIfChanged(Path.Combine(codeFolder, DataTableCodeGenerator.ManagerFileName), DataTableCodeGenerator.GenerateManager(tableNames));
    }

    /// <summary>
    /// 설정의 모든 테이블을 읽은 결과. (오류는 무시. 읽지 못한 테이블은 빠진다)
    /// </summary>
    private sealed class TableSet
    {
        public readonly List<DataTableDefinition> Definitions = new List<DataTableDefinition>();

        /// <summary>
        /// 이름이 있는 모든 테이블을 읽었는지. false면 읽지 못한 테이블이 있어 GenEnum 정의를 다 알 수 없다.
        /// </summary>
        public bool AllLoaded = true;
    }

    /// <summary>
    /// 설정의 모든 테이블을 읽는다. (코드 생성 토글과 관계없이. Excel 헤더와 GenEnum 항목)
    /// 미사용 파일 판단, DataTableManager.Init 목록, GenEnum 이름 검증에 쓴다.
    /// 읽으면서 GenEnum 정의(DataTableFieldType.GenEnumRegistry)를 채운다. 다른 테이블의 GenEnum을 일반 enum으로 쓰는 테이블은
    /// 정의를 찾기 전에는 읽지 못하므로, 새 정의가 더 나오지 않을 때까지 읽지 못한 테이블을 다시 읽는다. (테이블 순서와 무관)
    /// 정의가 하나라도 있으면 정의 목록이 완성된 뒤 모든 테이블을 한 번 더 읽어 결과를 만든다.
    /// (정의보다 먼저 읽힌 테이블은 이미 컴파일된 같은 이름의 enum으로 읽혔을 수 있으므로)
    /// 검증, 생성, 삭제는 모두 이 함수를 먼저 불러 GenEnumRegistry를 최신으로 만든 뒤 테이블을 읽는다.
    /// </summary>
    private static TableSet LoadAllTables(DataTableConfig config)
    {
        Dictionary<string, DataTableField> registry = new Dictionary<string, DataTableField>();
        DataTableFieldType.GenEnumRegistry = registry;

        DataTableDefinition[] loaded = new DataTableDefinition[config.Tables.Count];
        bool foundNew = true;
        while (foundNew)
        {
            foundNew = false;
            for (int i = 0; i < config.Tables.Count; i++)
            {
                DataTableConfig.TableEntry entry = config.Tables[i];
                if (loaded[i] != null || string.IsNullOrEmpty(entry.Name))
                    continue;

                DataTableDefinition definition = DataTableDefinition.Load(entry, GetTableLabel(entry, i), new DataTableErrors());
                if (definition == null)
                    continue;

                loaded[i] = definition;
                foreach (DataTableField field in definition.Fields)
                {
                    // 같은 이름을 여러 곳에서 정의한 경우는 ValidateGenEnumNames가 오류로 알린다. (먼저 읽은 정의를 쓴다)
                    if (field.Type.IsGenEnumDefinition && !registry.ContainsKey(field.Type.GenEnumName))
                    {
                        registry.Add(field.Type.GenEnumName, field);
                        foundNew = true;
                    }
                }
            }
        }

        TableSet result = new TableSet();
        for (int i = 0; i < config.Tables.Count; i++)
        {
            DataTableConfig.TableEntry entry = config.Tables[i];
            if (string.IsNullOrEmpty(entry.Name))
                continue;

            DataTableDefinition definition = loaded[i];
            if (registry.Count > 0)
                definition = DataTableDefinition.Load(entry, GetTableLabel(entry, i), new DataTableErrors());

            if (definition != null)
                result.Definitions.Add(definition);
            else
                result.AllLoaded = false;
        }

        return result;
    }

    /// <summary>
    /// 테이블 class, Manager 부분, 데이터를 만들지 않는 테이블 이름. (대상용 필드가 없거나 모두 GenEnum)
    /// 읽지 못한 테이블은 판단할 수 없으므로 넣지 않는다. (파일을 지우지 않도록)
    /// </summary>
    private static HashSet<string> GetTablesWithoutClass(TableSet tables)
    {
        HashSet<string> result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DataTableDefinition definition in tables.Definitions)
        {
            if (!definition.HasFields(Target) || definition.IsGenEnumOnly(Target))
                result.Add(definition.Name);
        }

        return result;
    }

    /// <summary>
    /// 대상(Target)용 GenEnum 필드가 만드는 enum 이름.
    /// </summary>
    private static HashSet<string> GetGenEnumNames(TableSet tables)
    {
        HashSet<string> result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DataTableDefinition definition in tables.Definitions)
        {
            foreach (DataTableField field in definition.GetGenEnumFields(Target))
                result.Add(field.Type.GenEnumName);
        }

        return result;
    }

    /// <summary>
    /// GenEnum 이름을 검증한다. 한 곳에서만 정의(모든 테이블, 모든 필드, 대상과 무관), 테이블명/예약 이름/using 타입/기존 class와 겹치면 안 된다.
    /// (이전에 생성한 GenEnum 파일의 enum은 기존 class에서 제외)
    /// 다른 테이블의 GenEnum을 일반 enum으로 쓰는 필드가 대상(Target)용이면, 정의한 필드도 대상용이어야 한다. (아니면 enum 파일이 생성되지 않는다)
    /// </summary>
    private static void ValidateGenEnumNames(DataTableConfig config, TableSet tables, DataTableErrors errors)
    {
        HashSet<string> globalTypeNames = GetRuntimeGlobalTypeNames();
        Dictionary<string, string> importedTypeNames = GetImportedTypeNames();
        string generatedFolder = DataTablePaths.GetProjectFullPath(DataTablePaths.GeneratedCodeFolder);

        HashSet<string> tableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DataTableConfig.TableEntry entry in config.Tables)
        {
            if (!string.IsNullOrEmpty(entry.Name))
                tableNames.Add(entry.Name);
        }

        // 파일 이름(GenEnum 이름.cs)이 겹치지 않도록 대소문자를 무시한다.
        Dictionary<string, string> owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DataTableDefinition definition in tables.Definitions)
        {
            foreach (DataTableField field in definition.Fields)
            {
                if (field.Type.IsGenEnumReference)
                {
                    if (field.IsIncluded(Target) && DataTableFieldType.GenEnumRegistry != null
                        && DataTableFieldType.GenEnumRegistry.TryGetValue(field.Type.GenEnumName, out DataTableField genEnumDefinition)
                        && !genEnumDefinition.IsIncluded(Target))
                    {
                        errors.Add(definition.Name, null, string.Format("{0} 필드가 쓰는 GenEnum({1})의 정의 필드가 {2}이 아니라 enum이 생성되지 않습니다. 정의 필드의 조건을 확인하세요.",
                            field.Name, field.Type.GenEnumName, TargetName));
                    }

                    continue;
                }

                if (!field.Type.IsGenEnumDefinition)
                    continue;

                string name = field.Type.GenEnumName;
                string owner = definition.Name + "." + field.Name;
                if (owners.TryGetValue(name, out string firstOwner))
                {
                    errors.Add(definition.Name, null, string.Format("GenEnum 이름({0})이 {1}에서도 정의되어 있습니다. GenEnum은 한 곳에서만 정의하고, 다른 곳에서는 일반 enum 자료형({0})으로 쓰세요.", name, firstOwner));
                    continue;
                }

                owners.Add(name, owner);

                if (tableNames.Contains(name))
                    errors.Add(definition.Name, null, string.Format("GenEnum 이름({0})이 테이블명과 겹칩니다. ({1})", name, owner));
                else if (_reservedNames.Contains(name))
                    errors.Add(definition.Name, null, string.Format("GenEnum 이름({0})은 DataTable 툴이 쓰는 이름이라 쓸 수 없습니다. ({1})", name, owner));
                else if (importedTypeNames.TryGetValue(name, out string importedType))
                    errors.Add(definition.Name, null, string.Format("GenEnum 이름({0})이 {1}와 겹칩니다. ({2})", name, importedType, owner));
                else if (globalTypeNames.Contains(name) && !IsGenEnumFile(Path.Combine(generatedFolder, DataTableCodeGenerator.GetGenEnumFileName(name))))
                    errors.Add(definition.Name, null, string.Format("GenEnum 이름({0})이 기존 class와 겹칩니다. ({1})", name, owner));
            }
        }
    }

    private static string GetNoFieldsNotice(string tableName)
    {
        return string.Format("[{0}] {1} 필드가 없어 건너뛰었습니다.", tableName, TargetName);
    }

    /// <summary>
    /// 대상 이름. (메시지 표시용)
    /// </summary>
    public static string TargetName => Target == DataTableTarget.Server ? "서버용" : "클라이언트용";

    private static bool IsGeneratedFile(string path)
    {
        return FirstLineStartsWith(path, DataTableCodeGenerator.GeneratedMarker);
    }

    private static bool IsGenEnumFile(string path)
    {
        return FirstLineStartsWith(path, DataTableCodeGenerator.GenEnumMarker);
    }

    private static bool FirstLineStartsWith(string path, string marker)
    {
        if (!File.Exists(path))
            return false;

        using (StreamReader reader = new StreamReader(path))
        {
            string firstLine = reader.ReadLine();
            return firstLine != null && firstLine.StartsWith(marker, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// 내용이 바뀐 경우에만 쓴다. (같은 내용이면 다시 컴파일하지 않도록)
    /// </summary>
    private static void WriteTextIfChanged(string path, string content)
    {
        if (File.Exists(path) && File.ReadAllText(path, _utf8NoBom) == content)
            return;

        File.WriteAllText(path, content, _utf8NoBom);
    }

    private static void WriteBytesIfChanged(string path, byte[] bytes)
    {
        if (File.Exists(path))
        {
            byte[] existing = File.ReadAllBytes(path);
            if (existing.SequenceEqual(bytes))
                return;
        }

        File.WriteAllBytes(path, bytes);
    }

    private static void ShowProgress(string step, string tableName, int index, int count)
    {
        EditorUtility.DisplayProgressBar(ProgressTitle, string.Format("{0} : {1}", step, tableName), count > 0 ? (float)index / count : 0f);
    }
}
