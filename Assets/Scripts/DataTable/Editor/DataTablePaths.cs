using System.IO;
using UnityEngine;

/// <summary>
/// DataTable 툴이 쓰는 경로 상수. (별도 설정 파일 없이 코드에 둔다.)
/// </summary>
public static class DataTablePaths
{
    /// <summary>
    /// Excel 파일 폴더. 프로젝트 루트 기준.
    /// </summary>
    public const string ExcelFolder = "ExcelDataTable";

    /// <summary>
    /// 생성 코드 폴더.
    /// </summary>
    public const string GeneratedCodeFolder = "Assets/Scripts/DataTable/Generated";

    /// <summary>
    /// DataTableConfig asset 폴더.
    /// </summary>
    public const string ConfigFolder = "Assets/Datas/DataTableConfig";

    /// <summary>
    /// DataTableConfig asset 경로.
    /// </summary>
    public const string ConfigAssetPath = ConfigFolder + "/DataTableConfig.asset";

    /// <summary>
    /// ResourceManager.LoadAsset의 기준 폴더.
    /// </summary>
    public const string BundleRootFolder = "Assets/Datas_Bundle";

    /// <summary>
    /// Binary 파일 폴더. BundleRootFolder 기준 상대 경로. (생성된 DataTableManager가 로드 키로 사용)
    /// </summary>
    public const string BinaryFolderInBundle = "DataTable";

    /// <summary>
    /// Binary 파일 폴더.
    /// </summary>
    public const string BinaryFolder = BundleRootFolder + "/" + BinaryFolderInBundle;

    /// <summary>
    /// Binary 파일 확장자. Unity가 TextAsset으로 임포트하는 확장자여야 한다.
    /// </summary>
    public const string BinaryExtension = ".bytes";

    /// <summary>
    /// Excel 파일 확장자.
    /// </summary>
    public const string ExcelExtension = ".xlsx";

    /// <summary>
    /// 생성되는 DataTableManager class 이름.
    /// </summary>
    public const string ManagerClassName = "DataTableManager";

    /// <summary>
    /// 프로젝트 루트의 절대 경로.
    /// </summary>
    public static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);

    /// <summary>
    /// Excel 파일 폴더의 절대 경로.
    /// </summary>
    public static string ExcelFolderFullPath => Path.Combine(ProjectRoot, ExcelFolder);

    /// <summary>
    /// ExcelDataTable 기준 상대 경로를 절대 경로로 바꾼다.
    /// </summary>
    public static string GetExcelFullPath(string excelFile)
    {
        return Path.Combine(ExcelFolderFullPath, excelFile);
    }

    /// <summary>
    /// 프로젝트 루트 기준 경로(Assets/...)를 절대 경로로 바꾼다.
    /// </summary>
    public static string GetProjectFullPath(string projectPath)
    {
        return Path.Combine(ProjectRoot, projectPath);
    }
}
