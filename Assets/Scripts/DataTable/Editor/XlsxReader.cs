using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;

/// <summary>
/// 외부 라이브러리 없이 .xlsx 파일을 읽는다. (.xlsx는 XML 파일을 zip으로 묶은 형식)
/// 셀 값은 모두 문자열로 돌려준다.
/// - 숫자 : 파일에 저장된 값 그대로 (서식은 해석하지 않는다)
/// - bool : "TRUE" / "FALSE"
/// - 수식 : Excel이 마지막으로 계산해서 저장한 값
/// Excel에서 파일을 열어 둔 상태에서도 읽을 수 있도록 FileShare.ReadWrite로 연다.
/// </summary>
public sealed class XlsxReader : IDisposable
{
    private const string RelationshipTypeOfficeDocument = "/officeDocument";
    private const string RelationshipTypeSharedStrings = "/sharedStrings";

    private readonly FileStream _stream;
    private readonly ZipArchive _archive;
    private readonly List<string> _sheetNames = new List<string>();
    private readonly Dictionary<string, string> _sheetEntries = new Dictionary<string, string>();
    private readonly List<string> _sharedStrings = new List<string>();

    public XlsxReader(string path)
    {
        _stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        try
        {
            _archive = new ZipArchive(_stream, ZipArchiveMode.Read);
            LoadWorkbook();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    /// 파일 안의 모든 Sheet 이름. (파일에 저장된 순서)
    /// </summary>
    public IReadOnlyList<string> SheetNames => _sheetNames;

    /// <summary>
    /// 파일을 열어 Sheet 이름 목록만 읽는다.
    /// </summary>
    public static List<string> ReadSheetNames(string path)
    {
        using (XlsxReader reader = new XlsxReader(path))
            return new List<string>(reader.SheetNames);
    }

    /// <summary>
    /// Sheet의 모든 셀을 읽는다. 결과는 [행][열] (0부터 시작).
    /// 값이 없는 셀은 빈 문자열이며, 행마다 길이가 다를 수 있다.
    /// </summary>
    public List<List<string>> ReadSheet(string sheetName)
    {
        if (!_sheetEntries.TryGetValue(sheetName, out string entryPath))
            throw new InvalidDataException(string.Format("Sheet를 찾을 수 없습니다. ({0})", sheetName));

        List<List<string>> rows = new List<List<string>>();
        using (XmlReader reader = OpenXml(entryPath))
        {
            if (reader == null)
                throw new InvalidDataException(string.Format("Sheet 데이터가 없습니다. ({0}, {1})", sheetName, entryPath));

            // 셀 데이터는 sheetData 안에만 있다. (확장 영역 등 다른 요소를 셀로 읽지 않도록 범위를 제한한다)
            bool found = false;
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "sheetData")
                {
                    found = true;
                    break;
                }
            }

            if (!found || reader.IsEmptyElement)
                return rows;

            using (XmlReader data = reader.ReadSubtree())
            {
                int rowIndex = -1;
                int columnIndex = -1;
                while (data.Read())
                {
                    if (data.NodeType != XmlNodeType.Element)
                        continue;

                    if (data.LocalName == "row")
                    {
                        string rowText = data.GetAttribute("r");
                        rowIndex = rowText != null ? int.Parse(rowText, CultureInfo.InvariantCulture) - 1 : rowIndex + 1;
                        columnIndex = -1;
                    }
                    else if (data.LocalName == "c")
                    {
                        string cellReference = data.GetAttribute("r");
                        columnIndex = cellReference != null ? ParseColumnIndex(cellReference) : columnIndex + 1;

                        string type = data.GetAttribute("t");
                        string value = ReadCellValue(data, type);
                        if (rowIndex >= 0 && columnIndex >= 0 && value.Length > 0)
                            SetCell(rows, rowIndex, columnIndex, value);
                    }
                }
            }
        }

        return rows;
    }

    public void Dispose()
    {
        _archive?.Dispose();
        _stream?.Dispose();
    }

    /// <summary>
    /// 열 인덱스(0부터)를 Excel 열 이름(A, B, ..., AA)으로 바꾼다.
    /// </summary>
    public static string GetColumnName(int columnIndex)
    {
        StringBuilder builder = new StringBuilder();
        int value = columnIndex + 1;
        while (value > 0)
        {
            int remainder = (value - 1) % 26;
            builder.Insert(0, (char)('A' + remainder));
            value = (value - 1) / 26;
        }

        return builder.ToString();
    }

    /// <summary>
    /// 행/열 인덱스(0부터)를 Excel 셀 주소(예: B12)로 바꾼다.
    /// </summary>
    public static string GetCellAddress(int rowIndex, int columnIndex)
    {
        return GetColumnName(columnIndex) + (rowIndex + 1).ToString(CultureInfo.InvariantCulture);
    }

    private void LoadWorkbook()
    {
        // _rels/.rels에서 workbook 위치를 찾는다. (보통 xl/workbook.xml)
        string workbookPath = "xl/workbook.xml";
        foreach (Relationship relationship in ReadRelationships("_rels/.rels", ""))
        {
            if (relationship.Type.EndsWith(RelationshipTypeOfficeDocument, StringComparison.Ordinal))
            {
                workbookPath = relationship.Target;
                break;
            }
        }

        string workbookFolder = GetFolder(workbookPath);
        string workbookRelsPath = workbookFolder + "_rels/" + GetFileName(workbookPath) + ".rels";
        Dictionary<string, string> targets = new Dictionary<string, string>();
        string sharedStringsPath = null;
        foreach (Relationship relationship in ReadRelationships(workbookRelsPath, workbookFolder))
        {
            targets[relationship.Id] = relationship.Target;
            if (relationship.Type.EndsWith(RelationshipTypeSharedStrings, StringComparison.Ordinal))
                sharedStringsPath = relationship.Target;
        }

        using (XmlReader reader = OpenXml(workbookPath))
        {
            if (reader == null)
                throw new InvalidDataException("workbook 정보가 없습니다. .xlsx 파일이 맞는지 확인하세요.");

            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "sheet")
                    continue;

                string name = reader.GetAttribute("name");
                string id = GetRelationshipIdAttribute(reader);
                if (name == null || id == null || !targets.TryGetValue(id, out string target))
                    continue;

                _sheetNames.Add(name);
                _sheetEntries[name] = target;
            }
        }

        LoadSharedStrings(sharedStringsPath ?? workbookFolder + "sharedStrings.xml");
    }

    private void LoadSharedStrings(string path)
    {
        using (XmlReader reader = OpenXml(path))
        {
            // 문자열 셀이 하나도 없으면 sharedStrings가 없을 수 있다.
            if (reader == null)
                return;

            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "si")
                    _sharedStrings.Add(ReadRichText(reader));
            }
        }
    }

    /// <summary>
    /// 현재 셀(c) 요소의 값을 읽는다. 읽고 나면 reader는 c 요소의 끝에 있다.
    /// </summary>
    private string ReadCellValue(XmlReader reader, string type)
    {
        if (reader.IsEmptyElement)
            return string.Empty;

        string value = null;
        string inlineText = null;
        using (XmlReader subtree = reader.ReadSubtree())
        {
            // 첫 Read는 c 요소 자신. 그다음부터 하위 노드.
            subtree.Read();
            subtree.Read();
            while (!subtree.EOF)
            {
                if (subtree.NodeType == XmlNodeType.Element && subtree.LocalName == "v")
                {
                    // ReadElementContentAsString은 v 요소 다음 노드로 이동한다.
                    value = subtree.ReadElementContentAsString();
                    continue;
                }

                if (subtree.NodeType == XmlNodeType.Element && subtree.LocalName == "is")
                {
                    // ReadRichText가 끝나면 is 요소의 끝에 있으므로 Read로 다음 노드로 간다.
                    inlineText = ReadRichText(subtree);
                }

                subtree.Read();
            }
        }

        switch (type)
        {
            case "s":
                if (value == null)
                    return string.Empty;
                int index = int.Parse(value, CultureInfo.InvariantCulture);
                if (index < 0 || index >= _sharedStrings.Count)
                    throw new InvalidDataException(string.Format("공유 문자열 인덱스가 잘못되었습니다. ({0})", index));
                return _sharedStrings[index];

            case "inlineStr":
                return inlineText ?? string.Empty;

            case "b":
                return value == "1" ? "TRUE" : "FALSE";

            default:
                // n(숫자), str(수식 문자열), e(오류), d(날짜) : 저장된 값 그대로
                return value ?? string.Empty;
        }
    }

    /// <summary>
    /// si 또는 is 요소의 문자열을 읽는다. 서식이 섞인 문자열(r 요소)은 이어 붙이고, 윗주(rPh)는 제외한다.
    /// 읽고 나면 reader는 해당 요소의 끝에 있다.
    /// </summary>
    private static string ReadRichText(XmlReader reader)
    {
        if (reader.IsEmptyElement)
            return string.Empty;

        StringBuilder builder = new StringBuilder();
        using (XmlReader subtree = reader.ReadSubtree())
        {
            // 첫 Read는 si/is 요소 자신. 그다음부터 하위 노드.
            subtree.Read();
            subtree.Read();
            while (!subtree.EOF)
            {
                if (subtree.NodeType == XmlNodeType.Element && subtree.LocalName == "rPh")
                {
                    // Skip은 다음 형제 노드로 이동한다.
                    subtree.Skip();
                    continue;
                }

                if (subtree.NodeType == XmlNodeType.Element && subtree.LocalName == "t")
                {
                    // ReadElementContentAsString은 t 요소 다음 노드로 이동한다.
                    builder.Append(subtree.ReadElementContentAsString());
                    continue;
                }

                subtree.Read();
            }
        }

        return builder.ToString();
    }

    private static void SetCell(List<List<string>> rows, int rowIndex, int columnIndex, string value)
    {
        while (rows.Count <= rowIndex)
            rows.Add(new List<string>());

        List<string> row = rows[rowIndex];
        while (row.Count <= columnIndex)
            row.Add(string.Empty);

        row[columnIndex] = value;
    }

    /// <summary>
    /// 셀 주소(예: AB12)에서 열 인덱스(0부터)를 구한다.
    /// </summary>
    private static int ParseColumnIndex(string cellReference)
    {
        int column = 0;
        foreach (char c in cellReference)
        {
            if (c >= 'A' && c <= 'Z')
                column = column * 26 + (c - 'A' + 1);
            else if (c >= 'a' && c <= 'z')
                column = column * 26 + (c - 'a' + 1);
            else
                break;
        }

        return column - 1;
    }

    private XmlReader OpenXml(string entryPath)
    {
        ZipArchiveEntry entry = _archive.GetEntry(entryPath);
        if (entry == null)
            return null;

        // Entry 스트림은 XmlReader가 닫힐 때 같이 닫힌다.
        XmlReaderSettings settings = new XmlReaderSettings
        {
            CloseInput = true,
            DtdProcessing = DtdProcessing.Prohibit,
            IgnoreComments = true,
        };
        return XmlReader.Create(entry.Open(), settings);
    }

    private List<Relationship> ReadRelationships(string relsPath, string sourceFolder)
    {
        List<Relationship> result = new List<Relationship>();
        using (XmlReader reader = OpenXml(relsPath))
        {
            if (reader == null)
                return result;

            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "Relationship")
                    continue;

                if (reader.GetAttribute("TargetMode") == "External")
                    continue;

                string id = reader.GetAttribute("Id");
                string type = reader.GetAttribute("Type");
                string target = reader.GetAttribute("Target");
                if (id == null || type == null || target == null)
                    continue;

                result.Add(new Relationship(id, type, ResolvePath(sourceFolder, target)));
            }
        }

        return result;
    }

    /// <summary>
    /// sheet 요소의 r:id 속성을 찾는다. (Transitional / Strict 네임스페이스 모두 지원하기 위해 이름으로 찾는다.)
    /// </summary>
    private static string GetRelationshipIdAttribute(XmlReader reader)
    {
        string result = null;
        if (reader.MoveToFirstAttribute())
        {
            do
            {
                if (reader.LocalName == "id" && !string.IsNullOrEmpty(reader.NamespaceURI))
                {
                    result = reader.Value;
                    break;
                }
            } while (reader.MoveToNextAttribute());

            reader.MoveToElement();
        }

        return result;
    }

    /// <summary>
    /// 관계 파일의 Target을 zip 안의 경로로 바꾼다. ("/"로 시작하면 zip 루트 기준, 아니면 sourceFolder 기준)
    /// </summary>
    private static string ResolvePath(string sourceFolder, string target)
    {
        string combined = target.StartsWith("/", StringComparison.Ordinal) ? target.Substring(1) : sourceFolder + target;

        List<string> parts = new List<string>();
        foreach (string part in combined.Replace('\\', '/').Split('/'))
        {
            if (part.Length == 0 || part == ".")
                continue;

            if (part == "..")
            {
                if (parts.Count > 0)
                    parts.RemoveAt(parts.Count - 1);
                continue;
            }

            parts.Add(part);
        }

        return string.Join("/", parts);
    }

    private static string GetFolder(string entryPath)
    {
        int index = entryPath.LastIndexOf('/');
        return index < 0 ? string.Empty : entryPath.Substring(0, index + 1);
    }

    private static string GetFileName(string entryPath)
    {
        int index = entryPath.LastIndexOf('/');
        return index < 0 ? entryPath : entryPath.Substring(index + 1);
    }

    private readonly struct Relationship
    {
        public readonly string Id;
        public readonly string Type;
        public readonly string Target;

        public Relationship(string id, string type, string target)
        {
            Id = id;
            Type = type;
            Target = target;
        }
    }
}
