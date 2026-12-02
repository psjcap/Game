using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// DataTable 목록 설정. 테이블마다 이름과 (Excel 파일, Sheet) 목록, 코드/데이터 생성 여부를 가진다.
/// asset은 DataTablePaths.ConfigAssetPath에 하나만 둔다. 편집은 DataTableWindow(Tools/DataTable)에서 한다.
/// </summary>
public class DataTableConfig : ScriptableObject
{
    /// <summary>
    /// 테이블을 이루는 Sheet 하나. (Excel 파일, Sheet 이름)
    /// </summary>
    [Serializable]
    public class SheetEntry
    {
        [SerializeField] private string _excelFile = string.Empty;
        [SerializeField] private string _sheetName = string.Empty;

        /// <summary>
        /// ExcelDataTable 폴더 기준 상대 경로. 구분자는 '/'.
        /// </summary>
        public string ExcelFile
        {
            get => _excelFile;
            set => _excelFile = value;
        }

        /// <summary>
        /// Sheet 이름.
        /// </summary>
        public string SheetName
        {
            get => _sheetName;
            set => _sheetName = value;
        }
    }

    /// <summary>
    /// 테이블 하나. 여러 Sheet를 가지면 모든 Sheet의 구조가 같아야 하며 데이터는 순서대로 이어 붙인다.
    /// </summary>
    [Serializable]
    public class TableEntry
    {
        [SerializeField] private string _name = string.Empty;
        [SerializeField] private bool _generateCode = true;
        [SerializeField] private bool _generateData = true;
        [SerializeField] private List<SheetEntry> _sheets = new List<SheetEntry>();

        /// <summary>
        /// 테이블명. class 이름과 Binary 파일 이름이 된다.
        /// </summary>
        public string Name
        {
            get => _name;
            set => _name = value;
        }

        /// <summary>
        /// 코드 생성 대상인지.
        /// </summary>
        public bool GenerateCode
        {
            get => _generateCode;
            set => _generateCode = value;
        }

        /// <summary>
        /// 데이터 생성 대상인지.
        /// </summary>
        public bool GenerateData
        {
            get => _generateData;
            set => _generateData = value;
        }

        public List<SheetEntry> Sheets => _sheets;
    }

    [SerializeField] private List<TableEntry> _tables = new List<TableEntry>();

    public List<TableEntry> Tables => _tables;

    /// <summary>
    /// 설정 asset을 읽는다. 없으면 새로 만든다.
    /// </summary>
    public static DataTableConfig LoadOrCreate()
    {
        DataTableConfig config = AssetDatabase.LoadAssetAtPath<DataTableConfig>(DataTablePaths.ConfigAssetPath);
        if (config != null)
            return config;

        string folder = DataTablePaths.GetProjectFullPath(DataTablePaths.ConfigFolder);
        if (!Directory.Exists(folder))
        {
            Directory.CreateDirectory(folder);
            AssetDatabase.Refresh();
        }

        config = CreateInstance<DataTableConfig>();
        AssetDatabase.CreateAsset(config, DataTablePaths.ConfigAssetPath);
        AssetDatabase.SaveAssets();
        return config;
    }
}
