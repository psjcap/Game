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
    /// 코드 생성이 켜진 테이블의 코드와 DataTableManager를 만든다.
    /// 설정에 없는 테이블의 이전 생성 파일은 지우지 않는다. (참조하는 코드가 깨지지 않도록. 정리는 Cleanup)
    /// </summary>
    public static bool GenerateCode(DataTableConfig config, DataTableErrors errors, out int generatedCount)
    {
        generatedCount = 0;
        ValidateTableNames(config, errors);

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
                if (definition != null)
                    definitions.Add(definition);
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

        foreach (DataTableDefinition definition in definitions)
        {
            WriteTextIfChanged(Path.Combine(folder, DataTableCodeGenerator.GetTableFileName(definition.Name)),
                DataTableCodeGenerator.GenerateTable(definition, Target));
            WriteTextIfChanged(Path.Combine(folder, DataTableCodeGenerator.GetManagerPartFileName(definition.Name)),
                DataTableCodeGenerator.GenerateManagerPart(definition, Target));
        }

        WriteManager(config, folder);

        AssetDatabase.Refresh();
        generatedCount = definitions.Count;
        return true;
    }

    /// <summary>
    /// 데이터 생성이 켜진 테이블의 Binary 파일을 만든다.
    /// 설정에 없는 테이블의 이전 Binary 파일은 지우지 않는다. (정리는 Cleanup)
    /// </summary>
    public static bool GenerateData(DataTableConfig config, DataTableErrors errors, out int generatedCount)
    {
        generatedCount = 0;
        ValidateTableNames(config, errors);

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
    /// 설정에 없는 테이블의 생성 파일(코드, Binary)을 찾는다. 결과는 프로젝트 기준 경로(Assets/...).
    /// 코드는 생성 표시가 있는 파일만 찾는다. (사람이 넣은 파일은 건드리지 않는다)
    /// </summary>
    public static List<string> FindStaleFiles(DataTableConfig config)
    {
        List<string> result = new List<string>();

        HashSet<string> keepCode = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DataTableCodeGenerator.ManagerFileName };
        HashSet<string> keepBinary = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DataTableConfig.TableEntry entry in config.Tables)
        {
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
                if (!keepCode.Contains(fileName) && IsGeneratedFile(path))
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
    /// 설정에 없는 테이블의 생성 파일(코드, Binary)을 지운다. 지운 파일 경로를 반환한다.
    /// DataTableManager.cs가 있으면 지운 테이블을 빼고 다시 만든다. (Init에서 지운 테이블을 부르지 않도록)
    /// </summary>
    public static List<string> Cleanup(DataTableConfig config)
    {
        List<string> staleFiles = FindStaleFiles(config);
        foreach (string assetPath in staleFiles)
            AssetDatabase.DeleteAsset(assetPath);

        string codeFolder = DataTablePaths.GetProjectFullPath(DataTablePaths.GeneratedCodeFolder);
        if (IsGeneratedFile(Path.Combine(codeFolder, DataTableCodeGenerator.ManagerFileName)))
            WriteManager(config, codeFolder);

        AssetDatabase.Refresh();
        return staleFiles;
    }

    /// <summary>
    /// DataTableManager.cs를 만든다. Init에는 설정에 있고 코드가 생성되어 있는 모든 테이블을 넣는다. (이번에 생성하지 않은 테이블 포함)
    /// </summary>
    private static void WriteManager(DataTableConfig config, string codeFolder)
    {
        List<string> tableNames = new List<string>();
        foreach (DataTableConfig.TableEntry entry in config.Tables)
        {
            if (IsGeneratedFile(Path.Combine(codeFolder, DataTableCodeGenerator.GetTableFileName(entry.Name)))
                && IsGeneratedFile(Path.Combine(codeFolder, DataTableCodeGenerator.GetManagerPartFileName(entry.Name))))
                tableNames.Add(entry.Name);
        }

        WriteTextIfChanged(Path.Combine(codeFolder, DataTableCodeGenerator.ManagerFileName), DataTableCodeGenerator.GenerateManager(tableNames));
    }

    private static bool IsGeneratedFile(string path)
    {
        if (!File.Exists(path))
            return false;

        using (StreamReader reader = new StreamReader(path))
        {
            string firstLine = reader.ReadLine();
            return firstLine != null && firstLine.StartsWith(DataTableCodeGenerator.GeneratedMarker, StringComparison.Ordinal);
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
